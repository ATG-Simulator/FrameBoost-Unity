#pragma once
#include <d3d12.h>

struct FbNrInput
{
    ID3D12Device* device;
    ID3D12GraphicsCommandList* cl;
    ID3D12Resource* color;       // output size, UAV
    ID3D12Resource* depth;       // render size, can be null
    ID3D12Resource* motion;      // render size, can be null
    unsigned outputWidth, outputHeight, renderWidth, renderHeight;
    float mvScaleX, mvScaleY;    // motion * scale = pixels
    int reset, depthInverted;
    // below 0 = default, for all values from here on
    float intensity;
    int style;
    float localStructure, localTone, skinStructure;
    int preset;                  // only used when DLSS 5 starts
    int passes;                  // 1 to 10
    float globalTone;
    int autoMask;
};
constexpr int kFbNrMaxPasses = 10;
