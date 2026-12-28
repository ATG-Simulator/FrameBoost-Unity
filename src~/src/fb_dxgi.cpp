// Gets our own swap chain in front of Unity's. DLSS-G and FSR frame generation both have to own the swap chain, and Unity has no
// API for that. So the two CreateSwapChain functions of the DXGI factory are replaced before Unity uses them, and Unity gets a
// SwapChainWrapper around whatever was created: DLSS-G's swap chain, FSR's, or a normal one.
#include "fb.h"

namespace fb
{
namespace
{
// V-table slots of CreateSwapChain (IDXGIFactory) and CreateSwapChainForHwnd (IDXGIFactory2). vtable_check.c checks the numbers.
constexpr int kSlotCreateSwapChain = 10;
constexpr int kSlotCreateSwapChainForHwnd = 15;

using PFN_CreateSwapChain = HRESULT(STDMETHODCALLTYPE*)(IDXGIFactory*, IUnknown*, DXGI_SWAP_CHAIN_DESC*, IDXGISwapChain**);
using PFN_CreateSwapChainForHwnd = HRESULT(STDMETHODCALLTYPE*)(IDXGIFactory2*, IUnknown*, HWND, const DXGI_SWAP_CHAIN_DESC1*,
                                                               const DXGI_SWAP_CHAIN_FULLSCREEN_DESC*, IDXGIOutput*, IDXGISwapChain1**);

void** g_vtable = nullptr;
PFN_CreateSwapChain o_CreateSwapChain = nullptr;
PFN_CreateSwapChainForHwnd o_CreateSwapChainForHwnd = nullptr;
thread_local int t_depth = 0; // above 0 while Streamline or FSR create their own swap chain through this factory

// While one of these exists, CreateSwapChain calls on this thread go straight to DXGI. Without it we would hook ourselves.
struct DepthGuard
{
    DepthGuard() { ++t_depth; }
    ~DepthGuard() { --t_depth; }
};

// What Unity holds instead of the real swap chain. QueryInterface returns the wrapper itself for every IDXGISwapChain version,
// otherwise Unity could get past it.
class SwapChainWrapper final : public IDXGISwapChain4
{
public:
        // noWaitable: with DLSS-G the waitable object belongs to Streamline's pacer unless the app asked for one
        // (ProgrammingGuideDLSS_G.md 12.1). We then answer like a swap chain that was created without that flag.
    SwapChainWrapper(IDXGISwapChain4* inner, bool noWaitable) : m_inner(inner), m_noWaitable(noWaitable) {}

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** out) override
    {
        if (!out)
            return E_POINTER;
        if (riid == __uuidof(IUnknown) || riid == __uuidof(IDXGIObject) || riid == __uuidof(IDXGIDeviceSubObject) || riid == __uuidof(IDXGISwapChain) ||
            riid == __uuidof(IDXGISwapChain1) || riid == __uuidof(IDXGISwapChain2) || riid == __uuidof(IDXGISwapChain3) || riid == __uuidof(IDXGISwapChain4))
        {
            AddRef();
            *out = static_cast<IDXGISwapChain4*>(this);
            return S_OK;
        }
        return m_inner->QueryInterface(riid, out);
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return ++m_refs; }
    ULONG STDMETHODCALLTYPE Release() override
    {
        ULONG r = --m_refs;
        if (r == 0)
        {
            Log(kLogInfo, "Swap chain released by the application");
                        // Destroy the FSR contexts before the last reference (frame-interpolation-swap-chain.md, "Shutdown").
            if (G().caps.swapchainKind == kSwapFFX || G().caps.swapchainKind == kSwapStreamlineOverFFX)
                FFX_OnSwapChainReleased();
            m_inner->Release();
            G().caps.swapchainKind = kSwapNone;
            delete this;
        }
        return r;
    }

    HRESULT STDMETHODCALLTYPE SetPrivateData(REFGUID n, UINT s, const void* d) override { return m_inner->SetPrivateData(n, s, d); }
    HRESULT STDMETHODCALLTYPE SetPrivateDataInterface(REFGUID n, const IUnknown* u) override { return m_inner->SetPrivateDataInterface(n, u); }
    HRESULT STDMETHODCALLTYPE GetPrivateData(REFGUID n, UINT* s, void* d) override { return m_inner->GetPrivateData(n, s, d); }
    HRESULT STDMETHODCALLTYPE GetParent(REFIID r, void** p) override { return m_inner->GetParent(r, p); }
    HRESULT STDMETHODCALLTYPE GetDevice(REFIID r, void** d) override { return m_inner->GetDevice(r, d); }

