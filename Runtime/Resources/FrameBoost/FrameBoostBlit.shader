// Copies between the camera and the plugin. Loaded by name, don't move this file.
// Unity's render textures are bottom row first on Direct3D, the plugin and the back buffer are top row first.
//
// The camera renders into the bottom left _FB_RenderSize pixels of its target. uv * _FB_RenderSize * texelSize addresses that part.
//
//   0-2  camera target -> _color, _depth, _motion
//   3    _output or _dlss5 -> screen. Without upscaling in Gamma projects: camera target -> _hudless
//   4    without upscaling in Linear projects: camera target -> _hudless
//   5    _output or _dlss5 -> _hudless, Linear projects
//   6    _output or _dlss5 -> _hudless, Gamma projects
//   7    _output -> _dlss5
//   8    final image -> _uiAlpha
//   9    writes _FB_Alpha to the alpha channel only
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
    float4 _FB_RenderSize; // xy: render size in pixels, z: 1 = compress highlights for DLSS 5, w: 1 = sRGB for DLSS 5

    float2 ViewportUVTopDown(float2 uv, float4 texelSize)
    {
        return float2(uv.x, 1.0 - uv.y) * _FB_RenderSize.xy * texelSize.xy;
    }

    float2 FlipV(float2 uv)
    {
        return float2(uv.x, 1.0 - uv.y);
    }

    // DLSS 5 expects sRGB colors no brighter than 1. Values up to 0.8 stay as they are, brighter ones are compressed into 0.8 to 1.
    // Returns the scale factor. It's based on the largest channel, which keeps the hue. weight goes to 1 for very bright lamps.
    float Squeeze(float3 c, out float weight)
    {
        float m = max(c.r, max(c.g, c.b)), t = max(m - 0.8, 0.0);
        weight = t / (t + 0.2);
        return t > 0.0 ? (0.8 + 0.2 * weight) / m : 1.0;
    }

    // Reverses FragDlss5. DLSS 5 darkens thin lamps, so bright pixels keep the upscaler's output.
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

    // In Linear projects the back buffer is sRGB, and _hudless has to match it.
    float3 EncodeSrgb(float3 c)
    {
        c = saturate(c);
        return float3(LinearToGammaSpaceExact(c.r), LinearToGammaSpaceExact(c.g), LinearToGammaSpaceExact(c.b));
    }

    float4 FragColor(v2f_img i) : SV_Target
    {
        return float4(tex2D(_MainTex, ViewportUVTopDown(i.uv, _MainTex_TexelSize)).rgb, 1.0);
    }

    // Raw depth, not linearized.
    float4 FragDepth(v2f_img i) : SV_Target
    {
        return SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, ViewportUVTopDown(i.uv, _CameraDepthTexture_TexelSize)).xxxx;
    }

    // Copied as is. The signs are handled in FrameBoostCamera.WriteFrame.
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
