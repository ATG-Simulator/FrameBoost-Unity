// We use "manual hooking" (docs/ProgrammingGuideManualHooking.md in the SDK): Streamline hooks nothing by itself, we hand it the
// device and the swap chain. slInit must come before any swap chain, so SL_Load runs from UnityPluginLoad.
//
// Streamline doesn't put back the command list state after an evaluate (section 7.0 there). Our lists only record barriers or
// another Streamline evaluate after it, so nothing is lost.
#include "fb.h"

#include "wintrust_compat.h"

#include "sl.h"
#include "sl_consts.h"
#include "sl_dlss.h"
#include "sl_dlss_d.h"
#include "sl_dlss_g.h"
#include "sl_pcl.h"
#include "sl_reflex.h"
#include "sl_security.h"

#include <algorithm>
#include <cstring>

namespace fb
{
namespace
{
HMODULE g_module = nullptr;
bool g_active = false;
bool g_deviceSet = false;
bool g_dlss = false, g_rr = false, g_dlssg = false, g_reflex = false, g_pcl = false, g_nr = false;
bool g_nrFailed = false;
std::vector<sl::Feature> g_features;

PFun_slInit* p_slInit = nullptr;
PFun_slShutdown* p_slShutdown = nullptr;
PFun_slIsFeatureSupported* p_slIsFeatureSupported = nullptr;
PFun_slSetD3DDevice* p_slSetD3DDevice = nullptr;
PFun_slUpgradeInterface* p_slUpgradeInterface = nullptr;
PFun_slGetFeatureFunction* p_slGetFeatureFunction = nullptr;
PFun_slGetNewFrameToken* p_slGetNewFrameToken = nullptr;
PFun_slSetConstants* p_slSetConstants = nullptr;
PFun_slSetTagForFrame* p_slSetTagForFrame = nullptr;
PFun_slEvaluateFeature* p_slEvaluateFeature = nullptr;
PFun_slGetFeatureVersion* p_slGetFeatureVersion = nullptr;

PFun_slDLSSGetOptimalSettings* p_slDLSSGetOptimalSettings = nullptr;
PFun_slDLSSSetOptions* p_slDLSSSetOptions = nullptr;
PFun_slDLSSDSetOptions* p_slDLSSDSetOptions = nullptr;
PFun_slDLSSGSetOptions* p_slDLSSGSetOptions = nullptr;
PFun_slDLSSGGetState* p_slDLSSGGetState = nullptr;
PFun_slReflexSetOptions* p_slReflexSetOptions = nullptr;
PFun_slReflexGetState* p_slReflexGetState = nullptr;
PFun_slReflexSleep* p_slReflexSleep = nullptr;
PFun_slPCLSetMarker* p_slPCLSetMarker = nullptr;

const sl::ViewportHandle& Viewport()
{
    static const sl::ViewportHandle v(0u);
    return v;
}

// The render thread works on a frame the main thread started earlier, so we keep the last few tokens.
constexpr uint32_t kTokenRing = 64;
sl::FrameToken* g_tokens[kTokenRing] = {};
uint32_t g_tokenIndex[kTokenRing] = {};
std::mutex g_tokenLock;

sl::FrameToken* Token(uint32_t frameIndex)
{
    std::lock_guard<std::mutex> guard(g_tokenLock);
    const uint32_t slot = frameIndex % kTokenRing;
    return g_tokens[slot] && g_tokenIndex[slot] == frameIndex ? g_tokens[slot] : nullptr;
}

// Used on the render thread. SL_BeforeSwapChainChange also writes here, from the thread that resizes.
sl::DLSSOptions g_dlssOptions;
bool g_dlssOptionsValid = false;
sl::DLSSGOptions g_dlssgOptions;
bool g_dlssgOptionsValid = false;
bool g_dlssgOptionsDirty = false;
bool g_dlssgOffForPresent = false;
bool g_dlssgTagged = false;
uint32_t g_presentCount = 0;

void OnSLLog(sl::LogType type, const char* msg)
{
    std::string m(msg ? msg : "");
    while (!m.empty() && (m.back() == '\n' || m.back() == '\r'))
        m.pop_back();
    if (type == sl::LogType::eError)
        Log(kLogError, "Streamline: %s", m.c_str());
    else if (type == sl::LogType::eWarn)
        Log(kLogWarn, "Streamline: %s", m.c_str());
    else if (Startup().verboseLog)
        Log(kLogInfo, "Streamline: %s", m.c_str());
}

template <typename T> bool Proc(T*& fn, const char* name)
{
    fn = reinterpret_cast<T*>(GetProcAddress(g_module, name));
    if (!fn)
        Log(kLogError, "sl.interposer.dll does not export %s", name);
    return fn != nullptr;
}

template <typename T> void FeatureProc(sl::Feature feature, T*& fn, const char* name)
{
    void* f = nullptr;
    if (p_slGetFeatureFunction(feature, name, f) == sl::Result::eOk)
        fn = reinterpret_cast<T*>(f);
}

void CopyVersion(uint32_t out[3], const sl::Version& v)
{
    out[0] = v.major;
    out[1] = v.minor;
    out[2] = v.build;
}

// C# already sends the matrices transposed (FrameBoostCamera.WriteTransposed), so just copy.
sl::float4x4 ToFloat4x4(const float m[16])
{
    sl::float4x4 r;
    for (int i = 0; i < 4; ++i)
        r[i] = sl::float4(m[i * 4 + 0], m[i * 4 + 1], m[i * 4 + 2], m[i * 4 + 3]);
    return r;
}

sl::DLSSMode ToDLSSMode(int32_t quality)
{
    switch (quality)
    {
    case kQualityNativeAA: return sl::DLSSMode::eDLAA;
    case kQualityQuality: return sl::DLSSMode::eMaxQuality;
    case kQualityBalanced: return sl::DLSSMode::eBalanced;
    case kQualityPerformance: return sl::DLSSMode::eMaxPerformance;
    case kQualityUltraPerformance: return sl::DLSSMode::eUltraPerformance;
    default: return sl::DLSSMode::eMaxQuality;
    }
}

// `state` is the state when Streamline reads the texture. That is Present for eValidUntilPresent
// (ProgrammingGuideDLSS_G.md 5.2).
sl::Resource MakeResource(void* native, D3D12_RESOURCE_STATES state)
{
    sl::Resource r(sl::ResourceType::eTex2d, native, static_cast<uint32_t>(state));
    if (native)
    {
        D3D12_RESOURCE_DESC d = static_cast<ID3D12Resource*>(native)->GetDesc();
        r.width = static_cast<uint32_t>(d.Width);
        r.height = d.Height;
        r.nativeFormat = static_cast<uint32_t>(d.Format);
        r.mipLevels = d.MipLevels;
        r.arrayLayers = d.DepthOrArraySize;
    }
    return r;
}

// ProgrammingGuide.md 2.11.1
void SetConstants(const Frame& f, sl::FrameToken& token)
{
    sl::Constants c;
    c.cameraViewToClip = ToFloat4x4(f.viewToClip);
    c.clipToCameraView = ToFloat4x4(f.clipToView);
    static const float kIdentity[16] = {1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1};
    c.clipToLensClip = ToFloat4x4(kIdentity);
    c.clipToPrevClip = ToFloat4x4(f.clipToPrevClip);
    c.prevClipToClip = ToFloat4x4(f.prevClipToClip);
    c.jitterOffset = sl::float2(f.jitterX, f.jitterY);
    c.mvecScale = sl::float2(f.mvScaleX, f.mvScaleY);
    c.cameraPinholeOffset = sl::float2(0.f, 0.f);
    c.cameraPos = sl::float3(f.cameraPos[0], f.cameraPos[1], f.cameraPos[2]);
    c.cameraUp = sl::float3(f.cameraUp[0], f.cameraUp[1], f.cameraUp[2]);
    c.cameraRight = sl::float3(f.cameraRight[0], f.cameraRight[1], f.cameraRight[2]);
    c.cameraFwd = sl::float3(f.cameraFwd[0], f.cameraFwd[1], f.cameraFwd[2]);
    c.cameraNear = f.cameraNear;
    c.cameraFar = f.cameraFar;
    c.cameraFOV = f.cameraFovY;
    c.cameraAspectRatio = f.cameraAspect;
    c.depthInverted = (f.flags & kFrameDepthInverted) ? sl::Boolean::eTrue : sl::Boolean::eFalse;
    c.cameraMotionIncluded = sl::Boolean::eTrue;
    c.motionVectors3D = sl::Boolean::eFalse;
    c.reset = (f.flags & kFrameReset) ? sl::Boolean::eTrue : sl::Boolean::eFalse;
    c.orthographicProjection = sl::Boolean::eFalse;
    c.motionVectorsDilated = sl::Boolean::eFalse;
    c.motionVectorsJittered = sl::Boolean::eFalse; // Unity renders them without jitter
    sl::Result r = p_slSetConstants(c, token, Viewport());
    if (r != sl::Result::eOk)
        Log(kLogWarn, "slSetConstants failed (%d)", static_cast<int>(r));
}

// Once per frame. DLSS, DLSS 5 and DLSS-G share the constants, whoever runs first sets them.
uint32_t g_constantsFrame = UINT32_MAX;
void EnsureConstants(const Frame& f, sl::FrameToken& token)
{
    if (g_constantsFrame != f.frameIndex)
    {
        SetConstants(f, token);
        g_constantsFrame = f.frameIndex;
    }
}
}

bool SL_Load()
{
    const std::wstring dir = PluginDirectory();
    const std::wstring interposer = dir + L"\\sl.interposer.dll";
    if (GetFileAttributesW(interposer.c_str()) == INVALID_FILE_ATTRIBUTES)
    {
        Log(kLogInfo, "Streamline not present (%ls)", interposer.c_str());
        return false;
    }
    if (!sl::security::verifyEmbeddedSignature(interposer.c_str()))
    {
        ReportError("sl.interposer.dll failed NVIDIA signature verification - Streamline disabled");
        return false;
    }
    g_module = LoadRuntimeDll(L"sl.interposer.dll");
    if (!g_module)
    {
        ReportError("Could not load sl.interposer.dll (the Microsoft Visual C++ 2015-2022 x64 runtime is required)");
        return false;
    }
    bool ok = Proc(p_slInit, "slInit") && Proc(p_slShutdown, "slShutdown") && Proc(p_slIsFeatureSupported, "slIsFeatureSupported") &&
              Proc(p_slSetD3DDevice, "slSetD3DDevice") && Proc(p_slUpgradeInterface, "slUpgradeInterface") &&
              Proc(p_slGetFeatureFunction, "slGetFeatureFunction") && Proc(p_slGetNewFrameToken, "slGetNewFrameToken") &&
              Proc(p_slSetConstants, "slSetConstants") && Proc(p_slSetTagForFrame, "slSetTagForFrame") &&
              Proc(p_slEvaluateFeature, "slEvaluateFeature") && Proc(p_slGetFeatureVersion, "slGetFeatureVersion");
    if (!ok)
        return false;
    G().caps.slLoaded = 1;

    // static, because Streamline keeps these pointers.
    static std::wstring pluginPath;
    static std::wstring logPath;
    static const wchar_t* pluginPaths[1];
    pluginPath = dir;
    logPath = UserDataDirectory();
    pluginPaths[0] = pluginPath.c_str();

    const StartupConfig& cfg = Startup();
    g_features = {sl::kFeatureDLSS, sl::kFeatureReflex, sl::kFeaturePCL};
    if (cfg.fgProvider == kFGProviderAuto || cfg.fgProvider == kFGProviderDLSSG)
        g_features.push_back(sl::kFeatureDLSS_G);
    if (GetFileAttributesW((dir + L"\\sl.dlss_d.dll").c_str()) != INVALID_FILE_ATTRIBUTES)
        g_features.push_back(sl::kFeatureDLSS_RR);
    // NVIDIA has not released this file yet; the name follows the others.
    if (cfg.allowOTA || GetFileAttributesW((dir + L"\\sl.dlss_nr.dll").c_str()) != INVALID_FILE_ATTRIBUTES)
        g_features.push_back(sl::kFeatureDLSS_NR);

    sl::Preferences pref;
    pref.showConsole = false;
    pref.logLevel = cfg.verboseLog ? sl::LogLevel::eVerbose : sl::LogLevel::eDefault;
    pref.pathsToPlugins = pluginPaths;
    pref.numPathsToPlugins = 1;
    pref.pathToLogsAndData = logPath.c_str();
    pref.logMessageCallback = &OnSLLog;
    // slSetTagForFrame needs eUseFrameBasedResourceTagging. For eDisableCLStateTracking see the top of the file.
    pref.flags = sl::PreferenceFlags::eDisableCLStateTracking | sl::PreferenceFlags::eUseManualHooking | sl::PreferenceFlags::eUseFrameBasedResourceTagging;
    if (cfg.allowOTA)
        pref.flags |= sl::PreferenceFlags::eAllowOTA | sl::PreferenceFlags::eLoadDownloadedPlugins;
    pref.featuresToLoad = g_features.data();
    pref.numFeaturesToLoad = static_cast<uint32_t>(g_features.size());
    pref.applicationId = 0; // we have none, NVIDIA accepts engine + version + project id instead
    pref.engine = sl::EngineType::eUnity;
    pref.engineVersion = cfg.engineVersion.c_str();
    pref.projectId = cfg.projectId.empty() ? nullptr : cfg.projectId.c_str();
    pref.renderAPI = sl::RenderAPI::eD3D12;

    sl::Result r = p_slInit(pref, sl::kSDKVersion);
    G().caps.slInitResult = static_cast<int32_t>(r);
    if (r != sl::Result::eOk)
    {
        ReportError("slInit failed (sl::Result %d)", static_cast<int>(r));
        return false;
    }
    g_active = true;
    Log(kLogInfo, "Streamline %d.%d.%d initialised (manual hooking, project id '%s', engine version '%s')", SL_VERSION_MAJOR, SL_VERSION_MINOR,
        SL_VERSION_PATCH, cfg.projectId.c_str(), cfg.engineVersion.c_str());
    return true;
}

bool SL_Active()
{
    return g_active;
}

void SL_OnDevice(ID3D12Device* device)
{
    if (!g_active || g_deviceSet || !device)
        return;
    sl::Result r = p_slSetD3DDevice(device);
    G().caps.slDeviceResult = static_cast<int32_t>(r);
    if (r != sl::Result::eOk)
    {
        ReportError("slSetD3DDevice failed (sl::Result %d)", static_cast<int>(r));
        return;
    }
    g_deviceSet = true;

    LUID luid = device->GetAdapterLuid();
    sl::AdapterInfo adapter;
    adapter.deviceLUID = reinterpret_cast<uint8_t*>(&luid);
    adapter.deviceLUIDSizeInBytes = sizeof(LUID);

    // Streamline logs an error for every question about a feature that slInit didn't get.
    auto requested = [](sl::Feature f) { return std::find(g_features.begin(), g_features.end(), f) != g_features.end(); };
    auto query = [&](sl::Feature f, int32_t& capsField, bool& flag, const char* name) {
        sl::Result res = requested(f) ? p_slIsFeatureSupported(f, adapter) : sl::Result::eErrorFeatureMissing;
        capsField = static_cast<int32_t>(res);
        flag = res == sl::Result::eOk;
        Log(kLogInfo, "%s: %s (sl::Result %d)", name, flag ? "supported" : "not supported", static_cast<int>(res));
    };
    Caps& caps = G().caps;
    query(sl::kFeatureDLSS, caps.dlssSupport, g_dlss, "DLSS Super Resolution");
    query(sl::kFeatureDLSS_RR, caps.dlssRrSupport, g_rr, "DLSS Ray Reconstruction");
    query(sl::kFeatureDLSS_G, caps.dlssgSupport, g_dlssg, "DLSS Frame Generation");
    query(sl::kFeatureReflex, caps.reflexSupport, g_reflex, "Reflex");
    query(sl::kFeatureDLSS_NR, caps.dlssNrSupport, g_nr, "DLSS 5 (3D-Guided Neural Rendering)");
    int32_t pclResult = 0;
    query(sl::kFeaturePCL, pclResult, g_pcl, "PC Latency stats");

    sl::FeatureVersion v;
    if (p_slGetFeatureVersion(sl::kFeatureDLSS, v) == sl::Result::eOk)
    {
        CopyVersion(caps.slVersion, v.versionSL);
        CopyVersion(caps.dlssVersion, v.versionNGX);
    }
    if (requested(sl::kFeatureDLSS_RR) && p_slGetFeatureVersion(sl::kFeatureDLSS_RR, v) == sl::Result::eOk)
        CopyVersion(caps.dlssRrVersion, v.versionNGX);
    if (requested(sl::kFeatureDLSS_G) && p_slGetFeatureVersion(sl::kFeatureDLSS_G, v) == sl::Result::eOk)
        CopyVersion(caps.dlssgVersion, v.versionNGX);
    if (requested(sl::kFeatureDLSS_NR) && p_slGetFeatureVersion(sl::kFeatureDLSS_NR, v) == sl::Result::eOk)
        CopyVersion(caps.dlssNrVersion, v.versionNGX);

    if (g_dlss)
    {
        FeatureProc(sl::kFeatureDLSS, p_slDLSSGetOptimalSettings, "slDLSSGetOptimalSettings");
        FeatureProc(sl::kFeatureDLSS, p_slDLSSSetOptions, "slDLSSSetOptions");
    }
    if (g_rr)
        FeatureProc(sl::kFeatureDLSS_RR, p_slDLSSDSetOptions, "slDLSSDSetOptions");
    if (g_dlssg)
    {
        FeatureProc(sl::kFeatureDLSS_G, p_slDLSSGSetOptions, "slDLSSGSetOptions");
        FeatureProc(sl::kFeatureDLSS_G, p_slDLSSGGetState, "slDLSSGGetState");
    }
    if (g_reflex)
    {
        FeatureProc(sl::kFeatureReflex, p_slReflexSetOptions, "slReflexSetOptions");
        FeatureProc(sl::kFeatureReflex, p_slReflexGetState, "slReflexGetState");
        FeatureProc(sl::kFeatureReflex, p_slReflexSleep, "slReflexSleep");
        if (p_slReflexSetOptions)
            p_slReflexSetOptions(sl::ReflexOptions{}); // has to be called at least once (ProgrammingGuideReflex.md 4.0)
        sl::ReflexState rs;
        if (p_slReflexGetState && p_slReflexGetState(rs) == sl::Result::eOk)
            caps.reflexLowLatencyAvailable = rs.lowLatencyAvailable ? 1 : 0;
    }
    if (g_pcl)
        FeatureProc(sl::kFeaturePCL, p_slPCLSetMarker, "slPCLSetMarker");
}

HRESULT SL_UpgradeFactory(IDXGIFactory** factory)
{
    if (!g_active)
        return E_FAIL;
    sl::Result r = p_slUpgradeInterface(reinterpret_cast<void**>(factory));
    return r == sl::Result::eOk ? S_OK : E_FAIL;
}

HRESULT SL_UpgradeSwapChain(IDXGISwapChain** swapChain)
{
    if (!g_active)
        return E_FAIL;
    sl::Result r = p_slUpgradeInterface(reinterpret_cast<void**>(swapChain));
    return r == sl::Result::eOk ? S_OK : E_FAIL;
}

bool SL_DLSSGAvailable()
{
    return g_deviceSet && g_dlssg;
}

// False when the plugin was loaded after Unity made its swap chain. Then nothing of Streamline can run (fb_plugin.cpp reports it).
bool SL_Ready()
{
    return g_deviceSet && (G().caps.swapchainKind == kSwapStreamline || G().caps.swapchainKind == kSwapStreamlineOverFFX);
}

void SL_BeginFrame(uint32_t frameIndex)
{
    if (!SL_Ready())
        return;
    sl::FrameToken* token = nullptr;
    if (p_slGetNewFrameToken(token, &frameIndex) != sl::Result::eOk || !token)
        return;
    {
        std::lock_guard<std::mutex> guard(g_tokenLock);
        g_tokens[frameIndex % kTokenRing] = token;
        g_tokenIndex[frameIndex % kTokenRing] = frameIndex;
    }
    // Both must be called even when Reflex is off (ProgrammingGuideReflex.md 4.0).
    if (p_slReflexSleep)
        p_slReflexSleep(*token);
    if (p_slPCLSetMarker)
        p_slPCLSetMarker(sl::PCLMarker::eSimulationStart, *token);
}

void SL_Marker(int marker, uint32_t frameIndex)
{
    if (!SL_Ready() || !p_slPCLSetMarker)
        return;
    if (sl::FrameToken* token = Token(frameIndex))
        p_slPCLSetMarker(static_cast<sl::PCLMarker>(marker), *token);
}

bool SL_ApplySettings(const Settings& s)
{
    if (!SL_Ready() || !p_slReflexSetOptions)
        return false;
    sl::ReflexOptions ro;
    ro.mode = s.reflexMode == 2 ? sl::ReflexMode::eLowLatencyWithBoost : s.reflexMode == 1 ? sl::ReflexMode::eLowLatency : sl::ReflexMode::eOff;
    ro.frameLimitUs = s.frameLimitFps > 0.f ? static_cast<uint32_t>(1000000.0f / s.frameLimitFps) : 0u;
    sl::Result r = p_slReflexSetOptions(ro);
    if (r != sl::Result::eOk)
        Log(kLogWarn, "slReflexSetOptions failed (%d)", static_cast<int>(r));
    return true;
}

bool SL_OptimalRenderSize(int quality, uint32_t outW, uint32_t outH, uint32_t* rw, uint32_t* rh)
{
    if (!SL_Ready() || !p_slDLSSGetOptimalSettings)
        return false;
    struct Entry { int quality; uint32_t w, h, rw, rh; };
    static Entry s_cache[8] = {};
    static int s_next = 0;
    for (const Entry& e : s_cache)
        if (e.rw && e.quality == quality && e.w == outW && e.h == outH)
        {
            *rw = e.rw;
            *rh = e.rh;
            return true;
        }
    sl::DLSSOptions o;
    o.mode = ToDLSSMode(quality);
    o.outputWidth = outW;
    o.outputHeight = outH;
    sl::DLSSOptimalSettings st;
    if (p_slDLSSGetOptimalSettings(o, st) != sl::Result::eOk || st.optimalRenderWidth == 0 || st.optimalRenderHeight == 0)
        return false;
    *rw = st.optimalRenderWidth;
    *rh = st.optimalRenderHeight;
    s_cache[s_next] = {quality, outW, outH, *rw, *rh};
    s_next = (s_next + 1) % static_cast<int>(std::size(s_cache));
    return true;
}

bool SL_Evaluate(ID3D12GraphicsCommandList* cl, const Frame& f, const Settings& s)
{
    if (!SL_Ready() || !g_dlss || !p_slDLSSSetOptions)
        return false;
    sl::FrameToken* token = Token(f.frameIndex);
    if (!token)
        return false;
    EnsureConstants(f, *token);

    // All modes use the same preset, so comparing dlaaPreset is enough.
    sl::DLSSOptions o;
    o.mode = ToDLSSMode(s.quality);
    o.outputWidth = f.outputWidth;
    o.outputHeight = f.outputHeight;
    o.preExposure = f.preExposure;
    o.colorBuffersHDR = s.hdr ? sl::Boolean::eTrue : sl::Boolean::eFalse;
    o.useAutoExposure = s.autoExposure ? sl::Boolean::eTrue : sl::Boolean::eFalse;
    const auto preset = static_cast<sl::DLSSPreset>(s.dlssPreset);
    o.dlaaPreset = o.qualityPreset = o.balancedPreset = o.performancePreset = o.ultraPerformancePreset = o.ultraQualityPreset = preset;
    const sl::DLSSOptions& p = g_dlssOptions;
    if (!g_dlssOptionsValid || o.mode != p.mode || o.outputWidth != p.outputWidth || o.outputHeight != p.outputHeight ||
        o.preExposure != p.preExposure || o.colorBuffersHDR != p.colorBuffersHDR || o.useAutoExposure != p.useAutoExposure ||
        o.dlaaPreset != p.dlaaPreset)
    {
        sl::Result r = p_slDLSSSetOptions(Viewport(), o);
        if (r != sl::Result::eOk)
        {
            Log(kLogWarn, "slDLSSSetOptions failed (%d)", static_cast<int>(r));
            return false;
        }
        g_dlssOptions = o;
        g_dlssOptionsValid = true;
        Log(kLogInfo, "DLSS options: mode %d, output %ux%u, render %ux%u, preset %d", static_cast<int>(o.mode), f.outputWidth, f.outputHeight,
            f.renderWidth, f.renderHeight, s.dlssPreset);
    }

    const D3D12_RESOURCE_STATES read = D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE | D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE;
    sl::Resource color = MakeResource(f.color, read);
    sl::Resource depth = MakeResource(f.depth, read);
    sl::Resource motion = MakeResource(f.motion, read);
    sl::Resource exposure = MakeResource(f.exposure, read);
    sl::Resource output = MakeResource(f.output, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
    sl::Extent renderExtent{0, 0, f.renderWidth, f.renderHeight};
    sl::Extent outputExtent{0, 0, f.outputWidth, f.outputHeight};
    sl::Extent exposureExtent{0, 0, 1, 1};
    sl::ResourceTag tColor(&color, sl::kBufferTypeScalingInputColor, sl::ResourceLifecycle::eValidUntilEvaluate, &renderExtent);
    sl::ResourceTag tDepth(&depth, sl::kBufferTypeDepth, sl::ResourceLifecycle::eValidUntilEvaluate, &renderExtent);
    sl::ResourceTag tMotion(&motion, sl::kBufferTypeMotionVectors, sl::ResourceLifecycle::eValidUntilEvaluate, &renderExtent);
    sl::ResourceTag tOutput(&output, sl::kBufferTypeScalingOutputColor, sl::ResourceLifecycle::eValidUntilEvaluate, &outputExtent);
    // Without it DLSS guesses the exposure and draws bright shapes too small. Presets L and M guess it anyway.
    sl::ResourceTag tExposure(&exposure, sl::kBufferTypeExposure, sl::ResourceLifecycle::eValidUntilEvaluate, &exposureExtent);
    // Ray Reconstruction removes the noise and scales in one step, instead of DLSS (ProgrammingGuideDLSS_RR.md).
    if (f.normalRoughness && g_rr && p_slDLSSDSetOptions)
    {
        sl::DLSSDOptions d; // the matrices change every frame, so send them every frame
        d.mode = o.mode;
        d.outputWidth = o.outputWidth;
        d.outputHeight = o.outputHeight;
        d.preExposure = o.preExposure;
        d.colorBuffersHDR = sl::Boolean::eTrue; // it takes nothing else (5.0)
        d.normalRoughnessMode = sl::DLSSDNormalRoughnessMode::ePacked;
        d.worldToCameraView = ToFloat4x4(f.worldToView);
        d.cameraViewToWorld = ToFloat4x4(f.viewToWorld);
        sl::Result r = p_slDLSSDSetOptions(Viewport(), d);
        if (r != sl::Result::eOk)
        {
            Log(kLogWarn, "slDLSSDSetOptions failed (%d)", static_cast<int>(r));
            return false;
        }
        sl::Resource albedo = MakeResource(f.albedo, read);
        sl::Resource specularAlbedo = MakeResource(f.specularAlbedo, read);
        sl::Resource normalRoughness = MakeResource(f.normalRoughness, read);
        sl::Resource specularHit = MakeResource(f.specularHit, read);
        sl::ResourceTag tAlbedo(&albedo, sl::kBufferTypeAlbedo, sl::ResourceLifecycle::eValidUntilEvaluate, &renderExtent);
        sl::ResourceTag tSpecularAlbedo(&specularAlbedo, sl::kBufferTypeSpecularAlbedo, sl::ResourceLifecycle::eValidUntilEvaluate, &renderExtent);
        sl::ResourceTag tNormal(&normalRoughness, sl::kBufferTypeNormalRoughness, sl::ResourceLifecycle::eValidUntilEvaluate, &renderExtent);
        sl::ResourceTag tHit(&specularHit, sl::kBufferTypeSpecularHitDistance, sl::ResourceLifecycle::eValidUntilEvaluate, &renderExtent);
        const sl::BaseStructure* rrInputs[] = {&Viewport(), &tColor, &tDepth, &tMotion, &tExposure, &tOutput, &tAlbedo, &tSpecularAlbedo, &tNormal, &tHit};
        r = p_slEvaluateFeature(sl::kFeatureDLSS_RR, *token, rrInputs, static_cast<uint32_t>(std::size(rrInputs)), reinterpret_cast<sl::CommandBuffer*>(cl));
        if (r != sl::Result::eOk)
        {
            Log(kLogWarn, "slEvaluateFeature(DLSS Ray Reconstruction) failed (%d)", static_cast<int>(r));
            return false;
        }
        std::lock_guard<std::mutex> guard(G().lock);
        ++G().caps.dlssRrEvaluations;
        return true;
    }
    const sl::BaseStructure* inputs[] = {&Viewport(), &tColor, &tDepth, &tMotion, &tExposure, &tOutput};
    sl::Result r = p_slEvaluateFeature(sl::kFeatureDLSS, *token, inputs, static_cast<uint32_t>(std::size(inputs)),
                                       reinterpret_cast<sl::CommandBuffer*>(cl));
    if (r != sl::Result::eOk)
    {
        Log(kLogWarn, "slEvaluateFeature(DLSS) failed (%d)", static_cast<int>(r));
        return false;
    }
    return true;
}

// Streamline 2.14 knows the feature and its buffer tags, but NVIDIA hasn't released sl_dlss_nr.h or the plugin. Without the header
// we can't set options, so this only passes the textures.
bool SL_EvaluateNR(ID3D12GraphicsCommandList* cl, const Frame& f, const Settings& s)
{
    if (!s.dlss5 || !SL_Ready() || !g_nr || g_nrFailed)
        return false;
    sl::FrameToken* token = Token(f.frameIndex);
    if (!token)
        return false;
    EnsureConstants(f, *token);
    // Input and output may be the same texture ("May alias kBufferTypeUpliftInputColor", sl_core_types.h).
    sl::Resource color = MakeResource(f.dlss5, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
    sl::Extent outputExtent{0, 0, f.outputWidth, f.outputHeight};
    sl::ResourceTag tIn(&color, sl::kBufferTypeUpliftInputColor, sl::ResourceLifecycle::eValidUntilEvaluate, &outputExtent);
    sl::ResourceTag tOut(&color, sl::kBufferTypeUpliftOutputColor, sl::ResourceLifecycle::eValidUntilEvaluate, &outputExtent);
    const D3D12_RESOURCE_STATES read = D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE | D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE;
    sl::Resource depth = MakeResource(f.depth, read);
    sl::Resource motion = MakeResource(f.motion, read);
    sl::Extent renderExtent{0, 0, f.renderWidth, f.renderHeight};
    sl::ResourceTag tDepth(&depth, sl::kBufferTypeDepth, sl::ResourceLifecycle::eValidUntilEvaluate, &renderExtent);
    sl::ResourceTag tMotion(&motion, sl::kBufferTypeMotionVectors, sl::ResourceLifecycle::eValidUntilEvaluate, &renderExtent);
    const sl::BaseStructure* inputs[] = {&Viewport(), &tIn, &tOut, &tDepth, &tMotion};
    sl::Result r = p_slEvaluateFeature(sl::kFeatureDLSS_NR, *token, inputs, static_cast<uint32_t>(std::size(inputs)),
                                       reinterpret_cast<sl::CommandBuffer*>(cl));
    if (r != sl::Result::eOk)
    {
        g_nrFailed = true;
        ReportError("DLSS 5 evaluate failed (sl::Result %d) - disabled for this session", static_cast<int>(r));
        return false;
    }
    return true;
}

// Streamline holds on to the textures until it gets null tags. Without this they'd stay alive after C# released them
// (ProgrammingGuideDLSS_G.md 5.2).
static void UntagFrameGeneration(const sl::FrameToken& token)
{
    if (!g_dlssgTagged || !p_slSetTagForFrame)
        return;
    sl::ResourceTag tags[] = {
        sl::ResourceTag(nullptr, sl::kBufferTypeDepth, sl::ResourceLifecycle::eValidUntilPresent),
        sl::ResourceTag(nullptr, sl::kBufferTypeMotionVectors, sl::ResourceLifecycle::eValidUntilPresent),
        sl::ResourceTag(nullptr, sl::kBufferTypeHUDLessColor, sl::ResourceLifecycle::eValidUntilPresent),
        sl::ResourceTag(nullptr, sl::kBufferTypeUIAlpha, sl::ResourceLifecycle::eValidUntilPresent),
    };
    p_slSetTagForFrame(token, Viewport(), tags, static_cast<uint32_t>(std::size(tags)), nullptr);
    g_dlssgTagged = false;
}

void SL_FrameGenerationOff()
{
    if (!SL_Ready() || !g_dlssg || !p_slDLSSGSetOptions || G().caps.fgProviderActive != kFGProviderDLSSG)
        return;
    if (sl::FrameToken* token = Token(G().renderFrameIndex.load()))
        UntagFrameGeneration(*token);
    if (g_dlssgOptionsValid && g_dlssgOptions.mode != sl::DLSSGMode::eOff)
    {
        g_dlssgOptions.mode = sl::DLSSGMode::eOff;
        g_dlssgOptionsDirty = true;
    }
}

// Render thread, after the upscaling. The state in the tags is the one at Present, and by then the textures are back in COMMON
// (ProgrammingGuideDLSS_G.md 5.2).
void SL_TagFrameGeneration(ID3D12GraphicsCommandList* cl, const Frame& f, const Settings& s)
{
    if (!SL_Ready() || !g_dlssg || !p_slDLSSGSetOptions || G().caps.fgProviderActive != kFGProviderDLSSG)
        return;
    sl::FrameToken* token = Token(f.frameIndex);
    if (!token)
        return;
    EnsureConstants(f, *token);

    const bool active = (f.flags & kFrameGenerateFrames) && (f.flags & kFrameGameplay) && f.depth && f.motion;
    if (active)
    {
        sl::Resource depth = MakeResource(f.depth, D3D12_RESOURCE_STATE_COMMON);
        sl::Resource motion = MakeResource(f.motion, D3D12_RESOURCE_STATE_COMMON);
        sl::Resource hudless = MakeResource(f.hudless, D3D12_RESOURCE_STATE_COMMON);
        sl::Resource ui = MakeResource(f.uiAlpha, D3D12_RESOURCE_STATE_COMMON);
        sl::Extent renderExtent{0, 0, f.renderWidth, f.renderHeight};
        sl::Extent outputExtent{0, 0, f.outputWidth, f.outputHeight};
        sl::ResourceTag tags[] = {
            sl::ResourceTag(&depth, sl::kBufferTypeDepth, sl::ResourceLifecycle::eValidUntilPresent, &renderExtent),
            sl::ResourceTag(&motion, sl::kBufferTypeMotionVectors, sl::ResourceLifecycle::eValidUntilPresent, &renderExtent),
            f.hudless ? sl::ResourceTag(&hudless, sl::kBufferTypeHUDLessColor, sl::ResourceLifecycle::eValidUntilPresent, &outputExtent)
                      : sl::ResourceTag(nullptr, sl::kBufferTypeHUDLessColor, sl::ResourceLifecycle::eValidUntilPresent),
            f.uiAlpha ? sl::ResourceTag(&ui, sl::kBufferTypeUIAlpha, sl::ResourceLifecycle::eValidUntilPresent, &outputExtent)
                      : sl::ResourceTag(nullptr, sl::kBufferTypeUIAlpha, sl::ResourceLifecycle::eValidUntilPresent),
        };
        sl::Result r = p_slSetTagForFrame(*token, Viewport(), tags, static_cast<uint32_t>(std::size(tags)), reinterpret_cast<sl::CommandBuffer*>(cl));
        if (r != sl::Result::eOk)
            Log(kLogWarn, "slSetTagForFrame(DLSS-G) failed (%d)", static_cast<int>(r));
        else
            g_dlssgTagged = true;
    }
    else
    {
        UntagFrameGeneration(*token);
    }

    sl::DLSSGOptions o;
    o.mode = !active ? sl::DLSSGMode::eOff : (s.fgDynamic && G().caps.dlssgDynamicSupported) ? sl::DLSSGMode::eDynamic : sl::DLSSGMode::eOn;
    const int32_t maxFrames = G().caps.dlssgMaxFramesToGenerate > 0 ? G().caps.dlssgMaxFramesToGenerate : 1;
    o.numFramesToGenerate = static_cast<uint32_t>(std::max(1, std::min(s.framesToGenerate, maxFrames)));
    o.flags = sl::DLSSGFlags::eRetainResourcesWhenOff;
    o.dynamicTargetFrameRate = s.fgDynamicTargetFps;
    // The UI and the scene behind it are calculated apart from each other (6.6).
    o.enableUserInterfaceRecomposition = f.hudless && f.uiAlpha ? sl::Boolean::eTrue : sl::Boolean::eFalse;
    if (!g_dlssgOptionsValid || o.mode != g_dlssgOptions.mode || o.numFramesToGenerate != g_dlssgOptions.numFramesToGenerate ||
        o.dynamicTargetFrameRate != g_dlssgOptions.dynamicTargetFrameRate ||
        o.enableUserInterfaceRecomposition != g_dlssgOptions.enableUserInterfaceRecomposition)
    {
        g_dlssgOptions = o;
        g_dlssgOptionsValid = true;
        g_dlssgOptionsDirty = true; // has to be sent on the presenting thread (section 6.0)
    }
}

// DLSS-G has to be off while the swap chain changes (ProgrammingGuideDLSS_G.md 12.0). Options only count from the next Present
// on (6.0), so that one keeps it off and the one after it switches it on again.
void SL_BeforeSwapChainChange()
{
    if (!SL_Ready() || !p_slDLSSGSetOptions || !g_dlssgOptionsValid || (g_dlssgOptions.mode == sl::DLSSGMode::eOff && !g_dlssgOptionsDirty))
        return;
    sl::DLSSGOptions off = g_dlssgOptions;
    off.mode = sl::DLSSGMode::eOff;
    sl::Result r = p_slDLSSGSetOptions(Viewport(), off);
    Log(kLogInfo, "DLSS-G turned off for a swap chain change (%d)", static_cast<int>(r));
    g_dlssgOptionsDirty = true;
    g_dlssgOffForPresent = true;
}

// Around every Present. New DLSS-G options count from the next Present on, so they go out just before it
// (ProgrammingGuideDLSS_G.md 6.0).
void SL_OnPresent(bool before)
{
    if (!SL_Ready())
        return;
    static uint32_t s_presentFrame = 0;
    if (before)
        s_presentFrame = TakePresentFrame();
    sl::FrameToken* token = Token(s_presentFrame);
    if (before)
    {
        if (g_dlssgOffForPresent)
        {
            g_dlssgOffForPresent = false;
        }
        else if (g_dlssgOptionsDirty && p_slDLSSGSetOptions)
        {
            sl::Result r = p_slDLSSGSetOptions(Viewport(), g_dlssgOptions);
            Log(kLogInfo, "DLSS-G options: mode %d, frames to generate %u -> %d", static_cast<int>(g_dlssgOptions.mode),
                g_dlssgOptions.numFramesToGenerate, static_cast<int>(r));
            g_dlssgOptionsDirty = false;
        }
        if (token && p_slPCLSetMarker)
            p_slPCLSetMarker(sl::PCLMarker::ePresentStart, *token);
        return;
    }
    if (token && p_slPCLSetMarker)
        p_slPCLSetMarker(sl::PCLMarker::ePresentEnd, *token);

    if (p_slDLSSGGetState && (++g_presentCount % 30) == 1)
    {
        sl::DLSSGState st;
        if (p_slDLSSGGetState(Viewport(), st, nullptr) == sl::Result::eOk)
        {
            std::lock_guard<std::mutex> guard(G().lock);
            Caps& caps = G().caps;
            caps.dlssgMaxFramesToGenerate = static_cast<int32_t>(st.numFramesToGenerateMax);
            caps.dlssgDynamicSupported = st.bIsDynamicMFGSupported == sl::Boolean::eTrue;
            caps.dlssgVsyncSupported = st.bIsVsyncSupportAvailable == sl::Boolean::eTrue;
            caps.dlssgStatus = static_cast<int32_t>(st.status);
            caps.dlssgFramesPresented = st.numFramesActuallyPresented;
            // Counts the real frame too, so more than 1 means generated frames are on screen (ProgrammingGuideDLSS_G.md 13.0).
            caps.fgPresenting = st.numFramesActuallyPresented > 1;
        }
    }
}

// Has to run while the device still exists (ProgrammingGuideManualHooking.md 3.0).
void SL_Shutdown()
{
    if (g_active && p_slShutdown)
        p_slShutdown();
    g_active = false;
    g_deviceSet = false;
}
}