        // DXGI_PRESENT_TEST shows nothing, so it doesn't count as a frame.
    HRESULT STDMETHODCALLTYPE Present(UINT sync, UINT flags) override
    {
        const bool real = (flags & DXGI_PRESENT_TEST) == 0;
        if (real)
        {
            BeforeRealPresent();
            OnPresent(true);
        }
        const bool ffxLock = real && IsFfxKind();
        if (ffxLock)
            FFX_PresentLock(true);
        HRESULT hr = m_inner->Present(sync, flags);
        if (ffxLock)
            FFX_PresentLock(false);
        if (real)
        {
            OnPresent(false);
            PresentStats();
        }
        return hr;
    }
    HRESULT STDMETHODCALLTYPE GetBuffer(UINT i, REFIID r, void** s) override { return m_inner->GetBuffer(i, r, s); }
        // DLSS-G has to be off while the swap chain changes (ProgrammingGuideDLSS_G.md 12.0). SL_OnPresent switches it on again.
    HRESULT STDMETHODCALLTYPE SetFullscreenState(BOOL f, IDXGIOutput* t) override
    {
        SL_BeforeSwapChainChange();
        return m_inner->SetFullscreenState(f, t);
    }
    HRESULT STDMETHODCALLTYPE GetFullscreenState(BOOL* f, IDXGIOutput** t) override { return m_inner->GetFullscreenState(f, t); }
    HRESULT STDMETHODCALLTYPE GetDesc(DXGI_SWAP_CHAIN_DESC* d) override { return m_inner->GetDesc(d); }
    HRESULT STDMETHODCALLTYPE ResizeBuffers(UINT c, UINT w, UINT h, DXGI_FORMAT f, UINT fl) override
    {
        SL_BeforeSwapChainChange();
        HRESULT hr = m_inner->ResizeBuffers(c, w, h, f, fl);
        RecordDesc();
        return hr;
    }
    HRESULT STDMETHODCALLTYPE ResizeTarget(const DXGI_MODE_DESC* d) override
    {
        SL_BeforeSwapChainChange();
        return m_inner->ResizeTarget(d);
    }
    HRESULT STDMETHODCALLTYPE GetContainingOutput(IDXGIOutput** o) override { return m_inner->GetContainingOutput(o); }
    HRESULT STDMETHODCALLTYPE GetFrameStatistics(DXGI_FRAME_STATISTICS* s) override { return m_inner->GetFrameStatistics(s); }
    HRESULT STDMETHODCALLTYPE GetLastPresentCount(UINT* c) override { return m_inner->GetLastPresentCount(c); }

    HRESULT STDMETHODCALLTYPE GetDesc1(DXGI_SWAP_CHAIN_DESC1* d) override { return m_inner->GetDesc1(d); }
    HRESULT STDMETHODCALLTYPE GetFullscreenDesc(DXGI_SWAP_CHAIN_FULLSCREEN_DESC* d) override { return m_inner->GetFullscreenDesc(d); }
    HRESULT STDMETHODCALLTYPE GetHwnd(HWND* h) override { return m_inner->GetHwnd(h); }
    HRESULT STDMETHODCALLTYPE GetCoreWindow(REFIID r, void** u) override { return m_inner->GetCoreWindow(r, u); }
    HRESULT STDMETHODCALLTYPE Present1(UINT sync, UINT flags, const DXGI_PRESENT_PARAMETERS* p) override
    {
        const bool real = (flags & DXGI_PRESENT_TEST) == 0;
        if (real)
        {
            BeforeRealPresent();
            OnPresent(true);
        }
        const bool ffxLock = real && IsFfxKind();
        if (ffxLock)
            FFX_PresentLock(true);
        HRESULT hr = m_inner->Present1(sync, flags, p);
        if (ffxLock)
            FFX_PresentLock(false);
        if (real)
        {
            OnPresent(false);
            PresentStats();
        }
        return hr;
    }
    BOOL STDMETHODCALLTYPE IsTemporaryMonoSupported() override { return m_inner->IsTemporaryMonoSupported(); }
    HRESULT STDMETHODCALLTYPE GetRestrictToOutput(IDXGIOutput** o) override { return m_inner->GetRestrictToOutput(o); }
    HRESULT STDMETHODCALLTYPE SetBackgroundColor(const DXGI_RGBA* c) override { return m_inner->SetBackgroundColor(c); }
    HRESULT STDMETHODCALLTYPE GetBackgroundColor(DXGI_RGBA* c) override { return m_inner->GetBackgroundColor(c); }
    HRESULT STDMETHODCALLTYPE SetRotation(DXGI_MODE_ROTATION r) override { return m_inner->SetRotation(r); }
    HRESULT STDMETHODCALLTYPE GetRotation(DXGI_MODE_ROTATION* r) override { return m_inner->GetRotation(r); }

