// Copies pictures between URP and the plugin.
// Unity's textures are upside down compared to the screen, and the plugin wants the top row first. Flipped() turns them around.
// Don't move this file, it is loaded by its name.
Shader "Hidden/FrameBoost/Blit"
{
    HLSLINCLUDE
    #pragma target 4.5
    #pragma only_renderers d3d11 webgpu
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/GlobalSamplers.hlsl"

    TEXTURE2D(_FB_Color);
    TEXTURE2D_FLOAT(_FB_Depth);
    TEXTURE2D(_FB_Motion);
    TEXTURE2D(_FB_Dlss5);
    float4 _FB_Size; // xy: size of the target in pixels, z: exposure, only if DLSS 5 needs smaller highlights, w: 1 = sRGB for DLSS 5
    float4 _FB_Sharpen; // x: strength, 0 = off, y: exposure

    float4 Vert(uint id : SV_VertexID) : SV_POSITION
    {
        return GetFullScreenTriangleVertexPosition(id);
    }

    int2 Flipped(float4 position)
    {
        return int2(position.x, _FB_Size.y - position.y);
    }

    // DLSS 5 wants normal sRGB colors and nothing above 1. So everything up to 0.8 stays the same,
    // and brighter colors get squeezed into 0.8 to 1. Returns the factor. weight goes to 1 for very bright lamps.
    float Squeeze(float3 c, out float weight)
    {
        float m = max(c.r, max(c.g, c.b)), t = max(m - 0.8, 0.0);
        weight = t / (t + 0.2);
        return t > 0.0 ? (0.8 + 0.2 * weight) / m : 1.0;
    }

    #ifdef FB_MASK
    TEXTURE2D(_FB_Mask);
    float4 _FB_MaskJitter;

    // the mask has the size before upscaling, and its first row is the bottom
    float Masked(int2 p)
    {
        float2 uv = float2(p.x + 0.5, _FB_Size.y - p.y - 0.5) / _FB_Size.xy;
        float off = saturate(SAMPLE_TEXTURE2D_LOD(_FB_Mask, sampler_LinearClamp, uv + _FB_MaskJitter.xy, 0).r);
        return off > 0.999 ? 1.0 : off;
    }
    #endif

    // DLSS 5 makes thin lamps darker, so bright pixels use the picture of the upscaler instead.
    float3 LoadDlss5(int2 p)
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

    float3 LoadResult(int2 p)
    {
        float3 c = LoadDlss5(p);
        #ifdef FB_MASK
        c = lerp(c, LOAD_TEXTURE2D(_FB_Color, p).rgb, Masked(p));
        #endif
        return c;
    }

    // The depth stays as it is. The signs of the motion are fixed later, see FrameBoostCamera.WriteFrame.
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

    // AMD's sharpening (RCAS), the file comes with URP.
    #define A_GPU 1
    #define A_HLSL 1
    #define FSR_RCAS_F 1
    #include "Packages/com.unity.render-pipelines.core/Runtime/PostProcessing/Shaders/ffx/ffx_a.hlsl"
    #define APrxMedRcpF1 rcp // AMD's faster version makes the picture a bit darker
    #include "Packages/com.unity.render-pipelines.core/Runtime/PostProcessing/Shaders/ffx/ffx_fsr1.hlsl"

    AF4 FsrRcasLoadF(ASU2 p)
    {
        return float4(LoadResult(p) * _FB_Sharpen.y, 1.0);
    }

    void FsrRcasInputF(inout AF1 r, inout AF1 g, inout AF1 b) {}

    float4 Result(int2 p)
    {
        float4 c = float4(LoadResult(p), 1.0);
        if (_FB_Sharpen.x > 0.0)
        {
            FsrRcasF(c.r, c.g, c.b, p, asuint(float4(_FB_Sharpen.x, 0.0, 0.0, 0.0)));
            c.rgb /= _FB_Sharpen.y;
        }
        return c;
    }

    float4 FragResult(float4 position : SV_POSITION) : SV_Target { return Result(Flipped(position)); }
    float4 FragSharpen(float4 position : SV_POSITION) : SV_Target { return Result(int2(position.xy)); }

    TEXTURE2D(_FB_Albedo);
    TEXTURE2D(_FB_SpecularAlbedo);
    TEXTURE2D(_FB_Normal);
    TEXTURE2D(_FB_Specular);

    void FragGuides(float4 position : SV_POSITION, out float4 albedo : SV_Target0, out float4 specularAlbedo : SV_Target1, out float4 normal
        : SV_Target2, out float hit : SV_Target3)
    {
        int2 p = Flipped(position);
        float4 colorMetallic = LOAD_TEXTURE2D(_FB_Albedo, p);
        albedo = float4(colorMetallic.rgb * (0.96 * (1.0 - colorMetallic.a)), 1.0);
        specularAlbedo = float4(LOAD_TEXTURE2D(_FB_SpecularAlbedo, p).rgb, 1.0);
        normal = LOAD_TEXTURE2D(_FB_Normal, p);
        hit = LOAD_TEXTURE2D(_FB_Specular, p).a;
    }

    TEXTURE2D(_FB_Ui);

    // Some UI has no alpha. Then we only see that a pixel has changed, so it counts as solid.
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

        Pass // 0: Inputs, before the upscaler
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragInputs
            ENDHLSL
        }

        Pass // 1: Scale, if the upscaler fails
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragScale
            ENDHLSL
        }

        Pass // 2: Dlss5, the picture for DLSS 5
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragDlss5
            ENDHLSL
        }

        Pass // 3: Result, back to URP
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragResult
            #pragma multi_compile_local_fragment _ FB_MASK
            ENDHLSL
        }

        Pass // 4: Guides, for Ray Reconstruction
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragGuides
            ENDHLSL
        }

        Pass // 5: UiAlpha, for DLSS Frame Generation
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragUiAlpha
            ENDHLSL
        }

        Pass // 6: Sharpen, after STP on a web page
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragSharpen
            ENDHLSL
        }
    }
    Fallback Off
}
