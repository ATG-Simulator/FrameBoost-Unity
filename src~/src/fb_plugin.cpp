// Plugin entry points: everything that Unity and C# call.
// We record our own command lists and submit them through Unity. All of Unity's textures have to be in
// D3D12_RESOURCE_STATE_COMMON before and after that, as in Unity's NativeRenderingPlugin sample.
#include "fb.h"

namespace fb
{
int PopLog(char* buffer, int capacity);

namespace
{
// same numbers as in FrameBoostNative.cs
enum EventId : int
{
    kEventBeginRender = 0x4642'0001,
    kEventEndRender = 0x4642'0002,
    kEventUpscale = 0x4642'0003,
    kEventFrameGeneration = 0x4642'0004,
    kEventFrameGenerationOff = 0x4642'0005,
    kEventDlss5 = 0x4642'0006,
    kEventDenoise = 0x4642'0007,
    kEventUiAlpha = 0x4642'0008
};

// sl::PCLMarker
constexpr int kMarkerSimulationEnd = 1;
constexpr int kMarkerRenderSubmitStart = 2;
constexpr int kMarkerRenderSubmitEnd = 3;

// fence: signaled when the GPU is done with this list. UINT64_MAX = still recording.
struct CommandSlot
{
    ID3D12CommandAllocator* allocator = nullptr;
    ID3D12GraphicsCommandList* list = nullptr;
    UINT64 fence = 0;
};
constexpr int kSlots = 16; // up to four per frame, so a list is long finished when it gets reused
CommandSlot g_slots[kSlots];
int g_nextSlot = 0;
HANDLE g_fenceEvent = nullptr;
std::atomic<uint32_t> g_frameCounter{0};
uint32_t g_upscaledFrame = 0;

bool IsEditor()
{
    std::string exe = ExeBaseName();
    for (auto& c : exe)
        c = static_cast<char>(tolower(c));
    return exe == "unity";
}

void FillAdapterCaps()
{
    ID3D12Device* device = G().device;
    if (!device)
        return;
    IDXGIFactory4* factory = nullptr;
    if (FAILED(CreateDXGIFactory1(IID_PPV_ARGS(&factory))))
        return;
    IDXGIAdapter1* adapter = nullptr;
    if (SUCCEEDED(factory->EnumAdapterByLuid(device->GetAdapterLuid(), IID_PPV_ARGS(&adapter))))
    {
        DXGI_ADAPTER_DESC1 d{};
        adapter->GetDesc1(&d);
        std::lock_guard<std::mutex> guard(G().lock);
        G().caps.vendorId = d.VendorId;
        WideCharToMultiByte(CP_UTF8, 0, d.Description, -1, G().caps.adapterName, sizeof(G().caps.adapterName) - 1, nullptr, nullptr);
        adapter->Release();
    }
    factory->Release();
}

bool AnyNvidiaAdapter()
{
    IDXGIFactory1* factory = nullptr;
    if (FAILED(CreateDXGIFactory1(IID_PPV_ARGS(&factory))))
        return false;
    bool found = false;
    IDXGIAdapter1* adapter = nullptr;
    for (UINT i = 0; factory->EnumAdapters1(i, &adapter) != DXGI_ERROR_NOT_FOUND; ++i)
    {
        DXGI_ADAPTER_DESC1 d{};
        adapter->GetDesc1(&d);
        adapter->Release();
        found |= d.VendorId == 0x10DE && !(d.Flags & DXGI_ADAPTER_FLAG_SOFTWARE);
    }
    factory->Release();
    return found;
}

// Returns the next free list, or null if the GPU is stuck. The frame is skipped in that case.
// Always call Submit before calling this again.
ID3D12GraphicsCommandList* BeginList()
{
    ID3D12Device* device = G().device;
    IUnityGraphicsD3D12v7* d3d12 = G().d3d12;
    if (!device || !d3d12)
        return nullptr;
    CommandSlot& s = g_slots[g_nextSlot];
    g_nextSlot = (g_nextSlot + 1) % kSlots;
    if (!s.allocator)
    {
        if (FAILED(device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(&s.allocator))) ||
            FAILED(device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, s.allocator, nullptr, IID_PPV_ARGS(&s.list))))
        {
            ReportError("Could not create a D3D12 command list");
            return nullptr;
        }
        s.list->Close(); // new lists start open, but Reset expects a closed one
    }
    ID3D12Fence* fence = d3d12->GetFrameFence();
    if (fence && fence->GetCompletedValue() < s.fence)
    {
        if (!g_fenceEvent)
            g_fenceEvent = CreateEventW(nullptr, FALSE, FALSE, nullptr);
        fence->SetEventOnCompletion(s.fence, g_fenceEvent);
        if (WaitForSingleObject(g_fenceEvent, 2000) != WAIT_OBJECT_0)
        {
            Log(kLogWarn, "Timed out waiting for the GPU before reusing a command allocator; skipping this frame's work");
            return nullptr;
        }
    }
    s.allocator->Reset();
    s.list->Reset(s.allocator, nullptr);
    s.fence = UINT64_MAX;
    return s.list;
}

