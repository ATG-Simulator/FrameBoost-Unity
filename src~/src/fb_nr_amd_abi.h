// Between GfxPluginFrameBoost.dll (MSVC) and FrameBoostNrAmd.dll (MinGW). Two compilers, so plain C types only. The LUID is passed
// in because COM methods that return a struct work differently in MinGW.
#pragma once
#include <windows.h>
#include <d3d12.h>
#include <stdint.h>

#define FB_NR_AMD_ABI 1

enum FbNrAmdState
{
    kFbNrAmdFailed = 0,    // can't run, FbNrAmd_Status says why. Stays like this until the next FbNrAmd_Open
    kFbNrAmdPreparing = 1, // still building in the background, the frame was not changed
    kFbNrAmdSkipped = 2,   // ready, but this frame was not changed
    kFbNrAmdRan = 3,       // the result is in FbNrAmdFrame::color
};

struct FbNrAmdOpen
{
    uint32_t structSize;
    uint32_t abi;
    const wchar_t* folder;      // the folder that contains dlssnr-amd
    const wchar_t* logFile;     // overwritten by every FbNrAmd_Open
    ID3D12Device* device;
    ID3D12CommandQueue* queue;  // the one Unity renders on
    LUID luid;                  // of the device
};

// The textures are in D3D12_RESOURCE_STATE_COMMON before and after the call.
struct FbNrAmdFrame
{
    uint32_t structSize;
    uint32_t frameIndex;
    ID3D12Resource* color;      // R16G16B16A16_FLOAT, changed in place
    ID3D12Resource* motion;     // R16G16_FLOAT, the top left renderWidth x renderHeight is used
    uint32_t outputWidth, outputHeight, renderWidth, renderHeight;
    float mvScaleX, mvScaleY;   // raw motion * scale = way to the previous position, whole screen = 1
    int32_t reset;              // the history is no longer valid
    int32_t passes;             // 1 to 10
    float intensity;            // from here on: negative = the model's default
    int32_t style;
    float localStructure, localTone, skinStructure;
    int32_t autoMask;
};

// returns at once, the work is done in the background
typedef int(__cdecl* PFN_FbNrAmd_Open)(const FbNrAmdOpen*);      // FbNrAmdState; does no slow work itself
typedef int(__cdecl* PFN_FbNrAmd_Run)(const FbNrAmdFrame*);      // render thread, may submit to `queue`
typedef int(__cdecl* PFN_FbNrAmd_Status)(char* text, int size);  // one line of UTF-8 for the menu
typedef void(__cdecl* PFN_FbNrAmd_Close)(void);                  // before the device goes away