        // See noWaitable above.
    HRESULT STDMETHODCALLTYPE SetSourceSize(UINT w, UINT h) override { return m_inner->SetSourceSize(w, h); }
    HRESULT STDMETHODCALLTYPE GetSourceSize(UINT* w, UINT* h) override { return m_inner->GetSourceSize(w, h); }
    HRESULT STDMETHODCALLTYPE SetMaximumFrameLatency(UINT l) override { return m_noWaitable ? DXGI_ERROR_INVALID_CALL : m_inner->SetMaximumFrameLatency(l); }
    HRESULT STDMETHODCALLTYPE GetMaximumFrameLatency(UINT* l) override { return m_noWaitable ? DXGI_ERROR_INVALID_CALL : m_inner->GetMaximumFrameLatency(l); }
    HANDLE STDMETHODCALLTYPE GetFrameLatencyWaitableObject() override { return m_noWaitable ? nullptr : m_inner->GetFrameLatencyWaitableObject(); }
    HRESULT STDMETHODCALLTYPE SetMatrixTransform(const DXGI_MATRIX_3X2_F* m) override { return m_inner->SetMatrixTransform(m); }
    HRESULT STDMETHODCALLTYPE GetMatrixTransform(DXGI_MATRIX_3X2_F* m) override { return m_inner->GetMatrixTransform(m); }

    UINT STDMETHODCALLTYPE GetCurrentBackBufferIndex() override
    {
        m_appAskedIndex = true;
        ++m_statAppIndex;
        return m_inner->GetCurrentBackBufferIndex();
    }
    HRESULT STDMETHODCALLTYPE CheckColorSpaceSupport(DXGI_COLOR_SPACE_TYPE c, UINT* s) override { return m_inner->CheckColorSpaceSupport(c, s); }
    HRESULT STDMETHODCALLTYPE SetColorSpace1(DXGI_COLOR_SPACE_TYPE c) override { return m_inner->SetColorSpace1(c); }
    HRESULT STDMETHODCALLTYPE ResizeBuffers1(UINT c, UINT w, UINT h, DXGI_FORMAT f, UINT fl, const UINT* m, IUnknown* const* q) override
    {
        SL_BeforeSwapChainChange();
        HRESULT hr = m_inner->ResizeBuffers1(c, w, h, f, fl, m, q);
        RecordDesc();
        return hr;
    }

    HRESULT STDMETHODCALLTYPE SetHDRMetaData(DXGI_HDR_METADATA_TYPE t, UINT s, void* m) override { return m_inner->SetHDRMetaData(t, s, m); }

        // FrameBoostCamera needs the back buffer format to decide about the hudless copy.
    void RecordDesc()
    {
        DXGI_SWAP_CHAIN_DESC1 d{};
        if (FAILED(m_inner->GetDesc1(&d)))
            return;
        std::lock_guard<std::mutex> g(G().lock);
        G().caps.backbufferFormat = static_cast<int32_t>(d.Format);
        G().caps.backbufferWidth = d.Width;
        G().caps.backbufferHeight = d.Height;
    }

    static bool IsFfxKind()
    {
        const int32_t kind = G().caps.swapchainKind;
        return kind == kSwapFFX || kind == kSwapStreamlineOverFFX;
    }

        // DLSS-G wants this called every frame on its swap chain, or it reports eFailGetCurrentBackBufferIndexNotCalled
        // (sl_dlss_g.h). If Unity didn't call it since the last Present, we do.
    void BeforeRealPresent()
    {
        const int32_t kind = G().caps.swapchainKind;
        if (!m_appAskedIndex && (kind == kSwapStreamline || kind == kSwapStreamlineOverFFX))
        {
            m_inner->GetCurrentBackBufferIndex();
            ++m_statOwnIndex;
        }
        m_appAskedIndex = false;
    }