// resources: all Unity textures that the list uses, up to 11
void Submit(ID3D12GraphicsCommandList* list, void* const* resources, int count)
{
    list->Close();
    UnityGraphicsD3D12ResourceState states[11];
    int n = 0;
    for (int i = 0; i < count && n < 11; ++i)
    {
        if (!resources[i])
            continue;
        bool duplicate = false;
        for (int j = 0; j < n; ++j)
            duplicate |= states[j].resource == resources[i];
        if (duplicate)
            continue;
        states[n].resource = static_cast<ID3D12Resource*>(resources[i]);
        states[n].expected = D3D12_RESOURCE_STATE_COMMON;
        states[n].current = D3D12_RESOURCE_STATE_COMMON;
        ++n;
    }
    UINT64 fenceValue = G().d3d12->ExecuteCommandList(list, n, states);
    const int slot = (g_nextSlot + kSlots - 1) % kSlots;
    g_slots[slot].fence = fenceValue;
}

// up to 8 textures, null is allowed
void Transition(ID3D12GraphicsCommandList* list, void* const* resources, int count, D3D12_RESOURCE_STATES before, D3D12_RESOURCE_STATES after)
{
    D3D12_RESOURCE_BARRIER b[8];
    int n = 0;
    for (int i = 0; i < count && n < 8; ++i)
    {
        if (!resources[i])
            continue;
        b[n] = {};
        b[n].Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
        b[n].Transition.pResource = static_cast<ID3D12Resource*>(resources[i]);
        b[n].Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
        b[n].Transition.StateBefore = before;
        b[n].Transition.StateAfter = after;
        ++n;
    }
    if (n)
        list->ResourceBarrier(n, b);
}

Settings CurrentSettings()
{
    std::lock_guard<std::mutex> guard(G().lock);
    return G().settings;
}

Settings SettingsFor(const Frame& f)
{
    Settings s = CurrentSettings();
    s.upscaler = f.upscaler;
    s.quality = f.quality;
    return s;
}

void DoUpscale(const Frame& f)
{
    const Settings s = SettingsFor(f);
    if (s.upscaler == kUpscalerOff || !f.color || !f.depth || !f.motion || !f.output)
        return;
    ID3D12GraphicsCommandList* list = BeginList();
    if (!list)
        return;
    const D3D12_RESOURCE_STATES read = D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE | D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE;
    void* inputs[] = {f.color, f.depth, f.motion, f.exposure, f.albedo, f.specularAlbedo, f.normalRoughness, f.specularHit};
    void* outputs[] = {f.output};
    Transition(list, inputs, 8, D3D12_RESOURCE_STATE_COMMON, read);
    Transition(list, outputs, 1, D3D12_RESOURCE_STATE_COMMON, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);

    bool ok = s.upscaler == kUpscalerDLSS ? SL_Evaluate(list, f, s) : FFX_Evaluate(list, f, s);
    if (ok)
        g_upscaledFrame = f.frameIndex;

    Transition(list, inputs, 8, read, D3D12_RESOURCE_STATE_COMMON);
    Transition(list, outputs, 1, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, D3D12_RESOURCE_STATE_COMMON);
    void* all[] = {f.color, f.depth, f.motion, f.exposure, f.albedo, f.specularAlbedo, f.normalRoughness, f.specularHit, f.output};
    Submit(list, all, 9);

    std::lock_guard<std::mutex> guard(G().lock);
    G().caps.lastEvaluateOk = ok ? 1 : 0;
    if (!ok)
        ++G().caps.evaluateFailures;
}

