// The FB_ functions run on Unity's main thread, OnRenderEvent and Present run on the render thread.
// Both use the settings and the caps, so lock State::lock first.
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
// Everything from here to Caps has a twin in Runtime/FrameBoostNative.cs. Same fields, same order. Always change both files.
enum Upscaler : int32_t { kUpscalerOff = 0, kUpscalerDLSS = 1, kUpscalerFSR = 2 };
enum Quality : int32_t { kQualityNativeAA = 0, kQualityQuality = 1, kQualityBalanced = 2, kQualityPerformance = 3, kQualityUltraPerformance = 4 };
enum FGProvider : int32_t { kFGProviderOff = 0, kFGProviderAuto = 1, kFGProviderDLSSG = 2, kFGProviderFSR = 3 };
enum SwapchainKind : int32_t { kSwapNone = 0, kSwapNative = 1, kSwapStreamline = 2, kSwapFFX = 3, kSwapStreamlineOverFFX = 4 };

// Comes from FB_SetSettings. It can change while a frame is still running, so things for one exact frame are in Frame::flags.
struct Settings
{
    int32_t upscaler;
    int32_t quality;
    int32_t dlssPreset;          // sl::DLSSPreset, 0 = default
    float   sharpness;           // FSR only, 0 = off
    int32_t frameGeneration;     // kFrameGenerateFrames decides for each frame
    int32_t framesToGenerate;    // 1 = 2x, 2 = 3x and so on
    int32_t fgDynamic;
    float   fgDynamicTargetFps;  // 0 = refresh rate of the display
    int32_t reflexMode;          // 0 = off, 1 = on, 2 = on + boost
    float   frameLimitFps;       // 0 = no limit
    int32_t dlss5;
    int32_t hdr;                 // only for upscaling
    int32_t autoExposure;
    int32_t debugView;
    // DLSS 5, below 0 = default
    float   dlss5Intensity;      // 0 = no change, 1 = default
    int32_t dlss5Style;
    float   dlss5LocalStructure;
    float   dlss5LocalTone;
    float   dlss5SkinStructure;  // -1 = same as local structure
    int32_t dlss5Preset;         // used when DLSS 5 starts
    int32_t dlss5Passes;         // 1 to 10, each pass starts with the result of the one before
    float   dlss5GlobalTone;
    int32_t dlss5AutoMask;       // -1 = default, 0 = off, 1 = on
};
static_assert(sizeof(Settings) == 92,"Settings layout: update NativeSettings in FrameBoostNative.cs");

// The first row of all textures is the top. They have to be in D3D12_RESOURCE_STATE_COMMON between events.
struct Frame
{
    uint32_t frameIndex;         // from FB_BeginFrame
    uint32_t flags;              // see FrameFlags
    void*    color;              // render size
    void*    depth;              // render size, R32_FLOAT
    void*    motion;             // render size, RG16_FLOAT
    void*    output;             // output size, needs UAV
    void*    hudless;            // output size, the picture without UI. null on HDR screens
    void*    exposure;           // 1x1, R32_FLOAT, the number from tone mapping
    void*    dlss5;              // output size, the picture that DLSS 5 changes. null without DLSS 5
    uint32_t renderWidth, renderHeight, outputWidth, outputHeight;
    float    jitterX, jitterY;   // in pixels, y goes down
    float    mvScaleX, mvScaleY; // motion * scale = where the pixel was before, in UV
    float    frameTimeMs;
    float    cameraNear, cameraFar, cameraFovY, cameraAspect; // field of view in radians
    float    preExposure;        // always 1
    float    viewToClip[16];     // row vectors, no jitter
    float    clipToView[16];
    float    clipToPrevClip[16]; // identity after a reset
    float    prevClipToClip[16];
    float    cameraPos[3], cameraUp[3], cameraRight[3], cameraFwd[3];
    // The next four are only for DLSS Ray Reconstruction, otherwise null. All have the render size.
    void*    albedo;             // color of the matte part
    void*    specularAlbedo;
    void*    normalRoughness;    // normal in world space, w = roughness
    void*    specularHit;        // R16_FLOAT, length of the reflected ray
    float    worldToView[16];
    float    viewToWorld[16];
    void*    uiAlpha;            // output size, R8_UNORM, how much of a pixel is UI. null without DLSS Frame Generation
};
static_assert(sizeof(Frame) == 592, "Frame layout: update NativeFrame in FrameBoostNative.cs");

