#ifndef FRAMEBOOST_RAY_PROGRAMS_INCLUDED
#define FRAMEBOOST_RAY_PROGRAMS_INCLUDED
// All rays start in this file. FrameBoostRays.raytrace uses it for Windows, FrameBoostSoftRays.compute for WebGPU.
// A light of color L makes a white surface L * cos bright, same as in URP.

#define PI 3.14159265359
#define VISIBLE 1        // these numbers say who can see an object, same as in FrameBoostRayScene.cs
#define CASTS_SHADOWS 2
#define ONLY_INDIRECT 4
#define CASTS_SHADOWS_TWO_SIDED 8
#define STAND_IN 64      // "Only for rays"
#ifdef FB_GLASS
#define GLASS 16
#define GLASS_SHADOW 32  // glass that throws a shadow
#else
#define GLASS 0
#endif

RaytracingAccelerationStructure _FB_Scene;
Texture2D<float> _FB_Depth;
float4x4 _FB_ClipToWorld, _FB_WorldToView;
float4 _FB_Camera;       // xyz: position, w: width of a pixel at 1 meter
float2 _FB_Turn;         // with more rays per pixel, this file runs more often. x: 1 / how often, y: 1 = first time
float4 _FB_Frame;        // x: frame number, y: bounces, z: radius of ambient occlusion, w: smoothness where reflections stop
float4 _FB_SunDir;       // xyz: to the sun, w: cosine of its size
float4 _FB_SunColor;     // w: 1 = casts shadows
#if defined(FB_FINE) || defined(FB_GLASS) || defined(FB_SOFT)
float4 _FB_Size;         // xy: size of the picture, z: 1 = Fast rays
#else
#define _FB_Size uint4(DispatchRaysDimensions().xy, 0, 0)
#endif
#ifdef FB_FINE
float4 _FB_Fine;         // x: Ray distance, 0 = everywhere, y: Ray length, z: 1 = Solid leaves, w: 1 = Reuse known light
#else
static const float4 _FB_Fine = float4(0, 1e5, 0, 0);
#endif
#ifdef FB_MASK
Texture2D<float4> _FB_Mask; // x: shadows, y: bounce light, ambient occlusion or path tracing, z: reflections, 1 = off
float _FB_MaskPath;      // 1 = path tracing, 2 = path tracing with Ray Reconstruction
float _FB_RaysUpTo;      // in meters, 1e6 = everywhere
bool Masked(uint2 pixel, int channel) { return _FB_Mask[pixel][channel] > 0.999; }
#else
#define Masked(pixel, channel) false
#endif
float2 _FB_Indirect;     // x: Indirect Multiplier of the sun, y: how much of the last frame's light we can use
float4 _FB_AmbientMode;  // x: 1 = use the sky texture, 0 = use the three colors, y: ambient, z: reflection intensity, w: shadow strength
float4 _FB_AmbientSky, _FB_AmbientEquator, _FB_AmbientGround;
float4 _FB_SkyDecode;
TextureCube _FB_Sky;
SamplerState sampler_FB_Sky;

// position.w: 0 = directional, 1 = point or spot, 2 = rectangle, 3 = disc
// color.w: casts shadows, direction.w: 1 = baked
// attenuation: 1 / range^2, fade of the falloff "Quadratic", angle of the spot
// right: half the width of an area light, w: half the height
struct LightData { float4 position; float4 color; float4 direction; float4 attenuation; float4 right; float indirect; };
StructuredBuffer<LightData> _FB_Lights;
#ifdef FB_COOKIES
struct CookieData { float4 x, y, w, kind, z; }; // x: number of the picture, y: 0 = directional, 1 = spot, 2 = point, z: 1 = repeats
StructuredBuffer<CookieData> _FB_Cookies;
Texture2DArray _FB_CookieArray;
SamplerState sampler_FB_CookieArray;
int _FB_SunCookie;       // number of the cookie, 0 = none

// same as in URP's LightCookie.hlsl
float3 Cookie(int number, float3 position)
{
    if (number == 0)
        return 1;
    CookieData d = _FB_Cookies[number - 1];
    float4 at = float4(position, 1);
    float3 p = float3(dot(d.x, at), dot(d.y, at), dot(d.z, at));
    float2 uv = p.xy;
    if (d.kind.y == 1)
        uv /= dot(d.w, at);
    else if (d.kind.y == 2)
    {
        p /= max(abs(p.x) + abs(p.y) + abs(p.z), 1e-6);
        uv = p.xy + (p.xy >= 0 ? saturate(-p.z) : -saturate(-p.z));
    }
    uv = uv * 0.5 + 0.5;
    if (d.kind.z == 0)
        uv = clamp(uv, 0.5 / 256, 1 - 0.5 / 256);
    return _FB_CookieArray.SampleLevel(sampler_FB_CookieArray, float3(uv, d.kind.x), 0).rgb;
}
#endif
int _FB_LightCount;
int _FB_TwoSidedShadows;
#define ALL_LIGHTS 0
#define ONLY_BAKED 1
#define NOT_BAKED 2

Texture2D<float4> _FB_OldLight, _FB_OldNormal, _FB_OldEmission;
float4x4 _FB_OldWorldToClip;
int _FB_OldKind;         // 0 = nothing we can use, 1 = bounce light, 2 = all matte light

#ifndef FB_SOFT // WebGPU can't read and write the same texture, so FrameBoostSoftRays.compute has its own ones
RWTexture2D<float4> _FB_Albedo;    // color, metallic
RWTexture2D<float4> _FB_Normal;    // normal in world space, roughness
RWTexture2D<float4> _FB_Emission;  // w: distance along the view, 0 = sky, below 0 = the rays don't know this object
RWTexture2D<float4> _FB_SpecularAlbedo;
RWTexture2D<uint> _FB_GeoNormal;   // the normal without the normal map
RWTexture2D<float4> _FB_Diffuse;   // w: length of the ray. In Shadows: rgb = shadow, w = distance to the object that throws it
RWTexture2D<float4> _FB_Specular;  // w: length of the ray
#define BEFORE(name) name
#endif

struct Surface
{
    float3 position, normal, geoNormal, albedo, diffuse, f0, emission;
    float metallic, roughness;
    float occlusion; // from the occlusion map, only for light from other surfaces and the sky
    uint flags;
    #ifdef FB_COAT
    float coat, coatRoughness; // strength of the clear coat
    #endif
    #ifdef FB_INSIDE
    uint inside;    // number of the setting, 0 = normal material
    float4 through; // light that comes out on the other side, w: before its color
    float3 scatter; // how far red, green and blue go inside, in meters, 0 = off
    #endif
};

#ifdef FB_INSIDE
float4 _FB_Inside[64]; // two rows per setting: through, scatter
#ifndef FB_SOFT
RWTexture2D<uint> _FB_InsideNumber;
#endif

void AddInside(inout Surface s, uint number)
{
    s.inside = number;
    s.through = _FB_Inside[number * 2];
    s.scatter = _FB_Inside[number * 2 + 1].rgb;
}
#endif

static uint s_seed;
void SeedPixel(uint2 pixel, uint salt) { s_seed = Hash(pixel.x + Hash(pixel.y + Hash(salt))); }

// Random numbers that spread out well over a few frames (R2 sequence).
float2 Random2()
{
    s_seed = Hash(s_seed);
    uint a = s_seed;
    s_seed = Hash(s_seed);
    return frac(float2(a, s_seed) * 2.3283064365e-10 + frac(_FB_Frame.x * float2(0.7548776662, 0.5698402910)));
}

#ifndef FB_SOFT
[shader("miss")]
void Miss(inout Payload p : SV_RayPayload) { p.t = -1; }
#endif

static bool s_solid; // Solid leaves: these rays ignore holes in textures

Payload Trace(float3 origin, float3 direction, float tMax, float cone, uint mask = VISIBLE, uint flags = 0)
{
    RayDesc ray = { origin, Random2().x * RANDOM_TO_TMIN, direction * (1 + cone), tMax / (1 + cone) };
    Payload p = (Payload)0;
    TraceRay(_FB_Scene, RAY_FLAG_CULL_BACK_FACING_TRIANGLES | flags, mask, 0, 1, 0, ray, p);
    return p;
}

// Back faces don't stop the light, same as in a shadow map. Our ray goes the other way, so front and back are swapped here.
bool Occluded(float3 origin, float3 direction, float tMax, out float blocker, uint skip = 0)
{
    blocker = 0;
    if (s_solid)
        skip |= RAY_FLAG_FORCE_OPAQUE;
    RayDesc ray = { origin, Random2().x * RANDOM_TO_TMIN, direction, tMax };
    Payload p = (Payload)0;
    TraceRay(_FB_Scene, RAY_FLAG_CULL_FRONT_FACING_TRIANGLES | RAY_FLAG_ACCEPT_FIRST_HIT_AND_END_SEARCH | skip, CASTS_SHADOWS, 0, 1, 0, ray, p);
    if (_FB_TwoSidedShadows && p.t < 0)
        TraceRay(_FB_Scene, RAY_FLAG_ACCEPT_FIRST_HIT_AND_END_SEARCH | skip, CASTS_SHADOWS_TWO_SIDED, 0, 1, 0, ray, p);
    blocker = max(p.t, 0);
    return p.t >= 0;
}
bool Occluded(float3 origin, float3 direction, float tMax) { float t; return Occluded(origin, direction, tMax, t, RAY_FLAG_SKIP_CLOSEST_HIT_SHADER); }

float3 Above(float3 position, float3 geoNormal, float3 direction)
{
    float size = max(max(abs(position.x), abs(position.y)), max(abs(position.z), distance(position, _FB_Camera.xyz)));
    return position + geoNormal * ((dot(geoNormal, direction) >= 0 ? 1 : -1) * (1e-3 + size * 2e-5));
}
float3 Above(Surface s, float3 direction) { return Above(s.position, s.geoNormal, direction); }

// A normal map can send a ray into the object itself. This turns it around, or bumpy things get too dark.
float3 Outside(Surface s, float3 direction) { return direction - 2 * min(0, dot(direction, s.geoNormal)) * s.geoNormal; }

