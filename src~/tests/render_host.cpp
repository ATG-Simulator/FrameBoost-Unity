// Tests upscaling and FSR frame generation without Unity. A small fake of Unity's D3D12 interface runs the plugin's command lists
// on a real queue. AMD's DLLs have to be next to the plugin. How to build and run it: Documentation~/TESTING.md.
//
// render_host.exe [plugin dll] [upscale-only]
//   upscale-only leaves out the swap chain and frame generation, for D3D12 translation layers that can't present without a screen.
//
// The input is one flat colour, so the output has to be the same colour. The event numbers must match EventId in fb_plugin.cpp.
#include "fb.h"
#include <cmath>
#include <cstring>
#include <cstdio>
#include <vector>

using namespace fb;

static int g_failures = 0;
#define CHECK(cond) do { if (!(cond)) { printf("FAIL %s:%d  %s\n", __FILE__, __LINE__, #cond); ++g_failures; } else printf("ok   %s\n", #cond); } while (0)

static UnityGfxRenderer g_renderer = kUnityGfxRendererNull;
static IUnityGraphicsDeviceEventCallback g_callback = nullptr;
static ID3D12Device* g_device = nullptr;
static ID3D12CommandQueue* g_queue = nullptr;
static ID3D12Fence* g_fence = nullptr;
static UINT64 g_fenceValue = 0;
static int g_executed = 0;

static UnityGfxRenderer UNITY_INTERFACE_API GetRenderer() { return g_renderer; }
static void UNITY_INTERFACE_API Register(IUnityGraphicsDeviceEventCallback cb) { g_callback = cb; }
static void UNITY_INTERFACE_API Unregister(IUnityGraphicsDeviceEventCallback) {}
static ID3D12Device* UNITY_INTERFACE_API GetDevice() { return g_device; }
static ID3D12CommandQueue* UNITY_INTERFACE_API GetQueue() { return g_queue; }
static ID3D12Fence* UNITY_INTERFACE_API GetFence() { return g_fence; }
static UINT64 UNITY_INTERFACE_API NextFence() { return g_fenceValue + 1; }
// Like Unity's ExecuteCommandList: runs the list and returns the fence value for it. The plugin has to declare every texture as
// COMMON.
static UINT64 UNITY_INTERFACE_API Execute(ID3D12GraphicsCommandList* list, int count, UnityGraphicsD3D12ResourceState* states)
{
    for (int i = 0; i < count; ++i)
        if (states[i].expected != D3D12_RESOURCE_STATE_COMMON || states[i].current != D3D12_RESOURCE_STATE_COMMON)
            printf("unexpected declared state\n");
    ID3D12CommandList* l = list;
    g_queue->ExecuteCommandLists(1, &l);
    g_queue->Signal(g_fence, ++g_fenceValue);
    ++g_executed;
    return g_fenceValue;
}
static void UNITY_INTERFACE_API Configure(int, const UnityD3D12PluginEventConfig*) {}

static IUnityGraphics MakeGraphics()
{
    IUnityGraphics g{};
    g.GetRenderer = GetRenderer;
    g.RegisterDeviceEventCallback = Register;
    g.UnregisterDeviceEventCallback = Unregister;
    return g;
}
static IUnityGraphicsD3D12v7 MakeD3D12()
{
    IUnityGraphicsD3D12v7 d{};
    d.GetDevice = GetDevice;
    d.GetCommandQueue = GetQueue;
    d.GetFrameFence = GetFence;
    d.GetNextFrameFenceValue = NextFence;
    d.ExecuteCommandList = Execute;
    d.ConfigureEvent = Configure;
    return d;
}
static IUnityGraphics g_graphics = MakeGraphics();
static IUnityGraphicsD3D12v7 g_d3d12 = MakeD3D12();

