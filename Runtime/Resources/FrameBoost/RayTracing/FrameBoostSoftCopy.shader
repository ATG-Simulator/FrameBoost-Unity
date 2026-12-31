// Copies a texture into one layer of a bigger texture, see SoftPictures in FrameBoostSoftScene.cs.
Shader "Hidden/FrameBoost/SoftCopy"
{
    SubShader
    {
        Pass
        {
            Cull Off
            ZTest Always
            ZWrite Off
            HLSLPROGRAM
            #pragma only_renderers webgpu
            #pragma vertex Triangle
            #pragma fragment Copy

            Texture2D _FB_From;
            SamplerState sampler_FB_From;
            float4 _FB_Set; // x: 1 / size, y: mip level, z: 1 = move the numbers from -1..1 to 0..1

            float4 Triangle(uint i : SV_VertexID) : SV_Position { return float4(float2(i & 1, i >> 1) * 4 - 1, 0.5, 1); }

            float4 Copy(float4 at : SV_Position) : SV_Target
            {
                float4 c = _FB_From.SampleLevel(sampler_FB_From, at.xy * _FB_Set.x, _FB_Set.y);
                return _FB_Set.z > 0 ? float4(c.rgb * 0.5 + 0.5, c.a) : c;
            }
            ENDHLSL
        }
    }
}