// For FSR Ray Regeneration, comes from FrameBoostRayTracing.cs. Render size.
// Careful: the first row is the bottom here, and the matrices fit to that.
struct Denoise
{
    uint32_t frameIndex;
    uint32_t reset;
    uint32_t width, height;
    uint32_t signals;            // FfxApiDenoiserSignalFlags
    uint32_t unused;
    void*    linearDepth;        // R32_FLOAT, distance along the view
    void*    motion;             // RGBA16_FLOAT, before minus now
    void*    normals;            // RGB10A2_UNORM, octahedral normal, roughness
    void*    specularAlbedo;     // square root of the color
    void*    diffuseAlbedo;      // square root of the color
    void*    input[3];           // sun, matte light or ambient occlusion, reflections
    void*    output[3];
    float    jitter[2];          // in pixels
    float    cameraDelta[3];     // before minus now
    float    sunDirection[3];    // away from the sun
    float    sunColor[3];
    float    sunRadius;          // in radians
    float    farClip;
    float    unused2;
    float    view[16];           // same order in memory as in Unity
    float    projection[16];     // without jitter
};
static_assert(sizeof(Denoise) == 296, "Denoise layout: update NativeDenoise in FrameBoostNative.cs");

// Set on the main thread, for exactly this frame.
enum FrameFlags : uint32_t
{
    kFrameReset = 1u << 0,
    kFrameGameplay = 1u << 1,
    kFrameDepthInverted = 1u << 2,
    kFrameGenerateFrames = 1u << 3,
};

// -1 = not tried or not asked yet
struct Caps
{
    int32_t structSize;
    int32_t isD3D12;
    int32_t isEditor;
    int32_t hooksInstalled;
    int32_t swapchainKind;
    int32_t fgProviderActive;
    uint32_t vendorId;
    int32_t slLoaded;
    int32_t slInitResult;           // sl::Result, 0 = ok
    int32_t slDeviceResult;
    int32_t dlssSupport;            // sl::Result, 0 = supported
    int32_t dlssgSupport;
    int32_t reflexSupport;
    int32_t dlssNrSupport;
    int32_t dlssgMaxFramesToGenerate; // updated every 30 frames
    int32_t dlssgDynamicSupported;
    int32_t dlssgVsyncSupported;
    int32_t dlssgStatus;            // bits of sl::DLSSGStatus
    uint32_t dlssgFramesPresented;
    int32_t reflexLowLatencyAvailable;
    uint32_t slVersion[3];
    uint32_t dlssVersion[3];        // 0 = not known yet
    uint32_t dlssgVersion[3];
    uint32_t dlssNrVersion[3];
    int32_t ffxLoaded;
    int32_t ffxUpscalerReady;
    int32_t ffxFgReady;
    int32_t fgPresenting;           // 1 = extra frames are running
    int32_t backbufferFormat;       // DXGI_FORMAT
    uint32_t backbufferWidth, backbufferHeight;
    int32_t lastEvaluateOk;
    uint32_t evaluateFailures;
    char    ffxUpscalerVersion[64];
    char    ffxFgVersion[64];
    char    adapterName[128];       // all texts are UTF-8
    char    lastError[256];
    int32_t dlssNrBridge;           // 1 = nvngx_dlssnr.dll is there
    int32_t dlssNrLastResult;       // 1 = ok
    uint32_t dlssNrEvaluations;
    int32_t dlssNrAmdState;         // FbNrAmdState, 0 = can't run
    char    dlssNrAmdText[256];
    int32_t dlssRrSupport;          // sl::Result, for DLSS Ray Reconstruction
    uint32_t dlssRrVersion[3];
    uint32_t dlssRrEvaluations;
    int32_t ffxDenoiserReady;
    uint32_t ffxDenoiserRuns, ffxDenoiserFailures;
    char    ffxDenoiserVersion[64];
};
static_assert(sizeof(Caps) == 1044, "Caps layout: update NativeCaps in FrameBoostNative.cs");

enum LogLevel { kLogInfo = 0, kLogWarn = 1, kLogError = 2 };
void Log(LogLevel level, const char* fmt, ...);          // works on every thread
void ReportError(const char* fmt, ...);                  // also shows up in Caps::lastError
std::wstring PluginDirectory();
std::wstring UserDataDirectory();
std::string  ExeBaseName();   // UTF-8
std::wstring ExeBaseNameW();
bool VerifySignature(const std::wstring& path, const wchar_t* expectedSigner); // checks the signature and who signed it
HMODULE LoadRuntimeDll(const std::wstring& fileName);

