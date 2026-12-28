// Loads GfxPluginFrameBoost.dll like Unity does and checks the C functions, the DXGI hooks and the swap chain wrapper. Run it in a
// folder without the NVIDIA and AMD DLLs, because it expects them to be missing. How to build it: Documentation~/TESTING.md.
//
// smoke_host.exe [path to GfxPluginFrameBoost.dll], returns 0 when everything passed. The fake Unity here only knows
// IUnityGraphics and never reports a device.
#include "fb.h"
#include <cstdio>
#include <string>

using namespace fb;

static int g_failures = 0;
#define CHECK(cond) do { if (!(cond)) { printf("FAIL %s:%d  %s\n", __FILE__, __LINE__, #cond); ++g_failures; } else printf("ok   %s\n", #cond); } while (0)

static IUnityGraphicsDeviceEventCallback g_callback = nullptr;
static UnityGfxRenderer UNITY_INTERFACE_API GetRenderer() { return kUnityGfxRendererNull; }
static void UNITY_INTERFACE_API Register(IUnityGraphicsDeviceEventCallback cb) { g_callback = cb; }
static void UNITY_INTERFACE_API Unregister(IUnityGraphicsDeviceEventCallback) { g_callback = nullptr; }
static IUnityGraphics MakeGraphics()
{
    IUnityGraphics g{};
    g.GetRenderer = GetRenderer;
    g.RegisterDeviceEventCallback = Register;
    g.UnregisterDeviceEventCallback = Unregister;
    return g;
}
static IUnityGraphics g_graphics = MakeGraphics();

static IUnityInterface* UNITY_INTERFACE_API GetInterface(UnityInterfaceGUID guid)
{
    UnityInterfaceGUID g = UNITY_GET_INTERFACE_GUID(IUnityGraphics);
    if (guid.m_GUIDHigh == g.m_GUIDHigh && guid.m_GUIDLow == g.m_GUIDLow)
        return reinterpret_cast<IUnityInterface*>(&g_graphics);
    return nullptr;
}
static IUnityInterface* UNITY_INTERFACE_API GetInterfaceSplit(unsigned long long h, unsigned long long l) { return GetInterface(UnityInterfaceGUID(h, l)); }
static void UNITY_INTERFACE_API RegisterInterface(UnityInterfaceGUID, IUnityInterface*) {}
static void UNITY_INTERFACE_API RegisterInterfaceSplit(unsigned long long, unsigned long long, IUnityInterface*) {}

// Not a D3D12 queue, so the hook has to pass it on to DXGI.
struct NotAQueue : IUnknown
{
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID, void** o) override { *o = nullptr; return E_NOINTERFACE; }
    ULONG STDMETHODCALLTYPE AddRef() override { return 1; }
    ULONG STDMETHODCALLTYPE Release() override { return 1; }
};

