// Built as nvngx.dll. nvngx_dlssnr.dll only starts when the DLL that calls it has "nvngx.dll" in its path, so this DLL makes the
// calls. For that it replaces GetModuleFileNameW in the import table of nvngx_dlssnr.dll. Nothing else in the process is changed.
//
// The parameter names come from the strings in the DLL and from two public projects, openNR (MIT) and OptiScaler. No code was
// copied.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <d3d12.h>
#include <cstdio>
#include <cstring>
#include <iterator>

#include "fb_nr_abi.h"

namespace
{
constexpr int kOk = 0x1;
constexpr int kFeature = 18;
constexpr int kSdk = 0x15;

struct PathList { const wchar_t* const* Path; unsigned int Length; };
struct FeatureInfo { PathList PathListInfo; void* InternalData; void* LoggingCallback; int MinimumLoggingLevel; int DisableOtherLoggingSinks; };
struct ID3D11Resource;
struct NgxParameter
{
    virtual void Set(const char*, unsigned long long) = 0;
    virtual void Set(const char*, float) = 0;
    virtual void Set(const char*, double) = 0;
    virtual void Set(const char*, unsigned int) = 0;
    virtual void Set(const char*, int) = 0;
    virtual void Set(const char*, ID3D11Resource*) = 0;
    virtual void Set(const char*, ID3D12Resource*) = 0;
    virtual void Set(const char*, void*) = 0;
    virtual int Get(const char*, unsigned long long*) const = 0;
    virtual int Get(const char*, float*) const = 0;
    virtual int Get(const char*, double*) const = 0;
    virtual int Get(const char*, unsigned int*) const = 0;
    virtual int Get(const char*, int*) const = 0;
    virtual int Get(const char*, ID3D11Resource**) const = 0;
    virtual int Get(const char*, ID3D12Resource**) const = 0;
    virtual int Get(const char*, void**) const = 0;
    virtual void Reset() = 0;
};

using PFN_Init = int(__cdecl*)(unsigned long long, const wchar_t*, ID3D12Device*, const FeatureInfo*, int);
using PFN_InitExt = int(__cdecl*)(unsigned long long, const wchar_t*, ID3D12Device*, int, const FeatureInfo*);
using PFN_Get = int(__cdecl*)(NgxParameter**);
using PFN_Create = int(__cdecl*)(ID3D12GraphicsCommandList*, int, NgxParameter*, void**);
using PFN_Eval = int(__cdecl*)(ID3D12GraphicsCommandList*, const void*, const NgxParameter*, void*);
using PFN_GMFN = DWORD(WINAPI*)(HMODULE, LPWSTR, DWORD);
using PFN_Release = int(__cdecl*)(void*);

HMODULE g_snippet = nullptr;
PFN_GMFN g_realGetModuleFileNameW = nullptr;
wchar_t g_selfPath[MAX_PATH] = {};
PFN_Create g_create = nullptr;
PFN_Eval g_eval = nullptr;
PFN_Release g_release = nullptr; // may be missing, then the old handles are just dropped
// What was made for the previous size. The GPU may still use it, so it is released 8 calls later.
struct Retired
{
    void* handles[kFbNrMaxPasses];
    ID3D12Resource* out;
    unsigned long long at;
};
constexpr unsigned long long kRetireRuns = 8;
Retired g_retired[4] = {};
int g_retiredCount = 0;
unsigned long long g_runs = 0;
NgxParameter* g_params = nullptr;
void* g_handles[kFbNrMaxPasses] = {}; // one per pass, each has its own history
int g_passesLast = 0;                  // passes of the last frame, any new one starts with Reset
ID3D12Resource* g_out = nullptr;
unsigned g_w = 0, g_h = 0;
bool g_failed = false;
int g_logs = 0;
wchar_t g_logPath[MAX_PATH] = {};

void LogLine(const char* text)
{
    if (!g_logPath[0])
    {
        wchar_t dir[MAX_PATH];
        GetEnvironmentVariableW(L"LOCALAPPDATA", dir, MAX_PATH);
        _snwprintf_s(g_logPath, _TRUNCATE, L"%s\\FrameBoost\\dlss5_bridge.txt", dir);
    }
    FILE* f = nullptr;
    _wfopen_s(&f, g_logPath, L"a");
    if (!f)
        return;
    fputs(text, f);
    fputc('\n', f);
    fclose(f);
}

DWORD WINAPI MineGetModuleFileNameW(HMODULE module, LPWSTR buf, DWORD size)
{
    if (buf && size && (module == nullptr || module == g_snippet || module == GetModuleHandleW(nullptr)))
    {
        wcsncpy_s(buf, size, g_selfPath, _TRUNCATE);
        return static_cast<DWORD>(wcslen(buf));
    }
    return g_realGetModuleFileNameW(module, buf, size);
}

bool PatchSnippetIAT(HMODULE mod)
{
    auto base = reinterpret_cast<BYTE*>(mod);
    auto dos = reinterpret_cast<IMAGE_DOS_HEADER*>(base);
    auto nt = reinterpret_cast<IMAGE_NT_HEADERS*>(base + dos->e_lfanew);
    auto& dir = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT];
    if (!dir.VirtualAddress)
        return false;
    auto imp = reinterpret_cast<IMAGE_IMPORT_DESCRIPTOR*>(base + dir.VirtualAddress);
    for (; imp->Name; ++imp)
    {
        const char* dll = reinterpret_cast<const char*>(base + imp->Name);
        if (_stricmp(dll, "kernel32.dll") != 0)
            continue;
        auto thunk = reinterpret_cast<IMAGE_THUNK_DATA*>(base + imp->FirstThunk);
        auto orig = reinterpret_cast<IMAGE_THUNK_DATA*>(base + (imp->OriginalFirstThunk ? imp->OriginalFirstThunk : imp->FirstThunk));
        for (; orig->u1.AddressOfData; ++orig, ++thunk)
        {
            if (IMAGE_SNAP_BY_ORDINAL(orig->u1.Ordinal))
                continue;
            auto name = reinterpret_cast<IMAGE_IMPORT_BY_NAME*>(base + orig->u1.AddressOfData);
            if (strcmp(name->Name, "GetModuleFileNameW") != 0)
                continue;
            DWORD old = 0;
            VirtualProtect(&thunk->u1.Function, sizeof(void*), PAGE_READWRITE, &old);
            g_realGetModuleFileNameW = reinterpret_cast<PFN_GMFN>(thunk->u1.Function);
            thunk->u1.Function = reinterpret_cast<ULONG_PTR>(&MineGetModuleFileNameW);
            VirtualProtect(&thunk->u1.Function, sizeof(void*), old, &old);
            return true;
        }
    }
    return false;
}