void SetMaterial(inout Surface s, float3 albedo, float metallic, float roughness)
{
    s.albedo = albedo;
    s.metallic = metallic;
    s.roughness = roughness;
    s.diffuse = albedo * (0.96 * max(0, 1 - metallic)); // everything reflects at least 4 %. max() because the number can be a tiny bit above 1
    s.f0 = lerp(0.04, albedo, metallic);
}

// Specular workflow: turns the specular color into a metallic value that looks the same.
void SetSpecular(inout Surface s, float3 f0)
{
    SetMaterial(s, s.albedo, (max(f0.r, max(f0.g, f0.b)) - 0.04) / 0.96, s.roughness);
    s.f0 = f0;
}

float Smoothness(Payload p)
{
    #if defined(FB_COAT) || defined(FB_GLASS)
    if (IsCoated(p.smoothness))
        return UnpackCoat(p.smoothness).z;
    #endif
    return p.smoothness < 0 ? p.smoothness + 2 : p.smoothness;
}

Surface HitSurface(Payload p, float3 origin, float3 direction)
{
    Surface s = (Surface)0;
    float4 am = UnpackUnorm4(p.albedoMetal);
    s.position = origin + direction * p.t;
    s.normal = UnpackDirection(p.normal);
    s.geoNormal = UnpackDirection(p.geoNormal);
    s.emission = float3(f16tof32(p.more.x), f16tof32(p.more.x >> 16), f16tof32(p.more.y));
    s.occlusion = (p.more.y >> 16 & 127) / 127.0;
    s.flags = p.more.y >> 23 & 15;
    #ifdef FB_INSIDE
    AddInside(s, p.more.y >> 27);
    #endif
    // With a strong normal map the reflected ray can go into the object. Then bend the normal back a little.
    float3 mirrored = reflect(direction, s.normal);
    float low = dot(mirrored, s.geoNormal) - 0.01;
    if (low < 0)
        s.normal = normalize(normalize(mirrored - low * s.geoNormal) - direction);
    if (dot(s.normal, direction) > -0.01)
        s.normal = normalize(s.normal - direction * (dot(s.normal, direction) + 0.01));
    SetMaterial(s, am.rgb * am.rgb, am.a, 1 - Smoothness(p));
    if (s.flags & SPECULAR)
    {
        float3 f0 = UnpackUnorm4(p.more.z).rgb;
        SetSpecular(s, f0 * f0);
    }
    return s;
}

float3x3 Basis(float3 n)
{
    float s = n.z >= 0 ? 1 : -1, a = -1 / (s + n.z), b = n.x * n.y * a;
    return float3x3(float3(1 + s * n.x * n.x * a, s * b, -s * n.x), float3(b, s + n.y * n.y * a, -n.y), n);
}

float3 CosineDirection(float3 n, float2 u)
{
    float r = sqrt(u.x), phi = 2 * PI * u.y;
    return normalize(mul(float3(r * cos(phi), r * sin(phi), sqrt(max(0, 1 - u.x))), Basis(n)));
}

float3 ConeDirection(float3 axis, float cosRadius, float2 u)
{
    float c = lerp(1, cosRadius, u.x), r = sqrt(max(0, 1 - c * c)), phi = 2 * PI * u.y;
    return normalize(mul(float3(r * cos(phi), r * sin(phi), c), Basis(axis)));
}

// Picks a random direction for a reflection, from Dupuy and Benyoub 2023 (GGX with spherical caps).
float3 GgxDirection(float3 n, float3 v, float alpha, float2 u)
{
    float3x3 basis = Basis(n);
    float3 local = mul(basis, v);
    float3 wi = normalize(float3(local.xy * alpha, local.z));
    float phi = 2 * PI * u.x, z = (1 - u.y) * (1 + wi.z) - wi.z, r = sqrt(saturate(1 - z * z));
    float3 h = float3(r * cos(phi), r * sin(phi), z) + wi;
    h = normalize(float3(h.xy * alpha, max(h.z, 1e-6)));
    return normalize(mul(reflect(-local, h), basis));
}

// How likely GgxDirection picks this direction.
float GgxChance(float3 n, float3 v, float3 d, float alpha)
{
    float nh = saturate(dot(n, normalize(v + d))), nv = saturate(dot(n, v)), a2 = alpha * alpha, x = nh * nh * (a2 - 1) + 1;
    return a2 / (2 * PI * x * x * (nv + sqrt(a2 + (1 - a2) * nv * nv)));
}

float SmithG1(float cosine, float alpha)
{
    float a2 = alpha * alpha;
    return 2 * cosine / (cosine + sqrt(a2 + (1 - a2) * cosine * cosine));
}

float3 Fresnel(float3 f0, float cosine) { float x = 1 - saturate(cosine), x2 = x * x; return f0 + (1 - f0) * (x2 * x2 * x); }

// How much a surface reflects from all sides together (Hill, EnvBRDFApprox2). NVIDIA's guide uses the same formula.
float3 SpecularAlbedo(float3 f0, float roughness, float nv)
{
    float alpha = roughness * roughness;
    float4 x = float4(1, nv, nv * nv, nv * nv * nv), y = float4(1, alpha, alpha * alpha, alpha * alpha * alpha);
    float2x2 m1 = float2x2(0.99044, -1.28514, 1.29678, -0.755907);
    float3x3 m2 = float3x3(1, 2.92338, 59.4188, 20.3225, -27.0302, 222.592, 121.563, 626.13, 316.627);
    float2x2 m3 = float2x2(0.0365463, 3.32707, 9.0632, -9.04756);
    float3x3 m4 = float3x3(1, 3.59685, -1.36772, 9.04401, -16.3174, 9.22949, 5.56589, 19.7886, -20.2123);
    float bias = dot(mul(m1, x.xy), y.xy) / dot(mul(m2, x.xyw), y.xyw);
    float scale = dot(mul(m3, x.xy), y.xy) / dot(mul(m4, x.xzw), y.xyw);
    bias *= saturate(f0.g * 50);
    return max(0, f0 * max(0, scale) + max(0, bias));
}

// Rough metal would be too dark, because light can bounce more than once between its tiny bumps.
// This brings the missing light back (Turquin 2019).
float3 ManyBounces(float3 f0, float roughness, float nv)
{
    static const float4x4 fit = float4x4(7.326, -39.39, 64.094, -32.701, -28.518, 177.831, -302.901, 156.148, 37.633, -246.24, 433.729, -225.763,
        -16.08, 108.581, -195.728, 102.677);
    float r2 = roughness * roughness, lost = r2 * dot(mul(fit, float4(1, nv, nv * nv, nv * nv * nv)), float4(1, roughness, r2, r2 * roughness));
    return 1 + f0 * (1 / (1 - clamp(lost, 0, 0.9)) - 1);
}

// same thing, but with URP's formula
float3 UrpSpecularAlbedo(Surface s, float nv)
{
    float a = s.roughness * s.roughness, x = 1 - nv;
    return lerp(s.f0, saturate(1.04 - s.roughness + 0.96 * s.metallic), x * x * x * x) / (a * a + 1);
}

// the other way around: from SpecularAlbedo back to the specular color
float3 SpecularColor(float3 specularAlbedo, float roughness, float nv)
{
    float2 x = SpecularAlbedo(float3(0, 1, 0), roughness, nv).rg;
    float bias = x.r, scale = max(x.g - x.r, 1e-3), g = (specularAlbedo.g - bias) / scale;
    if (g < 0.02)
        g = specularAlbedo.g / (scale + bias * 50);
    float2 rb = (specularAlbedo.rb - bias * saturate(g * 50)) / scale;
    return saturate(float3(rb.x, g, rb.y));
}

#ifdef FB_GLASS
struct Glass
{
    float3 position, normal, geoNormal, color, smooth; // normal has the bumps of frosted glass in it, smooth doesn't
    float index, depth, roughness;
    bool thin, inside, focuses;
};
static float4 s_inGlass = 0; // color and color depth of the glass around the ray, depth 0 = not in glass
static bool s_behindGlass = false; // Behind glass we show the background of the camera, not the sky from the lighting settings.

bool IsGlass(Payload p) { return p.t >= 0 && p.smoothness >= 10; }

Glass ReadGlass(Payload p, float3 origin, float3 direction)
{
    Glass g;
    float4 color = UnpackUnorm4(p.albedoMetal);
    g.color = color.rgb * color.rgb;
    g.thin = color.a > 0.5;
    g.inside = p.smoothness >= 20;
    g.index = p.smoothness - (g.inside ? 20 : 10);
    float3 more = asfloat(p.more);
    g.depth = max(more.x, 1e-4);
    g.roughness = 1 - more.y;
    g.focuses = more.z > 0;
    g.position = origin + direction * p.t;
    g.geoNormal = UnpackDirection(p.geoNormal);
    g.smooth = UnpackDirection(p.normal);
    if (dot(g.smooth, direction) > -1e-3)
        g.smooth = g.geoNormal;
    g.normal = g.smooth;
    return g;
}

// Frosted glass: tilt the normal a bit, different for every ray.
void Frost(inout Glass g, float3 direction)
{
    float alpha = g.roughness * g.roughness;
    if (alpha > 1e-3)
    {
        float3 h = GgxDirection(g.smooth, -direction, alpha, Random2()) - direction;
        if (dot(h, h) > 1e-6 && dot(h, direction) < 0)
            g.normal = normalize(h);
    }
}

// How much glass reflects. eta = index on this side / index on the other side.
float GlassFresnel(float cosine, float eta, out float through)
{
    float s2 = eta * eta * (1 - cosine * cosine);
    through = sqrt(max(0, 1 - s2));
    if (s2 >= 1)
        return 1;
    float a = (eta * cosine - through) / (eta * cosine + through), b = (eta * through - cosine) / (eta * through + cosine);
    return (a * a + b * b) * 0.5;
}