static bool Same(UnityInterfaceGUID a, UnityInterfaceGUID b) { return a.m_GUIDHigh == b.m_GUIDHigh && a.m_GUIDLow == b.m_GUIDLow; }
static IUnityInterface* UNITY_INTERFACE_API GetInterface(UnityInterfaceGUID guid)
{
    if (Same(guid, UNITY_GET_INTERFACE_GUID(IUnityGraphics))) return reinterpret_cast<IUnityInterface*>(&g_graphics);
    if (Same(guid, UNITY_GET_INTERFACE_GUID(IUnityGraphicsD3D12v7))) return reinterpret_cast<IUnityInterface*>(&g_d3d12);
    return nullptr;
}
static IUnityInterface* UNITY_INTERFACE_API GetInterfaceSplit(unsigned long long h, unsigned long long l) { return GetInterface(UnityInterfaceGUID(h, l)); }
static void UNITY_INTERFACE_API RegisterInterface(UnityInterfaceGUID, IUnityInterface*) {}
static void UNITY_INTERFACE_API RegisterInterfaceSplit(unsigned long long, unsigned long long, IUnityInterface*) {}

static void WaitIdle()
{
    g_queue->Signal(g_fence, ++g_fenceValue);
    HANDLE e = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    g_fence->SetEventOnCompletion(g_fenceValue, e);
    WaitForSingleObject(e, 60000);
    CloseHandle(e);
}

// Starts in COMMON, like the textures from FrameBoostCamera.
static ID3D12Resource* Texture(UINT w, UINT h, DXGI_FORMAT fmt, D3D12_RESOURCE_FLAGS flags)
{
    D3D12_HEAP_PROPERTIES heap{};
    heap.Type = D3D12_HEAP_TYPE_DEFAULT;
    D3D12_RESOURCE_DESC d{};
    d.Dimension = D3D12_RESOURCE_DIMENSION_TEXTURE2D;
    d.Width = w; d.Height = h; d.DepthOrArraySize = 1; d.MipLevels = 1; d.Format = fmt; d.SampleDesc.Count = 1; d.Flags = flags;
    ID3D12Resource* r = nullptr;
    HRESULT hr = g_device->CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &d, D3D12_RESOURCE_STATE_COMMON, nullptr, IID_PPV_ARGS(&r));
    if (FAILED(hr)) printf("CreateCommittedResource failed 0x%08lX\n", (unsigned long)hr);
    return r;
}

// Leaves the textures in COMMON.
static void Clear(ID3D12Resource* const* res, const float (*colors)[4], int n)
{
    ID3D12CommandAllocator* a = nullptr;
    ID3D12GraphicsCommandList* l = nullptr;
    g_device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(&a));
    g_device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, a, nullptr, IID_PPV_ARGS(&l));
    D3D12_DESCRIPTOR_HEAP_DESC hd{};
    hd.Type = D3D12_DESCRIPTOR_HEAP_TYPE_RTV;
    hd.NumDescriptors = n;
    ID3D12DescriptorHeap* heap = nullptr;
    g_device->CreateDescriptorHeap(&hd, IID_PPV_ARGS(&heap));
    UINT inc = g_device->GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_RTV);
    for (int i = 0; i < n; ++i)
    {
        D3D12_CPU_DESCRIPTOR_HANDLE h = heap->GetCPUDescriptorHandleForHeapStart();
        h.ptr += i * inc;
        g_device->CreateRenderTargetView(res[i], nullptr, h);
        D3D12_RESOURCE_BARRIER b{};
        b.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
        b.Transition.pResource = res[i];
        b.Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
        b.Transition.StateBefore = D3D12_RESOURCE_STATE_COMMON;
        b.Transition.StateAfter = D3D12_RESOURCE_STATE_RENDER_TARGET;
        l->ResourceBarrier(1, &b);
        l->ClearRenderTargetView(h, colors[i], 0, nullptr);
        std::swap(b.Transition.StateBefore, b.Transition.StateAfter);
        l->ResourceBarrier(1, &b);
    }
    l->Close();
    ID3D12CommandList* cl = l;
    g_queue->ExecuteCommandLists(1, &cl);
    WaitIdle();
    heap->Release(); l->Release(); a->Release();
}