bool Ensure(ID3D12Device* device)
{
    if (g_params)
        return true;
    if (g_failed)
        return false;
    HMODULE self = nullptr;
    GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                       reinterpret_cast<LPCWSTR>(&Ensure), &self);
    GetModuleFileNameW(self, g_selfPath, MAX_PATH);
    wchar_t dir[MAX_PATH];
    wcsncpy_s(dir, g_selfPath, _TRUNCATE);
    wchar_t* slash = wcsrchr(dir, L'\\');
    if (slash)
        *slash = 0;
    wchar_t snippet[MAX_PATH];
    _snwprintf_s(snippet, _TRUNCATE, L"%s\\nvngx_dlssnr.dll", dir);
    g_snippet = LoadLibraryW(snippet);
    if (!g_snippet)
    {
        LogLine("DLSS 5 bridge: nvngx_dlssnr.dll failed to load");
        g_failed = true;
        return false;
    }
    bool patched = PatchSnippetIAT(g_snippet);
    char msg[160];
    sprintf_s(msg, "DLSS 5 bridge: snippet loaded, GetModuleFileNameW patch %s", patched ? "ok" : "MISSING");
    LogLine(msg);

    const wchar_t* paths[] = {dir};
    FeatureInfo info = {};
    info.PathListInfo.Path = paths;
    info.PathListInfo.Length = 1;
    wchar_t data[MAX_PATH];
    GetTempPathW(MAX_PATH, data);
    auto init = reinterpret_cast<PFN_Init>(GetProcAddress(g_snippet, "NVSDK_NGX_D3D12_Init_Ext"));
    int result = init ? init(0, data, device, &info, kSdk) : 0xBAD00000;
    sprintf_s(msg, "DLSS 5 bridge: snippet Init_Ext 0x%08X", result);
    LogLine(msg);
    if (result != kOk)
    {
        g_failed = true;
        return false;
    }
    g_create = reinterpret_cast<PFN_Create>(GetProcAddress(g_snippet, "NVSDK_NGX_D3D12_CreateFeature"));
    g_release = reinterpret_cast<PFN_Release>(GetProcAddress(g_snippet, "NVSDK_NGX_D3D12_ReleaseFeature"));
    LogLine(g_release ? "DLSS 5 bridge: ReleaseFeature available" : "DLSS 5 bridge: ReleaseFeature not exported; feature handles are dropped on resize");
    g_eval = reinterpret_cast<PFN_Eval>(GetProcAddress(g_snippet, "NVSDK_NGX_D3D12_EvaluateFeature"));
    wchar_t corePath[MAX_PATH] = {};
    WIN32_FIND_DATAW found;
    HANDLE search = FindFirstFileW(L"C:\\Windows\\System32\\DriverStore\\FileRepository\\nv_*", &found);
    if (search != INVALID_HANDLE_VALUE)
    {
        do
        {
            if (!(found.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY))
                continue;
            _snwprintf_s(corePath, _TRUNCATE, L"C:\\Windows\\System32\\DriverStore\\FileRepository\\%s\\_nvngx.dll", found.cFileName);
            if (GetFileAttributesW(corePath) != INVALID_FILE_ATTRIBUTES)
                break;
            corePath[0] = 0;
        } while (FindNextFileW(search, &found));
        FindClose(search);
    }
    HMODULE core = corePath[0] ? LoadLibraryW(corePath) : nullptr;
    auto coreInit = reinterpret_cast<PFN_InitExt>(GetProcAddress(core, "NVSDK_NGX_D3D12_Init_Ext"));
    int coreResult = 0xBAD00000;
    if (coreInit)
    {
        __try { coreResult = coreInit(0, data, device, kSdk, &info); }
        __except (EXCEPTION_EXECUTE_HANDLER) { coreResult = 0xE0000002; }
    }
    auto get = reinterpret_cast<PFN_Get>(GetProcAddress(core, "NVSDK_NGX_D3D12_GetCapabilityParameters"));
    int got = 0xBAD00000;
    if (get)
    {
        __try { got = get(&g_params); }
        __except (EXCEPTION_EXECUTE_HANDLER) { got = 0xE0000001; }
    }
    sprintf_s(msg, "DLSS 5 bridge: core Init 0x%08X GetCapability 0x%08X params %p", coreResult, got, g_params);
    LogLine(msg);
    if (!g_create || !g_eval || !g_params)
    {
        LogLine("DLSS 5 bridge: capability parameters failed");
        g_failed = true;
        return false;
    }
    return true;
}
void ReleaseRetired(bool all)
{
    int keep = 0;
    for (int i = 0; i < g_retiredCount; ++i)
    {
        Retired& r = g_retired[i];
        if (!all && g_runs - r.at < kRetireRuns)
        {
            g_retired[keep++] = r;
            continue;
        }
        int released = 0;
        for (void* h : r.handles)
            if (h && g_release && g_release(h) == kOk)
                ++released;
        if (r.out)
            r.out->Release();
        char msg[96];
        sprintf_s(msg, "DLSS 5 bridge: released %d feature(s) and the output of a previous size", released);
        LogLine(msg);
    }
    g_retiredCount = keep;
}
} // namespace