// same for a thin sheet, that one has two surfaces
float GlassReflects(Glass g, float3 direction)
{
    float through, f = GlassFresnel(saturate(-dot(g.normal, direction)), g.inside ? g.index : 1 / g.index, through);
    return g.thin ? 2 * f / (1 + f) : f;
}

// The light has the full color after "depth" meters.
float3 GlassTint(float4 colorDepth, float way) { return pow(max(colorDepth.rgb, 1e-4), way / colorDepth.w); }

// Sends the ray through the glass, or back inside if the angle is too flat. way = how far it came.
void ThroughGlass(Glass g, float way, inout float3 origin, inout float3 direction, inout float3 light)
{
    if (g.thin)
    {
        float3 back = reflect(direction, g.normal), on = back - 2 * dot(back, g.smooth) * g.smooth;
        if (dot(on, g.geoNormal) < -1e-3)
            direction = normalize(on);
        light *= g.color;
    }
    else
    {
        float4 body = float4(g.color, g.depth);
        if (g.inside)
            light *= GlassTint(body, way);
        float cosine = saturate(-dot(g.normal, direction)), eta = g.inside ? g.index : 1 / g.index, through;
        bool mirrored = GlassFresnel(cosine, eta, through) >= 1;
        direction = normalize(mirrored ? reflect(direction, g.normal) : eta * direction + (eta * cosine - through) * g.normal);
        s_inGlass = mirrored || !g.inside ? body : 0;
    }
    origin = Above(g.position, g.geoNormal, direction);
}

// Focused light: up to 4 glass objects that can bend the light of the sun together
int _FB_FocusCount;
float4 _FB_FocusAt[4], _FB_FocusSize[4]; // center and half size of the box
RWTexture2D<uint> _FB_Focused;           // light on each pixel, three in a row for red, green and blue
#define FOCUS_UNIT 1024.0

int FocusOf(float3 position)
{
    for (int i = 0; i < _FB_FocusCount; i++)
        if (all(abs(position - _FB_FocusAt[i].xyz) <= _FB_FocusSize[i].xyz))
            return i;
    return -1;
}

float3 FocusedLightAt(uint2 pixel)
{
    if (_FB_FocusCount == 0)
        return 0;
    pixel.x *= 3;
    return float3(_FB_Focused[pixel], _FB_Focused[pixel + uint2(1, 0)], _FB_Focused[pixel + uint2(2, 0)]) / FOCUS_UNIT;
}

// what is left of the light after one surface
float3 GlassLoss(Glass g, float way, float3 direction)
{
    float3 left = g.thin ? g.color : g.inside ? GlassTint(float4(g.color, g.depth), way) : 1;
    g.inside = false; // light goes straight on here
    return left * (1 - GlassReflects(g, direction));
}

// Shadow of glass. Looks through up to 4 surfaces.
float3 GlassShadow(float3 origin, float3 direction, float tMax, bool sun)
{
    float3 light = 1;
    for (int i = 0; i < 4; i++)
    {
        Payload p = Trace(origin, direction, tMax, 0, GLASS_SHADOW);
        if (p.t < 0)
            break;
        Glass g = ReadGlass(p, origin, direction);
        if (sun && g.focuses && FocusOf(g.position) >= 0)
            return 0; // FocusedLight adds this light later
        light *= GlassLoss(g, p.t, direction);
        origin = Above(g.position, g.geoNormal, direction);
        tMax -= p.t;
    }
    return light;
}
#endif

float4 _FB_FlatReflection; // for materials with reflections turned off
float4 _FB_Background; // background color of the camera, w: 1 = use it instead of the sky

float3 SkyTexture(float3 d, float mip)
{
    float4 c = _FB_Sky.SampleLevel(sampler_FB_Sky, d, mip);
    return c.rgb * (_FB_SkyDecode.x * pow(max(_FB_SkyDecode.w * (c.a - 1) + 1, 0), _FB_SkyDecode.y));
}

float3 SkyDiffuse(float3 d)
{
    if (_FB_AmbientMode.x > 0)
        return SkyTexture(d, 2) * _FB_AmbientMode.y; // a bit blurry, so a small bright sun in the picture makes less noise
    return (d.y > 0 ? lerp(_FB_AmbientEquator, _FB_AmbientSky, d.y) : lerp(_FB_AmbientEquator, _FB_AmbientGround, -d.y)).rgb;
}
float3 SkyReflection(float3 d) { return SkyTexture(d, 0) * _FB_AmbientMode.z; }

float Luminance(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }

// Highlight of a light, same as DirectBRDFSpecular in URP. Multiply it with f0.
float SpecularTerm(Surface s, float3 l, float3 v)
{
    float3 h = normalize(l + v);
    float nh = saturate(dot(s.normal, h)), lh = saturate(dot(l, h));
    float r = max(s.roughness * s.roughness, 0.0078125), r2 = r * r;
    float d = nh * nh * (r2 - 1) + 1.00001;
    return min(r2 / (d * d * max(0.1, lh * lh) * (r * 4 + 2)), 1000);
}

#ifdef FB_COAT
// Clear coat: a second shiny layer on top. The formulas are from URP.
#ifndef FB_SOFT
RWTexture2D<float4> _FB_Coat; // strength, roughness, roughness of the layer below
#endif

float CoatFresnel(float nv) { float x = 1 - nv; return 0.04 + 0.96 * x * x * x * x; }

// what is left for the layer below
float UnderCoat(Surface s, float3 v) { return 1 - s.coat * CoatFresnel(saturate(dot(s.normal, v))); }

// through the coat, the layer below looks rougher
float RoughnessUnderCoat(float roughness, float strength)
{
    float alpha = max(roughness * roughness, 1e-3), scale = lerp(1, 1 / 1.5, strength);
    return sqrt(sqrt(2 / ((2 / (alpha * alpha) - 2) * scale * scale + 2)));
}

void AddCoat(inout Surface s, float4 coat)
{
    s.coat = coat.x;
    s.coatRoughness = coat.y;
    if (coat.x == 0)
        return;
    s.roughness = coat.z;
    s.f0 = max(lerp(s.f0, saturate(s.f0 * (s.f0 * 0.526868 + 0.529324) - 0.0482256), coat.x), 1e-3);
}

// how much each of the two layers reflects
void CoatShares(Surface s, float nv, out float3 below, out float top)
{
    float f = CoatFresnel(nv), x = (f - 0.04) / 0.96, b = s.coatRoughness * s.coatRoughness;
    below = UrpSpecularAlbedo(s, nv) * (1 - f * s.coat);
    top = lerp(0.04, saturate(1.04 - s.coatRoughness), x) / (b * b + 1) * s.coat;
}

// highlight of both layers
float3 Shine(Surface s, float3 l, float3 v)
{
    float3 below = SpecularTerm(s, l, v);
    if (s.coat == 0)
        return below;
    Surface top = s;
    top.roughness = s.coatRoughness;
    return below * UnderCoat(s, v) + SpecularTerm(top, l, v) * 0.04 * s.coat / s.f0;
}
#define SHINE float3
#define ShineSize(shine) Luminance(s.f0 * (shine))
#else
#define SHINE float
#define Shine SpecularTerm
#define ShineSize(shine) (Luminance(s.f0) * (shine))
#endif

// Thin things also get light from behind.
#ifdef FB_INSIDE
#define ARRIVES(cosine) ((cosine) > 0 || any(s.through.rgb > 0) ? abs(cosine) : 0)
#define MATTE_SHARE(cosine) ((cosine) > 0 ? (float3)(1 - s.through.w) : s.through.rgb)
#define SHINE_SHARE(cosine) ((cosine) > 0 ? 1 : 0)
#else
#define ARRIVES(cosine) saturate(cosine)
#define MATTE_SHARE(cosine) 1
#define SHINE_SHARE(cosine) 1
#endif

// Direction and color of a light, without shadow. Same formulas as in URP's RealtimeLights.hlsl. u = random point on an area light.
float3 LocalLight(LightData light, float3 position, float2 u, out float3 l, out float dist)
{
    float area = 0;
    if (light.position.w > 1)
    {
        bool disc = light.position.w == 3;
        float3 up = normalize(cross(light.direction.xyz, light.right.xyz)) * light.right.w;
        float2 at = disc ? sqrt(u.x) * float2(cos(2 * PI * u.y), sin(2 * PI * u.y)) : u * 2 - 1;
        light.position.xyz += light.right.xyz * at.x + up * at.y;
        area = length(light.right.xyz) * light.right.w * (disc ? PI : 4);
        light.position.w = 1;
    }
    float3 to = light.position.xyz - position * light.position.w;
    float d2 = max(dot(to, to), 6.1035e-5);
    dist = light.position.w > 0 ? sqrt(d2) : 1e6;
    l = to / sqrt(d2);
    if (light.position.w == 0)
        return light.color.rgb;
    float f = d2 * light.attenuation.x;
    if (area > 0) // area lights
        return light.color.rgb * (saturate(dot(light.direction.xyz, l)) * area / (PI * max(d2, area * 0.01)));
    if (light.attenuation.y > 0)
    {
        float cone = saturate(dot(light.direction.xyz, l) * light.attenuation.z + light.attenuation.w);
        return light.color.rgb * (saturate((1 - f) * light.attenuation.y) / (1 + 25 * f) * cone * cone);
    }
    float fade = saturate(1 - f * f);
    float spot = saturate(dot(light.direction.xyz, l) * light.attenuation.z + light.attenuation.w);
    return light.color.rgb * (fade * fade / d2 * spot * spot);
}

