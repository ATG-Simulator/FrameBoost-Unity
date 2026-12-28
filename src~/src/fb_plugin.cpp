// Unity's entry points, the plugin events, and the functions that C# calls (bindings in Runtime/FrameBoostNative.cs).
//
// We record our own command lists and give them to Unity with ExecuteCommandList. Every Unity texture in them is in
// D3D12_RESOURCE_STATE_COMMON before and after, and we tell Unity so, which lets it place the barriers. Unity's
// NativeRenderingPlugin sample does the same (RenderAPI_D3D12.cpp).
//
// Documentation~/ARCHITECTURE.md shows the order of the events in a frame.
#include "fb.h"

namespace fb
{
int PopLog(char* buffer, int capacity);

namespace
{
// Same ids as FrameBoostNative.Event* in C#.
enum EventId : int
{
    kEventBeginRender = 0x4642'0001,   // data = frame index
    kEventEndRender = 0x4642'0002,     // data = frame index
    kEventUpscale = 0x4642'0003,       // data = Frame*
    kEventFrameGeneration = 0x4642'0004, // data = Frame*
    kEventFrameGenerationOff = 0x4642'0005, // no data
    kEventDlss5Amd = 0x4642'0006       // data = Frame*, right after kEventUpscale
};

// sl::PCLMarker
constexpr int kMarkerSimulationEnd = 1;
constexpr int kMarkerRenderSubmitStart = 2;
constexpr int kMarkerRenderSubmitEnd = 3;

// `fence` is the value from ExecuteCommandList, UINT64_MAX while we are recording. Render thread only.
struct CommandSlot
{
    ID3D12CommandAllocator* allocator = nullptr;
    ID3D12GraphicsCommandList* list = nullptr;
    UINT64 fence = 0;
};
constexpr int kSlots = 8; // at most two lists per frame, so a slot rests for about four frames
CommandSlot g_slots[kSlots];
int g_nextSlot = 0;
HANDLE g_fenceEvent = nullptr;
std::atomic<uint32_t> g_frameCounter{0};
uint32_t g_dlss5AmdFrame = 0; // this frame was upscaled and waits for kEventDlss5Amd

bool IsEditor()
{
    std::string exe = ExeBaseName();
    for (auto& c : exe)
        c = static_cast<char>(tolower(c));
    return exe == "unity";
}

// The adapter Unity's device is on.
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

// Asked before there is a device, to decide whether Streamline is loaded at all.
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

// The next list, open for recording. Null when that isn't possible, or when the GPU needs more than two seconds; then we
// skip this frame's work. Every BeginList needs its Submit before the next BeginList.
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
        s.list->Close(); // a new list is open, and Reset needs a closed one
    }
    // The GPU may still be reading it.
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
    s.fence = UINT64_MAX; // until Submit
    return s.list;
}

// `resources` are the Unity textures the list uses, at most 8.
void Submit(ID3D12GraphicsCommandList* list, void* const* resources, int count)
{
    list->Close();
    UnityGraphicsD3D12ResourceState states[8];
    int n = 0;
    for (int i = 0; i < count && n < 8; ++i)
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

// Skips null entries. At most 8 resources.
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

// If this fails, the output still has the plain scaled copy that C# made before the event.
void DoUpscale(const Frame& f)
{
    const Settings s = CurrentSettings();
    if (s.upscaler == kUpscalerOff || !f.color || !f.depth || !f.motion || !f.output)
        return;
    ID3D12GraphicsCommandList* list = BeginList();
    if (!list)
        return;
    const D3D12_RESOURCE_STATES read = D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE | D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE;
    void* inputs[] = {f.color, f.depth, f.motion};
    void* outputs[] = {f.output};
    Transition(list, inputs, 3, D3D12_RESOURCE_STATE_COMMON, read);
    Transition(list, outputs, 1, D3D12_RESOURCE_STATE_COMMON, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);

    bool ok = s.upscaler == kUpscalerDLSS ? SL_Evaluate(list, f, s) : FFX_Evaluate(list, f, s);
    // DLSS 5 comes after the upscaler. Streamline's own version is tried first, but returned eErrorFeatureNotSupported on an RTX
    // 4090, so normally the direct way with nvngx_dlssnr.dll runs. After FSR only that one can run, because Streamline has no
    // constants for this frame. An AMD card needs our list submitted first, so it gets its own event (kEventDlss5Amd).
    if (ok && s.dlss5 && NRAmd_Active())
        g_dlss5AmdFrame = f.frameIndex;
    else if (ok && s.dlss5 && (s.upscaler != kUpscalerDLSS || !SL_EvaluateNR(list, f, s)))
        NR_Evaluate(list, f, s);

    Transition(list, inputs, 3, read, D3D12_RESOURCE_STATE_COMMON);
    Transition(list, outputs, 1, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, D3D12_RESOURCE_STATE_COMMON);
    void* all[] = {f.color, f.depth, f.motion, f.output};
    Submit(list, all, 4);

    std::lock_guard<std::mutex> guard(G().lock);
    G().caps.lastEvaluateOk = ok ? 1 : 0;
    if (!ok)
        ++G().caps.evaluateFailures;
}

// Prepares frame generation. Whether frames are generated is decided from the flags in SL_TagFrameGeneration and
// FFX_PrepareFrameGeneration. hudless needs no transition, both vendors take it in COMMON.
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
        SL_TagFrameGeneration(list, f, s); // the tags name COMMON, the state at Present
    else if (provider == kFGProviderFSR)
        FFX_PrepareFrameGeneration(list, f, s);
    Transition(list, inputs, 2, read, D3D12_RESOURCE_STATE_COMMON);
    void* all[] = {f.depth, f.motion, f.hudless};
    Submit(list, all, 3);
}