// RGBA16F only.
static bool ReadPixel(ID3D12Resource* tex, UINT x, UINT y, float out[4])
{
    D3D12_RESOURCE_DESC d = tex->GetDesc();
    D3D12_PLACED_SUBRESOURCE_FOOTPRINT fp{};
    UINT64 total = 0;
    g_device->GetCopyableFootprints(&d, 0, 1, 0, &fp, nullptr, nullptr, &total);
    D3D12_HEAP_PROPERTIES heap{};
    heap.Type = D3D12_HEAP_TYPE_READBACK;
    D3D12_RESOURCE_DESC bd{};
    bd.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER; bd.Width = total; bd.Height = 1; bd.DepthOrArraySize = 1; bd.MipLevels = 1;
    bd.SampleDesc.Count = 1; bd.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
    ID3D12Resource* buf = nullptr;
    if (FAILED(g_device->CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &bd, D3D12_RESOURCE_STATE_COPY_DEST, nullptr, IID_PPV_ARGS(&buf))))
        return false;
    ID3D12CommandAllocator* a = nullptr;
    ID3D12GraphicsCommandList* l = nullptr;
    g_device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(&a));
    g_device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, a, nullptr, IID_PPV_ARGS(&l));
    D3D12_TEXTURE_COPY_LOCATION src{}, dst{};
    src.pResource = tex; src.Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX; src.SubresourceIndex = 0;
    dst.pResource = buf; dst.Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT; dst.PlacedFootprint = fp;
    l->CopyTextureRegion(&dst, 0, 0, 0, &src, nullptr); // COMMON turns into COPY_SOURCE by itself
    l->Close();
    ID3D12CommandList* cl = l;
    g_queue->ExecuteCommandLists(1, &cl);
    WaitIdle();
    uint8_t* p = nullptr;
    buf->Map(0, nullptr, reinterpret_cast<void**>(&p));
    const uint16_t* px = reinterpret_cast<const uint16_t*>(p + y * fp.Footprint.RowPitch + x * 8);
    for (int i = 0; i < 4; ++i)
    {
                // half to float, without Inf and NaN
        uint16_t h = px[i];
        int e = (h >> 10) & 0x1F, m = h & 0x3FF;
        float v = e == 0 ? std::ldexp(static_cast<float>(m), -24) : std::ldexp(static_cast<float>(m | 0x400), e - 25);
        out[i] = (h & 0x8000) ? -v : v;
    }
    buf->Unmap(0, nullptr);
    buf->Release(); l->Release(); a->Release();
    return true;
}