// Light from the sun and all lamps. The result is not multiplied with the material yet.
// most: if there are more lamps than this, pick some by chance and make them brighter. On average that is the same.
// indirect: use the Indirect Multiplier of each light
// known: this part is already in the picture of the last frame, so don't add it twice
void DirectLight(Surface s, float3 v, bool sun, int which, int most, bool indirect, float known, out float3 diffuse, out float3 specular)
{
    diffuse = specular = 0;
    #ifdef FB_GLASS
    float4 sunWay = 0; // direction and length of the shadow ray, 0 = no ray
    #endif
    bool shadowed = !(s.flags & NO_SHADOW) || which == ONLY_BAKED;
    float2 u = Random2(), pick = Random2(), at = Random2();
    if (sun && any(_FB_SunColor.rgb > 0))
    {
        float cosine = dot(s.normal, _FB_SunDir.xyz);
        if (ARRIVES(cosine) > 0)
        {
            float3 d = ConeDirection(_FB_SunDir.xyz, _FB_SunDir.w, u);
            if (_FB_SunColor.w == 0 || !shadowed || !Occluded(Above(s, d), d, 1e5))
            {
                float strength = indirect ? _FB_Indirect.x : 1;
                float3 c = _FB_SunColor.rgb * ARRIVES(cosine);
                #ifdef FB_COOKIES
                c *= Cookie(_FB_SunCookie, s.position);
                #endif
                diffuse = c * (strength - (which == ALL_LIGHTS ? known : 0)) * MATTE_SHARE(cosine);
                specular = c * (strength * Shine(s, _FB_SunDir.xyz, v)) * SHINE_SHARE(cosine);
                #ifdef FB_GLASS
                sunWay = _FB_SunColor.w > 0 && shadowed ? float4(d, 1e5) : 0;
                #endif
            }
        }
    }
    float total = 0, chosen = 0;
    float3 light = 0, dir = 0, matte = 1;
    SHINE spec = 0;
    float dist = 0, shadows = 0, rest = 1, r = pick.x;
    int count = min(_FB_LightCount, most);
    float share = _FB_LightCount / (float)max(count, 1), first = count < _FB_LightCount ? Random2().x : 0;
    for (int k = 0; k < count; k++)
    {
        int i = min((int)((k + first) * share), _FB_LightCount - 1);
        float3 l;
        float far;
        bool baked = _FB_Lights[i].direction.w > 0;
        float strength = indirect ? _FB_Lights[i].indirect : 1;
        if (which == NOT_BAKED && baked)
            strength -= known;
        if (strength <= 0 || (which == ONLY_BAKED && !baked))
            continue;
        float3 c = LocalLight(_FB_Lights[i], s.position, at, l, far);
        float cosine = dot(s.normal, l);
        c *= ARRIVES(cosine) * strength;
        #ifdef FB_COOKIES
        if (_FB_Lights[i].position.w < 2)
            c *= Cookie((int)_FB_Lights[i].right.w, s.position);
        #endif
        SHINE term = Shine(s, l, v) * SHINE_SHARE(cosine);
        float3 share3 = MATTE_SHARE(cosine);
        float weight = Luminance(c) * (Luminance(s.diffuse * share3) + ShineSize(term) + 1e-3);
        if (weight <= 0)
            continue;
        total += weight;
        float p = weight / total;
        if (r < p)
        {
            r /= p;
            light = c; dir = l; dist = far; spec = term; matte = share3; chosen = weight; shadows = shadowed ? _FB_Lights[i].color.w : 0;
            rest = which == ALL_LIGHTS ? 1 - known / strength : 1;
        }
        else
            r = (r - p) / max(1 - p, 1e-6);
    }
    if (chosen > 0 && (shadows == 0 || !Occluded(Above(s, dir), dir, dist * 0.999)))
    {
        light *= total / chosen * share;
        #ifndef FB_GLASS
        diffuse += light * matte * rest;
        specular += light * spec;
        #endif
    }
    #ifdef FB_GLASS
    else
        light = 0;
    for (int j = 0; j < 2; j++)
    {
        float4 way = j == 0 ? sunWay : float4(dir, any(light > 0) && shadows > 0 ? dist * 0.999 : 0);
        float3 left = 1;
        if (way.w > 0)
            left = GlassShadow(Above(s, way.xyz), way.xyz, way.w, j == 0);
        if (j == 0)
        {
            diffuse *= left;
            specular *= left;
        }
        else
        {
            diffuse += light * matte * left * rest;
            specular += light * left * spec;
        }
    }
    #endif
    if (s.flags & NO_HIGHLIGHT)
        specular = 0;
}

bool OldLight(Surface s, out float3 light)
{
    light = 0;
    float4 clip = mul(_FB_OldWorldToClip, float4(s.position, 1));
    if (_FB_OldKind == 0 || clip.w <= 0 || any(abs(clip.xy) >= clip.w))
        return false;
    uint2 pixel = (clip.xy / clip.w * 0.5 + 0.5) * _FB_Size.xy;
    if (abs(_FB_OldEmission[pixel].w - clip.w) > clip.w * 0.01 + 0.005 || dot(_FB_OldNormal[pixel].xyz, s.normal) < 0.9)
        return false;
    #ifdef FB_MASK
    if (_FB_OldLight[pixel].a < 1) // a mask has changed this pixel, so we can't use it
        return false;
    #endif
    light = _FB_OldLight[pixel].rgb;
    return true;
}

float3 DirectLight(Surface s, float3 v, bool last, bool indirect)
{
    float3 diffuse, specular, old;
    float known = last && OldLight(s, old) ? (indirect ? _FB_Indirect.y : 1) : 0;
    if (_FB_Fine.w > 0 && known >= 1 && _FB_OldKind == 2 && s.roughness > 0.5 && s.metallic < 0.1)
        return old * s.diffuse;
    DirectLight(s, v, true, known > 0 && _FB_OldKind == 1 ? NOT_BAKED : ALL_LIGHTS, 16, indirect, known, diffuse, specular);
    if (known > 0)
        diffuse += old * known * (_FB_OldKind == 1 ? s.occlusion : 1);
    return diffuse * s.diffuse + specular * s.f0;
}

#ifdef FB_INSIDE
// Thin things: pick the front or the back by chance. Multiply the light with the result.
float3 ChooseSide(inout Surface s)
{
    float other = Luminance(s.through.rgb), front = 1 - s.through.w, chance = other > 0 ? clamp(other / (other + front), 0.1, 0.9) : 0;
    if (Random2().x >= chance)
        return front / (1 - chance);
    s.normal = -s.normal;
    s.geoNormal = -s.geoNormal;
    return s.through.rgb / chance;
}

#define NEARBY 1
#define OTHER_SIDE 2

// Light inside solid things: it goes in at one point and comes out at another one nearby. This moves s to a random point like that.
// share: multiply the light there with this. The formulas are from HDRP (DiffusionProfile.hlsl, Burley).
int Scatter(inout Surface s, out float3 share)
{
    share = 1;
    float most = max(s.scatter.r, max(s.scatter.g, s.scatter.b)), width = distance(s.position, _FB_Camera.xyz) * _FB_Camera.w;
    if (most * 10 < width) // smaller than a pixel, nobody can see it
        return 0;
    float3 reach = max(s.scatter, most * 1e-3), up = s.geoNormal;
    float2 u = Random2(), pick = Random2(), at = Random2();
    float least = 1e-4 + max(max(abs(s.position.x), abs(s.position.y)), max(abs(s.position.z), distance(s.position, _FB_Camera.xyz))) * 2e-6;
    for (int k = 0; k < 2; k++)
    {
        // First try to go through to the other side, then look for a point nearby.
        float3 from = s.position - up * least, d = CosineDirection(-up, u);
        float range = most * 15;
        if (k == 1)
        {
            float one = pick.x < 1.0 / 3 ? reach.r : pick.x < 2.0 / 3 ? reach.g : reach.b, c = 1 - at.x * 0.999, y = pow(2 * c + sqrt(1 + 4 * c * c), 1.0 / 3);
            float r = -3 * one * log(y - 1 / y);
            float3 f = (exp(-r / reach) + exp(-r / (3 * reach))) / reach;
            share *= f * 3 / max(f.r + f.g + f.b, 1e-20);
            float3x3 basis = Basis(up);
            range = r + least;
            from = s.position + up * range + (basis[0] * cos(2 * PI * at.y) + basis[1] * sin(2 * PI * at.y)) * r;
            range *= 2;
            d = -up;
        }
        RayDesc ray = { from, Random2().x * RANDOM_TO_TMIN, d * (1 + width), range / (1 + width) };
        Payload p = (Payload)0;
        TraceRay(_FB_Scene, k == 0 ? RAY_FLAG_CULL_FRONT_FACING_TRIANGLES : RAY_FLAG_CULL_BACK_FACING_TRIANGLES, VISIBLE, 0, 1, 0, ray, p);
        Surface there = (Surface)0;
        if (p.t >= 0)
            there = HitSurface(p, from, d);
        bool same = p.t >= 0 && there.inside == s.inside;
        if (k == 0)
        {
            float3 thick = (p.t + least) / (3 * reach), through = same ? 0.125 * exp(-3 * thick) + 0.375 * exp(-thick) : 0;
            float chance = Luminance(through) > 0.002 ? clamp(Luminance(through) * 1.5, 0.1, 0.75) : 0;
            through *= chance > 0 ? 1 : 0;
            share = (1 - through) / (1 - chance);
            if (pick.y < chance)
            {
                share = through / chance;
                s.position = there.position;
                s.normal = -there.normal;
                s.geoNormal = -there.geoNormal;
                return OTHER_SIDE;
            }
        }
        else if (same)
        {
            s.position = there.position;
            s.normal = there.normal;
            s.geoNormal = there.geoNormal;
        }
    }
    return NEARBY;
}
#endif

// Rays hit a small lamp only by luck, and that makes noise. So we aim some of the rays at the glowing objects.
// "glow" makes these rays weaker, because now they come more often. On average the light stays the same.
#define GLOW 7
int _FB_GlowCount;
float _FB_GlowMost; // never aim more than this part of the rays
float4 _FB_Glow[128 * GLOW]; // for each lamp: center and brightness, three half axes, and a matrix from the world into the box

// 8 neighbors are a group. Looking at 16 groups is much faster than looking at 128 lamps.
// Empty places in a group give no light.
#define GROUP 8
float4 _FB_GlowGroup[16 * 2]; // for each group: center and brightness, then size (squared) and radius

