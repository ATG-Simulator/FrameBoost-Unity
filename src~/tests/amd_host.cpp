// Tests FrameBoostNrAmd.dll without Unity, on a real D3D12 device with a moving test picture. Messages from the D3D12 debug layer
// count as failures. How to build and run it: Documentation~/TESTING.md.
//
// amd_host.exe <dll> <folder with dlssnr-amd> <adapter index> <mode> [frames] [w h]
//   refuse    not an RX 9000: it has to say why, and leave every frame as it is
//   run       the network runs, the same input gives the same picture twice, intensity 0 gives the input back
//   motion    a moving picture with its motion vectors looks like a still one, with reversed vectors it doesn't
//   stress    size changes, 1 to 10 passes, extreme settings, close and open again
//   quit      the process ends while the network is still being built (after [frames] frames)
//   close     Close while it is being built returns soon, and Open works again
//   control   a wrong barrier on purpose, the debug layer has to report it
#include "../src/fb_nr_amd_abi.h"
#include <d3d12sdklayers.h>
#include <dxgi1_6.h>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <vector>

static int g_failures = 0;
#define CHECK(cond) do { if (!(cond)) { printf("FAIL line %d  %s\n", __LINE__, #cond); ++g_failures; } else printf("ok   %s\n", #cond); } while (0)

static ID3D12Device* g_device;
static ID3D12CommandQueue* g_queue;
static ID3D12Fence* g_fence;
static UINT64 g_value = 0;
static PFN_FbNrAmd_Open Open;
static PFN_FbNrAmd_Run Run;
static PFN_FbNrAmd_Status Status;
static PFN_FbNrAmd_Close Close;

static float Half(uint16_t h)
{
    const int e = h >> 10 & 31, m = h & 1023;
    const float v = e == 31 ? (m ? NAN : INFINITY) : e ? std::ldexp(1024.f + m, e - 25) : std::ldexp((float)m, -24);
    return h & 0x8000 ? -v : v;
}
static uint16_t ToHalf(float v) // good enough for the small numbers here
{
    uint16_t s = v < 0 ? 0x8000 : 0;
    v = std::fabs(v);
    if (v < 6.2e-5f) return s;
    int e;
    const float m = std::frexp(v, &e);
    return s | (uint16_t)((e + 14) << 10) + (uint16_t)std::lround((m * 2 - 1) * 1024);
}

static void WaitFor(UINT64 value)
{
    if (g_fence->GetCompletedValue() >= value) return;
    HANDLE e = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    g_fence->SetEventOnCompletion(value, e);
    if (WaitForSingleObject(e, 60000) != WAIT_OBJECT_0) { printf("FAIL the GPU did not finish within 60 s\n"); exit(3); }
    CloseHandle(e);
}
static void WaitIdle() { g_queue->Signal(g_fence, ++g_value); WaitFor(g_value); }

static ID3D12Resource* Make(D3D12_HEAP_TYPE type, D3D12_RESOURCE_DESC d, D3D12_RESOURCE_STATES state)
{
    D3D12_HEAP_PROPERTIES heap{};
    heap.Type = type;
    ID3D12Resource* r = nullptr;
    if (FAILED(g_device->CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &d, state, nullptr, IID_PPV_ARGS(&r)))) { printf("FAIL no memory\n"); exit(3); }
    return r;
}
static D3D12_RESOURCE_DESC Tex(UINT w, UINT h, DXGI_FORMAT f)
{
    D3D12_RESOURCE_DESC d{};
    d.Dimension = D3D12_RESOURCE_DIMENSION_TEXTURE2D;
    d.Width = w; d.Height = h; d.DepthOrArraySize = 1; d.MipLevels = 1; d.Format = f; d.SampleDesc.Count = 1;
    d.Flags = D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS;
    return d;
}
static D3D12_RESOURCE_DESC Buf(UINT64 size)
{
    D3D12_RESOURCE_DESC d{};
    d.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
    d.Width = size; d.Height = 1; d.DepthOrArraySize = 1; d.MipLevels = 1; d.SampleDesc.Count = 1; d.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
    return d;
}

struct Pixels { UINT w, h, channels; std::vector<uint16_t> v; };