// Settings for the start. First FrameBoost.boot.cfg next to the DLL, then the file of the player.
// Each line is key=value, lines with # are ignored.
struct StartupConfig
{
    int32_t fgProvider = kFGProviderAuto;
    bool    streamline = true;
    bool    ffx = true;
    bool    allowOTA = false;
    bool    verboseLog = false;
    std::string projectId;              // NVIDIA wants a project id, the build writes Unity's
    std::string engineVersion = "6000";
};
StartupConfig& Startup();
void LoadStartupConfig();
bool SaveUserConfig(int32_t fgProvider, bool streamline, bool ffx, bool allowOTA, bool verboseLog);

struct State
{
    std::mutex lock;                         // for caps and settings
    IUnityInterfaces* unity = nullptr;
    IUnityGraphics* graphics = nullptr;
    IUnityGraphicsD3D12v7* d3d12 = nullptr;  // null if there is no device
    ID3D12Device* device = nullptr;          // belongs to Unity, don't release it
    ID3D12CommandQueue* queue = nullptr;     // same here
    Caps caps{};
    Settings settings{};
    std::atomic<uint32_t> renderFrameIndex{0};
    std::mutex presentLock;
    uint32_t presentFrames[8] = {};
    uint32_t presentHead = 0, presentCount = 0;
};
State& G();

void QueuePresentFrame(uint32_t frameIndex);
uint32_t TakePresentFrame();

bool InstallFactoryHooks();              // only in a built game, before Unity opens the window
void RemoveFactoryHooks();

bool SL_Load();
bool SL_Active();
void SL_OnDevice(ID3D12Device* device);
HRESULT SL_UpgradeFactory(IDXGIFactory** factory);       // swaps *factory for the one from Streamline
HRESULT SL_UpgradeSwapChain(IDXGISwapChain** swapChain);
bool SL_DLSSGAvailable();
void SL_BeginFrame(uint32_t frameIndex); // main thread, Reflex waits in here
void SL_Marker(int marker, uint32_t frameIndex);         // sl::PCLMarker
bool SL_ApplySettings(const Settings& s);                // main thread, returns false if Streamline isn't ready yet
bool SL_OptimalRenderSize(int quality, uint32_t outW, uint32_t outH, uint32_t* rw, uint32_t* rh);
bool SL_Ready();
// These write into our own command list, on the render thread.
bool SL_Evaluate(ID3D12GraphicsCommandList* cl, const Frame& f, const Settings& s);
bool SL_EvaluateNR(ID3D12GraphicsCommandList* cl, const Frame& f, const Settings& s);
bool NR_Evaluate(ID3D12GraphicsCommandList* cl, const Frame& f, const Settings& s);
void NR_Probe();
// DLSS 5 on AMD cards, in fb_nr.cpp. All on the render thread, only NRAmd_Probe isn't.
void NRAmd_Probe();
bool NRAmd_Active();
void NRAmd_Run(const Frame& f, const Settings& s); // changes f.dlss5
void NRAmd_Close();                      // call this before the device is gone
void SL_TagFrameGeneration(ID3D12GraphicsCommandList* cl, const Frame& f, const Settings& s);
void SL_FrameGenerationOff();
void SL_OnPresent(bool before);
void SL_BeforeSwapChainChange();
void SL_Shutdown();

bool FFX_Load();
bool FFX_Active();
bool FFX_OptimalRenderSize(int quality, uint32_t outW, uint32_t outH, uint32_t* rw, uint32_t* rh);
HRESULT FFX_CreateSwapChainForHwnd(IDXGIFactory* factory, ID3D12CommandQueue* queue, HWND hwnd, const DXGI_SWAP_CHAIN_DESC1* desc,
                                   const DXGI_SWAP_CHAIN_FULLSCREEN_DESC* fullscreen, IDXGISwapChain4** out);
bool FFX_Evaluate(ID3D12GraphicsCommandList* cl, const Frame& f, const Settings& s);
void FFX_PrepareFrameGeneration(ID3D12GraphicsCommandList* cl, const Frame& f, const Settings& s);
void FFX_OnSwapChainReleased();
void FFX_ProbeDenoiser();                // needs the device
bool FFX_Denoise(ID3D12GraphicsCommandList* cl, const Denoise& f);
void FFX_FrameGenerationOff();
void FFX_Shutdown();
void FFX_PresentLock(bool lock);         // AMD wants this lock around Present

void OnPresent(bool before);
}
