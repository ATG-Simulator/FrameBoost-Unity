// Renders the masks, see FrameBoostMasks.cs. Loaded by name, don't move this file.
Shader "Hidden/FrameBoost/Mask"
{
    HLSLINCLUDE
    #pragma target 4.5
    #pragma only_renderers d3d11 webgpu
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

    float4 _FB_MaskRays;
    float _FB_MaskDlss5, _FB_MaskMirrored;
    float4x4 _FB_MaskMvp, _FB_MaskViewProj;
    float4 _FB_MaskLinear; // distance = 1 / (depth * x + y)
    Texture2D<float> _FB_MaskDepth;

    struct Off { float4 rays : SV_Target0; float dlss5 : SV_Target1; };

    struct FromMesh { float3 position : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };

    float4 VertObject(FromMesh v) : SV_POSITION
    {
        UNITY_SETUP_INSTANCE_ID(v);
        float4 c = mul(_FB_MaskViewProj, float4(TransformObjectToWorld(v.position), 1.0));
        c.y = -c.y;
        return c;
    }

    // only the visible part of the object, so holes in leaves stay unmasked
    Off FragObject(float4 at : SV_POSITION)
    {
        float seen = 1.0 / (_FB_MaskDepth[at.xy] * _FB_MaskLinear.x + _FB_MaskLinear.y);
        if (abs(at.w - seen) > at.w * 1e-3 + 1e-3)
            discard;
        Off o = { _FB_MaskRays, _FB_MaskDlss5 };
        return o;
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off ZTest Always ZWrite Off

        // Counts the volume's faces behind the pixel: +1 when leaving the volume, -1 when entering. The sum is 1 inside.
        // ZClip is off, otherwise distant faces would be missing.
        Pass // 0: Volume
        {
            ZClip False
            Blend One One
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Vert(float3 p : POSITION) : SV_POSITION { float4 c = mul(_FB_MaskMvp, float4(p, 1.0)); c.y = -c.y; return c; }
            Off Frag(float4 at : SV_POSITION, bool front : SV_IsFrontFace)
            {
                if (at.z >= _FB_MaskDepth[at.xy])
                    discard;
                float side = front != (_FB_MaskMirrored > 0.0) ? -1.0 : 1.0;
                Off o = { _FB_MaskRays * side, _FB_MaskDlss5 * side };
                return o;
            }
            ENDHLSL
        }

        Pass // 1: ObjectsMore
        {
            Blend One One
            BlendOp Max
            HLSLPROGRAM
            #pragma vertex VertObject
            #pragma fragment FragObject
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
            ENDHLSL
        }

        Pass // 2: ObjectsLess
        {
            Blend One One
            BlendOp Min
            HLSLPROGRAM
            #pragma vertex VertObject
            #pragma fragment FragObject
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
            ENDHLSL
        }

        Pass // 3: Floor, where two "Only Inside" masks overlap the value drops below 0
        {
            Blend One One
            BlendOp Max
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Vert(uint id : SV_VertexID) : SV_POSITION { return GetFullScreenTriangleVertexPosition(id); }
            Off Frag() { return (Off)0; }
            ENDHLSL
        }

        Pass // 4: Limit, for "Rays up to". 0 up to 80 % of the distance, 1 at the end
        {
            Blend One One
            BlendOp Max
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4x4 _FB_MaskToWorld;
            float4 _FB_MaskLimit; // xyz: camera, w: Rays up to
            float4 Vert(uint id : SV_VertexID) : SV_POSITION { return GetFullScreenTriangleVertexPosition(id); }
            Off Frag(float4 at : SV_POSITION)
            {
                float2 size;
                _FB_MaskDepth.GetDimensions(size.x, size.y);
                float4 p = mul(_FB_MaskToWorld, float4(at.xy / size * 2.0 - 1.0, _FB_MaskDepth[at.xy], 1.0));
                float off = saturate((distance(p.xyz / p.w, _FB_MaskLimit.xyz) / _FB_MaskLimit.w - 0.8) * 5.0);
                Off o = { float4(off.xxx, 0.0), 0.0 };
                return o;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
