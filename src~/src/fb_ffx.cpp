// FSR upscaling and FSR frame generation through AMD's FFX API (FSR SDK 2.3.0). The .md files named here are in the SDK under
// Kits/FidelityFX/docs/.
// g_fg and g_upscale are made again when the size, the flags or a format changes. The old one is destroyed later, once the GPU
// is done with it (ReplacedContexts). If a configuration can't be created, it is not tried again every frame (g_*FailedKey).
//
// g_fgLock: AMD wants Present and the frame generation calls kept apart when they may run at the same time
// (frame-interpolation-api.md, "Thread safety"). The generation callback runs inside Present and must not take the lock.
#include "fb.h"

#include "api/include/ffx_api.h"
#include "api/include/ffx_api_types.h"
#include "api/include/dx12/ffx_api_dx12.h"
#include "framegeneration/include/ffx_framegeneration.h"
#include "framegeneration/include/dx12/ffx_api_framegeneration_dx12.h"
#include "upscalers/include/ffx_upscale.h"
#include "denoisers/include/ffx_denoiser.h"

#include <atomic>
#include <cstring>
#include <mutex>
#include <utility>
#include <vector>

namespace fb
{
namespace
{
PfnFfxCreateContext p_create = nullptr;
PfnFfxDestroyContext p_destroy = nullptr;
PfnFfxConfigure p_configure = nullptr;
PfnFfxQuery p_query = nullptr;
PfnFfxDispatch p_dispatch = nullptr;
bool g_loaded = false;

ffxContext g_upscale = nullptr;
// A change of these needs a new context. The render size is not in here, the context is big enough for every mode.
struct UpscaleKey
{
    uint32_t w = 0, h = 0, flags = 0;
    bool operator==(const UpscaleKey& o) const { return w == o.w && h == o.h && flags == o.flags; }
} g_upscaleKey, g_upscaleFailedKey;

ffxContext g_denoiser = nullptr;
struct DenoiserKey
{
    uint32_t w = 0, h = 0, signals = 0;
    bool operator==(const DenoiserKey& o) const { return w == o.w && h == o.h && signals == o.signals; }
} g_denoiserKey;
bool g_denoiserDll = false;

ffxContext g_swapCtx = nullptr;
IDXGISwapChain4* g_ffxSwapChain = nullptr; // not ours, configure needs exactly this pointer
DXGI_FORMAT g_backBufferFormat = DXGI_FORMAT_UNKNOWN;
ffxContext g_fg = nullptr;
struct FgKey
{
    uint32_t w = 0, h = 0, flags = 0, hudlessFormat = 0, backBufferFormat = 0;
    bool operator==(const FgKey& o) const
    {
        return w == o.w && h == o.h && flags == o.flags && hudlessFormat == o.hudlessFormat && backBufferFormat == o.backBufferFormat;
    }
} g_fgKey, g_fgFailedKey;
std::mutex g_fgLock;
std::atomic<uint64_t> g_lockUses{0}, g_lockContended{0};

void AcquireFgLock()
{
    if (!g_fgLock.try_lock())
    {
        ++g_lockContended;
        g_fgLock.lock();
    }
    ++g_lockUses;
}

struct FgGuard
{
    FgGuard() { AcquireFgLock(); }
    ~FgGuard() { g_fgLock.unlock(); }
    FgGuard(const FgGuard&) = delete;
    FgGuard& operator=(const FgGuard&) = delete;
};

uint64_t g_frameId = 0;     // has to go up by exactly one per frame (frame-interpolation-api.md)

// Has to be chained into every create call, and into queries without a context (ffx-api.md).
ffxCreateBackendDX12Desc BackendDesc()
{
    ffxCreateBackendDX12Desc b{};
    b.header.type = FFX_API_CREATE_CONTEXT_DESC_TYPE_BACKEND_DX12;
    b.device = G().device;
    return b;
}

void ProviderVersion(ffxContext* ctx, char* out, size_t cap)
{
    ffxQueryGetProviderVersion q{};
    q.header.type = FFX_API_QUERY_DESC_TYPE_GET_PROVIDER_VERSION;
    if (p_query(ctx, &q.header) == FFX_API_RETURN_OK && q.versionName)
    {
        std::lock_guard<std::mutex> guard(G().lock);
        strncpy(out, q.versionName, cap - 1);
    }
}

uint32_t ToFfxQuality(int32_t quality)
{
    switch (quality)
    {
    case kQualityNativeAA: return FFX_UPSCALE_QUALITY_MODE_NATIVEAA;
    case kQualityQuality: return FFX_UPSCALE_QUALITY_MODE_QUALITY;
    case kQualityBalanced: return FFX_UPSCALE_QUALITY_MODE_BALANCED;
    case kQualityPerformance: return FFX_UPSCALE_QUALITY_MODE_PERFORMANCE;
    case kQualityUltraPerformance: return FFX_UPSCALE_QUALITY_MODE_ULTRA_PERFORMANCE;
    default: return FFX_UPSCALE_QUALITY_MODE_QUALITY;
    }
}

// FFX doesn't wait for the GPU when it destroys a context. If a frame still uses it, AMD cards lose the device (D3D12 debug
// layer: "FSR3UPSCALER_DilatedDepth is referenced by GPU operations in-flight").
struct ReplacedContexts
{
    std::vector<std::pair<ffxContext, UINT64>> list; // with the fence value of the last frame that may use it

