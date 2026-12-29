// On Direct3D, Unity's render textures are upside down compared to the back buffer (Unity manual, "Platform-specific rendering
// differences"). Frame generation works on the back buffer, so everything the plugin gets is stored top-down as well.
// SV_Position counts the rows of the texture itself, so Flipped() is right in both directions.
//
//   0  depth, motion and camera colour -> _depth, _motion, _color (no _color when only Frame Generation runs)
//   1  _color -> _output, scaled
//   2  _output -> _dlss5, only with DLSS 5
//   3  _output or _dlss5 -> camera colour, sharpened after DLSS
//   4  what the rays know about the surfaces -> _guides, only for DLSS Ray Reconstruction
//   5  the UI, the finished picture and the picture without UI -> _uiAlpha, only for DLSS Frame Generation
//
// Loaded by name with Resources.Load, so don't move this file.
Shader "Hidden/FrameBoost/Blit"
{
    HLSLINCLUDE
    #pragma target 4.5
    #pragma only_renderers d3d11
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/GlobalSamplers.hlsl"

    TEXTURE2D(_FB_Color);
    TEXTURE2D_FLOAT(_FB_Depth);
    TEXTURE2D(_FB_Motion);
    TEXTURE2D(_FB_Dlss5);
    float4 _FB_Size; // xy: size of the target in pixels, z: the exposure for DLSS 5 when highlights are squeezed for it, otherwise 0, w: 1 = sRGB for DLSS 5
    float4 _FB_Sharpen; // x: strength, 0 = off, y: exposure

    float4 Vert(uint id : SV_VertexID) : SV_POSITION
    {
        return GetFullScreenTriangleVertexPosition(id);
    }

    int2 Flipped(float4 position)
    {
        return int2(position.x, _FB_Size.y - position.y);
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

    // Near 1 a tiny change means a lot of light, and DLSS 5 dims thin lamps. So the upscaler's picture gradually takes over there.
    float3 LoadResult(int2 p)
    {
        float3 c = LOAD_TEXTURE2D(_FB_Dlss5, p).rgb;
        if (_FB_Size.w > 0.0)
            c = SRGBToLinear(max(c, 0.0));
        if (_FB_Size.z <= 0.0)
            return c;
        float3 upscaled = LOAD_TEXTURE2D(_FB_Color, p).rgb * _FB_Size.z;
        float weight, factor = Squeeze(upscaled, weight);
        return lerp(c / factor, upscaled, weight) / _FB_Size.z;
    }

    // Depth is raw, not linearised. Motion is unchanged: FrameBoostCamera passes the scale (-1, 1) along that turns it around.
    void FragInputs(float4 position : SV_POSITION, out float depth : SV_Target0, out float2 motion : SV_Target1, out float4 color : SV_Target2)
    {
        int2 p = Flipped(position);
        color = float4(LOAD_TEXTURE2D(_FB_Color, p).rgb, 1.0);
        depth = LOAD_TEXTURE2D(_FB_Depth, p).r;
        motion = LOAD_TEXTURE2D(_FB_Motion, p).rg;
    }

    float4 FragScale(float4 position : SV_POSITION) : SV_Target
    {
        return SAMPLE_TEXTURE2D_LOD(_FB_Color, sampler_LinearClamp, position.xy / _FB_Size.xy, 0);
    }

    float4 FragDlss5(float4 position : SV_POSITION) : SV_Target
    {
        float3 c = LOAD_TEXTURE2D(_FB_Color, int2(position.xy)).rgb;
        float weight;
        if (_FB_Size.z > 0.0)
        {
            c *= _FB_Size.z;
            c *= Squeeze(c, weight);
        }
        return float4(_FB_Size.w > 0.0 ? LinearToSRGB(max(c, 0.0)) : c, 1.0);
    }

    // AMD's sharpening (RCAS) from the file that URP uses too. Like FSR 3.1, it works on the colour times the exposure.
    #define A_GPU 1
    #define A_HLSL 1
    #define FSR_RCAS_F 1
    #include "Packages/com.unity.render-pipelines.core/Runtime/PostProcessing/Shaders/ffx/ffx_a.hlsl"
    #define APrxMedRcpF1 rcp // AMD's fast version makes the picture 0.3 % darker
    #include "Packages/com.unity.render-pipelines.core/Runtime/PostProcessing/Shaders/ffx/ffx_fsr1.hlsl"

    AF4 FsrRcasLoadF(ASU2 p)
    {
        return float4(LoadResult(p) * _FB_Sharpen.y, 1.0);
    }

    void FsrRcasInputF(inout AF1 r, inout AF1 g, inout AF1 b) {}

    float4 FragResult(float4 position : SV_POSITION) : SV_Target
    {
        int2 p = Flipped(position);
        float4 c = float4(LoadResult(p), 1.0);
        if (_FB_Sharpen.x > 0.0)
        {
            FsrRcasF(c.r, c.g, c.b, p, asuint(float4(_FB_Sharpen.x, 0.0, 0.0, 0.0)));
            c.rgb /= _FB_Sharpen.y;
        }
        return c;
    }

    TEXTURE2D(_FB_Albedo);
    TEXTURE2D(_FB_SpecularAlbedo);
    TEXTURE2D(_FB_Normal);
    TEXTURE2D(_FB_Specular);

    void FragGuides(float4 position : SV_POSITION, out float4 albedo : SV_Target0, out float4 specularAlbedo : SV_Target1, out float4 normal : SV_Target2, out float hit : SV_Target3)
    {
        int2 p = Flipped(position);
        float4 colorMetallic = LOAD_TEXTURE2D(_FB_Albedo, p);
        albedo = float4(colorMetallic.rgb * (0.96 * (1.0 - colorMetallic.a)), 1.0);
        specularAlbedo = float4(LOAD_TEXTURE2D(_FB_SpecularAlbedo, p).rgb, 1.0);
        normal = LOAD_TEXTURE2D(_FB_Normal, p);
        hit = LOAD_TEXTURE2D(_FB_Specular, p).a;
    }

    TEXTURE2D(_FB_Ui);

    // Everything else that was drawn after the 3D picture (IMGUI, UI shaders that write no alpha) has no known opacity. It counts as solid.
    float4 FragUiAlpha(float4 position : SV_POSITION) : SV_Target
    {
        int2 p = int2(position.xy);
        float alpha = LOAD_TEXTURE2D(_FB_Ui, Flipped(position)).a;
        if (alpha == 0.0 && any(abs(LOAD_TEXTURE2D(_FB_Color, p).rgb - LOAD_TEXTURE2D(_FB_Dlss5, p).rgb) > 1.5 / 255.0))
            alpha = 1.0;
        return alpha;
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always

        Pass // 0: Inputs
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragInputs
            ENDHLSL
        }

        Pass // 1: Scale
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragScale
            ENDHLSL
        }

        Pass // 2: Dlss5
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragDlss5
            ENDHLSL
        }

        Pass // 3: Result
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragResult
            ENDHLSL
        }

        Pass // 4: Guides
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragGuides
            ENDHLSL
        }

        Pass // 5: UiAlpha
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragUiAlpha
            ENDHLSL
        }
    }
    Fallback Off
}
