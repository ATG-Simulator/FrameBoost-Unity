// Fills the places where a mask turns an effect off. Runs after the noise filter.
Shader "Hidden/FrameBoost/RayMix"
{
    HLSLINCLUDE
    #pragma target 5.0
    #pragma only_renderers d3d11 webgpu
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/EntityLighting.hlsl"
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/ImageBasedLighting.hlsl"
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

    Texture2D<float4> _FB_Mask, _FB_Normal, _FB_Emission, _FB_Raw;
    Texture2D<float> _FB_Depth, _FB_Occlusion; // _FB_Occlusion: URP's own, or white
    float4 _FB_MaskChannel, _FB_Value, _FB_Size;
    float4x4 _FB_ClipToWorld;
    float4 _FB_SHAr, _FB_SHAg, _FB_SHAb, _FB_SHBr, _FB_SHBg, _FB_SHBb, _FB_SHC;

    float4 Vert(uint id : SV_VertexID) : SV_POSITION { return GetFullScreenTriangleVertexPosition(id); }

    float Off(int2 p)
    {
        float off = saturate(dot(_FB_Mask[p], _FB_MaskChannel));
        if (off == 0.0 || _FB_Depth[p] == 0.0)
            discard;
        return off > 0.999 ? 1.0 : off;
    }
    float Occlusion(float2 at) { return _FB_Occlusion.SampleLevel(sampler_LinearClamp, at / _FB_Size.xy, 0.0); }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZTest Always ZWrite Off Cull Off
        // Alpha gets smaller too. URP uses it to mix our reflections with its own.
        Blend SrcAlpha OneMinusSrcAlpha, Zero OneMinusSrcAlpha

        Pass // 0: Value, always the same number
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Frag(float4 at : SV_POSITION) : SV_Target { return float4(_FB_Value.rgb * Occlusion(at.xy), Off(at.xy)); }
            ENDHLSL
        }

        Pass // 1: Sky, the ambient light
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Frag(float4 at : SV_POSITION) : SV_Target
            {
                float off = Off(at.xy);
                float3 n = normalize(_FB_Normal[at.xy].xyz);
                return float4(max(SHEvalLinearL0L1(n, _FB_SHAr, _FB_SHAg, _FB_SHAb) + SHEvalLinearL2(n, _FB_SHBr, _FB_SHBg, _FB_SHBb, _FB_SHC), 0.0) * Occlusion(at.xy), off);
            }
            ENDHLSL
        }

        Pass // 2: ShadowMap, URP's own shadows
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fragment _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            float4 Frag(float4 at : SV_POSITION) : SV_Target
            {
                float off = Off(at.xy);
                float4 p = mul(_FB_ClipToWorld, float4(at.xy / _FB_Size.xy * 2.0 - 1.0, _FB_Depth[at.xy], 1.0));
                p.xyz /= p.w;
                float lit = lerp(SampleMainLightRealtimeShadow(TransformWorldToShadowCoord(p.xyz, false), false), 1.0, GetMainLightShadowFade(p.xyz));
                return float4(lit.xxx, off);
            }
            ENDHLSL
        }

        Pass // 3: Raw, the rays without the noise filter
        {
            Blend SrcAlpha OneMinusSrcAlpha, Zero One
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Frag(float4 at : SV_POSITION) : SV_Target { return float4(_FB_Raw[at.xy].rgb, Off(at.xy)); }
            ENDHLSL
        }

        // The last two passes are for the light cookies. _FB_Value: x: 1 = in alpha, y: 1 = in red, z: mip level
        Pass // 4: flat cookies
        {
            Blend One Zero
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            Texture2D _FB_CookieMap;
            float4 Frag(float4 at : SV_POSITION) : SV_Target
            {
                float4 c = _FB_CookieMap.SampleLevel(sampler_LinearClamp, at.xy / 256.0, _FB_Value.z);
                return float4(_FB_Value.x > 0.0 ? c.aaa : _FB_Value.y > 0.0 ? c.rrr : c.rgb, 1.0);
            }
            ENDHLSL
        }

        Pass // 5: cube cookies
        {
            Blend One Zero
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl"
            TextureCube _FB_CookieCube;
            float4 Frag(float4 at : SV_POSITION) : SV_Target
            {
                float4 c = _FB_CookieCube.SampleLevel(sampler_LinearClamp, UnpackNormalOctQuadEncode(at.xy / 256.0 * 2.0 - 1.0), _FB_Value.z);
                return float4(_FB_Value.x > 0.0 ? c.aaa : _FB_Value.y > 0.0 ? c.rrr : c.rgb, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
