// What fb_nr.cpp passes to nvngx_bridge.cpp.
#pragma once
#include <d3d12.h>

struct FbNrInput
{
    ID3D12Device* device;
    ID3D12GraphicsCommandList* cl;
    ID3D12Resource* color;       // output size, UAV
    ID3D12Resource* depth;       // render size (top left part), may be null
    ID3D12Resource* motion;      // same
    unsigned outputWidth, outputHeight, renderWidth, renderHeight;
    float mvScaleX, mvScaleY;    // raw motion * scale = pixels of the render size
    int reset, depthInverted;
        // Negative = the model's default.
    float intensity;
    int style;
    float localStructure, localTone, skinStructure;
    int preset;                  // only read when the feature is created
    int passes;                  // 1 to 10
    float globalTone;
    int autoMask;
};
constexpr int kFbNrMaxPasses = 10;