// Texture <-> memory. The texture is in COMMON before and after.
static void Transfer(ID3D12Resource* tex, Pixels& p, bool upload)
{
    const UINT row = (p.w * p.channels * 2 + 255) & ~255u;
    ID3D12Resource* buf = Make(upload ? D3D12_HEAP_TYPE_UPLOAD : D3D12_HEAP_TYPE_READBACK, Buf((UINT64)row * p.h), upload ? D3D12_RESOURCE_STATE_GENERIC_READ : D3D12_RESOURCE_STATE_COPY_DEST);
    char* mem = nullptr;
    const D3D12_RANGE none{};
    if (upload)
    {
        buf->Map(0, &none, (void**)&mem);
        for (UINT y = 0; y < p.h; ++y) memcpy(mem + (size_t)y * row, &p.v[(size_t)y * p.w * p.channels], p.w * p.channels * 2);
        buf->Unmap(0, nullptr);
    }
    ID3D12CommandAllocator* a = nullptr;
    ID3D12GraphicsCommandList* l = nullptr;
    g_device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(&a));
    g_device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, a, nullptr, IID_PPV_ARGS(&l));
    D3D12_RESOURCE_BARRIER b{};
    b.Transition = {tex, D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES, D3D12_RESOURCE_STATE_COMMON, upload ? D3D12_RESOURCE_STATE_COPY_DEST : D3D12_RESOURCE_STATE_COPY_SOURCE};
    l->ResourceBarrier(1, &b);
    D3D12_TEXTURE_COPY_LOCATION t{}, m{};
    t.pResource = tex; t.Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;
    m.pResource = buf; m.Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT;
    m.PlacedFootprint.Footprint = {p.channels == 4 ? DXGI_FORMAT_R16G16B16A16_FLOAT : DXGI_FORMAT_R16G16_FLOAT, p.w, p.h, 1, row};
    const D3D12_BOX box{0, 0, 0, p.w, p.h, 1};
    l->CopyTextureRegion(upload ? &t : &m, 0, 0, 0, upload ? &m : &t, &box);
    std::swap(b.Transition.StateBefore, b.Transition.StateAfter);
    l->ResourceBarrier(1, &b);
    l->Close();
    ID3D12CommandList* cl = l;
    g_queue->ExecuteCommandLists(1, &cl);
    WaitIdle();
    if (!upload)
    {
        p.v.resize((size_t)p.w * p.h * p.channels);
        buf->Map(0, nullptr, (void**)&mem);
        for (UINT y = 0; y < p.h; ++y) memcpy(&p.v[(size_t)y * p.w * p.channels], mem + (size_t)y * row, p.w * p.channels * 2);
        buf->Unmap(0, &none);
    }
    l->Release(); a->Release(); buf->Release();
}

// Gradient, checkerboard and a soft disc, moved right by `shift` and down by `down` pixels.
static Pixels Picture(UINT w, UINT h, int shift, int down = 0)
{
    Pixels p{w, h, 4, std::vector<uint16_t>((size_t)w * h * 4)};
    for (UINT y = 0; y < h; ++y)
        for (UINT x = 0; x < w; ++x)
        {
            const int sx = ((int)x - shift + 64 * (int)w) % (int)w;
            const int sy = ((int)y - down + 64 * (int)h) % (int)h;
            const float u = sx / (float)w, v = sy / (float)h, d = std::hypot((u - .5f) * w / h, v - .5f);
            const float check = ((sx / 16 + sy / 16) & 1) ? .15f : 0.f, disc = d < .3f ? .4f * (1 - d / .3f) : 0.f;
            uint16_t* o = &p.v[((size_t)y * w + x) * 4];
            o[0] = ToHalf(.1f + .5f * u + check); o[1] = ToHalf(.1f + .4f * v + disc); o[2] = ToHalf(.2f + check + disc); o[3] = ToHalf(1);
        }
    return p;
}

