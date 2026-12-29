// The property names are those of URP's Lit shader, so a renderer's MaterialPropertyBlock works too.
Shader "Hidden/FrameBoost/RayHit"
{
    Properties
    {
        _BaseMap("", 2D) = "white" {}
        _BaseColor("", Color) = (1, 1, 1, 1)
        _BumpMap("", 2D) = "bump" {}
        _BumpScale("", Float) = 1
        _MetallicGlossMap("", 2D) = "white" {}
        _SpecGlossMap("", 2D) = "white" {}
        _SpecColor("", Color) = (0, 0, 0, 0)
        _Metallic("", Float) = 0
        _Smoothness("", Float) = 0.5
        _EmissionMap("", 2D) = "white" {}
        [HDR] _EmissionColor("", Color) = (0, 0, 0, 0)
        _Cutoff("", Float) = 0.5
        _FB_Maps("", Vector) = (0, 0, 0, 0)
        _FB_Kind("", Vector) = (0, 0, 0, 0)

        _FB_Control0("", 2D) = "black" {}
        _FB_Control1("", 2D) = "black" {}
        _FB_Layer0("", 2D) = "white" {}
        _FB_Layer1("", 2D) = "white" {}
        _FB_Layer2("", 2D) = "white" {}
        _FB_Layer3("", 2D) = "white" {}
        _FB_Layer4("", 2D) = "white" {}
        _FB_Layer5("", 2D) = "white" {}
        _FB_Layer6("", 2D) = "white" {}
        _FB_Layer7("", 2D) = "white" {}
        _FB_LayerNormal0("", 2D) = "bump" {}
        _FB_LayerNormal1("", 2D) = "bump" {}
        _FB_LayerNormal2("", 2D) = "bump" {}
        _FB_LayerNormal3("", 2D) = "bump" {}
        _FB_LayerNormal4("", 2D) = "bump" {}
        _FB_LayerNormal5("", 2D) = "bump" {}
        _FB_LayerNormal6("", 2D) = "bump" {}
        _FB_LayerNormal7("", 2D) = "bump" {}
    }
    SubShader
    {
        Pass
        {
            Name "FrameBoostRays"
            HLSLPROGRAM
            #pragma only_renderers d3d11
            #pragma raytracing surface_shader
            #pragma multi_compile_local _ FB_TERRAIN
            #include "UnityRayTracingMeshUtils.cginc"
            #include "FrameBoostRays.hlsl"

            Texture2D _BaseMap, _BumpMap, _MetallicGlossMap, _SpecGlossMap, _EmissionMap;
            SamplerState sampler_BaseMap;
            cbuffer UnityPerMaterial
            {
            float4 _BaseMap_ST, _BaseColor, _SpecColor, _EmissionColor;
            float4 _FB_Maps; // 1 where a map is used: normal, metallic or specular, emission; w: 1 = smoothness comes from the base map's alpha, -1 = the base map was drawn by FrameBoostRayMaterial.cs
            float4 _FB_Kind; // x: unlit, y: specular workflow, z: see-through: 1 = mixed, 2 = added, 3 = multiplied, 4 and 5 = 1 and 2 with the colour already multiplied, w: colours of the vertices count
            float _BumpScale, _Metallic, _Smoothness, _Cutoff;
            float4 _FB_LayerST[8], _FB_LayerColor[8], _FB_LayerValues[8]; // values: metallic, smoothness, where it comes from, strength of the normal map
            float _FB_LayerCount;
            }

            struct Corner { float3 position, normal; float4 tangent; float2 uv; };

            Corner Fetch(uint i)
            {
                Corner c;
                c.position = UnityRayTracingFetchVertexAttribute3(i, kVertexAttributePosition);
                c.normal = UnityRayTracingFetchVertexAttribute3(i, kVertexAttributeNormal);
                c.tangent = UnityRayTracingFetchVertexAttribute4(i, kVertexAttributeTangent);
                c.uv = UnityRayTracingFetchVertexAttribute2(i, kVertexAttributeTexCoord0);
                return c;
            }

            float4 VertexColor(uint3 index, float3 w)
            {
                if (_FB_Kind.w == 0)
                    return 1;
                return UnityRayTracingFetchVertexAttribute4(index.x, kVertexAttributeColor) * w.x + UnityRayTracingFetchVertexAttribute4(index.y, kVertexAttributeColor) * w.y +
                       UnityRayTracingFetchVertexAttribute4(index.z, kVertexAttributeColor) * w.z;
            }

            float Cover(float4 c)
            {
                return saturate(_FB_Kind.z == 2 || _FB_Kind.z == 5 ? max(c.r, max(c.g, c.b)) * (_FB_Kind.z == 2 ? c.a : 1) : _FB_Kind.z == 3 ? 1 - dot(c.rgb, 1 / 3.0) : c.a);
            }

            [shader("anyhit")]
            void CutOut(inout Payload p, BuiltInTriangleIntersectionAttributes hit)
            {
                uint3 index = UnityRayTracingFetchTriangleIndices(PrimitiveIndex());
                float3 w = float3(1 - hit.barycentrics.x - hit.barycentrics.y, hit.barycentrics);
                float2 uv = UnityRayTracingFetchVertexAttribute2(index.x, kVertexAttributeTexCoord0) * w.x +
                            UnityRayTracingFetchVertexAttribute2(index.y, kVertexAttributeTexCoord0) * w.y +
                            UnityRayTracingFetchVertexAttribute2(index.z, kVertexAttributeTexCoord0) * w.z;
                float4 c = _BaseMap.SampleLevel(sampler_BaseMap, uv * _BaseMap_ST.xy + _BaseMap_ST.zw, 0) * _BaseColor * VertexColor(index, w);
                // A see-through surface stops the share of rays that it covers, so the average of many rays is right.
                float limit = _FB_Kind.z > 0 ? frac(RayTMin() / RANDOM_TO_TMIN + Hash(PrimitiveIndex() + Hash(InstanceIndex())) * 2.3283064365e-10) : _Cutoff;
                if ((_FB_Kind.z > 0 ? Cover(c) : c.a) <= limit)
                    IgnoreHit();
            }

        #ifdef FB_TERRAIN
            Texture2D _FB_Control0, _FB_Control1, _FB_Layer0, _FB_Layer1, _FB_Layer2, _FB_Layer3, _FB_Layer4, _FB_Layer5, _FB_Layer6, _FB_Layer7;
            Texture2D _FB_LayerNormal0, _FB_LayerNormal1, _FB_LayerNormal2, _FB_LayerNormal3, _FB_LayerNormal4, _FB_LayerNormal5, _FB_LayerNormal6, _FB_LayerNormal7;
            SamplerState sampler_FB_Control0;

            // Like URP's TerrainLitPasses.hlsl, but without mask maps and without blending by height or density.
            void Terrain(inout Payload p, float3 position, float2 uv, float3 normal, float3 geo, float cone)
            {
                float total = 0;
                float2 size;
                _FB_Control0.GetDimensions(size.x, size.y);
                float2 at = (uv * (size - 1) + 0.5) / size;
                float4 weights[2] = { _FB_Control0.SampleLevel(sampler_FB_Control0, at, 0), _FB_Control1.SampleLevel(sampler_FB_Control0, at, 0) };
                float3 color = 0, bump = 0;
                float metallic = 0, smoothness = 0;
                #define LAYER(i) { float weight = i < _FB_LayerCount ? weights[i / 4][i % 4] : 0; if (weight > 0.002) { \
                    float4 st = _FB_LayerST[i], values = _FB_LayerValues[i]; \
                    _FB_Layer##i.GetDimensions(size.x, size.y); \
                    float mip = max(0, log2(max(cone * max(size.x * st.x, size.y * st.y), 1e-10))); \
                    float2 to = position.xz * st.xy + st.zw; \
                    float4 c = _FB_Layer##i.SampleLevel(sampler_BaseMap, to, mip), n = _FB_LayerNormal##i.SampleLevel(sampler_BaseMap, to, mip); \
                    n.xy = (float2(n.r * n.a, n.g) * 2 - 1); \
                    color += weight * c.rgb * _FB_LayerColor[i].rgb; \
                    bump += weight * float3(n.xy * values.w, sqrt(saturate(1 - dot(n.xy, n.xy)))); \
                    metallic += weight * values.x; \
                    smoothness += weight * (values.z < 0.5 ? c.a * values.y : values.z < 1.5 ? c.a : values.y); \
                    total += weight; } }
                LAYER(0) LAYER(1) LAYER(2) LAYER(3) LAYER(4) LAYER(5) LAYER(6) LAYER(7)
                if (total == 0)
                {
                    color = 0.5;
                    bump = float3(0, 0, 1);
                    total = 1;
                }
                float3 t = normalize(float3(1, 0, 0) - normal * normal.x);
                normal = normalize((t * bump.x + cross(t, normal) * bump.y + normal * bump.z) / total);
                p.albedoMetal = PackUnorm4(float4(sqrt(saturate(color / total)), metallic / total));
                p.normal = PackDirection(normal);
                p.geoNormal = PackDirection(geo);
                p.smoothness = saturate(smoothness / total) - 2;
                p.emission = 0;
            }
        #endif

            [shader("closesthit")]
            void Surface(inout Payload p, BuiltInTriangleIntersectionAttributes hit)
            {
                uint3 index = UnityRayTracingFetchTriangleIndices(PrimitiveIndex());
                Corner a = Fetch(index.x), b = Fetch(index.y), c = Fetch(index.z);
                float3 w = float3(1 - hit.barycentrics.x - hit.barycentrics.y, hit.barycentrics);
                float3x3 toWorld = (float3x3)ObjectToWorld3x4();
                float3 ab = mul(toWorld, b.position - a.position), ac = mul(toWorld, c.position - a.position);
                float3 geo = cross(ab, ac);
                float area = length(geo);
                geo /= max(area, 1e-20);
                if (dot(geo, WorldRayDirection()) > 0)
                    geo = -geo;
                float rayLength = length(WorldRayDirection());
                float cone = max(rayLength - 1, 0) * rayLength / max(abs(dot(geo, WorldRayDirection())), 0.05 * rayLength);
                p.t = RayTCurrent() * rayLength;

            #ifdef FB_TERRAIN
                Terrain(p, a.position * w.x + b.position * w.y + c.position * w.z, a.uv * w.x + b.uv * w.y + c.uv * w.z, normalize(a.normal * w.x + b.normal * w.y + c.normal * w.z), geo, cone);
                return;
            #endif

                float2 uv = (a.uv * w.x + b.uv * w.y + c.uv * w.z) * _BaseMap_ST.xy + _BaseMap_ST.zw;
                float2 e0 = (b.uv - a.uv) * _BaseMap_ST.xy, e1 = (c.uv - a.uv) * _BaseMap_ST.xy, size;
                _BaseMap.GetDimensions(size.x, size.y);
                float density = abs(e0.x * e1.y - e0.y * e1.x) / max(area, 1e-20);
                // Pictures from FrameBoostRayMaterial.cs use one mip level finer, because the original shader has already filtered them once.
                float mip = max(0, 0.5 * log2(max(density * cone * cone * size.x * size.y, 1e-20)) - (_FB_Maps.w < 0 ? 1 : 0));

                float3 normal = a.normal * w.x + b.normal * w.y + c.normal * w.z;
                normal = normalize(mul(normal, (float3x3)WorldToObject3x4()));
                if (_FB_Maps.x > 0)
                {
                    float4 tangent = a.tangent * w.x + b.tangent * w.y + c.tangent * w.z;
                    float3 t = normalize(mul(toWorld, tangent.xyz));
                    float3 bt = cross(normal, t) * tangent.w * (determinant(toWorld) < 0 ? -1 : 1);
                    float4 packed = _BumpMap.SampleLevel(sampler_BaseMap, uv, mip);
                    float2 xy = (float2(packed.r * packed.a, packed.g) * 2 - 1) * _BumpScale; // both of Unity's normal map formats
                    normal = normalize(t * xy.x + bt * xy.y + normal * sqrt(saturate(1 - dot(xy, xy))));
                }
                if (HitKind() == HIT_KIND_TRIANGLE_BACK_FACE)
                    normal = -normal;

                float4 base = _BaseMap.SampleLevel(sampler_BaseMap, uv, mip) * _BaseColor * VertexColor(index, w);
                float metallic = _Metallic, smoothness = _Smoothness;
                if (_FB_Kind.y > 0)
                {
                    float4 spec = _FB_Maps.y > 0 ? _SpecGlossMap.SampleLevel(sampler_BaseMap, uv, mip) : float4(_SpecColor.rgb, 1);
                    smoothness *= _FB_Maps.w > 0 ? base.a : spec.a;
                    // The rays only know metallic, so convert the specular colour to it.
                    metallic = saturate((max(spec.r, max(spec.g, spec.b)) - 0.04) / 0.96);
                    base.rgb = lerp(base.rgb, spec.rgb, metallic);
                }
                else
                {
                    float4 gloss = _FB_Maps.y > 0 ? _MetallicGlossMap.SampleLevel(sampler_BaseMap, uv, mip) : float4(_Metallic, 0, 0, 1);
                    metallic = gloss.r;
                    smoothness *= _FB_Maps.w > 0 ? base.a : gloss.a;
                }
                float3 emission = _EmissionColor.rgb;
                if (_FB_Maps.z > 0)
                    emission *= _EmissionMap.SampleLevel(sampler_BaseMap, uv, mip).rgb;
                if (_FB_Kind.x > 0)
                {
                    emission = _FB_Kind.z == 3 ? 0 : _FB_Kind.z >= 2 ? base.rgb * (_FB_Kind.z == 2 ? base.a : 1) / max(Cover(base), 1e-4) : base.rgb;
                    base.rgb = 0;
                    metallic = smoothness = 0;
                }
                p.albedoMetal = PackUnorm4(float4(sqrt(saturate(base.rgb)), metallic));
                p.normal = PackDirection(normal);
                p.geoNormal = PackDirection(geo);
                p.smoothness = saturate(smoothness);
                p.emission = emission;
            }
            ENDHLSL
        }
    }
}