// roughly how much light we get from a lamp or a group. alpha: roughness of a reflection, 0 = matte
float GlowLight(Surface s, float3 v, float alpha, float4 lamp, float size, float radius)
{
    float3 to = lamp.xyz - s.position;
    float d2 = max(dot(to, to), 1e-6), d = sqrt(d2), up = dot(to, s.normal) + radius;
    return up > 0 ? lamp.w / (d2 + size) * (alpha > 0 ? GgxChance(s.normal, v, to / d, min(1, alpha + radius / d)) : min(1, up / d) / PI) : 0;
}
float LampLight(Surface s, float3 v, float alpha, int i)
{
    float size = _FB_Glow[i * GLOW + 2].w;
    return GlowLight(s, v, alpha, _FB_Glow[i * GLOW], size, sqrt(size));
}
float GroupLight(Surface s, float3 v, float alpha, int i)
{
    return GlowLight(s, v, alpha, _FB_GlowGroup[i * 2], _FB_GlowGroup[i * 2 + 1].x, _FB_GlowGroup[i * 2 + 1].y);
}

// Keeps one of many by chance. Something with twice the light is chosen twice as often.
void Choose(float light, int i, inout float total, inout float random, inout int chosen)
{
    if (light <= 0)
        return;
    total += light;
    float p = light / total;
    bool take = random < p;
    chosen = take ? i : chosen;
    random = take ? random / p : (random - p) / max(1 - p, 1e-6);
}

// how likely we aim in this direction
float GlowChance(int i, float3 from, float3 d)
{
    float3 o = 0, l = 0;
    for (int k = 0; k < 3; k++)
    {
        float4 row = _FB_Glow[i * GLOW + 4 + k];
        o[k] = dot(row.xyz, from) + row.w;
        l[k] = dot(row.xyz, d);
    }
    l = abs(l) < 1e-9 ? 1e-9 : l;
    float3 a = (-1 - o) / l, b = (1 - o) / l, near = min(a, b), far = max(a, b);
    float t0 = max(max(near.x, 0), max(near.y, near.z)), t1 = min(far.x, min(far.y, far.z));
    return t1 > t0 ? (t1 - t0) * (t1 * t1 + t1 * t0 + t0 * t0) * _FB_Glow[i * GLOW + 1].w : 0;
}

// The light around this place in the last frame. Never read the same pixel here. Its random numbers continue from frame to frame,
// and then dark rooms get much too bright.
bool OldLightNearby(Surface s, out float3 light)
{
    light = 0;
    float4 clip = mul(_FB_OldWorldToClip, float4(s.position, 1));
    if (_FB_OldKind == 0 || clip.w <= 0 || any(abs(clip.xy) >= clip.w))
        return false;
    uint h = Hash(s_seed + (uint)_FB_Frame.x);
    int2 away = int2(h & 15, (h >> 4) & 15) - 8;
    away.x += away.x >= 0 ? 1 : 0;
    light = _FB_OldLight[clamp((int2)((clip.xy / clip.w * 0.5 + 0.5) * _FB_Size.xy) + away, 0, (int2)_FB_Size.xy - 1)].rgb;
    return true;
}

// Picks a lamp and a random direction to it. Multiply the light with glow.
float3 Aim(Surface s, float3 v, float alpha, float3 usual, out float glow)
{
    float3 d = usual;
    glow = 1;
    if (_FB_GlowCount == 0)
        return d;
    float total = 0, chance = 0;
    float2 pick = Random2(), at = Random2(), more = Random2();
    int i, k, group = 0, lamp = 0, groups = (_FB_GlowCount + GROUP - 1) / GROUP;
    for (i = 0; i < groups; i++)
        Choose(GroupLight(s, v, alpha, i), i, total, pick.x, group);
    if (total <= 0)
        return d;
    // lamps that hardly matter here are not worth a ray
    float3 old;
    float share = 0.5 * total / (total + 0.006);
    if (OldLightNearby(s, old))
    {
        float part = total / max(Luminance(old), 0.006);
        share = min(share, 0.5 * part / (part + 0.2));
    }
    share = min(share, _FB_GlowMost);
    if (pick.y < share)
    {
        float sum = 0;
        for (k = 0; k < GROUP; k++)
            Choose(LampLight(s, v, alpha, group * GROUP + k), group * GROUP + k, sum, pick.x, lamp);
        float3 p = float3(at, more.x) * 2 - 1;
        d = normalize(_FB_Glow[lamp * GLOW].xyz + _FB_Glow[lamp * GLOW + 1].xyz * p.x + _FB_Glow[lamp * GLOW + 2].xyz * p.y
            + _FB_Glow[lamp * GLOW + 3].xyz * p.z - s.position);
        if (sum <= 0 || dot(d, s.normal) <= 0)
        {
            glow = 0;
            return usual;
        }
    }
    float cosine = dot(d, s.normal);
    if (cosine <= 0)
        return usual;
    for (i = 0; i < groups; i++)
    {
        float3 to = _FB_GlowGroup[i * 2].xyz - s.position;
        if (length(to - d * dot(to, d)) <= _FB_GlowGroup[i * 2 + 1].y) // the ray touches this group
        {
            float all = 0, found = 0;
            for (k = 0; k < GROUP; k++)
            {
                float light = LampLight(s, v, alpha, i * GROUP + k);
                all += light;
                found += light * GlowChance(i * GROUP + k, s.position, d);
            }
            chance += GroupLight(s, v, alpha, i) * found / max(all, 1e-20);
        }
    }
    float even = alpha > 0 ? GgxChance(s.normal, v, d, alpha) : cosine / PI;
    glow = even / (even * (1 - share) + chance / total * share);
    return d;
}

float3 MatteDirection(Surface s, float2 u, out float glow) { return Aim(s, 0, 0, CosineDirection(s.normal, u), glow); }

#define SHINY 0.05 // smoother than this, a reflection finds the lamp by itself
float3 GlossyDirection(Surface s, float3 v, float alpha, float2 u, out float glow)
{
    glow = 1;
    float3 d = GgxDirection(s.normal, v, alpha, u);
    if (alpha >= SHINY)
        d = Aim(s, v, alpha, d, glow);
    return d;
}

float3 Gather(float3 origin, float3 direction, bool diffuseRay, float cone, float spread, int bounces, out float firstDistance)
{
    float3 light = 0, throughput = 1;
    bool indirect = diffuseRay; // reflections show things as bright as they are
    firstDistance = 1e4;
    for (int i = 0; i < bounces; i++)
    {
        // "Solid leaves" ignores all holes. Glass and particles would be solid too, so these rays skip them.
        // A very blurry reflection counts as bounce light here.
        s_solid = (diffuseRay || spread > 0.25) && _FB_Fine.z > 0;
        uint mask = s_solid ? VISIBLE | STAND_IN | GLASS : VISIBLE | STAND_IN | ONLY_INDIRECT | GLASS, flags = s_solid ? RAY_FLAG_FORCE_OPAQUE : 0;
        #ifdef FB_GLASS
        // Keep the number of TraceRay calls low. Every single one can make the first start on AMD cards slower.
        float before = 0;
        Payload p;
        for (int k = 0; ; k++)
        {
            p = Trace(origin, direction, diffuseRay ? _FB_Fine.y : 1e5, cone, mask, flags);
            if (k == 8 || !IsGlass(p))
                break;
            before += p.t;
            Glass g = ReadGlass(p, origin, direction);
            Frost(g, direction);
            ThroughGlass(g, p.t, origin, direction, throughput);
        }
        if (IsGlass(p)) // the ray is stuck inside of the glass
            break;
        if (s_inGlass.w > 0 && p.t >= 0)
            throughput *= GlassTint(s_inGlass, p.t);
        s_inGlass = 0;
        #else
        Payload p = Trace(origin, direction, diffuseRay ? _FB_Fine.y : 1e5, cone, mask, flags);
        #endif
        #ifdef FB_GLASS
        if (p.t < 0 && i == 0 && s_behindGlass && _FB_Background.w > 0)
        {
            light += throughput * _FB_Background.rgb;
            break;
        }
        #endif
        if (p.t < 0)
        {
            light += throughput * (diffuseRay ? SkyDiffuse(direction) : SkyReflection(direction));
            break;
        }
        if (i == 0)
            firstDistance = p.t
            #ifdef FB_GLASS
                + before
            #endif
                ;
        cone += spread * p.t;
        Surface s = HitSurface(p, origin, direction);
        float3 v = -direction;
        light += throughput * (s.emission + DirectLight(s, v, i == bounces - 1, indirect));
        if (i == bounces - 1)
            break;
        throughput *= s.occlusion;
        float nv = saturate(dot(s.normal, v));
        float3 specularAlbedo = SpecularAlbedo(s.f0, s.roughness, nv);
        float ps = Luminance(specularAlbedo), chance = clamp(ps / max(ps + Luminance(s.diffuse), 1e-4), 0.1, 0.9);
        if (s.metallic > 0.99)
            chance = 1;
        if (s.flags & NO_REFLECTION)
        {
            light += throughput * UrpSpecularAlbedo(s, nv) * _FB_FlatReflection.rgb;
            chance = 0;
        }
        float2 u = Random2(), pick = Random2();
        diffuseRay = pick.x >= chance;
        if (diffuseRay)
        {
            indirect = true;
            #ifdef FB_INSIDE
            throughput *= ChooseSide(s);
            #endif
            float glow;
            direction = MatteDirection(s, u, glow);
            throughput *= s.diffuse * (glow / (1 - chance));
            spread = 0.5;
        }
        else
        {
            float alpha = max(s.roughness * s.roughness, 1e-3);
            float glow;
            direction = GlossyDirection(s, v, alpha, u, glow);
            throughput *= glow * Fresnel(s.f0, dot(normalize(v + direction), v)) * ManyBounces(s.f0, s.roughness,
                nv) * (SmithG1(max(saturate(dot(s.normal, direction)), 1e-4), alpha) / chance);
            spread = alpha;
        }
        direction = Outside(s, direction);
        origin = Above(s, direction);
    }
    return any(isnan(light) | isinf(light)) ? 0 : light;
}