struct Scene
{
    UINT w, h, rw, rh;
    ID3D12Resource *color, *motion;
    FbNrAmdFrame f{};
    Scene(UINT width, UINT height) : w(width), h(height), rw(width * 2 / 3), rh(height * 2 / 3)
    {
        color = Make(D3D12_HEAP_TYPE_DEFAULT, Tex(w, h, DXGI_FORMAT_R16G16B16A16_FLOAT), D3D12_RESOURCE_STATE_COMMON);
        motion = Make(D3D12_HEAP_TYPE_DEFAULT, Tex(rw, rh, DXGI_FORMAT_R16G16_FLOAT), D3D12_RESOURCE_STATE_COMMON);
        Motion(4, 0);
        f.structSize = sizeof f;
        f.color = color; f.motion = motion;
        f.outputWidth = w; f.outputHeight = h; f.renderWidth = rw; f.renderHeight = rh;
        f.mvScaleX = f.mvScaleY = -1;
        f.passes = 1; f.intensity = 1; f.localStructure = f.localTone = 1; f.skinStructure = -1; f.autoMask = 1;
    }
    ~Scene() { WaitIdle(); color->Release(); motion->Release(); }
    void Motion(float right, float down) // in pixels, since the last frame
    {
        Pixels m{rw, rh, 2, std::vector<uint16_t>((size_t)rw * rh * 2)};
        for (size_t i = 0; i < m.v.size(); i += 2) { m.v[i] = ToHalf(right / w); m.v[i + 1] = ToHalf(down / h); } // like Unity: current - previous
        Transfer(motion, m, true);
    }
    int Frame(uint32_t index, Pixels* in = nullptr) { return Frame(index, Picture(w, h, (int)(index % 60) * 4), in); }
    int Frame(uint32_t index, Pixels p, Pixels* in = nullptr)
    {
        Transfer(color, p, true);
        if (in) *in = p;
        f.frameIndex = index;
        const int state = Run(&f);
        g_queue->Signal(g_fence, ++g_value);
        return state;
    }
    Pixels Read() { Pixels p{w, h, 4}; Transfer(color, p, false); return p; }
};

static std::string Text() { char t[512]; Status(t, sizeof t); return t; }

static bool Finite(const Pixels& p) { for (uint16_t v : p.v) if ((v & 0x7c00) == 0x7c00) return false; return true; }
static double Difference(const Pixels& a, const Pixels& b) // the largest one, without alpha
{
    double d = 0;
    for (size_t i = 0; i < a.v.size(); ++i) if (i % 4 != 3) d = (std::max)(d, (double)std::fabs(Half(a.v[i]) - Half(b.v[i])));
    return d;
}

// Average difference. Leaves out the borders, where the picture wraps around.
static double Inside(const Pixels& a, const Pixels& b)
{
    double sum = 0;
    size_t n = 0;
    for (UINT y = 64; y < a.h - 64; ++y)
        for (size_t i = (y * (size_t)a.w + 64) * 4; i < (y * (size_t)a.w + a.w - 64) * 4; ++i)
            if (i % 4 != 3) { sum += std::fabs(Half(a.v[i]) - Half(b.v[i])); ++n; }
    return sum / n;
}

// Runs frames until the network works, fails, or the time is over.
static int WaitReady(Scene& s, uint32_t& index, int seconds)
{
    int state = kFbNrAmdPreparing;
    for (const ULONGLONG end = GetTickCount64() + seconds * 1000ull; GetTickCount64() < end; Sleep(20))
    {
        state = s.Frame(index++);
        if (state == kFbNrAmdRan || state == kFbNrAmdFailed) break;
    }
    printf("     state %d after %u frames: %s\n", state, index, Text().c_str());
    return state;
}