        // For the verbose log: how many frames the swap chain showed for 120 frames of the game.
    void PresentStats()
    {
        if (!Startup().verboseLog || ++m_statApp < 120)
            return;
        UINT count = 0;
        if (SUCCEEDED(m_inner->GetLastPresentCount(&count)))
        {
            if (m_statHaveBase)
                Log(kLogInfo, "present stats: app %u swapchain %u backbufferindex app %u own %u", m_statApp, count - m_statBase,
                    m_statAppIndex, m_statOwnIndex);
            m_statBase = count;
            m_statHaveBase = true;
        }
        m_statApp = m_statAppIndex = m_statOwnIndex = 0;
    }

private:
    ~SwapChainWrapper() = default;
    UINT m_statApp = 0, m_statBase = 0, m_statAppIndex = 0, m_statOwnIndex = 0;
    bool m_statHaveBase = false;
    bool m_appAskedIndex = false;   // since the last Present
    IDXGISwapChain4* m_inner;
    const bool m_noWaitable;
    std::atomic<ULONG> m_refs{1};
};

// Streamline has to know the device before we choose the swap chain, because that depends on whether DLSS-G works on it.
void OnDeviceKnown(ID3D12CommandQueue* queue)
{
    ID3D12Device* device = nullptr;
    if (FAILED(queue->GetDevice(IID_PPV_ARGS(&device))))
        return;
    {
        std::lock_guard<std::mutex> guard(G().lock);
        G().device = device;
        G().queue = queue;
    }
    device->Release(); // Unity keeps it alive
    SL_OnDevice(device);
}

// Tries DLSS-G, then FSR, then a normal swap chain, so Unity always gets one. Needs a DepthGuard around it.
HRESULT CreateManagedSwapChain(IDXGIFactory2* factory, ID3D12CommandQueue* queue, HWND hwnd, const DXGI_SWAP_CHAIN_DESC1* desc,
                               const DXGI_SWAP_CHAIN_FULLSCREEN_DESC* fs, IDXGIOutput* output, IDXGISwapChain4** out, SwapchainKind* kind,
                               FGProvider* fgProvider)
{
    OnDeviceKnown(queue);

        // Only one of the two can own the swap chain, and that can't change until the game restarts.
    const int32_t provider = Startup().fgProvider;
    const bool wantDLSSG = SL_Active() && (provider == kFGProviderAuto || provider == kFGProviderDLSSG) && SL_DLSSGAvailable();
    const bool wantFFX = !wantDLSSG && FFX_Active() && (provider == kFGProviderAuto || provider == kFGProviderFSR);
    *fgProvider = kFGProviderOff;

    IDXGISwapChain1* sc1 = nullptr;
    HRESULT hr = E_FAIL;

    if (wantDLSSG)
    {
                // slUpgradeInterface swaps the pointer for Streamline's proxy, so take a reference of our own first.
        IDXGIFactory* proxy = factory;
        proxy->AddRef();
        if (SUCCEEDED(SL_UpgradeFactory(&proxy)))
        {
            IDXGIFactory2* proxy2 = nullptr;
            if (SUCCEEDED(proxy->QueryInterface(IID_PPV_ARGS(&proxy2))))
            {
                hr = proxy2->CreateSwapChainForHwnd(queue, hwnd, desc, fs, output, &sc1);
                proxy2->Release();
            }
        }
        proxy->Release();
        if (SUCCEEDED(hr))
        {
            *kind = kSwapStreamline;
            *fgProvider = kFGProviderDLSSG;
        }
        else
            Log(kLogWarn, "Streamline swap chain creation failed (0x%08lX), falling back", static_cast<unsigned long>(hr));
    }

    if (!sc1 && wantFFX)
    {
        IDXGISwapChain4* ffx = nullptr;
        hr = FFX_CreateSwapChainForHwnd(factory, queue, hwnd, desc, fs, &ffx);
        if (SUCCEEDED(hr) && ffx)
        {
            sc1 = ffx;
            *kind = kSwapFFX;
            *fgProvider = kFGProviderFSR;
        }
        else
            Log(kLogWarn, "FSR frame generation swap chain creation failed (0x%08lX), falling back", static_cast<unsigned long>(hr));
    }

    if (!sc1)
    {
                // Not through `factory`, that would end up in our hook again.
        hr = o_CreateSwapChainForHwnd(factory, queue, hwnd, desc, fs, output, &sc1);
        if (FAILED(hr))
            return hr;
        *kind = kSwapNative;
    }

        // Streamline must see every Present, also when the swap chain isn't its own.
    if (*kind != kSwapStreamline && SL_Active())
    {
        IDXGISwapChain* up = sc1;
        up->AddRef();
        if (SUCCEEDED(SL_UpgradeSwapChain(&up)))
        {
            sc1->Release();
            sc1 = nullptr;
            HRESULT qi = up->QueryInterface(IID_PPV_ARGS(&sc1));
            up->Release();
            if (FAILED(qi) || !sc1)
            {
                ReportError("Streamline-upgraded swap chain does not expose IDXGISwapChain1 (0x%08lX)", static_cast<unsigned long>(qi));
                return FAILED(qi) ? qi : E_NOINTERFACE;
            }
            *kind = *kind == kSwapFFX ? kSwapStreamlineOverFFX : kSwapStreamline;
        }
        else
            up->Release();
    }

    hr = sc1->QueryInterface(IID_PPV_ARGS(out));
    sc1->Release();
    return hr;
}

// D3D12 only (the "device" is a command queue there). Anything else goes to DXGI unchanged.
HRESULT STDMETHODCALLTYPE Hook_CreateSwapChainForHwnd(IDXGIFactory2* self, IUnknown* device, HWND hwnd, const DXGI_SWAP_CHAIN_DESC1* desc,
                                                      const DXGI_SWAP_CHAIN_FULLSCREEN_DESC* fs, IDXGIOutput* output, IDXGISwapChain1** out)
{
    ID3D12CommandQueue* queue = nullptr;
    if (t_depth > 0 || !device || !desc || !out || FAILED(device->QueryInterface(IID_PPV_ARGS(&queue))))
        return o_CreateSwapChainForHwnd(self, device, hwnd, desc, fs, output, out);

    DepthGuard guard;
    Log(kLogInfo, "Swap chain creation intercepted: %ux%u format %d buffers %u flags 0x%X", desc->Width, desc->Height, static_cast<int>(desc->Format),
        desc->BufferCount, desc->Flags);

    IDXGISwapChain4* managed = nullptr;
    SwapchainKind kind = kSwapNone;
    FGProvider provider = kFGProviderOff;
    HRESULT hr = CreateManagedSwapChain(self, queue, hwnd, desc, fs, output, &managed, &kind, &provider);
    queue->Release();
    if (FAILED(hr) || !managed)
    {
        *out = nullptr;
        return FAILED(hr) ? hr : E_FAIL;
    }

    {
        std::lock_guard<std::mutex> g(G().lock);
        G().caps.swapchainKind = kind;
        G().caps.fgProviderActive = provider;
    }
    static const char* kKinds[] = {"none", "native", "Streamline", "FSR frame generation", "Streamline over FSR frame generation"};
    Log(kLogInfo, "Swap chain ready: %s", kKinds[kind]);
        // ProgrammingGuideDLSS_G.md 12.1, see SwapChainWrapper.
    const bool slOwnsSwapChain = kind == kSwapStreamline || kind == kSwapStreamlineOverFFX;
    if (SL_Active() && !slOwnsSwapChain)
        ReportError("Streamline is loaded but the swap chain was created without it (%s): DLSS and DLSS Frame Generation are disabled.",
                    kKinds[kind]);
    const bool noWaitable = slOwnsSwapChain && (desc->Flags & DXGI_SWAP_CHAIN_FLAG_FRAME_LATENCY_WAITABLE_OBJECT) == 0;
    auto* wrapper = new SwapChainWrapper(managed, noWaitable);
    wrapper->RecordDesc();
    *out = wrapper;
    return S_OK;
}

HRESULT STDMETHODCALLTYPE Hook_CreateSwapChain(IDXGIFactory* self, IUnknown* device, DXGI_SWAP_CHAIN_DESC* desc, IDXGISwapChain** out)
{
        // Old entry point. Translate it, so there is only one path to maintain.
    IDXGIFactory2* f2 = nullptr;
    ID3D12CommandQueue* queue = nullptr;
    if (t_depth > 0 || !device || !desc || !out || FAILED(device->QueryInterface(IID_PPV_ARGS(&queue))))
        return o_CreateSwapChain(self, device, desc, out);
    queue->Release();
    if (FAILED(self->QueryInterface(IID_PPV_ARGS(&f2))))
        return o_CreateSwapChain(self, device, desc, out);

    DXGI_SWAP_CHAIN_DESC1 d1 = {};
    d1.Width = desc->BufferDesc.Width;
    d1.Height = desc->BufferDesc.Height;
    d1.Format = desc->BufferDesc.Format;
    d1.SampleDesc = desc->SampleDesc;
    d1.BufferUsage = desc->BufferUsage;
    d1.BufferCount = desc->BufferCount;
    d1.Scaling = DXGI_SCALING_STRETCH;
    d1.SwapEffect = desc->SwapEffect;
    d1.AlphaMode = DXGI_ALPHA_MODE_UNSPECIFIED;
    d1.Flags = desc->Flags;
    DXGI_SWAP_CHAIN_FULLSCREEN_DESC fs = {};
    fs.RefreshRate = desc->BufferDesc.RefreshRate;
    fs.ScanlineOrdering = desc->BufferDesc.ScanlineOrdering;
    fs.Scaling = desc->BufferDesc.Scaling;
    fs.Windowed = desc->Windowed;

    IDXGISwapChain1* sc1 = nullptr;
    HRESULT hr = Hook_CreateSwapChainForHwnd(f2, device, desc->OutputWindow, &d1, desc->Windowed ? nullptr : &fs, nullptr, &sc1);
    f2->Release();
    *out = sc1;
    return hr;
}
} // namespace