// One extremely bright ray would stay visible for a long time.
float3 LimitBright(float3 c) { return c * min(1, 64 / max(Luminance(c), 1e-6)); }

// The light that comes from one direction. Farther away than Ray distance we use the light of the sky.
float3 Bounce(Surface s, float3 d, float glow, bool diffuseRay, float cone, float spread, out float far)
{
    d = Outside(s, d);
    if (_FB_Fine.x > 0)
    {
        float range = distance(s.position, _FB_Camera.xyz) / _FB_Fine.x;
        if (Random2().x < range * 5 - 4)
        {
            far = 1e4;
            return LimitBright((diffuseRay ? SkyDiffuse(d) : SkyReflection(d)) * glow);
        }
    }
    return LimitBright(Gather(Above(s, d), d, diffuseRay, cone, spread, (int)_FB_Frame.y, far) * glow);
}

// the first row of Unity's textures is the bottom of the picture
float3 WorldPosition(uint2 pixel, float depth)
{
    float2 uv = (pixel + 0.5) / _FB_Size.xy;
    float4 p = mul(_FB_ClipToWorld, float4(uv * 2 - 1, depth, 1));
    return p.xyz / p.w;
}

float ViewDistance(float3 position) { return -mul(_FB_WorldToView, float4(position, 1)).z; }

// The normal of the triangle, from the depth of the pixels around it.
float3 FlatNormal(uint2 pixel, float depth, float3 position)
{
    int2 size = (int2)_FB_Size.xy;
    int2 px = int2(pixel.x + 1 < (uint)size.x ? 1 : -1, 0), py = int2(0, pixel.y + 1 < (uint)size.y ? 1 : -1);
    float dx = _FB_Depth[pixel + px], dy = _FB_Depth[pixel + py], dx2 = _FB_Depth[max((int2)pixel - px, 0)], dy2 = _FB_Depth[max((int2)pixel - py, 0)];
    if (abs(dx2 - depth) < abs(dx - depth)) { px = -px; dx = dx2; }
    if (abs(dy2 - depth) < abs(dy - depth)) { py = -py; dy = dy2; }
    float3 n = cross(WorldPosition(pixel + px, dx) - position, WorldPosition(pixel + py, dy) - position), toCamera = _FB_Camera.xyz - position;
    n = normalize(dot(n, n) > 0 ? n : toCamera);
    return dot(n, toCamera) < 0 ? -n : n;
}

#if !defined(FB_SOFT) || defined(GUIDES)
RAY_PROGRAM
void Guides()
{
    uint2 pixel = DispatchRaysIndex().xy;
    float depth = _FB_Depth[pixel];
    _FB_Albedo[pixel] = 0;
    _FB_Normal[pixel] = float4(0, 0, 1, 1);
    _FB_Emission[pixel] = 0;
    _FB_SpecularAlbedo[pixel] = 0;
    #ifdef FB_INSIDE
    _FB_InsideNumber[pixel] = 0;
    #endif
    if (depth == 0)
        return;
    #ifdef FB_MASK
    // masked pixels count as sky, so they get no rays and the filter skips them
    bool masked = _FB_MaskPath > 0 ? Masked(pixel, 1) : _FB_RaysUpTo < 1e6 && all(_FB_Mask[pixel].xyz > 0.999);
    if (masked && _FB_MaskPath == 1)
        return;
    #endif
    float3 position = WorldPosition(pixel, depth), origin = _FB_Camera.xyz;
    float3 toPixel = position - origin;
    float range = length(toPixel);
    float3 direction = toPixel / range;
    float viewDistance = ViewDistance(position);
    #ifdef FB_MASK
    if (masked)
        viewDistance = 0;
    #endif
    Payload p = Trace(origin, direction, range * 1.05 + 1, 0);
    if (p.t >= 0)
        p = Trace(origin, direction, range * 1.05 + 1, p.t * _FB_Camera.w);
    // Unity draws terrain that is far away with fewer triangles, so allow a bigger difference there.
    bool found = p.t >= 0 && abs(p.t - range) < (p.smoothness < 0 && p.smoothness > -50 ? range * 0.05 + 0.5 : range * 0.005 + 0.002);
    if (!found)
    {
        // Nothing found, but the camera sees something. Two reasons:
        // Leaves far away have a blurry texture, so their holes are not at the same place. A short ray that ignores holes finds them.
        // Some models have tiny gaps between their triangles. Then try again right next to it.
        float before = range * 0.995 - 0.002, side = range * _FB_Camera.w;
        float3 right = normalize(cross(direction, abs(direction.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0))), up = cross(right, direction);
        for (int i = 0; i < 3 && !found; i++)
        {
            float3 beside = i == 0 ? 0 : side * (i == 1 ? right + 0.3 * up : up - 0.3 * right);
            p = Trace(origin + direction * before + beside, direction, range * 0.01 + 0.004, side, VISIBLE, RAY_FLAG_FORCE_OPAQUE);
            found = p.t >= 0;
        }
        p.t += before;
    }
    if (found)
    {
        viewDistance *= p.t / range;
        float4 am = UnpackUnorm4(p.albedoMetal);
        Surface s = HitSurface(p, origin, direction);
        float3 specularAlbedo = SpecularAlbedo(s.f0, s.roughness, saturate(-dot(s.normal, direction)));
        #ifdef FB_COAT
        if (IsCoated(p.smoothness))
        {
            float3 packed = UnpackCoat(p.smoothness);
            if (packed.x > 0)
            {
                float4 coat = float4(packed.x, 1 - packed.y, RoughnessUnderCoat(s.roughness, packed.x), 0);
                _FB_Coat[pixel] = coat;
                AddCoat(s, coat);
                float top;
                CoatShares(s, saturate(-dot(s.normal, direction)), specularAlbedo, top);
                specularAlbedo += top;
                s.roughness = min(coat.y, coat.z); // the filter has to keep the sharper one of the two layers sharp
            }
        }
        #endif
        _FB_Albedo[pixel] = float4(s.albedo, s.metallic);
        _FB_Normal[pixel] = float4(s.normal, s.roughness);
        _FB_GeoNormal[pixel] = p.geoNormal;
        #ifdef FB_INSIDE
        _FB_InsideNumber[pixel] = s.inside;
        #endif
        _FB_Emission[pixel] = float4(s.emission, viewDistance);
        // two things in one number: the occlusion (up to 127) and the switches above it
        _FB_SpecularAlbedo[pixel] = float4(max(specularAlbedo, 1e-3), round((1 - s.occlusion) * 127) + s.flags * 128);
        return;
    }
    float3 n = FlatNormal(pixel, depth, position);
    _FB_Albedo[pixel] = float4(0.5, 0.5, 0.5, 0);
    _FB_Normal[pixel] = float4(n, 1);
    _FB_GeoNormal[pixel] = PackDirection(n);
    _FB_Emission[pixel] = float4(0, 0, 0, -viewDistance);
    _FB_SpecularAlbedo[pixel] = float4(SpecularAlbedo(0.04, 1, saturate(-dot(n, direction))), 0);
}
#endif

bool CameraSurface(uint2 pixel, out Surface s, out float3 v)
{
    float4 emission = _FB_Emission[pixel], normal = _FB_Normal[pixel], albedo = _FB_Albedo[pixel], shine = _FB_SpecularAlbedo[pixel];
    s = (Surface)0;
    v = 0;
    if (emission.w == 0)
        return false;
    s.position = WorldPosition(pixel, _FB_Depth[pixel]);
    s.geoNormal = UnpackDirection(_FB_GeoNormal[pixel]);
    // move the point exactly onto the surface
    s.position = _FB_Camera.xyz + (s.position - _FB_Camera.xyz) * (abs(emission.w) / ViewDistance(s.position));
    s.normal = normalize(normal.xyz);
    s.emission = emission.rgb;
    v = normalize(_FB_Camera.xyz - s.position);
    SetMaterial(s, albedo.rgb, albedo.a, normal.w);
    uint more = (uint)(shine.a + 0.5);
    s.occlusion = 1 - (more & 127) / 127.0;
    s.flags = more >> 7;
    #ifdef FB_INSIDE
    AddInside(s, _FB_InsideNumber[pixel]);
    #endif
    if (s.flags & SPECULAR)
        s.f0 = SpecularColor(shine.rgb, s.roughness, saturate(dot(s.normal, v)));
    #ifdef FB_COAT
    AddCoat(s, _FB_Coat[pixel]);
    if (s.coat > 0 && (s.flags & SPECULAR))
    {
        // shine has both layers in it. Two values are enough to get them apart again.
        float nv = saturate(dot(s.normal, v)), top;
        float3 black, white;
        s.f0 = 0;
        CoatShares(s, nv, black, top);
        s.f0 = 1;
        CoatShares(s, nv, white, top);
        s.f0 = clamp((shine.rgb - top - black) / max(white - black, 1e-3), 1e-3, 1);
    }
    #endif
    return true;
}

// adds up all rays of this frame, w: distance of the first one that hit something
float4 Add(float4 before, float4 now) { return float4(before.rgb + now.rgb * _FB_Turn.x, before.w > 0 ? before.w : now.w); }
float4 Average(float4 before, float4 now) { return _FB_Turn.y == 1 ? float4(now.rgb * _FB_Turn.x, now.w) : Add(before, now); }

RAY_PROGRAM
void Shadows()
{
    uint2 pixel = DispatchRaysIndex().xy;
    SeedPixel(pixel, 1);
    Surface s;
    float3 v;
    float lit = 1, blocker = 0;
    if (!Masked(pixel, 0) && CameraSurface(pixel, s, v))
    {
        float3 d = ConeDirection(_FB_SunDir.xyz, _FB_SunDir.w, Random2());
        lit = dot(s.normal, _FB_SunDir.xyz) > 0 ? 1 : 0;
        if (lit > 0 && Occluded(Above(s, d), d, 1e5, blocker))
            lit = 0;
        #ifdef FB_GLASS
        if (lit > 0)
            lit = Luminance(GlassShadow(Above(s, d), d, 1e5, true)); // URP only has one number for shadows, no color
        #endif
    }
    _FB_Diffuse[pixel] = Average(BEFORE(_FB_Diffuse)[pixel], float4(lerp(1, lit, _FB_AmbientMode.w).xxx, blocker));
}