// On failure the image stays unchanged.
void DoDlss5(const Frame& f)
{
    const Settings s = SettingsFor(f);
    if (!s.dlss5 || !f.dlss5 || f.frameIndex != g_upscaledFrame)
        return;
    if (NRAmd_Active())
    {
        NRAmd_Run(f, s);
        return;
    }
    ID3D12GraphicsCommandList* list = BeginList();
    if (!list)
        return;
    const D3D12_RESOURCE_STATES read = D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE | D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE;
    void* inputs[] = {f.depth, f.motion};
    void* picture[] = {f.dlss5};
    Transition(list, inputs, 2, D3D12_RESOURCE_STATE_COMMON, read);
    Transition(list, picture, 1, D3D12_RESOURCE_STATE_COMMON, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
    // Streamline has an entry for DLSS 5, but NVIDIA hasn't released that plugin yet. So nvngx_dlssnr.dll is called directly.
    if (s.upscaler != kUpscalerDLSS || !SL_EvaluateNR(list, f, s))
        NR_Evaluate(list, f, s);
    Transition(list, inputs, 2, read, D3D12_RESOURCE_STATE_COMMON);
    Transition(list, picture, 1, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, D3D12_RESOURCE_STATE_COMMON);
    void* all[] = {f.depth, f.motion, f.dlss5};
    Submit(list, all, 3);
}

// hudless can stay in COMMON
void DoFrameGeneration(const Frame& f)
{
    const Settings s = CurrentSettings();
    const int32_t provider = G().caps.fgProviderActive;
    if (provider == kFGProviderOff)
        return;
    ID3D12GraphicsCommandList* list = BeginList();
    if (!list)
        return;
    const D3D12_RESOURCE_STATES read = D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE | D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE;
    void* inputs[] = {f.depth, f.motion};
    Transition(list, inputs, 2, D3D12_RESOURCE_STATE_COMMON, read);
    if (provider == kFGProviderDLSSG)
        SL_TagFrameGeneration(list, f, s);
    else if (provider == kFGProviderFSR)
        FFX_PrepareFrameGeneration(list, f, s);
    Transition(list, inputs, 2, read, D3D12_RESOURCE_STATE_COMMON);
    void* all[] = {f.depth, f.motion, f.hudless};
    Submit(list, all, 3);
}

void DoDenoise(const Denoise& f)
{
    ID3D12GraphicsCommandList* list = BeginList();
    if (!list)
        return;
    const D3D12_RESOURCE_STATES read = D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE | D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE;
    void* inputs[] = {f.linearDepth, f.motion, f.normals, f.specularAlbedo, f.diffuseAlbedo, f.input[0], f.input[1], f.input[2]};
    Transition(list, inputs, 8, D3D12_RESOURCE_STATE_COMMON, read);
    Transition(list, f.output, 3, D3D12_RESOURCE_STATE_COMMON, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
    const bool ok = FFX_Denoise(list, f);
    Transition(list, inputs, 8, read, D3D12_RESOURCE_STATE_COMMON);
    Transition(list, f.output, 3, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, D3D12_RESOURCE_STATE_COMMON);
    void* all[11];
    memcpy(all, inputs, sizeof(inputs));
    memcpy(all + 8, f.output, sizeof(f.output));
    Submit(list, all, 11);
    std::lock_guard<std::mutex> guard(G().lock);
    ++(ok ? G().caps.ffxDenoiserRuns : G().caps.ffxDenoiserFailures);
}

// Copy the frame, C# reuses the same memory for the next one.
void UNITY_INTERFACE_API OnRenderEvent(int eventId, void* data)
{
    switch (eventId)
    {
    case kEventBeginRender:
        // SL_FrameGenerationOff needs the number too
        G().renderFrameIndex = static_cast<uint32_t>(reinterpret_cast<uintptr_t>(data));
        SL_Marker(kMarkerRenderSubmitStart, G().renderFrameIndex);
        break;
    case kEventEndRender:
        SL_Marker(kMarkerRenderSubmitEnd, static_cast<uint32_t>(reinterpret_cast<uintptr_t>(data)));
        QueuePresentFrame(static_cast<uint32_t>(reinterpret_cast<uintptr_t>(data)));
        break;
    case kEventUpscale:
        if (data)
        {
            Frame f;
            memcpy(&f, data, sizeof(f));
            DoUpscale(f);
        }
        break;
    case kEventDlss5:
        if (data)
        {
            Frame f;
            memcpy(&f, data, sizeof(f));
            DoDlss5(f);
        }
        break;
    case kEventDenoise:
        if (data)
        {
            Denoise f;
            memcpy(&f, data, sizeof(f));
            DoDenoise(f);
        }
        break;
    case kEventFrameGeneration:
        if (data)
        {
            Frame f;
            memcpy(&f, data, sizeof(f));
            DoFrameGeneration(f);
        }
        break;
    case kEventUiAlpha:
        // Nothing to do here. This event makes Unity transition the texture into the right state.
        if (data)
        {
            void* ui = static_cast<const Frame*>(data)->uiAlpha;
            if (ID3D12GraphicsCommandList* list = ui ? BeginList() : nullptr)
                Submit(list, &ui, 1);
        }
        break;
    case kEventFrameGenerationOff:
        if (G().caps.fgProviderActive == kFGProviderDLSSG)
            SL_FrameGenerationOff();
        else if (G().caps.fgProviderActive == kFGProviderFSR)
            FFX_FrameGenerationOff();
        break;
    default: break;
    }
}

void ReleaseCommandLists()
{
    for (auto& s : g_slots)
    {
        if (s.list)
            s.list->Release();
        if (s.allocator)
            s.allocator->Release();
        s = {};
    }
    if (g_fenceEvent)
        CloseHandle(g_fenceEvent);
    g_fenceEvent = nullptr;
}

void UNITY_INTERFACE_API OnGraphicsDeviceEvent(UnityGfxDeviceEventType type)
{
    if (type == kUnityGfxDeviceEventInitialize)
    {
        const UnityGfxRenderer renderer = G().graphics->GetRenderer();
        G().caps.isD3D12 = renderer == kUnityGfxRendererD3D12;
        if (renderer == kUnityGfxRendererNull)
        {
            Log(kLogInfo, "No graphics device yet at plugin load; waiting for Unity's device event");
            return;
        }
        if (renderer != kUnityGfxRendererD3D12)
        {
            Log(kLogWarn, "Graphics API is not Direct3D 12 (renderer %d); FrameBoost is inactive", static_cast<int>(renderer));
            return;
        }
        G().d3d12 = G().unity->Get<IUnityGraphicsD3D12v7>();
        if (!G().d3d12)
        {
            ReportError("IUnityGraphicsD3D12v7 is not available in this Unity version");
            return;
        }
        // These events don't submit anything to the GPU themselves.
        UnityD3D12PluginEventConfig config{};
        config.graphicsQueueAccess = kUnityD3D12GraphicsQueueAccess_DontCare;
        config.flags = kUnityD3D12EventConfigFlag_ModifiesCommandBuffersState;
        config.ensureActiveRenderTextureIsBound = false;
        for (int id : {kEventBeginRender, kEventEndRender, kEventFrameGenerationOff})
            G().d3d12->ConfigureEvent(id, &config);
        // Without the flush our list would run before Unity's own copies. GL.Flush doesn't work inside URP's render graph.
        config.flags |= kUnityD3D12EventConfigFlag_FlushCommandBuffers | kUnityD3D12EventConfigFlag_SyncWorkerThreads;
        for (int id : {kEventUpscale, kEventFrameGeneration, kEventDenoise})
            G().d3d12->ConfigureEvent(id, &config);
        // DLSS 5 on AMD cards submits its own GPU work.
        config.graphicsQueueAccess = kUnityD3D12GraphicsQueueAccess_Allow;
        G().d3d12->ConfigureEvent(kEventDlss5, &config);
        if (!G().device)
        {
            std::lock_guard<std::mutex> guard(G().lock);
            G().device = G().d3d12->GetDevice();
            G().queue = G().d3d12->GetCommandQueue();
        }
        FillAdapterCaps();
        NRAmd_Probe();
        FFX_ProbeDenoiser();
        Log(kLogInfo, "Direct3D 12 device ready (%s, vendor 0x%04X, swap chain: %d)", G().caps.adapterName, G().caps.vendorId, G().caps.swapchainKind);
        // Called before the swap chain is created, so it's fine if there is none yet.
        if (SL_Active() && !SL_Ready() && (!G().caps.hooksInstalled || G().caps.swapchainKind != kSwapNone))
            ReportError("Streamline was loaded but does not own the swap chain: the plugin loaded after Unity created it. "
                        "Enable 'Load on startup' on GfxPluginFrameBoost.dll. DLSS and DLSS Frame Generation are disabled.");
    }
    else if (type == kUnityGfxDeviceEventShutdown)
    {
        // Streamline has to shut down before the device does
        NRAmd_Close();
        ReleaseCommandLists();
        FFX_Shutdown();
        SL_Shutdown();
        G().d3d12 = nullptr;
        G().device = nullptr;
        G().queue = nullptr;
    }
}

float DefaultRatio(int quality)
{
    switch (quality)
    {
    case kQualityNativeAA: return 1.0f;
    case kQualityQuality: return 1.5f;
    case kQualityBalanced: return 1.7f;
    case kQualityPerformance: return 2.0f;
    case kQualityUltraPerformance: return 3.0f;
    default: return 1.5f;
    }
}
}

// Present shows the oldest finished frame, and the next one may have started already.
// Streamline needs the matching number, otherwise DLSS generates no frames.
void QueuePresentFrame(uint32_t frameIndex)
{
    State& g = G();
    std::lock_guard<std::mutex> guard(g.presentLock);
    const uint32_t cap = static_cast<uint32_t>(std::size(g.presentFrames));
    if (g.presentCount == cap)
    {
        g.presentHead = (g.presentHead + 1) % cap;
        --g.presentCount;
    }
    g.presentFrames[(g.presentHead + g.presentCount) % cap] = frameIndex;
    ++g.presentCount;
}

uint32_t TakePresentFrame()
{
    State& g = G();
    std::lock_guard<std::mutex> guard(g.presentLock);
    if (g.presentCount == 0)
        return g.renderFrameIndex.load();
    const uint32_t frame = g.presentFrames[g.presentHead];
    g.presentHead = (g.presentHead + 1) % static_cast<uint32_t>(std::size(g.presentFrames));
    --g.presentCount;
    return frame;
}
}