// Has to run before Unity creates its swap chain. The v-table is shared by the whole process, the factory made here is only used
// to find it.
bool InstallFactoryHooks()
{
    IDXGIFactory2* factory = nullptr;
    HRESULT hr = CreateDXGIFactory1(IID_PPV_ARGS(&factory));
    if (FAILED(hr))
    {
        Log(kLogError, "CreateDXGIFactory1 failed (0x%08lX); frame generation unavailable", static_cast<unsigned long>(hr));
        return false;
    }
    void** vtable = *reinterpret_cast<void***>(factory);
    DWORD oldProtect = 0;
    if (!VirtualProtect(&vtable[kSlotCreateSwapChain], sizeof(void*) * (kSlotCreateSwapChainForHwnd - kSlotCreateSwapChain + 1), PAGE_READWRITE, &oldProtect))
    {
        factory->Release();
        Log(kLogError, "VirtualProtect on the DXGI factory v-table failed (%lu)", GetLastError());
        return false;
    }
    o_CreateSwapChain = reinterpret_cast<PFN_CreateSwapChain>(vtable[kSlotCreateSwapChain]);
    o_CreateSwapChainForHwnd = reinterpret_cast<PFN_CreateSwapChainForHwnd>(vtable[kSlotCreateSwapChainForHwnd]);
    vtable[kSlotCreateSwapChain] = reinterpret_cast<void*>(&Hook_CreateSwapChain);
    vtable[kSlotCreateSwapChainForHwnd] = reinterpret_cast<void*>(&Hook_CreateSwapChainForHwnd);
    VirtualProtect(&vtable[kSlotCreateSwapChain], sizeof(void*) * (kSlotCreateSwapChainForHwnd - kSlotCreateSwapChain + 1), oldProtect, &oldProtect);
    g_vtable = vtable;
    factory->Release();
    Log(kLogInfo, "DXGI factory hooks installed");
    return true;
}