// `data` is a frame index or a Frame*. We copy the Frame, because C# reuses its memory.
void UNITY_INTERFACE_API OnRenderEvent(int eventId, void* data)
{
    switch (eventId)
    {
    case kEventBeginRender:
        // SL_FrameGenerationOff needs to know the frame, too.
        G().renderFrameIndex = static_cast<uint32_t>(reinterpret_cast<uintptr_t>(data));
        SL_Marker(kMarkerRenderSubmitStart, G().renderFrameIndex);
        break;
    case kEventEndRender:
        SL_Marker(kMarkerRenderSubmitEnd, static_cast<uint32_t>(reinterpret_cast<uintptr_t>(data)));
        QueuePresentFrame(static_cast<uint32_t>(reinterpret_cast<uintptr_t>(data))); // this frame is presented next
        break;
    case kEventUpscale:
        if (data)
        {
            Frame f;
            memcpy(&f, data, sizeof(f));
            DoUpscale(f);
        }
        break;
    case kEventDlss5Amd:
        if (data)
        {
            Frame f;
            memcpy(&f, data, sizeof(f));
            if (f.frameIndex == g_dlss5AmdFrame) // it was upscaled and DLSS 5 is on
                NRAmd_Run(f, CurrentSettings());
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
        // UnityPluginLoad calls this before there is a device. That is normal, Unity sends another event later.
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
        // These events don't submit to Unity's queue themselves. ModifiesCommandBuffersState is for changed bindings
        // (IUnityGraphicsD3D12.h).
        UnityD3D12PluginEventConfig config{};
        config.graphicsQueueAccess = kUnityD3D12GraphicsQueueAccess_DontCare;
        config.flags = kUnityD3D12EventConfigFlag_ModifiesCommandBuffersState;
        config.ensureActiveRenderTextureIsBound = false;
        for (int id : {kEventBeginRender, kEventEndRender, kEventUpscale, kEventFrameGeneration, kEventFrameGenerationOff})
            G().d3d12->ConfigureEvent(id, &config);
        // The AMD engine does submit to Unity's queue, so everything recorded so far has to go first.
        config.graphicsQueueAccess = kUnityD3D12GraphicsQueueAccess_Allow;
        config.flags = kUnityD3D12EventConfigFlag_FlushCommandBuffers | kUnityD3D12EventConfigFlag_SyncWorkerThreads |
                       kUnityD3D12EventConfigFlag_ModifiesCommandBuffersState;
        G().d3d12->ConfigureEvent(kEventDlss5Amd, &config);
                // The swap chain hook sets these too, but Unity 6 sends this event first.
        if (!G().device)
        {
            std::lock_guard<std::mutex> guard(G().lock);
            G().device = G().d3d12->GetDevice();
            G().queue = G().d3d12->GetCommandQueue();
        }
        FillAdapterCaps();
        NRAmd_Probe();
        Log(kLogInfo, "Direct3D 12 device ready (%s, vendor 0x%04X, swap chain: %d)", G().caps.adapterName, G().caps.vendorId, G().caps.swapchainKind);
        // Unity 6 sends this event before it creates the swap chain, so a missing swap chain alone is fine.
        if (SL_Active() && !SL_Ready() && (!G().caps.hooksInstalled || G().caps.swapchainKind != kSwapNone))
            ReportError("Streamline was loaded but does not own the swap chain: the plugin loaded after Unity created it. "
                        "Enable 'Load on startup' on GfxPluginFrameBoost.dll. DLSS and DLSS Frame Generation are disabled.");
    }
    else if (type == kUnityGfxDeviceEventShutdown)
    {
        // Streamline has to go before the device (ProgrammingGuide.md 2.15, ProgrammingGuideManualHooking.md 3.0).
        NRAmd_Close();
        ReleaseCommandLists();
        FFX_Shutdown();
        SL_Shutdown();
        G().d3d12 = nullptr;
        G().device = nullptr;
        G().queue = nullptr;
    }
}

// For when DLSS or FSR can't tell us the render size.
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
} // namespace

