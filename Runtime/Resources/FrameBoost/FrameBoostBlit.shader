// Copies between Unity's textures and the plugin's.
//
// On Direct3D, Unity's render textures are upside down compared to the back buffer (Unity manual, "Platform-specific rendering
// differences"). Frame generation works on the back buffer, so everything the plugin gets is stored top-down as well.
//
// The camera draws into the bottom-left _FB_RenderSize pixels of its target. uv * _FB_RenderSize * texelSize finds that part,
// whatever the size of the source texture is.
//
//   0-2  camera target -> _color, _depth, _motion
//   3    _output -> screen, or camera target -> _hudless without upscaling (Gamma projects)
//   4    camera target -> _hudless without upscaling (Linear projects)
//   5    _output -> _hudless (Linear projects)
//   6    _output -> _hudless (Gamma projects)
//
// Loaded by name with Resources.Load, so don't move this file.
Shader "Hidden/FrameBoost/Blit"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    sampler2D _MainTex;
    float4 _MainTex_TexelSize;
    UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
    float4 _CameraDepthTexture_TexelSize;
    sampler2D_half _CameraMotionVectorsTexture;
    float4 _CameraMotionVectorsTexture_TexelSize;
    float4 _FB_RenderSize; // xy: render size in pixels, z: 1 = highlights are squeezed for DLSS 5

    float2 ViewportUVTopDown(float2 uv, float4 texelSize)
    {
        return float2(uv.x, 1.0 - uv.y) * _FB_RenderSize.xy * texelSize.xy;
    }

    float2 FlipV(float2 uv)
    {
        return float2(uv.x, 1.0 - uv.y);
    }

    // DLSS 5 can't take values above 1. Up to 0.8 nothing changes, brighter values are pressed into 0.8 to 1. It scales by the
    // largest channel, so the hue stays. Stretch undoes it (exactly up to a brightness of about 40).
    float3 Squeeze(float3 c)
    {
        float m = max(c.r, max(c.g, c.b)), t = m - 0.8;
        return _FB_RenderSize.z > 0.5 && t > 0.0 ? c * ((0.8 + 0.2 * t / (t + 0.2)) / m) : c;
    }

    float3 Stretch(float3 c)
    {
        float m = max(c.r, max(c.g, c.b)), t = (min(m, 0.999) - 0.8) / 0.2;
        return _FB_RenderSize.z > 0.5 && t > 0.0 ? c * ((0.8 + 0.2 * t / (1.0 - t)) / m) : c;
    }

    // In Linear projects the back buffer holds sRGB values, and hudless has to match it.
    float3 EncodeSrgb(float3 c)
    {
        c = saturate(c);
        return float3(LinearToGammaSpaceExact(c.r), LinearToGammaSpaceExact(c.g), LinearToGammaSpaceExact(c.b));
    }

    float4 FragColor(v2f_img i) : SV_Target
    {
        return float4(Squeeze(tex2D(_MainTex, ViewportUVTopDown(i.uv, _MainTex_TexelSize)).rgb), 1.0);
    }

    // Raw depth, not linearised.
    float4 FragDepth(v2f_img i) : SV_Target
    {
        return SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, ViewportUVTopDown(i.uv, _CameraDepthTexture_TexelSize)).xxxx;
    }

    // Unchanged. FrameBoostCamera passes the scale (-1, 1) along that turns the direction around.
    float4 FragMotion(v2f_img i) : SV_Target
    {
        return float4(tex2D(_CameraMotionVectorsTexture, ViewportUVTopDown(i.uv, _CameraMotionVectorsTexture_TexelSize)).rg, 0.0, 0.0);
    }

    float4 FragFlip(v2f_img i) : SV_Target
    {
        float4 c = tex2D(_MainTex, FlipV(i.uv));
        return float4(Stretch(c.rgb), c.a);
    }

    float4 FragFlipEncodeSrgb(v2f_img i) : SV_Target
    {
        float4 c = tex2D(_MainTex, FlipV(i.uv));
        return float4(EncodeSrgb(c.rgb), 1.0);
    }

    float4 FragCopy(v2f_img i) : SV_Target
    {
        float4 c = tex2D(_MainTex, i.uv);
        return float4(Stretch(c.rgb), c.a);
    }

    float4 FragEncodeSrgb(v2f_img i) : SV_Target
    {
        float4 c = tex2D(_MainTex, i.uv);
        return float4(EncodeSrgb(Stretch(c.rgb)), 1.0);
    }
    ENDCG

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass // 0: Color
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment FragColor
            ENDCG
        }

        Pass // 1: Depth
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment FragDepth
            ENDCG
        }

        Pass // 2: Motion vectors
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment FragMotion
            ENDCG
        }

        Pass // 3: Flip
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment FragFlip
            ENDCG
        }

        Pass // 4: Flip + sRGB
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment FragFlipEncodeSrgb
            ENDCG
        }

        Pass // 5: sRGB
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment FragEncodeSrgb
            ENDCG
        }

        Pass // 6: Copy
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment FragCopy
            ENDCG
        }
    }
    Fallback Off
}