RAY_PROGRAM
void AmbientOcclusion()
{
    uint2 pixel = DispatchRaysIndex().xy;
    SeedPixel(pixel, 2);
    Surface s;
    float3 v;
    float open = 1;
    if (!Masked(pixel, 1) && CameraSurface(pixel, s, v))
    {
        float3 d = Outside(s, CosineDirection(s.normal, Random2()));
        open = Trace(Above(s, d), d, _FB_Frame.z, 0, VISIBLE | STAND_IN).t >= 0 ? 0 : 1;
    }
    _FB_Diffuse[pixel] = Average(BEFORE(_FB_Diffuse)[pixel], float4(open.xxx, 0));
}

#ifdef FB_GLASS
RWTexture2D<float4> _FB_GlassPicture; // a: 1 = there is glass
float4 _FB_FogColor, _FB_FogParams;   // same as in FrameBoostRayCompose.shader

float3 GlassFog(float3 color, float d)
{
    float fog = 1;
    if (d >= 1e4) // no fog on the sky
        return color;
    if (_FB_FogParams.x == 1) fog = saturate((_FB_FogParams.w - d) / max(_FB_FogParams.w - _FB_FogParams.z, 1e-4));
    else if (_FB_FogParams.x == 2) fog = exp(-_FB_FogParams.y * d);
    else if (_FB_FogParams.x == 3) fog = exp(-_FB_FogParams.y * d * _FB_FogParams.y * d);
    return lerp(_FB_FogColor.rgb, color, fog);
}

// What the camera sees of the glass: one ray for the reflection and one for what is behind it. FrameBoostGlass.shader shows it.
float4 CameraGlassAt(uint2 pixel)
{
    float depth = _FB_Depth[pixel];
    float3 origin = _FB_Camera.xyz, toPixel = WorldPosition(pixel, max(depth, 1e-6)) - origin, direction = normalize(toPixel);
    float range = depth > 0 ? length(toPixel) * 1.001 + 1e-3 : 1e5;
    #ifdef FB_MASK
    // The mask only knows what is behind the glass. "Rays up to" counts from the camera to the glass, so the ray just stops there.
    if (_FB_MaskPath > 0 && Masked(pixel, 1) && range < _FB_RaysUpTo)
        return 0;
    range = min(range, _FB_RaysUpTo);
    #endif
    Payload p = Trace(origin, direction, range, min(range, 100) * _FB_Camera.w, GLASS);
    if (!IsGlass(p))
        return 0;
    float cone = p.t * _FB_Camera.w, first = p.t, toView = ViewDistance(origin + direction);
    Glass g = ReadGlass(p, origin, direction);
    Frost(g, direction);
    float mirror = GlassReflects(g, direction), spread = max(g.roughness * g.roughness, _FB_Camera.w);
    float3 color = 0;
    for (int i = 0; i < 2; i++)
    {
        float3 at, d = reflect(direction, g.normal), share = mirror;
        s_inGlass = 0;
        s_behindGlass = i == 1;
        if (i == 0)
        {
            at = Above(g.position, g.geoNormal, d);
            s_inGlass = g.inside ? float4(g.color, g.depth) : 0;
            share *= dot(d, g.geoNormal) > 0 ? 1 : 0;
        }
        else
        {
            at = origin;
            d = direction;
            share = 1 - mirror;
            ThroughGlass(g, first, at, d, share);
        }
        if (all(share <= 0))
            continue;
        float way;
        float3 light = LimitBright(Gather(at, d, false, cone, spread, (int)_FB_Frame.y, way));
        color += GlassFog(light, way >= 1e4 ? way : (first + way) * toView) * share;
    }
    return float4(color, 1);
}

RAY_PROGRAM
void CameraGlass()
{
    uint2 pixel = DispatchRaysIndex().xy;
    SeedPixel(pixel, 8);
    float4 picture = CameraGlassAt(pixel); // Write only once per pixel. With two writes, an AMD card kept the first one.
    _FB_GlassPicture[pixel] = picture;
}

#ifndef FB_SOFT
float4x4 _FB_WorldToClip;

// Focused light: sends rays from the sun through the glass. Where they land, the pixel gets brighter.
// The idea is from "Caustics Using Screen-Space Photon Mapping" (Ray Tracing Gems, 2019).
RAY_PROGRAM
void FocusedLight()
{
    uint3 id = DispatchRaysIndex();
    uint2 grid = DispatchRaysDimensions().xy;
    SeedPixel(id.xy, 9 + id.z);
    float3x3 basis = Basis(_FB_SunDir.xyz);
    float3 size = _FB_FocusSize[id.z].xyz, half3 = mul(abs(basis), size); // size of the box, as the sun sees it
    float2 at = ((id.xy + Random2()) / grid * 2 - 1) * half3.xy;
    float3 toSun = ConeDirection(_FB_SunDir.xyz, _FB_SunDir.w, Random2()), direction = -toSun;
    float3 origin = _FB_FocusAt[id.z].xyz + mul(float3(at, 0), basis) + toSun * half3.z, enter = 0;
    float3 light = _FB_SunColor.rgb * (4 * half3.x * half3.y / (grid.x * grid.y));
    Payload p, first = (Payload)0;
    // One loop for four different rays, because AMD's driver can't build this with four TraceRay calls.
    // 0: find the glass, 1: does the sun shine on it, 2: same for objects with two-sided shadows, 3: go through the glass
    int part = 0;
    for (int i = 0; ; i++)
    {
        bool back = part == 1 || part == 2;
        uint mask = part == 0 ? GLASS_SHADOW : part == 1 ? CASTS_SHADOWS | GLASS_SHADOW : part == 2 ? CASTS_SHADOWS_TWO_SIDED : VISIBLE | STAND_IN | GLASS;
        RayDesc ray = { origin, Random2().x * RANDOM_TO_TMIN, back ? toSun : direction, part == 0 ? half3.z * 2 : 1e5 };
        p = (Payload)0;
        TraceRay(_FB_Scene, part == 1 ? RAY_FLAG_CULL_FRONT_FACING_TRIANGLES : part == 2 ? 0 : RAY_FLAG_CULL_BACK_FACING_TRIANGLES, mask, 0, 1, 0, ray, p);
        bool glass = IsGlass(p);
        if (i == 16 || (part == 0 && !glass) || (back && p.t >= 0 && !glass))
            return;
        if (part == 3 && !glass)
            break;
        Glass g = ReadGlass(p, origin, ray.Direction);
        bool focuses = g.focuses && FocusOf(g.position) >= 0;
        if (part == 0)
        {
            bool mine = focuses && FocusOf(g.position) == (int)id.z; // or it is another glass object in front of it
            if (mine)
            {
                part = 1;
                first = p;
                enter = origin;
                #ifdef FB_COOKIES
                light *= Cookie(_FB_SunCookie, g.position);
                #endif
            }
            origin = Above(g.position, g.geoNormal, mine ? toSun : direction);
            continue;
        }
        if (back && glass)
        {
            if (focuses)
                return; // the other object does this part
            light *= GlassLoss(g, p.t, toSun);
            origin = Above(g.position, g.geoNormal, toSun);
            continue;
        }
        if (back)
        {
            part = part == 1 && _FB_TwoSidedShadows ? 2 : 3;
            g = ReadGlass(first, enter, direction);
            origin = Above(g.position, g.geoNormal, toSun);
            if (part == 2)
                continue;
            p = first;
        }
        Frost(g, direction);
        float mirror = GlassReflects(g, direction);
        light *= mirror < 1 ? 1 - mirror : 1;
        ThroughGlass(g, p.t, origin, direction, light);
    }
    if (p.t < 0)
        return;
    if (s_inGlass.w > 0)
        light *= GlassTint(s_inGlass, p.t);
    Surface s = HitSurface(p, origin, direction);
    float4 clip = mul(_FB_WorldToClip, float4(s.position, 1));
    if (clip.w <= 0 || any(abs(clip.xy) >= clip.w))
        return;
    uint2 pixel = (clip.xy / clip.w * 0.5 + 0.5) * _FB_Size.xy;
    float far = ViewDistance(s.position);
    if (abs(_FB_Emission[pixel].w - far) > far * 0.01 + 0.005 || dot(_FB_Normal[pixel].xyz, s.normal) < 0.7)
        return; // the camera sees something else here
    // a pixel that shows a bigger area gets less light
    float3 view = s.position - _FB_Camera.xyz;
    float range = length(view), side = far * _FB_Camera.w, area = side * side * (far / range) / max(abs(dot(s.geoNormal, view / range)), 0.05);
    uint3 add = (uint3)min(light / area * FOCUS_UNIT + Random2().x, 1e6); // rounds up or down by chance, so weak light doesn't get lost
    pixel.x *= 3;
    InterlockedAdd(_FB_Focused[pixel], add.r);
    InterlockedAdd(_FB_Focused[pixel + uint2(1, 0)], add.g);
    InterlockedAdd(_FB_Focused[pixel + uint2(2, 0)], add.b);
}
#endif
#endif

// Fast rays: one ray for 2 x 2 pixels. Another pixel gets it in every frame, and it gets the light of all four.
bool FastPixel(out uint2 pixel)
{
    uint2 p = DispatchRaysIndex().xy;
    uint turn = (Hash(p.x + Hash(p.y + 77)) + (uint)_FB_Frame.x) & 3;
    pixel = p * 2 + uint2(turn & 1, (turn >> 1) ^ (turn & 1));
    return all(pixel < (uint2)_FB_Size.xy);
}

