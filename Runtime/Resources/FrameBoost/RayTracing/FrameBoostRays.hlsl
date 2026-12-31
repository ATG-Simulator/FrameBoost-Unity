#ifndef FRAMEBOOST_RAYS_INCLUDED
#define FRAMEBOOST_RAYS_INCLUDED

// The hit shader can only write here. If it reads something from the ray, AMD's RDNA 2 cards crash.
// So we hide two numbers in the ray: its length is 1 + how wide it is, and TMin is a tiny random number.
#define RANDOM_TO_TMIN 3e-5
struct Payload
{
    float t;          // distance, below 0 = hit nothing
    uint albedoMetal; // square root of the color, metallic
    uint normal;
    uint geoNormal;
    float smoothness; // also says what it is: 10 and more = glass, -2 and less = terrain, -100 and less = clear coat (see PackCoat)
    uint3 more;       // see PackMore, glass uses these for other things
};

// switches of the material
#define NO_HIGHLIGHT 1
#define NO_REFLECTION 2
#define NO_SHADOW 4   // gets no shadows
#define SPECULAR 8    // uses the specular workflow

// Three numbers in one float, so the ray doesn't get bigger.
float PackCoat(float strength, float coatSmoothness,
    float smoothness) { uint3 u = (uint3)(saturate(float3(smoothness, coatSmoothness, strength)) * float3(255, 127, 63) + 0.5);
    return -100.0 - (u.x | u.y << 8 | u.z << 15); }
bool IsCoated(float smoothness) { return smoothness <= -100; }
float3 UnpackCoat(float packed) { uint u = (uint)(-packed - 99.5); return float3(u >> 15, u >> 8 & 127, u & 255) / float3(63, 127, 255); }

uint Hash(uint x) { x = x * 747796405u + 2891336453u; x = ((x >> ((x >> 28u) + 4u)) ^ x) * 277803737u; return (x >> 22u) ^ x; }

uint PackUnorm4(float4 v)
{
    uint4 u = (uint4)(saturate(v) * 255.0 + 0.5);
    return u.x | u.y << 8 | u.z << 16 | u.w << 24;
}
float4 UnpackUnorm4(uint u) { return float4(u & 255, u >> 8 & 255, u >> 16 & 255, u >> 24) / 255.0; }

uint PackDirection(float3 n)
{
    n /= abs(n.x) + abs(n.y) + abs(n.z);
    float2 p = n.z >= 0 ? n.xy : (1 - abs(n.yx)) * (n.xy >= 0 ? 1 : -1);
    uint2 u = (uint2)(saturate(p * 0.5 + 0.5) * 65535.0 + 0.5);
    return u.x | u.y << 16;
}

uint3 PackMore(float3 emission, float occlusion, uint flags, float3 specular)
{
    uint3 e = f32tof16(clamp(emission, 0, 65504));
    return uint3(e.x | e.y << 16, e.z | (uint)(saturate(occlusion) * 127 + 0.5) << 16 | flags << 23, PackUnorm4(float4(sqrt(saturate(specular)), 0)));
}

float3 UnpackDirection(uint u)
{
    float2 p = float2(u & 0xffff, u >> 16) / 65535.0 * 2 - 1;
    float3 n = float3(p, 1 - abs(p.x) - abs(p.y));
    float t = saturate(-n.z);
    n.xy += n.xy >= 0 ? -t : t;
    return normalize(n);
}
#endif