    // Render thread.
    void Add(ffxContext& context)
    {
        if (context)
            list.emplace_back(context, G().d3d12 ? G().d3d12->GetNextFrameFenceValue() : 0);
        context = nullptr;
    }
    void DestroyFinished()
    {
        if (list.empty() || !G().d3d12)
            return;
        ID3D12Fence* fence = G().d3d12->GetFrameFence();
        while (!list.empty() && fence && fence->GetCompletedValue() >= list.front().second)
        {
            p_destroy(&list.front().first, nullptr);
            list.erase(list.begin());
        }
    }
    void DestroyAll()
    {
        for (auto& entry : list)
            p_destroy(&entry.first, nullptr);
        list.clear();
    }
} g_oldUpscale, g_oldDenoiser, g_oldFg; // g_oldFg needs g_fgLock

void StopFrameGeneration()
{
    if (g_fg)
    {
        // Switching it off first waits for work that is still running (frame-interpolation-api.md).
        ffxConfigureDescFrameGeneration c{};
        c.header.type = FFX_API_CONFIGURE_DESC_TYPE_FRAMEGENERATION;
        c.swapChain = g_ffxSwapChain;
        c.frameGenerationEnabled = false;
        p_configure(&g_fg, &c.header);
    }
    g_oldFg.Add(g_fg);
    g_fgKey = {};
}

// kAbsent: not in this build. kRejected: a file is there but its signature is wrong, so we don't use FSR at all.
enum class DllState { kAbsent, kLoaded, kRejected };

DllState LoadSigned(const wchar_t* name, HMODULE* out)
{
    const std::wstring path = PluginDirectory() + L"\\" + name;
    if (GetFileAttributesW(path.c_str()) == INVALID_FILE_ATTRIBUTES)
    {
        Log(kLogInfo, "%ls is not in this build", name);
        return DllState::kAbsent;
    }
    if (!VerifySignature(path, L"Advanced Micro Devices"))
    {
        ReportError("%ls failed AMD signature verification - FSR disabled", name);
        return DllState::kRejected;
    }
    *out = LoadRuntimeDll(name);
    return *out ? DllState::kLoaded : DllState::kRejected;
}

void FfxMessage(uint32_t type, const wchar_t* message)
{
    char utf8[512] = {};
    WideCharToMultiByte(CP_UTF8, 0, message ? message : L"", -1, utf8, sizeof(utf8) - 1, nullptr, nullptr);
    Log(type == FFX_API_MESSAGE_TYPE_ERROR ? kLogError : kLogWarn, "FSR: %s", utf8);
}

ffxReturnCode_t DispatchFrameGenerationCallback(ffxDispatchDescFrameGeneration* params, void* userCtx)
{
    return p_dispatch(reinterpret_cast<ffxContext*>(userCtx), &params->header);
}
}

bool FFX_Load()
{
    // The loader finds the other two by name, so load them first, by full path.
    HMODULE upscaler = nullptr, framegen = nullptr, loader = nullptr;
    const DllState u = LoadSigned(L"amd_fidelityfx_upscaler_dx12.dll", &upscaler);
    if (u == DllState::kRejected)
        return false;
    const DllState fg = LoadSigned(L"amd_fidelityfx_framegeneration_dx12.dll", &framegen);
    if (fg == DllState::kRejected || (u == DllState::kAbsent && fg == DllState::kAbsent))
        return false;
    HMODULE denoiser = nullptr;
    const DllState d = LoadSigned(L"amd_fidelityfx_denoiser_dx12.dll", &denoiser);
    if (d == DllState::kRejected)
        return false;
    g_denoiserDll = d == DllState::kLoaded;
    if (LoadSigned(L"amd_fidelityfx_loader_dx12.dll", &loader) != DllState::kLoaded)
        return false;
    const bool haveUpscaler = u == DllState::kLoaded, haveFramegen = fg == DllState::kLoaded;
    p_create = reinterpret_cast<PfnFfxCreateContext>(GetProcAddress(loader, "ffxCreateContext"));
    p_destroy = reinterpret_cast<PfnFfxDestroyContext>(GetProcAddress(loader, "ffxDestroyContext"));
    p_configure = reinterpret_cast<PfnFfxConfigure>(GetProcAddress(loader, "ffxConfigure"));
    p_query = reinterpret_cast<PfnFfxQuery>(GetProcAddress(loader, "ffxQuery"));
    p_dispatch = reinterpret_cast<PfnFfxDispatch>(GetProcAddress(loader, "ffxDispatch"));
    g_loaded = p_create && p_destroy && p_configure && p_query && p_dispatch;
    G().caps.ffxLoaded = g_loaded ? 1 : 0;
    Log(g_loaded ? kLogInfo : kLogError, "FSR runtime %s (upscaler dll: %s, frame generation dll: %s)", g_loaded ? "loaded" : "failed to load",
        haveUpscaler ? "yes" : "no", haveFramegen ? "yes" : "no");
    return g_loaded;
}

bool FFX_Active()
{
    return g_loaded;
}

bool FFX_OptimalRenderSize(int quality, uint32_t outW, uint32_t outH, uint32_t* rw, uint32_t* rh)
{
    if (!g_loaded || !G().device)
        return false;
    ffxQueryDescUpscaleGetRenderResolutionFromQualityMode q{};
    q.header.type = FFX_API_QUERY_DESC_TYPE_UPSCALE_GETRENDERRESOLUTIONFROMQUALITYMODE;
    q.displayWidth = outW;
    q.displayHeight = outH;
    q.qualityMode = ToFfxQuality(quality);
    q.pOutRenderWidth = rw;
    q.pOutRenderHeight = rh;
    ffxCreateBackendDX12Desc backend = BackendDesc();
    q.header.pNext = &backend.header;
    return p_query(nullptr, &q.header) == FFX_API_RETURN_OK && *rw > 0 && *rh > 0;
}

// The caller must have hooks switched off (DepthGuard), because FSR creates the real swap chain through the same factory.
HRESULT FFX_CreateSwapChainForHwnd(IDXGIFactory* factory, ID3D12CommandQueue* queue, HWND hwnd, const DXGI_SWAP_CHAIN_DESC1* desc,
                                   const DXGI_SWAP_CHAIN_FULLSCREEN_DESC* fullscreen, IDXGISwapChain4** out)
{
    if (!g_loaded)
        return E_FAIL;
    // FSR allows only one per window, and Unity has already let go of the old one.
    if (g_swapCtx)
        FFX_OnSwapChainReleased();

    DXGI_SWAP_CHAIN_DESC1 d = *desc;
    DXGI_SWAP_CHAIN_FULLSCREEN_DESC fs{};
    if (fullscreen)
        fs = *fullscreen;

    ffxCreateContextDescFrameGenerationSwapChainForHwndDX12 c{};
    c.header.type = FFX_API_CREATE_CONTEXT_DESC_TYPE_FRAMEGENERATIONSWAPCHAIN_FOR_HWND_DX12;
    c.swapchain = out;
    c.hwnd = hwnd;
    c.desc = &d;
    c.fullscreenDesc = fullscreen ? &fs : nullptr;
    c.dxgiFactory = factory;
    c.gameQueue = queue;
    ffxCreateContextDescFrameGenerationSwapChainVersionDX12 v{};
    v.header.type = FFX_API_CREATE_CONTEXT_DESC_TYPE_FRAMEGENERATIONSWAPCHAIN_VERSION_DX12;
    v.version = FFX_FRAMEGENERATION_SWAPCHAIN_DX12_VERSION;
    c.header.pNext = &v.header;

    ffxReturnCode_t r = p_create(&g_swapCtx, &c.header, nullptr);
    if (r != FFX_API_RETURN_OK || !*out)
    {
        g_swapCtx = nullptr;
        Log(kLogWarn, "FSR frame-interpolation swap chain creation failed (ffx %u)", r);
        return E_FAIL;
    }
    g_ffxSwapChain = *out;
    g_backBufferFormat = desc->Format;
    G().caps.ffxFgReady = 1;
    ProviderVersion(&g_swapCtx, G().caps.ffxFgVersion, sizeof(G().caps.ffxFgVersion));
    return S_OK;
}

// AMD's order: frame generation first, then its swap chain, then the last reference to the swap chain
// (frame-interpolation-swap-chain.md, "Shutdown").
void FFX_OnSwapChainReleased()
{
    if (!g_loaded)
        return;
    FgGuard guard;
    StopFrameGeneration();
    g_oldFg.DestroyAll();
    if (g_swapCtx)
        p_destroy(&g_swapCtx, nullptr);
    g_swapCtx = nullptr;
    g_ffxSwapChain = nullptr;
    G().caps.ffxFgReady = 0;
    if (g_lockUses > 1)
        Log(kLogInfo, "FSR FG lock: contended %llu of %llu", static_cast<unsigned long long>(g_lockContended.load()),
            static_cast<unsigned long long>(g_lockUses.load()));
}

void FFX_PresentLock(bool lock)
{
    if (lock)
        AcquireFgLock();
    else
        g_fgLock.unlock();
}

// The swap chain must not use the camera's textures any more, they may be about to go.
void FFX_FrameGenerationOff()
{
    if (!g_loaded)
        return;
    FgGuard guard;
    if (!g_fg || !g_ffxSwapChain)
        return;
    ffxConfigureDescFrameGeneration c{};
    c.header.type = FFX_API_CONFIGURE_DESC_TYPE_FRAMEGENERATION;
    c.swapChain = g_ffxSwapChain;
    c.frameGenerationEnabled = false;
    c.frameID = ++g_frameId;
    ffxReturnCode_t r = p_configure(&g_fg, &c.header);
    if (r != FFX_API_RETURN_OK)
        Log(kLogWarn, "FSR frame generation disable failed (ffx %u)", r);
    G().caps.fgPresenting = 0;
}

bool FFX_Evaluate(ID3D12GraphicsCommandList* cl, const Frame& f, const Settings& s)
{
    if (!g_loaded || !G().device)
        return false;
    uint32_t flags = 0;
    if (f.flags & kFrameDepthInverted)
        flags |= FFX_UPSCALE_ENABLE_DEPTH_INVERTED;
    if (s.hdr)
        flags |= FFX_UPSCALE_ENABLE_HIGH_DYNAMIC_RANGE;
    if (s.autoExposure)
        flags |= FFX_UPSCALE_ENABLE_AUTO_EXPOSURE;
    if (s.debugView)
        flags |= FFX_UPSCALE_ENABLE_DEBUG_VISUALIZATION;

    g_oldUpscale.DestroyFinished();
    const UpscaleKey key{f.outputWidth, f.outputHeight, flags};
    if (!g_upscale && key == g_upscaleFailedKey)
        return false;
    if (!g_upscale || !(g_upscaleKey == key))
    {
        g_oldUpscale.Add(g_upscale);
        ffxCreateContextDescUpscale c{};
        c.header.type = FFX_API_CREATE_CONTEXT_DESC_TYPE_UPSCALE;
        c.flags = flags;
        c.maxRenderSize = {f.outputWidth, f.outputHeight};
        c.maxUpscaleSize = {f.outputWidth, f.outputHeight};
        c.fpMessage = &FfxMessage;
        ffxCreateContextDescUpscaleVersion v{};
        v.header.type = FFX_API_CREATE_CONTEXT_DESC_TYPE_UPSCALE_VERSION;
        v.version = FFX_UPSCALER_VERSION;
        ffxCreateBackendDX12Desc backend = BackendDesc();
        c.header.pNext = &v.header;
        v.header.pNext = &backend.header;
        ffxReturnCode_t r = p_create(&g_upscale, &c.header, nullptr);
        if (r != FFX_API_RETURN_OK)
        {
            g_upscale = nullptr;
            g_upscaleFailedKey = key;
            ReportError("FSR upscaler context creation failed (ffx %u)", r);
            return false;
        }
        g_upscaleKey = key;
        G().caps.ffxUpscalerReady = 1;
        ProviderVersion(&g_upscale, G().caps.ffxUpscalerVersion, sizeof(G().caps.ffxUpscalerVersion));
        Log(kLogInfo, "FSR upscaler context: %ux%u flags 0x%X provider '%s'", f.outputWidth, f.outputHeight, flags, G().caps.ffxUpscalerVersion);
    }

    ffxDispatchDescUpscale d{};
    d.header.type = FFX_API_DISPATCH_DESC_TYPE_UPSCALE;
    d.commandList = cl;
    d.color = ffxApiGetResourceDX12(static_cast<ID3D12Resource*>(f.color), FFX_API_RESOURCE_STATE_PIXEL_COMPUTE_READ);
    d.depth = ffxApiGetResourceDX12(static_cast<ID3D12Resource*>(f.depth), FFX_API_RESOURCE_STATE_PIXEL_COMPUTE_READ);
    d.motionVectors = ffxApiGetResourceDX12(static_cast<ID3D12Resource*>(f.motion), FFX_API_RESOURCE_STATE_PIXEL_COMPUTE_READ);
    d.exposure = ffxApiGetResourceDX12(static_cast<ID3D12Resource*>(f.exposure), FFX_API_RESOURCE_STATE_PIXEL_COMPUTE_READ);
    d.reactive = ffxApiGetResourceDX12(nullptr);
    d.transparencyAndComposition = ffxApiGetResourceDX12(nullptr);
    d.output = ffxApiGetResourceDX12(static_cast<ID3D12Resource*>(f.output), FFX_API_RESOURCE_STATE_UNORDERED_ACCESS);
    d.jitterOffset = {f.jitterX, f.jitterY};
    // FSR wants the motion in pixels of the render size.
    d.motionVectorScale = {f.mvScaleX * f.renderWidth, f.mvScaleY * f.renderHeight};
    d.renderSize = {f.renderWidth, f.renderHeight};
    d.upscaleSize = {f.outputWidth, f.outputHeight};
    d.enableSharpening = s.sharpness > 0.f;
    d.sharpness = s.sharpness;
    d.frameTimeDelta = f.frameTimeMs;
    d.preExposure = f.preExposure > 0.f ? f.preExposure : 1.f;
    d.reset = (f.flags & kFrameReset) != 0;
    d.cameraNear = f.cameraNear;
    d.cameraFar = f.cameraFar;
    d.cameraFovAngleVertical = f.cameraFovY;
    d.viewSpaceToMetersFactor = 1.f; // 1 Unity unit = 1 metre
    d.flags = s.debugView ? FFX_UPSCALE_FLAG_DRAW_DEBUG_VIEW : 0;
    ffxReturnCode_t r = p_dispatch(&g_upscale, &d.header);
    if (r != FFX_API_RETURN_OK)
    {
        Log(kLogWarn, "FSR upscale dispatch failed (ffx %u)", r);
        return false;
    }
    return true;
}

// Asks AMD's file whether this card can do FSR Ray Regeneration (denoising.md, 2.3). It needs a Radeon RX 9000.
void FFX_ProbeDenoiser()
{
    if (!g_loaded || !g_denoiserDll || !G().device)
        return;
    uint64_t count = 0;
    ffxQueryDescGetVersions q{};
    q.header.type = FFX_API_QUERY_DESC_TYPE_GET_VERSIONS;
    q.createDescType = FFX_API_EFFECT_ID_DENOISER;
    q.device = G().device;
    q.outputCount = &count;
    ffxReturnCode_t r = p_query(nullptr, &q.header);
    std::vector<uint64_t> ids(static_cast<size_t>(count));
    std::vector<const char*> names(static_cast<size_t>(count));
    if (r == FFX_API_RETURN_OK && count > 0)
    {
        q.versionIds = ids.data();
        q.versionNames = names.data();
        r = p_query(nullptr, &q.header);
    }
    const bool ready = r == FFX_API_RETURN_OK && count > 0;
    std::lock_guard<std::mutex> guard(G().lock);
    G().caps.ffxDenoiserReady = ready ? 1 : 0;
    if (ready && names[0])
        strncpy(G().caps.ffxDenoiserVersion, names[0], sizeof(G().caps.ffxDenoiserVersion) - 1);
    Log(kLogInfo, "FSR Ray Regeneration %s (ffx %u, %llu versions) %s", ready ? "available" : "not available on this card", r,
        static_cast<unsigned long long>(count), G().caps.ffxDenoiserVersion);
}

// Not tested on a Radeon RX 9000 yet. DoDenoise has already put the textures into the right states.
bool FFX_Denoise(ID3D12GraphicsCommandList* cl, const Denoise& f)
{
    if (!g_loaded || !G().device || !G().caps.ffxDenoiserReady)
        return false;
    g_oldDenoiser.DestroyFinished();
    const DenoiserKey key{f.width, f.height, f.signals};
    if (!g_denoiser || !(g_denoiserKey == key))
    {
        g_oldDenoiser.Add(g_denoiser);
        ffxCreateContextDescDenoiser c{};
        c.header.type = FFX_API_CREATE_CONTEXT_DESC_TYPE_DENOISER;
        c.version = FFX_DENOISER_VERSION;
        c.maxRenderSize = {f.width, f.height};
        c.signalFlags = f.signals;
        ffxCreateBackendDX12Desc backend = BackendDesc();
        c.header.pNext = &backend.header;
        const ffxReturnCode_t r = p_create(&g_denoiser, &c.header, nullptr);
        if (r != FFX_API_RETURN_OK)
        {
            g_denoiser = nullptr;
            ReportError("FSR Ray Regeneration context creation failed (ffx %u)", r);
            return false;
        }
        g_denoiserKey = key;
        Log(kLogInfo, "FSR Ray Regeneration context: %ux%u signals 0x%X", f.width, f.height, f.signals);
    }
    const auto input = [](void* t) { return ffxApiGetResourceDX12(static_cast<ID3D12Resource*>(t), FFX_API_RESOURCE_STATE_PIXEL_COMPUTE_READ); };
    const auto output = [](void* t) { return ffxApiGetResourceDX12(static_cast<ID3D12Resource*>(t), FFX_API_RESOURCE_STATE_UNORDERED_ACCESS); };
    ffxDispatchDescDenoiser d{};
    d.header.type = FFX_API_DISPATCH_DESC_TYPE_DENOISER;
    d.commandList = cl;
    d.linearDepth = input(f.linearDepth);
    d.motionVectors = input(f.motion);
    d.normals = input(f.normals);
    d.specularAlbedo = input(f.specularAlbedo);
    d.diffuseAlbedo = input(f.diffuseAlbedo);
    d.motionVectorScale = {1.f, 1.f, 1.f};
    d.jitterOffsets = {f.jitter[0], f.jitter[1]};
    d.cameraPositionDelta = {f.cameraDelta[0], f.cameraDelta[1], f.cameraDelta[2]};
    static_assert(sizeof(d.view) == sizeof(f.view), "FfxApiMatrix4x4 is 16 floats");
    memcpy(&d.view, f.view, sizeof(d.view));
    memcpy(&d.projection, f.projection, sizeof(d.projection));
    d.linearDepthBounds = {0.f, f.farClip};
    d.renderSize = {f.width, f.height};
    d.frameIndex = f.frameIndex;
    d.flags = f.reset ? FFX_DENOISER_DISPATCH_RESET : 0;

    ffxDispatchDescHeader* last = &d.header;
    ffxDispatchDescDenoiserDominantLight sun{};
    ffxDispatchDescDenoiserAmbientOcclusion occlusion{};
    ffxDispatchDescDenoiserIndirectDiffuse diffuse{};
    ffxDispatchDescDenoiserIndirectSpecular specular{};
    const auto link = [&](auto& desc, uint32_t flag, uint64_t type, int i)
    {
        if (!(f.signals & flag))
            return;
        desc.header.type = type;
        desc.signal.input = input(f.input[i]);
        desc.signal.output = output(f.output[i]);
        last->pNext = &desc.header;
        last = &desc.header;
    };
    sun.direction = {f.sunDirection[0], f.sunDirection[1], f.sunDirection[2]};
    sun.emission = {f.sunColor[0], f.sunColor[1], f.sunColor[2]};
    sun.angularRadius = f.sunRadius;
    link(sun, FFX_DENOISER_SIGNAL_DOMINANT_LIGHT_VISIBILITY, FFX_API_DISPATCH_DESC_TYPE_DENOISER_DOMINANT_LIGHT, 0);
    link(occlusion, FFX_DENOISER_SIGNAL_AMBIENT_OCCLUSION, FFX_API_DISPATCH_DESC_TYPE_DENOISER_AMBIENT_OCCLUSION, 1);
    link(diffuse, FFX_DENOISER_SIGNAL_INDIRECT_DIFFUSE, FFX_API_DISPATCH_DESC_TYPE_DENOISER_INDIRECT_DIFFUSE, 1);
    link(specular, FFX_DENOISER_SIGNAL_INDIRECT_SPECULAR, FFX_API_DISPATCH_DESC_TYPE_DENOISER_INDIRECT_SPECULAR, 2);
    const ffxReturnCode_t r = p_dispatch(&g_denoiser, &d.header);
    if (r != FFX_API_RETURN_OK)
    {
        ReportError("FSR Ray Regeneration dispatch failed (ffx %u)", r);
        return false;
    }
    return true;
}

// AMD wants configure once per frame with the next frameID, then prepare, also while no frames are generated
// (frame-interpolation-api.md).
void FFX_PrepareFrameGeneration(ID3D12GraphicsCommandList* cl, const Frame& f, const Settings& s)
{
    if (!g_loaded)
        return;
    FgGuard guard;
    if (!g_swapCtx || !g_ffxSwapChain || !G().device)
        return;

    uint32_t hudlessFormat = FFX_API_SURFACE_FORMAT_UNKNOWN;
    if (f.hudless)
        hudlessFormat = ffxApiGetSurfaceFormatDX12(static_cast<ID3D12Resource*>(f.hudless)->GetDesc().Format);
    if (G().caps.backbufferFormat != 0)
        g_backBufferFormat = static_cast<DXGI_FORMAT>(G().caps.backbufferFormat);
    uint32_t flags = 0;
    if (f.flags & kFrameDepthInverted)
        flags |= FFX_FRAMEGENERATION_ENABLE_DEPTH_INVERTED;
    if (g_backBufferFormat == DXGI_FORMAT_R16G16B16A16_FLOAT || g_backBufferFormat == DXGI_FORMAT_R10G10B10A2_UNORM)
        flags |= FFX_FRAMEGENERATION_ENABLE_HIGH_DYNAMIC_RANGE;

    g_oldFg.DestroyFinished();
    const FgKey key{f.outputWidth, f.outputHeight, flags, hudlessFormat, static_cast<uint32_t>(g_backBufferFormat)};
    if (!g_fg && key == g_fgFailedKey)
        return;
    if (!g_fg || !(g_fgKey == key))
    {
        StopFrameGeneration();
        ffxCreateContextDescFrameGeneration c{};
        c.header.type = FFX_API_CREATE_CONTEXT_DESC_TYPE_FRAMEGENERATION;
        c.flags = flags;
        c.displaySize = {f.outputWidth, f.outputHeight};
        c.maxRenderSize = {f.outputWidth, f.outputHeight};
        c.backBufferFormat = ffxApiGetSurfaceFormatDX12(g_backBufferFormat);
        ffxCreateContextDescFrameGenerationVersion v{};
        v.header.type = FFX_API_CREATE_CONTEXT_DESC_TYPE_FRAMEGENERATION_VERSION;
        v.version = FFX_FRAMEGENERATION_VERSION;
        ffxCreateBackendDX12Desc backend = BackendDesc();
        ffxCreateContextDescFrameGenerationHudless hudless{};
        hudless.header.type = FFX_API_CREATE_CONTEXT_DESC_TYPE_FRAMEGENERATION_HUDLESS;
        hudless.hudlessBackBufferFormat = hudlessFormat;
        c.header.pNext = &v.header;
        v.header.pNext = &backend.header;
        if (hudlessFormat != FFX_API_SURFACE_FORMAT_UNKNOWN)
            backend.header.pNext = &hudless.header;
        ffxReturnCode_t r = p_create(&g_fg, &c.header, nullptr);
        if (r != FFX_API_RETURN_OK)
        {
            g_fg = nullptr;
            g_fgFailedKey = key;
            ReportError("FSR frame generation context creation failed (ffx %u)", r);
            return;
        }
        g_fgKey = key;
        Log(kLogInfo, "FSR frame generation context: %ux%u, back buffer DXGI format %d, hudless FfxApiSurfaceFormat %u", f.outputWidth, f.outputHeight,
            static_cast<int>(g_backBufferFormat), hudlessFormat);
    }

    const bool enabled = (f.flags & kFrameGenerateFrames) && (f.flags & kFrameGameplay) && f.depth && f.motion;
    ffxConfigureDescFrameGeneration c{};
    c.header.type = FFX_API_CONFIGURE_DESC_TYPE_FRAMEGENERATION;
    c.swapChain = g_ffxSwapChain;
    c.frameGenerationCallback = &DispatchFrameGenerationCallback;
    c.frameGenerationCallbackUserContext = &g_fg;
    c.frameGenerationEnabled = enabled;
    c.allowAsyncWorkloads = false;
    c.HUDLessColor = f.hudless ? ffxApiGetResourceDX12(static_cast<ID3D12Resource*>(f.hudless), FFX_API_RESOURCE_STATE_COMMON)
                               : ffxApiGetResourceDX12(nullptr);
    c.flags = s.debugView ? (FFX_FRAMEGENERATION_FLAG_DRAW_DEBUG_TEAR_LINES | FFX_FRAMEGENERATION_FLAG_DRAW_DEBUG_PACING_LINES) : 0;
    c.onlyPresentGenerated = false;
    c.generationRect = {0, 0, static_cast<int32_t>(f.outputWidth), static_cast<int32_t>(f.outputHeight)};
    c.frameID = ++g_frameId;
    ffxReturnCode_t r = p_configure(&g_fg, &c.header);
    if (r != FFX_API_RETURN_OK)
    {
        Log(kLogWarn, "FSR frame generation configure failed (ffx %u)", r);
        return;
    }
    G().caps.fgPresenting = enabled ? 1 : 0;
    if (!enabled)
        return; // configure had to run anyway to count frameID up

    // Needs the same frameID as the configure call.
    ffxDispatchDescFrameGenerationPrepareV2 p{};
    p.header.type = FFX_API_DISPATCH_DESC_TYPE_FRAMEGENERATION_PREPARE_V2;
    p.frameID = g_frameId;
    p.flags = c.flags;
    p.commandList = cl;
    p.renderSize = {f.renderWidth, f.renderHeight};
    p.jitterOffset = {f.jitterX, f.jitterY};
    p.motionVectorScale = {f.mvScaleX * f.renderWidth, f.mvScaleY * f.renderHeight};
    p.frameTimeDelta = f.frameTimeMs;
    p.reset = (f.flags & kFrameReset) != 0;
    p.cameraNear = f.cameraNear;
    p.cameraFar = f.cameraFar;
    p.cameraFovAngleVertical = f.cameraFovY;
    p.viewSpaceToMetersFactor = 1.f;
    p.depth = ffxApiGetResourceDX12(static_cast<ID3D12Resource*>(f.depth), FFX_API_RESOURCE_STATE_PIXEL_COMPUTE_READ);
    p.motionVectors = ffxApiGetResourceDX12(static_cast<ID3D12Resource*>(f.motion), FFX_API_RESOURCE_STATE_PIXEL_COMPUTE_READ);
    memcpy(p.cameraPosition, f.cameraPos, sizeof(p.cameraPosition));
    memcpy(p.cameraUp, f.cameraUp, sizeof(p.cameraUp));
    memcpy(p.cameraRight, f.cameraRight, sizeof(p.cameraRight));
    memcpy(p.cameraForward, f.cameraFwd, sizeof(p.cameraForward));
    r = p_dispatch(&g_fg, &p.header);
    if (r != FFX_API_RETURN_OK)
        Log(kLogWarn, "FSR frame generation prepare failed (ffx %u)", r);
}

// Runs while the device still exists. The DLLs stay loaded.
void FFX_Shutdown()
{
    if (!g_loaded)
        return;
    g_oldUpscale.Add(g_upscale);
    g_upscaleKey = {};
    g_oldUpscale.DestroyAll();
    g_oldDenoiser.Add(g_denoiser);
    g_denoiserKey = {};
    g_oldDenoiser.DestroyAll();
    FFX_OnSwapChainReleased();
}
}