// The result of the last NGX call (1 = it worked), or 0 when it didn't get that far.
extern "C" __declspec(dllexport) int __cdecl FB_DLSSNR_Run(const FbNrInput* in)
{
    if (!in || !Ensure(in->device))
        return 0;
    ID3D12Device* device = in->device;
    ID3D12GraphicsCommandList* cl = in->cl;
    ID3D12Resource* color = in->color;
    unsigned width = in->outputWidth, height = in->outputHeight;
    ++g_runs;
    ReleaseRetired(false);
    if (!g_out || g_w != width || g_h != height)
    {
        if (g_out)
        {
            if (g_retiredCount == static_cast<int>(std::size(g_retired)))
                ReleaseRetired(true); // many resizes within a few frames, better than leaking them
            Retired& r = g_retired[g_retiredCount++];
            memcpy(r.handles, g_handles, sizeof(g_handles));
            r.out = g_out;
            r.at = g_runs;
            g_out = nullptr;
            for (void*& h : g_handles)
                h = nullptr;
            g_passesLast = 0;
        }
        D3D12_RESOURCE_DESC desc = color->GetDesc();
        desc.Flags |= D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS;
        D3D12_HEAP_PROPERTIES heap = {};
        heap.Type = D3D12_HEAP_TYPE_DEFAULT;
        if (FAILED(device->CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &desc, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, nullptr, IID_PPV_ARGS(&g_out))))
        {
            LogLine("DLSS 5 bridge: output allocation failed");
            return 0;
        }
        g_w = width;
        g_h = height;
    }
    g_params->Set("Width", width);
    g_params->Set("Height", height);
    g_params->Set("PerfQualityValue", 5u);
    g_params->Set("DLSSNR.Enabled", 1);
    g_params->Set("DLSSNR.Width", width);
    g_params->Set("DLSSNR.Height", height);
    g_params->Set("DLSSNR.ScalingRatio", 1.0f);
        // Types and defaults as in OptiScaler.ini [DlssNr]. Negative = leave the model's default.
    g_params->Set("DLSSNR.Intensity", in->intensity);
    if (in->style >= 0)
        g_params->Set("DLSSNR.Style", in->style);
    if (in->localStructure >= 0.0f)
        g_params->Set("DLSSNR.LocalStructureStrength", in->localStructure);
    if (in->localTone >= 0.0f)
        g_params->Set("DLSSNR.LocalToneStrength", in->localTone);
    if (in->skinStructure >= 0.0f)
        g_params->Set("DLSSNR.SkinStructureStrength", in->skinStructure);
        // These two names are from RenoDX (openNR, neural_rendering_direct.hpp). The notes of OptiScaler's DLSS-NR fork say that 310.8
        // may ignore GlobalToneStrength. Not checked here.
    if (in->globalTone >= 0.0f)
        g_params->Set("DLSSNR.GlobalToneStrength", in->globalTone);
    if (in->autoMask >= 0)
        g_params->Set("DLSSNR.UseAutoMask", in->autoMask);
    g_params->Set("DLSSNR.Color", color);
    g_params->Set("DLSSNR.Output", g_out);
    g_params->Set("DLSSNR.ColorSubrectWidth", width);
    g_params->Set("DLSSNR.ColorSubrectHeight", height);
    g_params->Set("DLSSNR.OutputSubrectWidth", width);
    g_params->Set("DLSSNR.OutputSubrectHeight", height);
        // These two have the render size, not the output size.
    if (in->depth)
    {
        g_params->Set("DLSSNR.Depth", in->depth);
        g_params->Set("DLSSNR.DepthSubrectWidth", in->renderWidth);
        g_params->Set("DLSSNR.DepthSubrectHeight", in->renderHeight);
        g_params->Set("DLSSNR.DepthInverted", in->depthInverted);
    }
    if (in->motion)
    {
        g_params->Set("DLSSNR.MVec", in->motion);
        g_params->Set("DLSSNR.MVecSubrectWidth", in->renderWidth);
        g_params->Set("DLSSNR.MVecSubrectHeight", in->renderHeight);
                // shortcut: the pixel scale FSR gets. Not checked if DLSSNR wants the same, try Frame::mvScale if motion looks wrong
        g_params->Set("DLSSNR.MVecScaleX", in->mvScaleX);
        g_params->Set("DLSSNR.MVecScaleY", in->mvScaleY);
    }
        // The model runs on its own result again, like in RenoDX and OptiScaler's fork. Each pass is copied back into color for the next.
    const int passes = in->passes < 1 ? 1 : in->passes > kFbNrMaxPasses ? kFbNrMaxPasses : in->passes;
    for (int p = 0; p < passes; ++p)
    {
        g_params->Set("DLSSNR.Reset", (in->reset || p >= g_passesLast || !g_handles[p]) ? 1 : 0);
        if (!g_handles[p])
        {
            g_params->Set("DLSSNR.Hint.Render.Preset", in->preset); // only read here
            int created = g_create(cl, kFeature, g_params, &g_handles[p]);
            char msg[96];
            sprintf_s(msg, "DLSS 5 bridge: CreateFeature(18) pass %d 0x%08X", p + 1, created);
            LogLine(msg);
            if (created != kOk)
            {
                g_failed = true;
                g_params = nullptr;
                return created;
            }
        }
        int evaluated = g_eval(cl, g_handles[p], g_params, nullptr);
        if (g_logs < 3)
        {
            char msg[96];
            sprintf_s(msg, "DLSS 5 bridge: EvaluateFeature 0x%08X (%d passes)", evaluated, passes);
            LogLine(msg);
            ++g_logs;
        }
        if (evaluated != kOk)
            return evaluated;
        D3D12_RESOURCE_BARRIER bar[2] = {};
        bar[0].Type = bar[1].Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
        bar[0].Transition.pResource = g_out;
        bar[0].Transition.StateBefore = D3D12_RESOURCE_STATE_UNORDERED_ACCESS;
        bar[0].Transition.StateAfter = D3D12_RESOURCE_STATE_COPY_SOURCE;
        bar[1].Transition.pResource = color;
        bar[1].Transition.StateBefore = D3D12_RESOURCE_STATE_UNORDERED_ACCESS;
        bar[1].Transition.StateAfter = D3D12_RESOURCE_STATE_COPY_DEST;
        bar[0].Transition.Subresource = bar[1].Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
        cl->ResourceBarrier(2, bar);
        cl->CopyResource(color, g_out);
        bar[0].Transition.StateBefore = D3D12_RESOURCE_STATE_COPY_SOURCE;
        bar[0].Transition.StateAfter = D3D12_RESOURCE_STATE_UNORDERED_ACCESS;
        bar[1].Transition.StateBefore = D3D12_RESOURCE_STATE_COPY_DEST;
        bar[1].Transition.StateAfter = D3D12_RESOURCE_STATE_UNORDERED_ACCESS;
        cl->ResourceBarrier(2, bar);
    }
    g_passesLast = passes;
    return kOk;
}