using namespace fb;

// With "Load on startup" Unity calls this before it creates the window, which we depend on.
// If it's called later, only FSR upscaling works.
extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginLoad(IUnityInterfaces* unity)
{
    G().unity = unity;
    G().graphics = unity->Get<IUnityGraphics>();
    G().caps.structSize = sizeof(Caps);
    G().caps.slInitResult = -1;
    G().caps.slDeviceResult = -1;
    G().caps.dlssSupport = G().caps.dlssgSupport = G().caps.reflexSupport = G().caps.dlssNrSupport = G().caps.dlssRrSupport = -1;
    G().caps.isEditor = IsEditor() ? 1 : 0;
    LoadStartupConfig();

    const UnityGfxRenderer renderer = G().graphics->GetRenderer();
    Log(kLogInfo, "FrameBoost loaded (%s, renderer at load: %d, frame generation provider setting: %d)", G().caps.isEditor ? "Editor" : "Player",
        static_cast<int>(renderer), Startup().fgProvider);

    if (G().caps.isEditor)
    {
        // The Editor has many windows, so only FSR upscaling runs there.
        if (Startup().ffx)
            FFX_Load();
    }
    else
    {
        if (renderer != kUnityGfxRendererNull)
            Log(kLogWarn, "The graphics device already exists: frame generation and DLSS need 'Load on startup' on GfxPluginFrameBoost.dll");
        if (Startup().streamline && AnyNvidiaAdapter())
            SL_Load(); // before Unity creates its swap chain
        if (Startup().ffx)
            FFX_Load();
        NR_Probe();
        G().caps.hooksInstalled = (renderer == kUnityGfxRendererNull && InstallFactoryHooks()) ? 1 : 0;
    }

    G().graphics->RegisterDeviceEventCallback(OnGraphicsDeviceEvent);
    if (renderer != kUnityGfxRendererNull)
        OnGraphicsDeviceEvent(kUnityGfxDeviceEventInitialize);
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginUnload()
{
    if (G().graphics)
        G().graphics->UnregisterDeviceEventCallback(OnGraphicsDeviceEvent);
    RemoveFactoryHooks();
}

// Exports for C#. Main thread only.

// Increment this here and in FrameBoostNative.cs when a function or struct changes. C# rejects a DLL with a different number.
FB_EXPORT int FB_GetApiVersion()
{
    return 10;
}

FB_EXPORT UnityRenderingEventAndData FB_GetRenderEventFunc()
{
    return OnRenderEvent;
}

FB_EXPORT int FB_GetCaps(Caps* out)
{
    if (!out || out->structSize != static_cast<int32_t>(sizeof(Caps)))
        return 0;
    std::lock_guard<std::mutex> guard(G().lock);
    *out = G().caps;
    return 1;
}

FB_EXPORT void FB_SetSettings(const Settings* s)
{
    if (!s)
        return;
    bool reflexChanged;
    {
        std::lock_guard<std::mutex> guard(G().lock);
        reflexChanged = s->reflexMode != G().settings.reflexMode || s->frameLimitFps != G().settings.frameLimitFps;
        G().settings = *s;
    }
    // Streamline may not be ready when the first settings arrive, so retry until it works.
    static bool s_pending = true;
    if (reflexChanged || s_pending)
        s_pending = !SL_ApplySettings(*s); // Reflex requires the main thread
}

FB_EXPORT int FB_GetRenderSize(int upscaler, int quality, uint32_t outW, uint32_t outH, uint32_t* renderW, uint32_t* renderH)
{
    if (!renderW || !renderH || outW == 0 || outH == 0)
        return 0;
    if (upscaler == kUpscalerDLSS && SL_OptimalRenderSize(quality, outW, outH, renderW, renderH))
        return 1;
    if (upscaler == kUpscalerFSR && FFX_OptimalRenderSize(quality, outW, outH, renderW, renderH))
        return 1;
    const float ratio = upscaler == kUpscalerOff ? 1.0f : DefaultRatio(quality);
    *renderW = std::max(1u, static_cast<uint32_t>(outW / ratio));
    *renderH = std::max(1u, static_cast<uint32_t>(outH / ratio));
    return 2;
}

FB_EXPORT uint32_t FB_BeginFrame()
{
    const uint32_t index = ++g_frameCounter;
    SL_BeginFrame(index);
    return index;
}

FB_EXPORT void FB_EndSimulation(uint32_t frameIndex)
{
    SL_Marker(kMarkerSimulationEnd, frameIndex);
}

FB_EXPORT int FB_PopLog(char* buffer, int capacity)
{
    return PopLog(buffer, capacity);
}

FB_EXPORT int FB_SaveStartupConfig(int fgProvider, int streamline, int ffx, int allowOTA, int verboseLog)
{
    return SaveUserConfig(fgProvider, streamline != 0, ffx != 0, allowOTA != 0, verboseLog != 0) ? 1 : 0;
}

FB_EXPORT void FB_GetStartupConfig(int* fgProvider, int* streamline, int* ffx, int* allowOTA, int* verboseLog)
{
    const StartupConfig& c = Startup();
    if (fgProvider) *fgProvider = c.fgProvider;
    if (streamline) *streamline = c.streamline ? 1 : 0;
    if (ffx) *ffx = c.ffx ? 1 : 0;
    if (allowOTA) *allowOTA = c.allowOTA ? 1 : 0;
    if (verboseLog) *verboseLog = c.verboseLog ? 1 : 0;
}
