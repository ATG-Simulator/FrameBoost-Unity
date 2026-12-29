#ifndef FRAMEBOOST_RAYS_INCLUDED
#define FRAMEBOOST_RAYS_INCLUDED

// Only results, from the surface to the ray. AMD's RDNA 2 hangs when the hit shader reads something that the ray has put in here, so two things
// travel in the ray itself: the length of the direction is 1 + the width of the ray at the start, and TMin is a random number, made tiny.
#define RANDOM_TO_TMIN 1e-5
struct Payload
{
    float t;          // distance, below 0 = nothing was hit
    uint albedoMetal; // square root of the colour, metallic
    uint normal;
    uint geoNormal;
    float smoothness; // minus 2 on a terrain
    float3 emission;
};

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
float3 UnpackDirection(uint u)
{
    float2 p = float2(u & 0xffff, u >> 16) / 65535.0 * 2 - 1;
    float3 n = float3(p, 1 - abs(p.x) - abs(p.y));
    float t = saturate(-n.z);
    n.xy += n.xy >= 0 ? -t : t;
    return normalize(n);
}
#endif
