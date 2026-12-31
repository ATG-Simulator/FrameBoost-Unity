#ifndef FRAMEBOOST_GLASS_INCLUDED
#define FRAMEBOOST_GLASS_INCLUDED
// Use this for your own glass shader. It gives you the ray traced picture of the glass.
// If it returns true, return float4(color, 1) with Blend One OneMinusSrcAlpha.
// Your shader needs a property with the name _Ior, or the rays don't know that it is glass.

Texture2D<float4> _FB_Glass;
float _FB_GlassOn; // 1 only while the camera with the rays draws

bool FrameBoostGlass(float4 positionCS, out float3 color)
{
    float4 rays = _FB_GlassOn > 0 ? _FB_Glass.Load(int3(positionCS.xy, 0)) : 0;
    color = rays.rgb;
    return rays.a > 0;
}

// For Shader Graph: add a Custom Function node with this file and the name FrameBoostGlass.
// For pixel use a Screen Position node, mode Pixel. found is 1 if there is a picture.
void FrameBoostGlass_float(float4 pixel, out float3 color, out float found)
{
    color = found = 0;
    #if !defined(SHADERGRAPH_PREVIEW) && UNITY_UV_STARTS_AT_TOP
    if (_ProjectionParams.x < 0)
        pixel.y = _ScaledScreenParams.y - pixel.y; // y goes the other way in Shader Graph
    found = FrameBoostGlass(pixel, color);
    #endif
}
#endif
