// Shared declarations of GfxPluginFrameBoost.dll (Unity, Windows x64, Direct3D 12).
//
//   fb_plugin.cpp   entry points, plugin events and the FB_ functions that C# calls
//   fb_dxgi.cpp     the hooks that take over the swap chain Unity creates
//   fb_sl.cpp       NVIDIA Streamline: DLSS, DLSS Frame Generation, Reflex (SL_)
//   fb_ffx.cpp      AMD FidelityFX: FSR and FSR frame generation (FFX_)
//   fb_nr.cpp       DLSS 5 (NR_ on NVIDIA cards, NRAmd_ on AMD cards)
//   fb_util.cpp     logging, start-up options, signature checks
//
// The FB_ functions run on Unity's main thread, OnRenderEvent and Present on its render thread. State::lock guards the
// settings and the caps, which both threads use.
#pragma once

#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <d3d12.h>
#include <dxgi1_6.h>
#include <atomic>
#include <cstdint>
#include <mutex>
#include <string>

#include "IUnityInterface.h"
#include "IUnityGraphics.h"
#include "IUnityGraphicsD3D12.h"

#define FB_EXPORT extern "C" __declspec(dllexport)

namespace fb
{
// Everything up to Caps has a copy in Runtime/FrameBoostNative.cs with the same fields in the same order. Change both.
enum Upscaler : int32_t { kUpscalerOff = 0, kUpscalerDLSS = 1, kUpscalerFSR = 2 };
enum Quality : int32_t { kQualityNativeAA = 0, kQualityQuality = 1, kQualityBalanced = 2, kQualityPerformance = 3, kQualityUltraPerformance = 4 };
enum FGProvider : int32_t { kFGProviderOff = 0, kFGProviderAuto = 1, kFGProviderDLSSG = 2, kFGProviderFSR = 3 };
enum SwapchainKind : int32_t { kSwapNone = 0, kSwapNative = 1, kSwapStreamline = 2, kSwapFFX = 3, kSwapStreamlineOverFFX = 4 };

// Sent by FB_SetSettings. The render thread copies them for every event, so a change may already apply to a frame that
// started before it. What has to fit one exact frame is in Frame::flags.
struct Settings
{
    int32_t upscaler;            // Upscaler
    int32_t quality;             // Quality
    int32_t dlssPreset;          // sl::DLSSPreset, 0 = default
    float   sharpness;           // FSR only, 0 = off
    int32_t frameGeneration;     // the frame itself decides with kFrameGenerateFrames
    int32_t framesToGenerate;    // 1 = 2x, 2 = 3x and so on
    int32_t fgDynamic;
    float   fgDynamicTargetFps;  // 0 = display refresh rate
    int32_t reflexMode;          // 0 off, 1 on, 2 on + boost
    float   frameLimitFps;       // 0 = unlimited
    int32_t dlss5;
    int32_t hdr;                 // the upscaler input is linear HDR. FSR frame generation looks at the back buffer format instead
    int32_t autoExposure;
    int32_t debugView;
    // DLSS 5 (nvngx_bridge.cpp). Negative = the model's default.
    float   dlss5Intensity;      // 0 = the upscaled picture, 1 = the model's default
    int32_t dlss5Style;
    float   dlss5LocalStructure;
    float   dlss5LocalTone;
    float   dlss5SkinStructure;  // -1 = follow local structure
    int32_t dlss5Preset;         // read when DLSS 5 starts
    int32_t dlss5Passes;         // 1..10, each pass works on the result of the one before
    float   dlss5GlobalTone;
    int32_t dlss5AutoMask;       // -1 default, 0 off, 1 on
};
static_assert(sizeof(Settings) == 92,"Settings layout: update NativeSettings in FrameBoostNative.cs");

// One frame, filled in by FrameBoostCamera.WriteFrame. OnRenderEvent copies it before it does anything else.
//
// All textures are stored top-down like the back buffer and are in D3D12_RESOURCE_STATE_COMMON between events.
struct Frame
{
    uint32_t frameIndex;         // from FB_BeginFrame
    uint32_t flags;              // FrameFlags
    void*    color;              // render size
    void*    depth;              // render size, R32_FLOAT, raw depth
    void*    motion;             // render size, RG16_FLOAT, as Unity writes them
    void*    output;             // output size, needs UAV
    void*    hudless;            // output size, the picture without UI. Only for 8-bit back buffers, otherwise null
    uint32_t renderWidth, renderHeight, outputWidth, outputHeight;
    float    jitterX, jitterY;   // in pixels, y down, as in the FSR docs
    float    mvScaleX, mvScaleY; // motion vector * scale = where the pixel was, in UV units
    float    frameTimeMs;
    float    cameraNear, cameraFar, cameraFovY, cameraAspect; // cameraFovY in radians
    float    preExposure;        // always 1 for now
    float    viewToClip[16];     // the matrices are for row vectors, as Streamline wants them, and without jitter
    float    clipToView[16];
    float    clipToPrevClip[16]; // identity after a reset
    float    prevClipToClip[16];
    float    cameraPos[3], cameraUp[3], cameraRight[3], cameraFwd[3];
};

// Decided on the main thread for exactly this frame. By the time the event runs, the main thread may be a frame ahead.
enum FrameFlags : uint32_t
{
    kFrameReset = 1u << 0,          // cut, teleport, new size
    kFrameGameplay = 1u << 1,       // a real game frame, no menu
    kFrameDepthInverted = 1u << 2,  // reversed-Z
    kFrameGenerateFrames = 1u << 3,
};

// What FB_GetCaps returns. -1 means not tried or not asked yet; UnityPluginLoad sets that.
struct Caps
{
    int32_t structSize;             // set by the caller, FB_GetCaps refuses a wrong size
    int32_t isD3D12;
    int32_t isEditor;
    int32_t hooksInstalled;         // the swap chain hooks were in place in time
    int32_t swapchainKind;          // SwapchainKind
    int32_t fgProviderActive;       // the provider that is really attached
    uint32_t vendorId;
    int32_t slLoaded;               // loaded and its signature was fine
    int32_t slInitResult;           // sl::Result, 0 = ok
    int32_t slDeviceResult;         // sl::Result
    int32_t dlssSupport;            // sl::Result, 0 = supported
    int32_t dlssgSupport;
    int32_t reflexSupport;
    int32_t dlssNrSupport;          // through Streamline
    int32_t dlssgMaxFramesToGenerate; // refreshed every 30 presents
    int32_t dlssgDynamicSupported;
    int32_t dlssgVsyncSupported;
    int32_t dlssgStatus;            // sl::DLSSGStatus bits
    uint32_t dlssgFramesPresented;  // from the last query
    int32_t reflexLowLatencyAvailable;
    uint32_t slVersion[3];
    uint32_t dlssVersion[3];        // 0 = not known yet
    uint32_t dlssgVersion[3];
    uint32_t dlssNrVersion[3];
    int32_t ffxLoaded;
    int32_t ffxUpscalerReady;       // an FSR upscaler has been created at least once
    int32_t ffxFgReady;             // the FSR swap chain exists
    int32_t fgPresenting;           // FSR: switched on. DLSS-G: more frames presented than rendered
    int32_t backbufferFormat;       // DXGI_FORMAT
    uint32_t backbufferWidth, backbufferHeight;
    int32_t lastEvaluateOk;
    uint32_t evaluateFailures;      // since start
    char    ffxUpscalerVersion[64];
    char    ffxFgVersion[64];
    char    adapterName[128];       // the texts are UTF-8 and end with a zero
    char    lastError[256];
    int32_t dlssNrBridge;           // nvngx_dlssnr.dll and the bridge were found
    int32_t dlssNrLastResult;       // NGX result, 1 = ok
    uint32_t dlssNrEvaluations;
    int32_t dlssNrAmdState;         // FbNrAmdState, 0 = can't run
    char    dlssNrAmdText[256];     // empty on other cards
};
static_assert(sizeof(Caps) == 948, "Caps layout: update NativeCaps in FrameBoostNative.cs");

enum LogLevel { kLogInfo = 0, kLogWarn = 1, kLogError = 2 };
void Log(LogLevel level, const char* fmt, ...);          // thread safe
void ReportError(const char* fmt, ...);                  // also stored in Caps::lastError
std::wstring PluginDirectory();          // where the plugin and all vendor DLLs are
std::wstring UserDataDirectory();        // %LOCALAPPDATA%\FrameBoost
std::string  ExeBaseName();   // UTF-8
std::wstring ExeBaseNameW();
bool VerifySignature(const std::wstring& path, const wchar_t* expectedSigner); // Authenticode, plus the signer's name
HMODULE LoadRuntimeDll(const std::wstring& fileName);

// Read once at start: FrameBoost.boot.cfg next to the DLL (written by the build), then the player's own <exe>.cfg.
// Lines of key=value, # starts a comment.
struct StartupConfig
{
    int32_t fgProvider = kFGProviderAuto;
    bool    streamline = true;
    bool    ffx = true;
    bool    allowOTA = false;           // let Streamline download newer NVIDIA files
    bool    verboseLog = false;
    std::string projectId;              // NGX needs one when there is no NVIDIA application id. The build writes the product GUID
    std::string engineVersion = "6000";
};
StartupConfig& Startup();
void LoadStartupConfig();
bool SaveUserConfig(int32_t fgProvider, bool streamline, bool ffx, bool allowOTA, bool verboseLog);

struct State
{
    std::mutex lock;                         // caps and settings, and device/queue while they are being set
    IUnityInterfaces* unity = nullptr;
    IUnityGraphics* graphics = nullptr;
    IUnityGraphicsD3D12v7* d3d12 = nullptr;  // null while there is no device
    ID3D12Device* device = nullptr;          // not ours
    ID3D12CommandQueue* queue = nullptr;     // not ours
    Caps caps{};
    Settings settings{};
    std::atomic<uint32_t> renderFrameIndex{0}; // what the render thread is working on
    // Frames that are finished but not presented yet, oldest first. With Graphics Jobs the render thread may already work
    // on frame N+1 when frame N is presented, so renderFrameIndex would be wrong there.
    std::mutex presentLock;
    uint32_t presentFrames[8] = {};
    uint32_t presentHead = 0, presentCount = 0;
};
State& G();

void QueuePresentFrame(uint32_t frameIndex);
uint32_t TakePresentFrame();             // renderFrameIndex when there is none

// fb_dxgi.cpp
bool InstallFactoryHooks();              // only in players, before the device exists
void RemoveFactoryHooks();

// fb_sl.cpp
bool SL_Load();
bool SL_Active();
void SL_OnDevice(ID3D12Device* device);
HRESULT SL_UpgradeFactory(IDXGIFactory** factory);       // replaces *factory with Streamline's
HRESULT SL_UpgradeSwapChain(IDXGISwapChain** swapChain); // same for the swap chain
bool SL_DLSSGAvailable();
void SL_BeginFrame(uint32_t frameIndex); // main thread, waits for Reflex
void SL_Marker(int marker, uint32_t frameIndex);         // a sl::PCLMarker
bool SL_ApplySettings(const Settings& s);                // main thread. False when Streamline wasn't ready yet
bool SL_OptimalRenderSize(int quality, uint32_t outW, uint32_t outH, uint32_t* rw, uint32_t* rh);
bool SL_Ready();                         // false when Streamline doesn't see the Presents
// These record into our own command list on the render thread.
bool SL_Evaluate(ID3D12GraphicsCommandList* cl, const Frame& f, const Settings& s);
bool SL_EvaluateNR(ID3D12GraphicsCommandList* cl, const Frame& f, const Settings& s); // DLSS 5 through Streamline
bool NR_Evaluate(ID3D12GraphicsCommandList* cl, const Frame& f, const Settings& s); // DLSS 5 with nvngx_dlssnr.dll
void NR_Probe(); // looks for nvngx_dlssnr.dll
// fb_nr.cpp, DLSS 5 on an AMD card. Render thread, except NRAmd_Probe.
void NRAmd_Probe();                      // only looks, doesn't load anything
bool NRAmd_Active();
void NRAmd_Run(const Frame& f, const Settings& s); // changes f.output in place and submits to Unity's queue itself
void NRAmd_Close();                      // before the device goes away
void SL_TagFrameGeneration(ID3D12GraphicsCommandList* cl, const Frame& f, const Settings& s);
void SL_FrameGenerationOff();            // no camera sends inputs
void SL_OnPresent(bool before);
void SL_BeforeSwapChainChange();         // DLSS-G has to be off for a resize
void SL_Shutdown();

// fb_ffx.cpp
bool FFX_Load();
bool FFX_Active();
bool FFX_OptimalRenderSize(int quality, uint32_t outW, uint32_t outH, uint32_t* rw, uint32_t* rh);
HRESULT FFX_CreateSwapChainForHwnd(IDXGIFactory* factory, ID3D12CommandQueue* queue, HWND hwnd, const DXGI_SWAP_CHAIN_DESC1* desc,
                                   const DXGI_SWAP_CHAIN_FULLSCREEN_DESC* fullscreen, IDXGISwapChain4** out);
bool FFX_Evaluate(ID3D12GraphicsCommandList* cl, const Frame& f, const Settings& s);
void FFX_PrepareFrameGeneration(ID3D12GraphicsCommandList* cl, const Frame& f, const Settings& s);
void FFX_OnSwapChainReleased();          // has to run before the last reference to the swap chain goes
void FFX_FrameGenerationOff();           // keeps the context, so it can be switched on again
void FFX_Shutdown();
void FFX_PresentLock(bool lock);         // needed around the FSR swap chain's Present (frame-interpolation-api.md, "Thread safety")

void OnPresent(bool before);             // fb_dxgi.cpp
} // namespace fb
