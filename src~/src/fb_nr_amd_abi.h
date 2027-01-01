// Interface between GfxPluginFrameBoost.dll and FrameBoostNrAmd.dll. They are built with two different compilers,
// so only use plain C types here.
#pragma once
#include <windows.h>
#include <d3d12.h>
#include <stdint.h>

#define FB_NR_AMD_ABI 1

enum FbNrAmdState
{
    kFbNrAmdFailed = 0,    // unavailable, FbNrAmd_Status has the reason
    kFbNrAmdPreparing = 1, // still loading, the image wasn't changed
    kFbNrAmdSkipped = 2,   // ready, but this frame was skipped
    kFbNrAmdRan = 3,       // done, the result is in FbNrAmdFrame::color
};

struct FbNrAmdOpen
{
    uint32_t structSize;
    uint32_t abi;
    const wchar_t* folder;      // the folder that contains dlssnr-amd
    const wchar_t* logFile;
    ID3D12Device* device;
    ID3D12CommandQueue* queue;
    LUID luid;
};

// The textures have to be in D3D12_RESOURCE_STATE_COMMON.
struct FbNrAmdFrame
{
    uint32_t structSize;
    uint32_t frameIndex;
    ID3D12Resource* color;      // R16G16B16A16_FLOAT, modified in place
    ID3D12Resource* motion;     // R16G16_FLOAT, only the top left part is used
    uint32_t outputWidth, outputHeight, renderWidth, renderHeight;
    float mvScaleX, mvScaleY;   // motion * scale = offset to the previous position, 1 = the whole screen
    int32_t reset;
    int32_t passes;             // 1 to 10
    float intensity;            // from here on, below 0 = default
    int32_t style;
    float localStructure, localTone, skinStructure;
    int32_t autoMask;
};

typedef int(__cdecl* PFN_FbNrAmd_Open)(const FbNrAmdOpen*);      // returns an FbNrAmdState immediately
typedef int(__cdecl* PFN_FbNrAmd_Run)(const FbNrAmdFrame*);      // render thread
typedef int(__cdecl* PFN_FbNrAmd_Status)(char* text, int size);  // one line of text for the menu, UTF-8
typedef void(__cdecl* PFN_FbNrAmd_Close)(void);                  // call before the device is destroyed
