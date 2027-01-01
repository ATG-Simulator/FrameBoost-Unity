Shader "Hidden/FrameBoost/RayCompose"
{
    Properties
    {
        [HideInInspector] _FB_From("", Float) = 1
        [HideInInspector] _FB_To("", Float) = 0
    }
    SubShader
    {
        ZTest Always ZWrite Off Cull Off
        Blend [_FB_From] [_FB_To], One [_FB_To] // replaces URP's image, only masks blend the two
        Pass
        {
            Name "Compose"
            HLSLPROGRAM
            #pragma only_renderers d3d11 webgpu
            #pragma target 5.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local _ FB_MASK
            Texture2D<float4> _FB_Mask;
            Texture2D<float4> _FB_Albedo, _FB_Normal, _FB_Emission, _FB_Diffuse, _FB_Specular, _FB_SpecularAlbedo;
            float4 _FB_FogColor, _FB_FogParams; // x: 1 = linear, 2 = exp, 3 = exp2, y: density, z: start, w: end

            float4 Vert(uint id : SV_VertexID) : SV_Position { return float4(id == 1 ? 3 : -1, id == 2 ? 3 : -1, 0.5, 1); }

            float4 Frag(float4 at : SV_Position) : SV_Target
            {
                int2 p = at.xy;
                float4 emission = _FB_Emission[p], albedo = _FB_Albedo[p];
                if (emission.w <= 0)
                    discard;
                float3 c = _FB_Diffuse[p].rgb * albedo.rgb * (0.96 * (1 - albedo.a)) + _FB_Specular[p].rgb * _FB_SpecularAlbedo[p].rgb + emission.rgb;
                float d = emission.w, fog = 1;
                if (_FB_FogParams.x == 1) fog = saturate((_FB_FogParams.w - d) / max(_FB_FogParams.w - _FB_FogParams.z, 1e-4));
                else if (_FB_FogParams.x == 2) fog = exp(-_FB_FogParams.y * d);
                else if (_FB_FogParams.x == 3) fog = exp(-_FB_FogParams.y * d * _FB_FogParams.y * d);
                float on = 1;
                #ifdef FB_MASK
                on = 1 - saturate(_FB_Mask[p].y);
                #endif
                return float4(lerp(_FB_FogColor.rgb, c, fog), on);
            }
            ENDHLSL
        }
    }
}