int wmain(int argc, wchar_t** argv)
{
    setvbuf(stdout, nullptr, _IONBF, 0);
    if (argc < 5) { printf("usage: amd_host <dll> <folder> <adapter> <refuse|run|motion|stress|quit|close|control> [frames] [w h]\n"); return 2; }
    const std::wstring mode = argv[4];
    const int frames = argc > 5 ? _wtoi(argv[5]) : 60;
    const UINT W = argc > 7 ? _wtoi(argv[6]) : 1280, H = argc > 7 ? _wtoi(argv[7]) : 720;

    ID3D12Debug* debug = nullptr;
    const bool layer = !GetEnvironmentVariableW(L"NO_DEBUG_LAYER", nullptr, 0) && SUCCEEDED(D3D12GetDebugInterface(IID_PPV_ARGS(&debug)));
    if (layer) debug->EnableDebugLayer();
    printf("     D3D12 debug layer %s\n", layer ? "on" : "OFF");
    IDXGIFactory4* factory = nullptr;
    CreateDXGIFactory2(0, IID_PPV_ARGS(&factory));
    IDXGIAdapter1* adapter = nullptr;
    if (FAILED(factory->EnumAdapters1(_wtoi(argv[3]), &adapter))) { printf("no such adapter\n"); return 2; }
    DXGI_ADAPTER_DESC1 desc{};
    adapter->GetDesc1(&desc);
    printf("     %ls\n", desc.Description);
    if (FAILED(D3D12CreateDevice(adapter, D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(&g_device)))) { printf("no D3D12 device\n"); return 2; }
    D3D12_COMMAND_QUEUE_DESC qd{};
    g_device->CreateCommandQueue(&qd, IID_PPV_ARGS(&g_queue));
    g_device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&g_fence));
    ID3D12InfoQueue* info = nullptr;
    if (layer) g_device->QueryInterface(IID_PPV_ARGS(&info));

    HMODULE dll = LoadLibraryW(argv[1]);
    if (!dll) { printf("LoadLibrary failed: %lu\n", GetLastError()); return 2; }
    Open = (PFN_FbNrAmd_Open)GetProcAddress(dll, "FbNrAmd_Open");
    Run = (PFN_FbNrAmd_Run)GetProcAddress(dll, "FbNrAmd_Run");
    Status = (PFN_FbNrAmd_Status)GetProcAddress(dll, "FbNrAmd_Status");
    Close = (PFN_FbNrAmd_Close)GetProcAddress(dll, "FbNrAmd_Close");
    const std::wstring log = std::wstring(argv[2]) + L"\\dlss5_amd_" + mode + L".txt";
    FbNrAmdOpen open{sizeof(FbNrAmdOpen), FB_NR_AMD_ABI, argv[2], log.c_str(), g_device, g_queue, desc.AdapterLuid};
    const int opened = Open(&open);
    printf("     open: state %d, %s\n", opened, Text().c_str());

    uint32_t index = 1;
    {
        Scene s(W, H);
        if (mode == L"refuse")
        {
            Pixels in;
            CHECK(WaitReady(s, index, 90) == kFbNrAmdFailed);
            CHECK(!Text().empty());
            CHECK(s.Frame(index++, &in) == kFbNrAmdFailed);
            CHECK(s.Read().v == in.v);
        }
        else if (mode == L"run")
        {
            CHECK(WaitReady(s, index, 600) == kFbNrAmdRan);
            int ran = 0;
            for (int i = 0; i < frames; ++i) ran += s.Frame(index++) == kFbNrAmdRan;
            printf("     %d of %d frames ran, %s\n", ran, frames, Text().c_str());
            CHECK(ran == frames);
            Pixels in, a, b;
            s.f.reset = 1;
            index = 6000; CHECK(s.Frame(index, &in) == kFbNrAmdRan); a = s.Read();
            index = 6060; CHECK(s.Frame(index) == kFbNrAmdRan); b = s.Read();
            printf("     changed by at most %.4f, first pixels %.4f %.4f %.4f -> %.4f %.4f %.4f\n", Difference(in, a), Half(in.v[0]), Half(in.v[1]), Half(in.v[2]), Half(a.v[0]), Half(a.v[1]), Half(a.v[2]));
            CHECK(Finite(a));
            CHECK(a.v != in.v);
            CHECK(a.v == b.v);
            uint64_t hash = 14695981039346656037ull;
            for (uint16_t v : a.v) hash = (hash ^ v) * 1099511628211ull;
            printf("     picture %016llx (the same in every run on the same card, driver and model)\n", (unsigned long long)hash);
            s.f.intensity = 0;
            CHECK(s.Frame(6120) == kFbNrAmdRan);
            const double zero = Difference(in, s.Read());
            printf("     intensity 0: differs from the input by at most %.5f\n", zero);
            CHECK(zero < 0.004);
        }
        else if (mode == L"motion")
        {
            CHECK(WaitReady(s, index, 600) == kFbNrAmdRan);
                        // {movement x, y, vectors x, y}: still, moving right, moving right with reversed vectors, then the same downwards
            const int cases[5][4] = {{0, 0, 0, 0}, {24, 0, 24, 0}, {24, 0, -24, 0}, {0, 12, 0, 12}, {0, 12, 0, -12}};
            Pixels out[5];
            for (int i = 0; i < 5; ++i)
            {
                const int* c = cases[i];
                s.Motion((float)c[2], (float)c[3]);
                s.f.reset = 1; CHECK(s.Frame(index++, Picture(W, H, 100 - c[0], 100 - c[1])) == kFbNrAmdRan);
                s.f.reset = 0; CHECK(s.Frame(index++, Picture(W, H, 100, 100)) == kFbNrAmdRan);
                out[i] = s.Read();
            }
            for (int i = 1; i < 5; i += 2)
            {
                const double right = Inside(out[i], out[0]), wrong = Inside(out[i + 1], out[0]);
                printf("     %s: right vectors differ from standing still by %.7f, reversed ones by %.7f\n", i == 1 ? "x" : "y", right, wrong);
                CHECK(right * 4 < wrong);
            }
        }
        else if (mode == L"stress")
        {
            CHECK(WaitReady(s, index, 600) == kFbNrAmdRan);
            for (int passes = 1; passes <= 10; ++passes) { s.f.passes = passes; CHECK(s.Frame(index++) == kFbNrAmdRan); }
            s.f.passes = 99; CHECK(s.Frame(index++) == kFbNrAmdRan);
            s.f.passes = -5; CHECK(s.Frame(index++) == kFbNrAmdRan);
            for (float v : {-1.f, 0.f, 2.f, 1e9f, NAN, INFINITY})
            {
                s.f.intensity = s.f.localStructure = s.f.localTone = s.f.skinStructure = v;
                s.f.style = v > 1 ? 99 : -7;
                CHECK(s.Frame(index++) == kFbNrAmdRan);
                CHECK(Finite(s.Read()));
            }
            s.f.color = nullptr; CHECK(Run(&s.f) == kFbNrAmdSkipped);
            s.f.color = s.color;
            Pixels same;
            s.f.renderWidth = W + 1; CHECK(s.Frame(index++, &same) == kFbNrAmdSkipped);
            CHECK(s.Read().v == same.v);
            s.f.renderWidth = s.rw;
            for (int i = 0; i < 2; ++i)
            {
                Scene other(i ? 1000 : 1922, i ? 562 : 1081);
                Pixels in;
                CHECK(other.Frame(index++, &in) == kFbNrAmdPreparing);
                CHECK(other.Read().v == in.v);
                CHECK(WaitReady(other, index, 600) == kFbNrAmdRan);
                CHECK(Finite(other.Read()));
            }
            s.f.passes = 1; s.f.intensity = 1;
            Close();
            CHECK(Status(nullptr, 0) == kFbNrAmdFailed);
            CHECK(Open(&open) == kFbNrAmdPreparing);
            CHECK(WaitReady(s, index, 600) == kFbNrAmdRan);
        }
        else if (mode == L"quit")
        {
            for (int i = 0; i < frames; ++i) s.Frame(index++), Sleep(2);
            printf("     leaving without Close, state %d: %s\n", Status(nullptr, 0), Text().c_str());
            exit(0);
        }
        else if (mode == L"close")
        {
            CHECK(s.Frame(index++) == kFbNrAmdPreparing);
            Sleep(200);
            printf("     closing, state %d: %s\n", Status(nullptr, 0), Text().c_str());
            const ULONGLONG start = GetTickCount64();
            Close();
            printf("     Close took %llu ms\n", GetTickCount64() - start);
            CHECK(GetTickCount64() - start < 5000);
            CHECK(Status(nullptr, 0) == kFbNrAmdFailed);
            CHECK(Open(&open) == kFbNrAmdPreparing);
            CHECK(WaitReady(s, index, 600) == kFbNrAmdRan);
        }
        else if (mode == L"control")
        {
            ID3D12CommandAllocator* a = nullptr;
            ID3D12GraphicsCommandList* l = nullptr;
            g_device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(&a));
            g_device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, a, nullptr, IID_PPV_ARGS(&l));
            D3D12_RESOURCE_BARRIER b{};
            b.Transition = {s.color, D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES, D3D12_RESOURCE_STATE_RENDER_TARGET, D3D12_RESOURCE_STATE_COPY_SOURCE};
            l->ResourceBarrier(1, &b);
            b.Transition.StateBefore = D3D12_RESOURCE_STATE_COPY_DEST;
            l->ResourceBarrier(1, &b);
            l->Close();
            ID3D12CommandList* cl = l;
            g_queue->ExecuteCommandLists(1, &cl);
        }
        WaitIdle();
    }
    Close();
    UINT64 bad = 0;
    for (UINT64 i = 0; info && i < info->GetNumStoredMessages(); ++i)
    {
        SIZE_T size = 0;
        info->GetMessage(i, nullptr, &size);
        std::vector<char> mem(size);
        auto* m = (D3D12_MESSAGE*)mem.data();
        info->GetMessage(i, m, &size);
        if (m->Severity > D3D12_MESSAGE_SEVERITY_WARNING) continue;
        if (++bad <= 8) printf("     debug layer: %s\n", m->pDescription);
    }
    printf("     debug layer errors and warnings: %llu\n", bad);
    if (mode == L"control") CHECK(bad > 0);
    else CHECK(bad == 0);
    printf(g_failures ? "FAILED: %d\n" : "PASSED\n", g_failures);
    return g_failures ? 1 : 0;
}
