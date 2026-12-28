// DLSS 5. On NVIDIA cards nvngx.dll (nvngx_bridge.cpp) does the work, on Radeon RX 9000 FrameBoostNrAmd.dll
// (amd/fb_nr_amd.cpp). This file loads them and passes the frame on.
#include "fb.h"
#include "fb_nr_abi.h"
#include "fb_nr_amd_abi.h"

namespace fb
{
namespace
{
using PFN_Run = int(__cdecl*)(const FbNrInput*);
PFN_Run g_run = nullptr;
bool g_failed = false;
int g_logs = 0;

bool Ensure()
{
    if (g_run)
        return true;
    if (g_failed)
        return false;
    HMODULE self = nullptr;
    GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                       reinterpret_cast<LPCWSTR>(&Ensure), &self);
    wchar_t path[MAX_PATH];
    GetModuleFileNameW(self, path, MAX_PATH);
    wchar_t* slash = wcsrchr(path, L'\\');
    if (!slash)
    {
        g_failed = true;
        return false;
    }
    wcscpy_s(slash + 1, MAX_PATH - static_cast<size_t>(slash + 1 - path), L"nvngx.dll");
    HMODULE mod = LoadLibraryW(path);
    if (!mod)
    {
        Log(kLogError, "DLSS 5: nvngx.dll bridge is not next to the plugin (%lu)", GetLastError());
        g_failed = true;
        return false;
    }
    g_run = reinterpret_cast<PFN_Run>(GetProcAddress(mod, "FB_DLSSNR_Run"));
    if (!g_run)
    {
        Log(kLogError, "DLSS 5: FB_DLSSNR_Run missing from nvngx.dll");
        g_failed = true;
        return false;
    }
    Log(kLogInfo, "DLSS 5: loaded nvngx.dll bridge");
    return true;
}
} // namespace

// Only looks if both files are there.
void NR_Probe()
{
    std::wstring dir = PluginDirectory();
    G().caps.dlssNrBridge = GetFileAttributesW((dir + L"\\nvngx.dll").c_str()) != INVALID_FILE_ATTRIBUTES &&
                            GetFileAttributesW((dir + L"\\nvngx_dlssnr.dll").c_str()) != INVALID_FILE_ATTRIBUTES;
}

bool NR_Evaluate(ID3D12GraphicsCommandList* cl, const Frame& f, const Settings& s)
{
    if (!cl || !G().device || !f.output || !f.outputWidth || !f.outputHeight)
        return false;
    int result = 0;
    if (Ensure())
    {
        FbNrInput in = {};
        in.device = G().device;
        in.cl = cl;
        in.color = static_cast<ID3D12Resource*>(f.output);
        in.depth = static_cast<ID3D12Resource*>(f.depth);
        in.motion = static_cast<ID3D12Resource*>(f.motion);
        in.outputWidth = f.outputWidth;
        in.outputHeight = f.outputHeight;
        in.renderWidth = f.renderWidth;
        in.renderHeight = f.renderHeight;
        in.mvScaleX = f.mvScaleX * f.renderWidth;
        in.mvScaleY = f.mvScaleY * f.renderHeight;
        in.reset = (f.flags & kFrameReset) ? 1 : 0;
        in.depthInverted = (f.flags & kFrameDepthInverted) ? 1 : 0;
        in.intensity = s.dlss5Intensity;
        in.style = s.dlss5Style;
        in.localStructure = s.dlss5LocalStructure;
        in.localTone = s.dlss5LocalTone;
        in.skinStructure = s.dlss5SkinStructure;
        in.preset = s.dlss5Preset;
        in.passes = s.dlss5Passes;
        in.globalTone = s.dlss5GlobalTone;
        in.autoMask = s.dlss5AutoMask;
        result = g_run(&in);
    }
    bool ok = result == 0x1; // NVSDK_NGX_Result_Success
    if (g_logs < 4)
    {
        Log(ok ? kLogInfo : kLogError, "DLSS 5: bridge evaluate 0x%08X", static_cast<unsigned>(result));
        ++g_logs;
    }
    std::lock_guard<std::mutex> guard(G().lock);
    G().caps.dlssNrLastResult = result;
    ++G().caps.dlssNrEvaluations;
    if (ok)
    {
        G().caps.dlssNrSupport = 0;
                // shortcut: fixed to the one version we tested, read it from the file if others are used
        G().caps.dlssNrVersion[0] = 310;
        G().caps.dlssNrVersion[1] = 8;
        G().caps.dlssNrVersion[2] = 0;
    }
    return ok;
}