int main(int argc, char** argv)
{
    const char* dll = argc > 1 ? argv[1] : "GfxPluginFrameBoost.dll";
    const bool upscaleOnly = argc > 2 && strcmp(argv[2], "upscale-only") == 0;
    HMODULE m = LoadLibraryA(dll);
    CHECK(m != nullptr);
    if (!m) return 1;
    auto load = reinterpret_cast<void(UNITY_INTERFACE_API*)(IUnityInterfaces*)>(GetProcAddress(m, "UnityPluginLoad"));
    auto getCaps = reinterpret_cast<int (*)(Caps*)>(GetProcAddress(m, "FB_GetCaps"));
    auto renderSize = reinterpret_cast<int (*)(int, int, uint32_t, uint32_t, uint32_t*, uint32_t*)>(GetProcAddress(m, "FB_GetRenderSize"));
    auto popLog = reinterpret_cast<int (*)(char*, int)>(GetProcAddress(m, "FB_PopLog"));
    auto saveCfg = reinterpret_cast<int (*)(int, int, int, int, int)>(GetProcAddress(m, "FB_SaveStartupConfig"));
    auto beginFrame = reinterpret_cast<uint32_t (*)()>(GetProcAddress(m, "FB_BeginFrame"));
    auto setSettings = reinterpret_cast<void (*)(const Settings*)>(GetProcAddress(m, "FB_SetSettings"));
    auto eventFunc = reinterpret_cast<UnityRenderingEventAndData (*)()>(GetProcAddress(m, "FB_GetRenderEventFunc"));
        // Only read when the plugin loads, so save it first.
    CHECK(saveCfg(upscaleOnly ? kFGProviderOff : kFGProviderFSR, 1, 1, 0, 1) == 1);

    IUnityInterfaces ui = {GetInterface, RegisterInterface, GetInterfaceSplit, RegisterInterfaceSplit};
    load(&ui); // like a plugin with "Load on startup"

    const UINT displayW = 640, displayH = 360;
    CHECK(SUCCEEDED(D3D12CreateDevice(nullptr, D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(&g_device))));
    D3D12_COMMAND_QUEUE_DESC qd{};
    qd.Type = D3D12_COMMAND_LIST_TYPE_DIRECT;
    CHECK(SUCCEEDED(g_device->CreateCommandQueue(&qd, IID_PPV_ARGS(&g_queue))));
    CHECK(SUCCEEDED(g_device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&g_fence))));

    WNDCLASSW wc{};
    wc.lpfnWndProc = DefWindowProcW;
    wc.hInstance = GetModuleHandleW(nullptr);
    wc.lpszClassName = L"FrameBoostRender";
    RegisterClassW(&wc);
    HWND hwnd = CreateWindowW(L"FrameBoostRender", L"render", WS_OVERLAPPEDWINDOW, 0, 0, displayW, displayH, nullptr, nullptr, wc.hInstance, nullptr);
    IDXGIFactory2* factory = nullptr;
    CreateDXGIFactory1(IID_PPV_ARGS(&factory));
    DXGI_SWAP_CHAIN_DESC1 sd{};
    sd.Width = displayW; sd.Height = displayH; sd.Format = DXGI_FORMAT_R8G8B8A8_UNORM; sd.SampleDesc.Count = 1;
    sd.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT; sd.BufferCount = 3; sd.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
    IDXGISwapChain1* sc = nullptr;
    if (!upscaleOnly)
        CHECK(SUCCEEDED(factory->CreateSwapChainForHwnd(g_queue, hwnd, &sd, nullptr, nullptr, &sc)));

        // Same order as in Unity, the device comes first and then this event.
    g_renderer = kUnityGfxRendererD3D12;
    g_callback(kUnityGfxDeviceEventInitialize);

    Caps caps{};
    caps.structSize = sizeof(Caps);
    getCaps(&caps);
    CHECK(caps.isD3D12 == 1);
    CHECK(caps.ffxLoaded == 1);
    if (!upscaleOnly)
        CHECK(caps.swapchainKind == kSwapFFX && caps.fgProviderActive == kFGProviderFSR);

    uint32_t rw = 0, rh = 0;
    int how = renderSize(kUpscalerFSR, kQualityQuality, displayW, displayH, &rw, &rh);
    printf("FSR quality render size %ux%u (source %d)\n", rw, rh, how);
    CHECK(how == 1 && rw == 426 && rh == 240); // 1 = FSR's own answer, 2 would be our fixed ratio

    ID3D12Resource* color = Texture(rw, rh, DXGI_FORMAT_R16G16B16A16_FLOAT, D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET);
    ID3D12Resource* depth = Texture(rw, rh, DXGI_FORMAT_R32_FLOAT, D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET);
    ID3D12Resource* motion = Texture(rw, rh, DXGI_FORMAT_R16G16_FLOAT, D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET);
    ID3D12Resource* output = Texture(displayW, displayH, DXGI_FORMAT_R16G16B16A16_FLOAT, D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS);
    ID3D12Resource* hudless = Texture(displayW, displayH, DXGI_FORMAT_R8G8B8A8_UNORM, D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET);
    ID3D12Resource* toClear[] = {color, depth, motion, hudless};
        // In the order of toClear. No motion, because the picture doesn't move.
    const float colors[][4] = {{0.5f, 0.25f, 0.125f, 1.f}, {0.5f, 0, 0, 0}, {0, 0, 0, 0}, {0.7f, 0.5f, 0.3f, 1.f}};
    Clear(toClear, colors, 4);

    Settings s{};
    s.upscaler = kUpscalerFSR;
    s.quality = kQualityQuality;
    s.frameGeneration = 1;
    s.framesToGenerate = 1;
    s.hdr = 1;
    setSettings(&s);

    UnityRenderingEventAndData ev = eventFunc();
    IDXGISwapChain3* sc3 = nullptr;
    if (sc)
        sc->QueryInterface(IID_PPV_ARGS(&sc3));
        // The events in the order the C# side sends them.
    for (int frame = 0; frame < 8; ++frame)
    {
        Frame f{};
        f.frameIndex = beginFrame();
        f.flags = kFrameGameplay | kFrameDepthInverted | kFrameGenerateFrames | (frame == 0 ? kFrameReset : 0);
        f.color = color; f.depth = depth; f.motion = motion; f.output = output; f.hudless = hudless;
        f.renderWidth = rw; f.renderHeight = rh; f.outputWidth = displayW; f.outputHeight = displayH;
        f.jitterX = 0.25f * ((frame & 1) ? 1 : -1); f.jitterY = 0.1f;
        f.mvScaleX = -1.f; f.mvScaleY = -1.f;
        f.frameTimeMs = 16.6f; f.cameraNear = 0.3f; f.cameraFar = 1000.f; f.cameraFovY = 1.0f; f.cameraAspect = float(displayW) / displayH;
        f.preExposure = 1.f;
        f.cameraFwd[2] = 1.f; f.cameraUp[1] = 1.f; f.cameraRight[0] = 1.f;
        ev(0x46420001, reinterpret_cast<void*>(static_cast<uintptr_t>(f.frameIndex)));
        ev(0x46420003, &f);
        ev(0x46420004, &f);
        ev(0x46420002, reinterpret_cast<void*>(static_cast<uintptr_t>(f.frameIndex)));
        if (sc3)
        {
                        // Every game draws into the back buffer. FSR only creates its buffers in GetBuffer, and without them its frame
                        // generation loses the device.
            ID3D12Resource* backBuffer = nullptr;
            CHECK(SUCCEEDED(sc3->GetBuffer(sc3->GetCurrentBackBufferIndex(), IID_PPV_ARGS(&backBuffer))));
            Clear(&backBuffer, colors + 3, 1);
            backBuffer->Release();
        }
        HRESULT hr = sc3 ? sc3->Present(0, 0) : S_OK;
        if (FAILED(hr)) printf("Present failed 0x%08lX\n", (unsigned long)hr);
        WaitIdle();
    }
    getCaps(&caps);
    const int fgPresentingBefore = caps.fgPresenting;
    ev(0x46420005, nullptr); // off again
    getCaps(&caps);
    if (!upscaleOnly)
    {
        printf("frame generation presenting before off event=%d after=%d\n", fgPresentingBefore, caps.fgPresenting);
        CHECK(fgPresentingBefore == 1 && caps.fgPresenting == 0);
    }
    printf("executed %d plugin command lists, lastEvaluateOk=%d failures=%u upscaler='%s' fg='%s'\n", g_executed, caps.lastEvaluateOk,
           caps.evaluateFailures, caps.ffxUpscalerVersion, caps.ffxFgVersion);
    CHECK(g_executed == (upscaleOnly ? 8 : 16)); // one for the upscaling, one for frame generation
    CHECK(caps.lastEvaluateOk == 1 && caps.evaluateFailures == 0);
    CHECK(caps.ffxUpscalerReady == 1);
    CHECK(g_device->GetDeviceRemovedReason() == S_OK);

    float px[4] = {};
    CHECK(ReadPixel(output, displayW / 2, displayH / 2, px));
    printf("output centre pixel = %.3f %.3f %.3f %.3f (input 0.5 0.25 0.125)\n", px[0], px[1], px[2], px[3]);
    CHECK(std::fabs(px[0] - 0.5f) < 0.03f && std::fabs(px[1] - 0.25f) < 0.03f && std::fabs(px[2] - 0.125f) < 0.03f);

    if (sc)
    {
        sc3->Release();
        CHECK(sc->Release() == 0);
    }
    g_callback(kUnityGfxDeviceEventShutdown);
    char line[1100];
    while (popLog(line, sizeof(line)))
        printf("  log: %s\n", line);
    printf("%s (%d failures)\n", g_failures ? "RENDER TEST FAILED" : "RENDER TEST PASSED", g_failures);
    return g_failures ? 1 : 0;
}
