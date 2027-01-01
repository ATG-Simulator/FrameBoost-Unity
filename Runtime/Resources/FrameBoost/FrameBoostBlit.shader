// On Direct3D, Unity's render textures are upside down compared to the back buffer (Unity manual, "Platform-specific rendering
// differences"). Frame generation works on the back buffer, so everything the plugin gets is stored top-down as well.
//
// The camera draws into the bottom-left _FB_RenderSize pixels of its target. uv * _FB_RenderSize * texelSize finds that part,
// whatever the size of the source texture is.
//
//   0-2  camera target -> _color, _depth, _motion
//   3    _output or _dlss5 -> screen, or camera target -> _hudless without upscaling (Gamma projects)
//   4    camera target -> _hudless without upscaling (Linear projects)
//   5    _output or _dlss5 -> _hudless (Linear projects)
//   6    _output or _dlss5 -> _hudless (Gamma projects)
//   7    _output -> _dlss5, only with DLSS 5
//
// Loaded by name with Resources.Load, so don't move this file.
Shader "Hidden/FrameBoost/Blit"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
    }

    CGINCLUDE
    #pragma only_renderers d3d11
    #include "UnityCG.cginc"

    sampler2D _MainTex;
    float4 _MainTex_TexelSize;
    UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
    float4 _CameraDepthTexture_TexelSize;
    sampler2D_half _CameraMotionVectorsTexture;
    float4 _CameraMotionVectorsTexture_TexelSize;
    sampler2D _FB_Upscaled;
    sampler2D _FB_Hudless;
    float _FB_Alpha;
    float4 _FB_RenderSize; // xy: render size in pixels, z: 1 = highlights are squeezed for DLSS 5, w: 1 = sRGB for DLSS 5

    float2 ViewportUVTopDown(float2 uv, float4 texelSize)
    {
        return float2(uv.x, 1.0 - uv.y) * _FB_RenderSize.xy * texelSize.xy;
    }

    float2 FlipV(float2 uv)
    {
        return float2(uv.x, 1.0 - uv.y);
    }

    // DLSS 5 wants sRGB values like in a finished picture. With linear ones it makes dark areas brighter and grass bluish. It also can't
    // take values above 1. So everything up to 0.8 stays as it is, and brighter values are pressed into 0.8 to 1. We scale by the
    // largest channel, so the hue stays. weight: 0 up to 0.8, near 1 for lamps. Returns the factor.
    float Squeeze(float3 c, out float weight)
    {
        float m = max(c.r, max(c.g, c.b)), t = max(m - 0.8, 0.0);
        weight = t / (t + 0.2);
        return t > 0.0 ? (0.8 + 0.2 * weight) / m : 1.0;
    }

    // Undoes FragDlss5. Near 1 a tiny change means a lot of light, and DLSS 5 dims thin lamps. So the upscaler's picture gradually
    // takes over there. Without DLSS 5 it changes nothing.
    float3 Result(float3 c, float2 uv)
    {
        if (_FB_RenderSize.w > 0.5)
        {
            c = max(c, 0.0);
            c = float3(GammaToLinearSpaceExact(c.r), GammaToLinearSpaceExact(c.g), GammaToLinearSpaceExact(c.b));
        }
        if (_FB_RenderSize.z < 0.5)
            return c;
        float3 upscaled = tex2D(_FB_Upscaled, uv).rgb;
        float weight, factor = Squeeze(upscaled, weight);
        return lerp(c / factor, upscaled, weight);
    }

    // In Linear projects the back buffer holds sRGB values, and hudless has to match it.
    float3 EncodeSrgb(float3 c)
    {
        c = saturate(c);
        return float3(LinearToGammaSpaceExact(c.r), LinearToGammaSpaceExact(c.g), LinearToGammaSpaceExact(c.b));
    }

    float4 FragColor(v2f_img i) : SV_Target
    {
        return float4(tex2D(_MainTex, ViewportUVTopDown(i.uv, _MainTex_TexelSize)).rgb, 1.0);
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
        return float4(Result(c.rgb, FlipV(i.uv)), c.a);
    }

    float4 FragFlipEncodeSrgb(v2f_img i) : SV_Target
    {
        float4 c = tex2D(_MainTex, FlipV(i.uv));
        return float4(EncodeSrgb(c.rgb), 1.0);
    }

    float4 FragCopy(v2f_img i) : SV_Target
    {
        float4 c = tex2D(_MainTex, i.uv);
        return float4(Result(c.rgb, i.uv), c.a);
    }

    float4 FragEncodeSrgb(v2f_img i) : SV_Target
    {
        float4 c = tex2D(_MainTex, i.uv);
        return float4(EncodeSrgb(Result(c.rgb, i.uv)), 1.0);
    }

    float4 FragDlss5(v2f_img i) : SV_Target
    {
        float3 c = max(tex2D(_MainTex, i.uv).rgb, 0.0);
        float weight;
        if (_FB_RenderSize.z > 0.5)
            c *= Squeeze(c, weight);
        if (_FB_RenderSize.w > 0.5)
            c = float3(LinearToGammaSpaceExact(c.r), LinearToGammaSpaceExact(c.g), LinearToGammaSpaceExact(c.b));
        return float4(c, 1.0);
    }

    float4 FragUiAlpha(v2f_img i) : SV_Target
    {
        float4 c = tex2D(_MainTex, i.uv);
        return c.a == 0.0 && any(abs(c.rgb - tex2D(_FB_Hudless, i.uv).rgb) > 1.5 / 255.0) ? 1.0 : c.a;
    }

    float4 FragAlpha(v2f_img i) : SV_Target
    {
        return _FB_Alpha;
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

        Pass // 7: DLSS 5
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment FragDlss5
            ENDCG
        }

        Pass // 8: UI alpha
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment FragUiAlpha
            ENDCG
        }

        Pass // 9: Alpha only
        {
            ColorMask A
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment FragAlpha
            ENDCG
        }
    }
    Fallback Off
}