// Present takes the oldest finished frame. With Graphics Jobs it can happen after the next frame has begun; Streamline then
// looked for the wrong frame, found no tags, and DLSS-G generated nothing.
void QueuePresentFrame(uint32_t frameIndex)
{
    State& g = G();
    std::lock_guard<std::mutex> guard(g.presentLock);
    const uint32_t cap = static_cast<uint32_t>(std::size(g.presentFrames));
    if (g.presentCount == cap) // no Presents, for example while minimised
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
        return g.renderFrameIndex.load(); // a Present before the first frame
    const uint32_t frame = g.presentFrames[g.presentHead];
    g.presentHead = (g.presentHead + 1) % static_cast<uint32_t>(std::size(g.presentFrames));
    --g.presentCount;
    return frame;
}
} // namespace fb

using namespace fb;

// With "Load on startup" Unity calls this before it has a graphics device or a swap chain. The hooks and slInit need that.
// If it comes later, only FSR upscaling can still work.
extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginLoad(IUnityInterfaces* unity)
{
    G().unity = unity;
    G().graphics = unity->Get<IUnityGraphics>();
    G().caps.structSize = sizeof(Caps);
    G().caps.slInitResult = -1;
    G().caps.slDeviceResult = -1;
    G().caps.dlssSupport = G().caps.dlssgSupport = G().caps.reflexSupport = G().caps.dlssNrSupport = -1;
    G().caps.isEditor = IsEditor() ? 1 : 0;
    LoadStartupConfig();

    const UnityGfxRenderer renderer = G().graphics->GetRenderer();
    Log(kLogInfo, "FrameBoost loaded (%s, renderer at load: %d, frame generation provider setting: %d)", G().caps.isEditor ? "Editor" : "Player",
        static_cast<int>(renderer), Startup().fgProvider);

    if (G().caps.isEditor)
    {
        // The Editor has a swap chain for every view, so only FSR upscaling is possible there.
        if (Startup().ffx)
            FFX_Load();
    }
    else
    {
        if (renderer != kUnityGfxRendererNull)
            Log(kLogWarn, "The graphics device already exists: frame generation and DLSS need 'Load on startup' on GfxPluginFrameBoost.dll");
        if (Startup().streamline && AnyNvidiaAdapter())
            SL_Load(); // has to come before any swap chain (ProgrammingGuideManualHooking.md 3.0)
        if (Startup().ffx)
            FFX_Load();
        NR_Probe();
        G().caps.hooksInstalled = (renderer == kUnityGfxRendererNull && InstallFactoryHooks()) ? 1 : 0;
    }

    G().graphics->RegisterDeviceEventCallback(OnGraphicsDeviceEvent);
    if (renderer != kUnityGfxRendererNull)
        OnGraphicsDeviceEvent(kUnityGfxDeviceEventInitialize); // we were loaded late
}

// The vendor DLLs are shut down with the device, not here.
extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginUnload()
{
    if (G().graphics)
        G().graphics->UnregisterDeviceEventCallback(OnGraphicsDeviceEvent);
    RemoveFactoryHooks();
}

// The functions for C#. Main thread only.

// C# refuses another number than it expects. Raise it when the functions or structs change.
FB_EXPORT int FB_GetApiVersion()
{
    return 4;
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
    // C# sends the settings before Streamline is ready, so try again until Reflex really got them.
    static bool s_pending = true;
    if (reflexChanged || s_pending)
        s_pending = !SL_ApplySettings(*s); // slReflexSetOptions is not thread safe, so on the main thread
}

// Returns 1 for a size from DLSS or FSR, 2 for our own ratio, 0 for bad arguments.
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

// Call as early in the frame as possible: Reflex waits in here.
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

// For the next start. Returns 1 on success.
FB_EXPORT int FB_SaveStartupConfig(int fgProvider, int streamline, int ffx, int allowOTA, int verboseLog)
{
    return SaveUserConfig(fgProvider, streamline != 0, ffx != 0, allowOTA != 0, verboseLog != 0) ? 1 : 0;
}

// What this session was started with, not what has been saved since.
FB_EXPORT void FB_GetStartupConfig(int* fgProvider, int* streamline, int* ffx, int* allowOTA, int* verboseLog)
{
    const StartupConfig& c = Startup();
    if (fgProvider) *fgProvider = c.fgProvider;
    if (streamline) *streamline = c.streamline ? 1 : 0;
    if (ffx) *ffx = c.ffx ? 1 : 0;
    if (allowOTA) *allowOTA = c.allowOTA ? 1 : 0;
    if (verboseLog) *verboseLog = c.verboseLog ? 1 : 0;
}
