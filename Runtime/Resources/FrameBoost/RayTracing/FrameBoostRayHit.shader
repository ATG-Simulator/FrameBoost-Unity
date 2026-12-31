// Runs when a ray hits something and tells the ray what is there.
// The properties have the same names as in URP's Lit, so a MaterialPropertyBlock works here too.
Shader "Hidden/FrameBoost/RayHit"
{
    Properties
    {
        _BaseMap("", 2D) = "white" {}
        _BaseColor("", Color) = (1, 1, 1, 1)
        _BumpMap("", 2D) = "bump" {}
        _BumpScale("", Float) = 1
        _OcclusionMap("", 2D) = "white" {}
        _OcclusionStrength("", Float) = 1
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
        _FB_More("", Vector) = (0, 0, 0, 0)
        _DetailMask("", 2D) = "white" {}
        _DetailAlbedoMap("", 2D) = "linearGrey" {}
        _DetailNormalMap("", 2D) = "bump" {}
        _ParallaxMap("", 2D) = "black" {}
        _FB_Detail("", Vector) = (0, 0, 0, 0)
        _Ior("", Float) = 1.5
        _Thin("", Float) = 1
        _ATDistance("", Float) = 0.1
        _Caustics("", Float) = 0
        _ClearCoatMap("", 2D) = "white" {}
        _ClearCoatMask("", Float) = 0
        _ClearCoatSmoothness("", Float) = 1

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
            #pragma multi_compile_local _ FB_TERRAIN FB_DETAIL FB_GLASS
            #pragma multi_compile_local _ FB_COAT
            #include "UnityRayTracingMeshUtils.cginc"
            #include "FrameBoostRays.hlsl"

            Texture2D _BaseMap, _BumpMap, _MetallicGlossMap, _SpecGlossMap, _EmissionMap, _OcclusionMap;
            SamplerState sampler_BaseMap, sampler_BumpMap, sampler_MetallicGlossMap, sampler_SpecGlossMap, sampler_EmissionMap, sampler_OcclusionMap;
            cbuffer UnityPerMaterial
            {
            float4 _BaseMap_ST, _BaseColor, _SpecColor, _EmissionColor;
            float4 _FB_Maps; // x: normal map, y: metallic map, z: emission map, 1 = yes, 2 = made by FrameBoostRayMaterial.cs
            // w: 1 = smoothness is in the alpha of the base map, -1 = base map made by FrameBoostRayMaterial.cs
            float4 _FB_Kind; // x: unlit, y: specular workflow, w: use vertex colors
            // z: see-through, 1 = mixed, 2 = added, 3 = multiplied, 4 and 5 = like 1 and 2, but the alpha is in the color already
            float4 _FB_More; // x: has an occlusion map, y: switches from FrameBoostRays.hlsl, z: only the back is drawn
            float _BumpScale, _Metallic, _Smoothness, _Cutoff, _OcclusionStrength;
            // values: metallic, smoothness, where the smoothness comes from, strength of the normal map
            float4 _FB_LayerST[8], _FB_LayerColor[8], _FB_LayerValues[8];
            float _FB_LayerCount;
            float4 _DetailAlbedoMap_ST, _FB_Detail; // x: has a detail map, y: strength of its color, z: strength of its normals, w: _Parallax
            float _Ior, _Thin, _ATDistance, _Caustics;
            float _ClearCoatMask, _ClearCoatSmoothness;
            }

            #ifdef FB_COAT
            Texture2D _ClearCoatMap;
            SamplerState sampler_ClearCoatMap;
            #endif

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

            // some meshes have no normals or tangents
            void Complete(inout Corner a, inout Corner b, inout Corner c)
            {
                float3 p0 = b.position - a.position, p1 = c.position - a.position;
                if (!UnityRayTracingHasVertexAttribute(kVertexAttributeNormal) || all(a.normal == 0))
                    a.normal = b.normal = c.normal = cross(p0, p1);
                if (!UnityRayTracingHasVertexAttribute(kVertexAttributeTangent) || all(a.tangent.xyz == 0))
                {
                    float2 u0 = b.uv - a.uv, u1 = c.uv - a.uv;
                    float turn = u0.x * u1.y - u0.y * u1.x < 0 ? -1 : 1;
                    float3 t = (p0 * u1.y - p1 * u0.y) * turn, up = (p1 * u0.x - p0 * u1.x) * turn;
                    if (all(t == 0))
                        t = p0;
                    a.tangent = b.tangent = c.tangent = float4(t, dot(cross(a.normal, t), up) < 0 ? -1 : 1);
                }
            }

            // area = how much of the texture the ray covers, so it picks the right mip level
            float4 Read(Texture2D map, SamplerState how, float2 uv, float area)
            {
                float2 size;
                map.GetDimensions(size.x, size.y);
                return map.SampleLevel(how, uv, max(0, 0.5 * log2(max(area * size.x * size.y, 1e-20))));
            }

            // works with both formats of Unity's normal maps
            float3 MapNormal(float4 packed, float scale)
            {
                float2 xy = float2(packed.r * packed.a, packed.g) * 2 - 1;
                return float3(xy * scale, max(sqrt(1 - saturate(dot(xy, xy))), 1e-6));
            }

            float4 VertexColor(uint3 index, float3 w)
            {
                if (_FB_Kind.w == 0)
                    return 1;
                return UnityRayTracingFetchVertexAttribute4(index.x, kVertexAttributeColor) * w.x
                    + UnityRayTracingFetchVertexAttribute4(index.y, kVertexAttributeColor) * w.y +
                       UnityRayTracingFetchVertexAttribute4(index.z, kVertexAttributeColor) * w.z;
            }

            float Cover(float4 c)
            {
                return saturate(_FB_Kind.z == 2 || _FB_Kind.z == 5 ? max(c.r, max(c.g, c.b)) * (_FB_Kind.z == 2 ? c.a : 1) : _FB_Kind.z == 3
                    ? 1 - dot(c.rgb, 1 / 3.0) : c.a);
            }

            [shader("anyhit")]
            void CutOut(inout Payload p, BuiltInTriangleIntersectionAttributes hit)
            {
                uint3 index = UnityRayTracingFetchTriangleIndices(PrimitiveIndex());
                float3 w = float3(1 - hit.barycentrics.x - hit.barycentrics.y, hit.barycentrics);
                float2 uv = UnityRayTracingFetchVertexAttribute2(index.x, kVertexAttributeTexCoord0) * w.x +
                            UnityRayTracingFetchVertexAttribute2(index.y, kVertexAttributeTexCoord0) * w.y +
                            UnityRayTracingFetchVertexAttribute2(index.z, kVertexAttributeTexCoord0) * w.z;
                float4 c = _BaseMap.SampleLevel(sampler_BaseMap, uv * _BaseMap_ST.xy + _BaseMap_ST.zw, 0);
                c.a = _FB_Maps.w > 0 ? 1 : _FB_Maps.y > 1 ? 1 - c.a : c.a; // 2 = the smoothness is in here, it comes from FrameBoostRayMaterial.cs
                c *= _BaseColor * VertexColor(index, w);
                // A see-through surface only stops some of the rays. On average that looks right.
                float limit = _FB_Kind.z > 0 ? frac(RayTMin() / RANDOM_TO_TMIN + Hash(PrimitiveIndex() + Hash(InstanceIndex())) * 2.3283064365e-10) : _Cutoff;
                if ((_FB_Kind.z > 0 ? Cover(c) : c.a) <= limit)
                    IgnoreHit();
            }

        #ifdef FB_TERRAIN
            Texture2D _FB_Control0, _FB_Control1, _FB_Layer0, _FB_Layer1, _FB_Layer2, _FB_Layer3, _FB_Layer4, _FB_Layer5, _FB_Layer6, _FB_Layer7;
            Texture2D _FB_LayerNormal0, _FB_LayerNormal1, _FB_LayerNormal2, _FB_LayerNormal3, _FB_LayerNormal4, _FB_LayerNormal5,
                _FB_LayerNormal6, _FB_LayerNormal7;
            SamplerState sampler_FB_Control0;

            // Like URP's terrain shader, but without mask maps and without blending by height.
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
                p.more = PackMore(0, 1, 0, 0);
            }
        #endif

        #ifdef FB_DETAIL
            // Same as DetailMap.hlsl and ParallaxMap.hlsl in URP.
            Texture2D _DetailMask, _DetailAlbedoMap, _DetailNormalMap, _ParallaxMap;
            SamplerState sampler_DetailMask, sampler_DetailAlbedoMap, sampler_DetailNormalMap, sampler_ParallaxMap;

            // URP does this at the corners of the triangle, so we do the same.
            float3 ViewAt(Corner c)
            {
                float3x3 toWorld = (float3x3)ObjectToWorld3x4();
                float3 n = normalize(mul(c.normal, (float3x3)WorldToObject3x4())), t = normalize(mul(toWorld, c.tangent.xyz));
                float3 view = normalize(WorldRayOrigin() - mul(ObjectToWorld3x4(), float4(c.position, 1)));
                return float3(dot(t, view), dot(cross(n, t) * c.tangent.w * (determinant(toWorld) < 0 ? -1 : 1), view), dot(n, view));
            }

            float2 ParallaxOffset(float2 uv, float area, float3 view)
            {
                float height = Read(_ParallaxMap, sampler_ParallaxMap, uv, area).g * _FB_Detail.w - _FB_Detail.w / 2;
                return height * (view.xy / (view.z + 0.42));
            }

            float3 DetailNormal(float3 normal, float2 uv, float area, float mask)
            {
                float3 n = normalize(MapNormal(Read(_DetailNormalMap, sampler_DetailNormalMap, uv, area), _FB_Detail.z));
                float3 t = normal + float3(0, 0, 1), u = n * float3(-1, -1, 1);
                return lerp(normal, t / t.z * dot(t, u) - u, mask);
            }
        #endif

            [shader("closesthit")]
            void Surface(inout Payload p, BuiltInTriangleIntersectionAttributes hit)
            {
                uint3 index = UnityRayTracingFetchTriangleIndices(PrimitiveIndex());
                Corner a = Fetch(index.x), b = Fetch(index.y), c = Fetch(index.z);
                Complete(a, b, c);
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
                Terrain(p, a.position * w.x + b.position * w.y + c.position * w.z, a.uv * w.x + b.uv * w.y + c.uv * w.z,
                    normalize(a.normal * w.x + b.normal * w.y + c.normal * w.z), geo, cone);
                return;
            #endif

                float2 uv = (a.uv * w.x + b.uv * w.y + c.uv * w.z) * _BaseMap_ST.xy + _BaseMap_ST.zw;
                float2 e0 = (b.uv - a.uv) * _BaseMap_ST.xy, e1 = (c.uv - a.uv) * _BaseMap_ST.xy;
                // Pictures from FrameBoostRayMaterial.cs are a bit soft already, so take a sharper mip level.
                float covered = abs(e0.x * e1.y - e0.y * e1.x) / max(area, 1e-20) * cone * cone * (_FB_Maps.w < 0 ? 0.25 : 1);

                float3 normal = normalize(mul(a.normal * w.x + b.normal * w.y + c.normal * w.z, (float3x3)WorldToObject3x4()));
                float4 tangent = a.tangent * w.x + b.tangent * w.y + c.tangent * w.z;
                float3 t = normalize(mul(toWorld, tangent.xyz)), bt = cross(normal, t) * tangent.w * (determinant(toWorld) < 0 ? -1 : 1), n = float3(0, 0, 1);
                float metallic = _Metallic, smoothness = _Smoothness, occlusion = 1;
                #ifdef FB_DETAIL
                if (_FB_Detail.w != 0)
                    uv += ParallaxOffset(uv, covered, normalize(ViewAt(a) * w.x + ViewAt(b) * w.y + ViewAt(c) * w.z));
                #endif
                if (_FB_Maps.x > 1)
                {
                    float4 drawn = Read(_BumpMap, sampler_BumpMap, uv, covered);
                    n = float3(drawn.xy, -drawn.z);
                    smoothness = drawn.a;
                }
                else if (_FB_Maps.x > 0)
                    n = MapNormal(Read(_BumpMap, sampler_BumpMap, uv, covered), _BumpScale);
                #ifdef FB_DETAIL
                float3 detail = 1;
                if (_FB_Detail.x > 0)
                {
                    float2 at = uv * _DetailAlbedoMap_ST.xy + _DetailAlbedoMap_ST.zw;
                    float smaller = covered * abs(_DetailAlbedoMap_ST.x * _DetailAlbedoMap_ST.y), mask = Read(_DetailMask, sampler_DetailMask, uv, covered).a;
                    detail = lerp(1, 2 * Read(_DetailAlbedoMap, sampler_DetailAlbedoMap, at, smaller).rgb * _FB_Detail.y - _FB_Detail.y + 1, mask);
                    n = DetailNormal(n, at, smaller, mask);
                }
                #endif
                normal = normalize(t * n.x + bt * n.y + normal * n.z);
                if ((HitKind() == HIT_KIND_TRIANGLE_BACK_FACE) != (_FB_More.z > 0))
                    normal = -normal;

                float4 base = Read(_BaseMap, sampler_BaseMap, uv, covered);
                float alpha = base.a;
                if (_FB_Maps.y > 1)
                    base.a = 1 - base.a;
                base *= _BaseColor * VertexColor(index, w);
                #ifdef FB_DETAIL
                base.rgb *= detail;
                #endif
                #ifdef FB_GLASS
                // see ReadGlass in FrameBoostRays.raytrace
                p.albedoMetal = PackUnorm4(float4(sqrt(saturate(base.rgb)), _Thin > 0 ? 1 : 0));
                p.normal = PackDirection(normal);
                p.geoNormal = PackDirection(geo);
                p.smoothness = (_Thin <= 0 && HitKind() == HIT_KIND_TRIANGLE_BACK_FACE ? 20 : 10) + clamp(_Ior, 1, 5);
                p.more = asuint(float3(_ATDistance, saturate(_Smoothness), _Caustics));
                return;
                #endif
                bool specular = _FB_Kind.y > 0;
                float3 f0 = 0;
                if (_FB_Maps.y > 1)
                {
                    // URP has a color here in one mode and only one number in the other
                    float4 drawn = Read(_MetallicGlossMap, sampler_MetallicGlossMap, uv, covered);
                    f0 = drawn.rgb;
                    specular = drawn.g + drawn.b > 0;
                    metallic = (drawn.r - 0.04) / 0.96;
                    occlusion = drawn.a;
                }
                else if (specular)
                {
                    float4 spec = _FB_Maps.y > 0 ? Read(_SpecGlossMap, sampler_SpecGlossMap, uv, covered) : float4(_SpecColor.rgb, 1);
                    f0 = spec.rgb;
                    smoothness *= _FB_Maps.w > 0 ? alpha : spec.a;
                }
                else
                {
                    float4 gloss = _FB_Maps.y > 0 ? Read(_MetallicGlossMap, sampler_MetallicGlossMap, uv, covered) : float4(_Metallic, 0, 0, 1);
                    metallic = gloss.r;
                    smoothness *= _FB_Maps.w > 0 ? alpha : gloss.a;
                }
                if (_FB_More.x > 0)
                    occlusion = lerp(1, Read(_OcclusionMap, sampler_OcclusionMap, uv, covered).g, _OcclusionStrength);
                uint flags = (uint)_FB_More.y;
                float3 emission = _EmissionColor.rgb;
                if (_FB_Maps.z > 0)
                    emission *= Read(_EmissionMap, sampler_EmissionMap, uv, covered).rgb;
                if (_FB_Kind.x > 0)
                {
                    emission = _FB_Kind.z == 3 ? 0 : _FB_Kind.z >= 2 ? base.rgb * (_FB_Kind.z == 2 ? base.a : 1) / max(Cover(base), 1e-4) : base.rgb;
                    base.rgb = f0 = 0;
                    smoothness = 0;
                    specular = true; // reflects nothing
                    flags = NO_HIGHLIGHT | NO_REFLECTION;
                }
                p.albedoMetal = PackUnorm4(float4(sqrt(saturate(base.rgb)), metallic));
                p.normal = PackDirection(normal);
                p.geoNormal = PackDirection(geo);
                p.smoothness = saturate(smoothness);
                #ifdef FB_COAT
                float2 coat = Read(_ClearCoatMap, sampler_ClearCoatMap, uv, covered).rg * float2(_ClearCoatMask, _ClearCoatSmoothness);
                p.smoothness = PackCoat(coat.x, coat.y, smoothness);
                #endif
                p.more = PackMore(emission, occlusion, flags | (specular ? SPECULAR : 0), f0);
            }
            ENDHLSL
        }
    }
    SubShader // For browsers. Nobody draws with it, but Unity needs one that works, or the material loses its textures.
    {
        Pass
        {
            HLSLPROGRAM
            #pragma only_renderers webgpu
            #pragma vertex Nothing
            #pragma fragment Nothing2
            float4 Nothing() : SV_Position { return 0; }
            float4 Nothing2() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