// DLSS 5 on AMD
namespace
{
PFN_FbNrAmd_Run g_amdRun = nullptr;
PFN_FbNrAmd_Status g_amdStatus = nullptr;
PFN_FbNrAmd_Close g_amdClose = nullptr; // set while it is open
bool g_amdRanOnce = false;

void SetAmdState(int state, const char* text)
{
    std::lock_guard<std::mutex> guard(G().lock);
    G().caps.dlssNrAmdState = state;
    strncpy_s(G().caps.dlssNrAmdText, text, _TRUNCATE);
}

// First frame with DLSS 5 on. The DLL stays loaded, because its worker thread may still be busy.
bool OpenAmd()
{
    const std::wstring dir = PluginDirectory();
    HMODULE mod = LoadLibraryW((dir + L"\\FrameBoostNrAmd.dll").c_str());
    auto open = mod ? reinterpret_cast<PFN_FbNrAmd_Open>(GetProcAddress(mod, "FbNrAmd_Open")) : nullptr;
    g_amdRun = mod ? reinterpret_cast<PFN_FbNrAmd_Run>(GetProcAddress(mod, "FbNrAmd_Run")) : nullptr;
    g_amdStatus = mod ? reinterpret_cast<PFN_FbNrAmd_Status>(GetProcAddress(mod, "FbNrAmd_Status")) : nullptr;
    auto close = mod ? reinterpret_cast<PFN_FbNrAmd_Close>(GetProcAddress(mod, "FbNrAmd_Close")) : nullptr;
    if (!open || !g_amdRun || !g_amdStatus || !close)
    {
        Log(kLogError, "DLSS 5 on AMD: FrameBoostNrAmd.dll could not be loaded (%lu)", mod ? 0ul : GetLastError());
        SetAmdState(kFbNrAmdFailed, "FrameBoostNrAmd.dll could not be loaded");
        return false;
    }
    const std::wstring log = UserDataDirectory() + L"\\dlss5_amd.txt";
    FbNrAmdOpen o{sizeof(FbNrAmdOpen), FB_NR_AMD_ABI, dir.c_str(), log.c_str(), G().device, G().queue, G().device->GetAdapterLuid()};
    Log(kLogInfo, "DLSS 5 on AMD: starting (experimental). Its log is %%LOCALAPPDATA%%\\FrameBoost\\dlss5_amd.txt");
    open(&o); // if this fails, the first Run says so
    g_amdClose = close;
    return true;
}
} // namespace

// Only checks the vendor. If the card can run the network is found out in FrameBoostNrAmd.dll, which asks AMD's driver.
void NRAmd_Probe()
{
    if (G().caps.isEditor || G().caps.vendorId != 0x1002)
        return;
    const std::wstring dir = PluginDirectory();
    const auto exists = [&](const wchar_t* file) { return GetFileAttributesW((dir + file).c_str()) != INVALID_FILE_ATTRIBUTES; };
    if (exists(L"\\FrameBoostNrAmd.dll") && (exists(L"\\dlssnr-amd\\CC_SMALL_FP8.bin") || exists(L"\\dlssnr-amd\\CC_SILVER_AARDWOLD.bin")))
        SetAmdState(kFbNrAmdPreparing, "not started yet");
    else
        SetAmdState(kFbNrAmdFailed, "DLSS 5 for AMD is not in this build");
}

bool NRAmd_Active()
{
    return G().caps.dlssNrAmdState != kFbNrAmdFailed; // only the render thread changes it later
}

void NRAmd_Run(const Frame& f, const Settings& s)
{
    if (!NRAmd_Active() || !G().device || !G().queue || (!g_amdClose && !OpenAmd()))
        return;
    FbNrAmdFrame in{};
    in.structSize = sizeof(in);
    in.frameIndex = f.frameIndex;
    in.color = static_cast<ID3D12Resource*>(f.output);
    in.motion = static_cast<ID3D12Resource*>(f.motion);
    in.outputWidth = f.outputWidth;
    in.outputHeight = f.outputHeight;
    in.renderWidth = f.renderWidth;
    in.renderHeight = f.renderHeight;
    in.mvScaleX = f.mvScaleX;
    in.mvScaleY = f.mvScaleY;
    in.reset = (f.flags & kFrameReset) ? 1 : 0;
    in.passes = s.dlss5Passes;
    in.intensity = s.dlss5Intensity;
    in.style = s.dlss5Style;
    in.localStructure = s.dlss5LocalStructure;
    in.localTone = s.dlss5LocalTone;
    in.skinStructure = s.dlss5SkinStructure;
    in.autoMask = s.dlss5AutoMask;
    const int state = g_amdRun(&in);
    char text[256] = "";
    g_amdStatus(text, sizeof(text));
    SetAmdState(state, text);
    if (state == kFbNrAmdFailed)
        Log(kLogError, "DLSS 5 on AMD is off: %s", text);
    else if (state == kFbNrAmdRan && !g_amdRanOnce)
    {
        g_amdRanOnce = true;
        Log(kLogInfo, "DLSS 5 on AMD: the network runs");
    }
}

void NRAmd_Close()
{
    if (g_amdClose)
        g_amdClose();
    g_amdClose = nullptr;
}
} // namespace fb