RAY_PROGRAM
void GlobalIllumination()
{
    uint2 pixel = DispatchRaysIndex().xy;
    SeedPixel(pixel, 3);
    Surface s;
    float3 v;
    float4 result = 0;
    if (!Masked(pixel, 1) && CameraSurface(pixel, s, v))
    {
        // Baked lights: URP takes them from the lightmap, and our light replaces the lightmap. So we add them here.
        // This has to come before the bounce, it is slow on AMD otherwise.
        float3 diffuse, specular;
        uint seed = s_seed;
        #ifdef FB_INSIDE
        // URP already draws the light on the front, so only add the light from behind.
        Surface start = s, back = s;
        float3 share;
        s.through = 0;
        int moved = Scatter(start, share);
        if (moved == OTHER_SIDE)
            back = start;
        else
            back.through.w = 1;
        float3 behind = 0;
        if (moved == OTHER_SIDE || any(back.through.rgb > 0))
            DirectLight(back, v, true, ALL_LIGHTS, 256, false, 0, behind, specular);
        if (moved == OTHER_SIDE)
            behind *= share;
        #endif
        DirectLight(s, v, false, ONLY_BAKED, 256, false, 0, diffuse, specular);
        #ifdef FB_INSIDE
        diffuse += behind;
        s = start;
        share *= ChooseSide(s);
        #else
        s_seed = seed;
        #endif
        if (_FB_Size.z == 0)
        {
            float glow;
            float3 d = MatteDirection(s, Random2(), glow);
            result.rgb = Bounce(s, d, glow, true, 0, 0.5, result.w);
            #ifdef FB_INSIDE
            result.rgb *= share;
            #endif
        }
        result.rgb += diffuse;
        #ifdef FB_GLASS
        result.rgb += FocusedLightAt(pixel) * _FB_AmbientMode.w;
        #endif
    }
    _FB_Diffuse[pixel] = Average(BEFORE(_FB_Diffuse)[pixel], result);
}

RAY_PROGRAM
void GlobalIlluminationFast()
{
    uint2 pixel;
    Surface s;
    float3 v;
    if (!FastPixel(pixel) || Masked(pixel, 1) || !CameraSurface(pixel, s, v))
        return;
    SeedPixel(pixel, 6);
    float far, glow;
    #ifdef FB_INSIDE
    float3 share;
    Scatter(s, share);
    share *= ChooseSide(s);
    #else
    float share = 1;
    #endif
    float3 d = MatteDirection(s, Random2(), glow);
    float3 light = Bounce(s, d, glow, true, 0, 0.5, far) * share * 4;
    _FB_Diffuse[pixel] = BEFORE(_FB_Diffuse)[pixel] + float4(light, far);
}

float _FB_CoatFrom;

RAY_PROGRAM
void Reflections()
{
    uint2 pixel = DispatchRaysIndex().xy;
    SeedPixel(pixel, 4);
    Surface s;
    float3 v;
    float4 result = 0;
    bool seen = !Masked(pixel, 2) && CameraSurface(pixel, s, v);
    float least = _FB_Frame.w;
    #ifdef FB_COAT
    if (seen && s.coat > 0)
    {
        least = _FB_CoatFrom; // a rough layer below the coat needs its own rays too
        // URP uses one picture for both layers, so each ray picks one of the two.
        float3 below;
        float top;
        CoatShares(s, saturate(dot(s.normal, v)), below, top);
        top *= smoothstep(least, least + 0.2, 1 - s.coatRoughness);
        if (Random2().x * (Luminance(below) * smoothstep(least, least + 0.2, 1 - s.roughness) + top) < top)
            s.roughness = s.coatRoughness;
    }
    #endif
    if (seen && 1 - s.roughness >= least)
    {
        float alpha = s.roughness * s.roughness;
        float glow = 1;
        float3 d = alpha < 1e-3 ? reflect(-v, s.normal) : GlossyDirection(s, v, alpha, Random2(), glow);
        if (dot(d, s.normal) <= 0)
            d = reflect(-v, s.normal);
        d = Outside(s, d);
        result.rgb = LimitBright(Gather(Above(s, d), d, false, distance(s.position, _FB_Camera.xyz) * _FB_Camera.w, max(alpha, _FB_Camera.w),
            (int)_FB_Frame.y, result.w) * glow);
    }
    _FB_Specular[pixel] = Average(BEFORE(_FB_Specular)[pixel], result);
}

// share: number of pixels for this ray
#ifdef FB_INSIDE
#define FROM , Surface from, float3 comesOut
#define FROM_HERE , from, comesOut
#else
#define FROM
#define FROM_HERE
#endif
void PathBounce(Surface s, float3 v, float3 specularAlbedo, float share, inout float4 diffuse, inout float4 specular FROM)
{
    float ps = Luminance(specularAlbedo), chance = clamp(ps / max(ps + Luminance(s.diffuse), 1e-4), 0.25, 0.75);
    if (s.metallic > 0.99)
        chance = 1;
    if (s.flags & NO_REFLECTION)
        chance = 0;
    share *= s.occlusion;
    float2 u = Random2(), pick = Random2();
    float cone = distance(s.position, _FB_Camera.xyz) * _FB_Camera.w;
    bool matte = pick.x >= chance;
    float alpha = s.roughness * s.roughness;
    float3 d, weight = share / (1 - chance);
    float glow = 1;
    if (matte)
    {
        #ifdef FB_INSIDE
        s = from;
        weight *= comesOut * ChooseSide(s);
        #endif
        d = MatteDirection(s, u, glow);
    }
    else
    {
        weight = share / (specularAlbedo * chance);
        #ifdef FB_COAT
        float3 layer = 0;
        if (s.coat > 0)
        {
            // Picks one of the two layers by chance.
            float top;
            CoatShares(s, saturate(dot(s.normal, v)), layer, top);
            float first = clamp(top / max(top + Luminance(layer), 1e-6), 0.1, 0.9);
            bool coated = Random2().x < first;
            layer = coated ? top / first : layer / (1 - first);
            if (coated)
                alpha = s.coatRoughness * s.coatRoughness;
        }
        #endif
        d = alpha < 1e-3 ? reflect(-v, s.normal) : GlossyDirection(s, v, alpha, u, glow);
        #ifdef FB_COAT
        if (s.coat > 0)
        {
            weight *= layer;
            if (dot(d, s.normal) <= 0)
                d = reflect(-v, s.normal);
        }
        else
        #endif
        weight *= Fresnel(s.f0, dot(normalize(v + d), v)) * ManyBounces(s.f0, s.roughness,
            saturate(dot(s.normal, v))) * SmithG1(max(dot(s.normal, d), 1e-4), max(alpha, 1e-3));
        if (dot(d, s.normal) <= 0)
            return;
    }
    float far; // only one TraceRay for all of them, see above
    float4 light = float4(Bounce(s, d, glow, matte, cone, matte ? 0.5 : max(alpha, _FB_Camera.w), far) * weight, 0);
    light.w = far;
    if (matte)
        diffuse += light;
    else
        specular += light;
}

// Divided by the color of the material, so the noise filter doesn't blur textures. FrameBoostRayCompose.shader multiplies it again.
RAY_PROGRAM
void PathTracing()
{
    uint2 pixel = DispatchRaysIndex().xy;
    SeedPixel(pixel, 5);
    Surface s;
    float3 v;
    float4 diffuse = 0, specular = 0;
    if (CameraSurface(pixel, s, v))
    {
        float3 specularAlbedo = max(_FB_SpecularAlbedo[pixel].rgb, 1e-3);
        #ifdef FB_INSIDE
        Surface from = s;
        float3 comesOut;
        bool moved = Scatter(from, comesOut) != 0;
        for (int k = moved ? 0 : 1; k < 2; k++) // the matte light comes from the point where it went in, the highlight from here
        {
            Surface place = s;
            if (k == 0)
                place = from;
            float3 matte;
            DirectLight(place, v, true, ALL_LIGHTS, 256, false, 0, matte, specular.rgb);
            if (k == 0 || !moved)
                diffuse.rgb = matte * comesOut;
        }
        #else
        DirectLight(s, v, true, ALL_LIGHTS, 256, false, 0, diffuse.rgb, specular.rgb);
        #endif
        specular.rgb *= s.f0 / specularAlbedo;
        if (s.flags & NO_REFLECTION)
            specular.rgb += _FB_FlatReflection.rgb * UrpSpecularAlbedo(s, saturate(dot(s.normal, v))) * s.occlusion / specularAlbedo;
        #ifdef FB_GLASS
        diffuse.rgb += FocusedLightAt(pixel);
        #endif
        #ifndef FB_GLASS // With glass this gets very big, so PathTracingFast does the work then.
        if (_FB_Size.z == 0)
            PathBounce(s, v, specularAlbedo, 1, diffuse, specular FROM_HERE);
        #endif
        #ifdef FB_COAT
        diffuse.rgb *= UnderCoat(s, v);
        #endif
        diffuse.rgb = LimitBright(diffuse.rgb);
        specular.rgb = LimitBright(specular.rgb);
    }
    _FB_Diffuse[pixel] = Average(BEFORE(_FB_Diffuse)[pixel], diffuse);
    _FB_Specular[pixel] = Average(BEFORE(_FB_Specular)[pixel], specular);
}

RAY_PROGRAM
void PathTracingFast()
{
    uint2 pixel;
    Surface s;
    float3 v;
    bool inside = FastPixel(pixel);
    float share = 4;
    #ifdef FB_GLASS
    if (_FB_Size.z == 0)
    {
        pixel = DispatchRaysIndex().xy;
        inside = true;
        share = 1;
    }
    #endif
    if (!inside || !CameraSurface(pixel, s, v))
        return;
    SeedPixel(pixel, 7);
    float4 diffuse = 0, specular = 0;
    #ifdef FB_INSIDE
    Surface from = s;
    float3 comesOut;
    Scatter(from, comesOut);
    #endif
    PathBounce(s, v, max(_FB_SpecularAlbedo[pixel].rgb, 1e-3), share, diffuse, specular FROM_HERE);
    #ifdef FB_COAT
    diffuse.rgb *= UnderCoat(s, v);
    #endif
    _FB_Diffuse[pixel] = Add(BEFORE(_FB_Diffuse)[pixel], diffuse);
    _FB_Specular[pixel] = Add(BEFORE(_FB_Specular)[pixel], specular);
}
#endif