int main(int argc, char** argv)
{
    const char* dll = argc > 1 ? argv[1] : "GfxPluginFrameBoost.dll";
    HMODULE m = LoadLibraryA(dll);
    CHECK(m != nullptr);
    if (!m) return 1;
    printf("sizeof(Settings)=%zu sizeof(Frame)=%zu sizeof(Caps)=%zu\n", sizeof(Settings), sizeof(Frame), sizeof(Caps));

    auto load = reinterpret_cast<void(UNITY_INTERFACE_API*)(IUnityInterfaces*)>(GetProcAddress(m, "UnityPluginLoad"));
    auto unload = reinterpret_cast<void(UNITY_INTERFACE_API*)()>(GetProcAddress(m, "UnityPluginUnload"));
    auto apiVersion = reinterpret_cast<int (*)()>(GetProcAddress(m, "FB_GetApiVersion"));
    auto getCaps = reinterpret_cast<int (*)(Caps*)>(GetProcAddress(m, "FB_GetCaps"));
    auto renderSize = reinterpret_cast<int (*)(int, int, uint32_t, uint32_t, uint32_t*, uint32_t*)>(GetProcAddress(m, "FB_GetRenderSize"));
    auto popLog = reinterpret_cast<int (*)(char*, int)>(GetProcAddress(m, "FB_PopLog"));
    auto saveCfg = reinterpret_cast<int (*)(int, int, int, int, int)>(GetProcAddress(m, "FB_SaveStartupConfig"));
    auto beginFrame = reinterpret_cast<uint32_t (*)()>(GetProcAddress(m, "FB_BeginFrame"));
    auto eventFunc = reinterpret_cast<void* (*)()>(GetProcAddress(m, "FB_GetRenderEventFunc"));
    CHECK(load && unload && apiVersion && getCaps && renderSize && popLog && saveCfg && beginFrame && eventFunc);

    IUnityInterfaces ui = {GetInterface, RegisterInterface, GetInterfaceSplit, RegisterInterfaceSplit};
    load(&ui);
    CHECK(g_callback != nullptr);
    CHECK(apiVersion() == 4);

    Caps caps{};
    caps.structSize = 1;
    CHECK(getCaps(&caps) == 0); // wrong struct size
    caps.structSize = sizeof(Caps);
    CHECK(getCaps(&caps) == 1);
    CHECK(caps.isEditor == 0);
    CHECK(caps.hooksInstalled == 1);
    CHECK(caps.slLoaded == 0 && caps.ffxLoaded == 0);

        // Without DLSS, FSR and a device we get the fixed ratios (return value 2).
    uint32_t rw = 0, rh = 0;
    CHECK(renderSize(2, 1, 1920, 1080, &rw, &rh) == 2 && rw == 1280 && rh == 720);   // FSR Quality, 1.5x
    CHECK(renderSize(1, 3, 3840, 2160, &rw, &rh) == 2 && rw == 1920 && rh == 1080);  // DLSS Performance, 2x
    CHECK(renderSize(0, 3, 1920, 1080, &rw, &rh) == 2 && rw == 1920 && rh == 1080);  // off
    CHECK(renderSize(1, 1, 0, 1080, &rw, &rh) == 0);
    CHECK(beginFrame() == 1 && beginFrame() == 2);
    CHECK(eventFunc() != nullptr);

    IDXGIFactory2* factory = nullptr;
    CHECK(SUCCEEDED(CreateDXGIFactory1(IID_PPV_ARGS(&factory))));
    if (factory)
    {
                // The v-table is shared, so a new factory has our functions too.
        void** vt = *reinterpret_cast<void***>(factory);
        MEMORY_BASIC_INFORMATION mbi{};
        VirtualQuery(vt[15], &mbi, sizeof(mbi));
        CHECK(mbi.AllocationBase == m);
        VirtualQuery(vt[10], &mbi, sizeof(mbi));
        CHECK(mbi.AllocationBase == m);
                // DXGI refuses this fake device. It just must not crash.
        NotAQueue fake;
        DXGI_SWAP_CHAIN_DESC1 d{};
        d.Width = 64; d.Height = 64; d.Format = DXGI_FORMAT_R8G8B8A8_UNORM; d.SampleDesc.Count = 1;
        d.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT; d.BufferCount = 2; d.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
        IDXGISwapChain1* sc = nullptr;
        HRESULT hr = factory->CreateSwapChainForHwnd(&fake, GetDesktopWindow(), &d, nullptr, nullptr, &sc);
        printf("pass-through CreateSwapChainForHwnd hr=0x%08lX\n", (unsigned long)hr);
        CHECK(FAILED(hr) && sc == nullptr);
        factory->Release();
    }

        // A real queue. Without DLSS and FSR we get a normal swap chain inside our wrapper.
    {
        WNDCLASSW wc{};
        wc.lpfnWndProc = DefWindowProcW;
        wc.hInstance = GetModuleHandleW(nullptr);
        wc.lpszClassName = L"FrameBoostSmoke";
        RegisterClassW(&wc);
        HWND hwnd = CreateWindowW(L"FrameBoostSmoke", L"smoke", WS_OVERLAPPEDWINDOW, 0, 0, 320, 240, nullptr, nullptr, wc.hInstance, nullptr);
        ID3D12Device* device = nullptr;
        HRESULT hr = D3D12CreateDevice(nullptr, D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(&device));
        printf("D3D12CreateDevice hr=0x%08lX\n", (unsigned long)hr);
        if (SUCCEEDED(hr) && hwnd)
        {
            D3D12_COMMAND_QUEUE_DESC qd{};
            qd.Type = D3D12_COMMAND_LIST_TYPE_DIRECT;
            ID3D12CommandQueue* queue = nullptr;
            CHECK(SUCCEEDED(device->CreateCommandQueue(&qd, IID_PPV_ARGS(&queue))));
            IDXGIFactory2* f = nullptr;
            CHECK(SUCCEEDED(CreateDXGIFactory1(IID_PPV_ARGS(&f))));
            DXGI_SWAP_CHAIN_DESC1 d{};
            d.Width = 320; d.Height = 240; d.Format = DXGI_FORMAT_R8G8B8A8_UNORM; d.SampleDesc.Count = 1;
            d.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT; d.BufferCount = 3; d.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
            IDXGISwapChain1* sc = nullptr;
            hr = f->CreateSwapChainForHwnd(queue, hwnd, &d, nullptr, nullptr, &sc);
            printf("managed CreateSwapChainForHwnd hr=0x%08lX\n", (unsigned long)hr);
            CHECK(SUCCEEDED(hr) && sc);
            if (sc)
            {
                Caps c{};
                c.structSize = sizeof(Caps);
                getCaps(&c);
                CHECK(c.swapchainKind == kSwapNative);
                CHECK(c.backbufferWidth == 320 && c.backbufferHeight == 240 && c.backbufferFormat == DXGI_FORMAT_R8G8B8A8_UNORM);
                IDXGISwapChain3* sc3 = nullptr;
                                // Has to be the wrapper again, not the swap chain inside.
                CHECK(SUCCEEDED(sc->QueryInterface(IID_PPV_ARGS(&sc3))) && sc3 == reinterpret_cast<IDXGISwapChain3*>(sc));
                ID3D12Resource* bb = nullptr;
                CHECK(SUCCEEDED(sc3->GetBuffer(sc3->GetCurrentBackBufferIndex(), IID_PPV_ARGS(&bb))));
                if (bb) bb->Release();
                for (int i = 0; i < 3; ++i)
                    CHECK(SUCCEEDED(sc3->Present(0, 0)));
                CHECK(SUCCEEDED(sc3->ResizeBuffers(0, 400, 300, DXGI_FORMAT_UNKNOWN, 0)));
                getCaps(&c);
                CHECK(c.backbufferWidth == 400 && c.backbufferHeight == 300);
                                // The last Release deletes the wrapper.
                sc3->Release();
                CHECK(sc->Release() == 0);
                getCaps(&c);
                CHECK(c.swapchainKind == kSwapNone);
            }
            f->Release();
            queue->Release();
            device->Release();
        }
        else
            printf("skipping phase 2: no D3D12 device in this environment\n");
        if (hwnd) DestroyWindow(hwnd);
    }

        // Writes <exe>.cfg into %LOCALAPPDATA%\FrameBoost. Only affects this test.
    CHECK(saveCfg(3, 1, 1, 0, 1) == 1);
    char line[1100];
    int lines = 0;
    while (popLog(line, sizeof(line))) { printf("  log: %s\n", line); ++lines; }
    CHECK(lines > 0);

    unload();
    IDXGIFactory2* f2 = nullptr;
    if (SUCCEEDED(CreateDXGIFactory1(IID_PPV_ARGS(&f2))))
    {
        void** vt = *reinterpret_cast<void***>(f2);
        MEMORY_BASIC_INFORMATION mbi{};
        VirtualQuery(vt[15], &mbi, sizeof(mbi));
        CHECK(mbi.AllocationBase != m); // the original function is back
        f2->Release();
    }
    printf("%s (%d failures)\n", g_failures ? "SMOKE TEST FAILED" : "SMOKE TEST PASSED", g_failures);
    return g_failures ? 1 : 0;
}