// Only puts back what is still ours. Someone else may have hooked after us.
void RemoveFactoryHooks()
{
    if (!g_vtable)
        return;
    DWORD oldProtect = 0;
    if (VirtualProtect(&g_vtable[kSlotCreateSwapChain], sizeof(void*) * (kSlotCreateSwapChainForHwnd - kSlotCreateSwapChain + 1), PAGE_READWRITE, &oldProtect))
    {
        if (g_vtable[kSlotCreateSwapChain] == reinterpret_cast<void*>(&Hook_CreateSwapChain))
            g_vtable[kSlotCreateSwapChain] = reinterpret_cast<void*>(o_CreateSwapChain);
        if (g_vtable[kSlotCreateSwapChainForHwnd] == reinterpret_cast<void*>(&Hook_CreateSwapChainForHwnd))
            g_vtable[kSlotCreateSwapChainForHwnd] = reinterpret_cast<void*>(o_CreateSwapChainForHwnd);
        VirtualProtect(&g_vtable[kSlotCreateSwapChain], sizeof(void*) * (kSlotCreateSwapChainForHwnd - kSlotCreateSwapChain + 1), oldProtect, &oldProtect);
    }
    g_vtable = nullptr;
}

void OnPresent(bool before)
{
    SL_OnPresent(before);
}
} // namespace fb
