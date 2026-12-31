// Finds out what a ray hits, without ray tracing cores. For WebGPU, browsers can't use the cores yet.
// FrameBoostSoftScene.cs puts all triangles into a tree of boxes. A ray only looks into the boxes that it touches.
// First comes a tree with all objects, then every object has its own tree with its triangles.
#ifndef FRAMEBOOST_SOFT_RAYS_INCLUDED
#define FRAMEBOOST_SOFT_RAYS_INCLUDED

struct SoftNode { float3 low; uint first; float3 high; uint count; }; // count 0: first and first + 1 are the two smaller boxes
struct SoftObject
{
    float4 toWorld[3], toObject[3];
    uint root, material, mask, flags;
};
// the names are the same as in FrameBoostRayHit.shader
struct SoftMaterial
{
    float4 baseMapST, baseColor, specColor, emissionColor;
    float4 maps, kind, more;
    float bumpScale, metallic, smoothness, cutoff;
    float occlusionStrength, coat, coatSmoothness, unused;
    int baseMap, bumpMap, glossMap, emissionMap; // place in _FB_SoftColors or _FB_SoftData, -1 = none
    int occlusionMap, coatMap, unused1, unused2;
};
struct SoftTriangle { uint4 corner[3]; }; // position, color with 8 bits each
struct SoftCorners { uint4 corner[3]; };   // normal, tangent, uv
StructuredBuffer<SoftNode> _FB_SoftNodes;
StructuredBuffer<SoftTriangle> _FB_SoftTriangles;
StructuredBuffer<SoftCorners> _FB_SoftCorners; // same order as the triangles
StructuredBuffer<SoftObject> _FB_SoftObjects;
StructuredBuffer<SoftMaterial> _FB_SoftMaterials;
Texture2DArray<float4> _FB_SoftColors, _FB_SoftData;
SamplerState sampler_LinearRepeat;
int _FB_SoftRoot; // where the tree with all objects starts, -1 = there are none

#define OBJECT_TWO_SIDED 1
#define OBJECT_FLIPPED 2
#define OBJECT_HOLES 4 // cut out or see-through

#define RayDesc SoftRay
struct SoftRay { float3 Origin; float TMin; float3 Direction; float TMax; };
#undef RAY_FLAG_FORCE_OPAQUE
#define RAY_FLAG_FORCE_OPAQUE 0x01
#define RAY_FLAG_ACCEPT_FIRST_HIT_AND_END_SEARCH 0x04
#define RAY_FLAG_SKIP_CLOSEST_HIT_SHADER 0x08
#define RAY_FLAG_CULL_BACK_FACING_TRIANGLES 0x10
#define RAY_FLAG_CULL_FRONT_FACING_TRIANGLES 0x20
#define TraceRay(scene, flags, mask, a, b, c, ray, p) SoftTrace(flags, mask, ray, p)

float4 SoftRead(Texture2DArray<float4> maps, int map, float2 uv, float area)
{
    float3 size;
    maps.GetDimensions(size.x, size.y, size.z);
    return maps.SampleLevel(sampler_LinearRepeat, float3(uv, map), max(0, 0.5 * log2(max(area * size.x * size.y, 1e-20))));
}

float3 SoftNormal(float4 packed, float scale)
{
    float2 xy = float2(packed.r * packed.a, packed.g) * 2 - 1;
    return float3(xy * scale, max(sqrt(1 - saturate(dot(xy, xy))), 1e-6));
}

float SoftCover(SoftMaterial m, float4 c)
{
    return saturate(m.kind.z == 2 || m.kind.z == 5 ? max(c.r, max(c.g, c.b)) * (m.kind.z == 2 ? c.a : 1) : m.kind.z == 3 ? 1 - dot(c.rgb, 1 / 3.0) : c.a);
}

float2 SoftUv(uint4 corner) { return asfloat(corner.zw); }

float4 SoftColor(SoftMaterial m, SoftTriangle t, float3 w)
{
    return m.kind.w == 0 ? 1 : UnpackUnorm4(t.corner[0].w) * w.x + UnpackUnorm4(t.corner[1].w) * w.y + UnpackUnorm4(t.corner[2].w) * w.z;
}

// Is there a hole at this place?
bool SoftHole(SoftObject object, uint found, float2 at, float random, uint number)
{
    SoftMaterial m = _FB_SoftMaterials[object.material];
    float3 w = float3(1 - at.x - at.y, at);
    SoftCorners c0 = _FB_SoftCorners[found];
    float2 uv = SoftUv(c0.corner[0]) * w.x + SoftUv(c0.corner[1]) * w.y + SoftUv(c0.corner[2]) * w.z;
    float4 c = m.baseMap < 0 ? 1 : _FB_SoftColors.SampleLevel(sampler_LinearRepeat, float3(uv * m.baseMapST.xy + m.baseMapST.zw, m.baseMap), 0);
    c.a = m.maps.w > 0 ? 1 : m.maps.y > 1 ? 1 - c.a : c.a;
    c *= m.baseColor * SoftColor(m, _FB_SoftTriangles[found], w);
    float limit = m.kind.z > 0 ? frac(random + Hash(found + Hash(number)) * 2.3283064365e-10) : m.cutoff;
    return (m.kind.z > 0 ? SoftCover(m, c) : c.a) <= limit;
}

// distance to a box, 1e30 = the ray misses it
float SoftBox(SoftNode n, float3 origin, float3 inverse, float tMin, float tMax)
{
    float3 a = (n.low - origin) * inverse, b = (n.high - origin) * inverse, near = min(a, b), far = max(a, b);
    float t0 = max(max(near.x, near.y), max(near.z, tMin)), t1 = min(min(far.x, far.y), min(far.z, tMax));
    return t0 <= t1 * 1.0000004 ? t0 : 1e30;
}

float3 SoftInverse(float3 d) { return 1 / (abs(d) < 1e-20 ? 1e-20 : d); }

// Tells the ray what is there, same as Surface in FrameBoostRayHit.shader.
void SoftSurface(inout Payload p, SoftObject object, uint found, float2 at, bool back, float t, float3 direction)
{
    SoftMaterial m = _FB_SoftMaterials[object.material];
    SoftTriangle tri = _FB_SoftTriangles[found];
    SoftCorners corners = _FB_SoftCorners[found];
    float3 p0 = asfloat(tri.corner[0].xyz), p1 = asfloat(tri.corner[1].xyz), p2 = asfloat(tri.corner[2].xyz);
    uint4 c0 = corners.corner[0], c1 = corners.corner[1], c2 = corners.corner[2];
    float3 w = float3(1 - at.x - at.y, at);
    float3x3 toWorld = float3x3(object.toWorld[0].xyz, object.toWorld[1].xyz, object.toWorld[2].xyz),
        toObject = float3x3(object.toObject[0].xyz, object.toObject[1].xyz, object.toObject[2].xyz);
    float3 geo = cross(mul(toWorld, p1 - p0), mul(toWorld, p2 - p0));
    float area = length(geo);
    geo /= max(area, 1e-20);
    if (dot(geo, direction) > 0)
        geo = -geo;
    float rayLength = length(direction);
    float cone = max(rayLength - 1, 0) * rayLength / max(abs(dot(geo, direction)), 0.05 * rayLength);
    p.t = t * rayLength;

    float2 uv0 = SoftUv(c0) * m.baseMapST.xy, uv1 = SoftUv(c1) * m.baseMapST.xy, uv2 = SoftUv(c2) * m.baseMapST.xy;
    float2 uv = uv0 * w.x + uv1 * w.y + uv2 * w.z + m.baseMapST.zw, e0 = uv1 - uv0, e1 = uv2 - uv0;
    float covered = abs(e0.x * e1.y - e0.y * e1.x) / max(area, 1e-20) * cone * cone * (m.maps.w < 0 ? 0.25 : 1);
    float3 normal = normalize(mul(UnpackDirection(c0.x) * w.x + UnpackDirection(c1.x) * w.y + UnpackDirection(c2.x) * w.z, toObject));
    float smoothness = m.smoothness, metallic = m.metallic, occlusion = 1;
    if (m.bumpMap >= 0)
    {
        // the last bit of the tangent says in which direction the other one goes
        float3 t = normalize(mul(toWorld, UnpackDirection(c0.y & ~1u) * w.x + UnpackDirection(c1.y & ~1u) * w.y + UnpackDirection(c2.y & ~1u) * w.z));
        float3 bt = cross(normal, t) * ((c0.y & 1) != 0 ? -1 : 1) * (determinant(toWorld) < 0 ? -1 : 1), n;
        float4 drawn = SoftRead(_FB_SoftData, m.bumpMap, uv, covered);
        if (m.maps.x > 1)
        {
            n = float3(drawn.xy * 2 - 1, 1 - drawn.z * 2);
            smoothness = drawn.a;
        }
        else
            n = SoftNormal(drawn, m.bumpScale);
        normal = normalize(t * n.x + bt * n.y + normal * n.z);
    }
    if (back != (m.more.z > 0))
        normal = -normal;
    p.normal = PackDirection(normal);
    p.geoNormal = PackDirection(geo);

    float4 base = m.baseMap < 0 ? 1 : SoftRead(_FB_SoftColors, m.baseMap, uv, covered);
    float alpha = base.a;
    if (m.maps.y > 1)
        base.a = 1 - base.a;
    base *= m.baseColor * SoftColor(m, tri, w);
    bool specular = m.kind.y > 0;
    float3 f0 = 0;
    float4 gloss = m.glossMap < 0 ? 1 : SoftRead(_FB_SoftData, m.glossMap, uv, covered);
    if (m.maps.y > 1)
    {
        f0 = gloss.rgb;
        specular = gloss.g + gloss.b > 0;
        metallic = (gloss.r - 0.04) / 0.96;
        occlusion = gloss.a;
    }
    else
    {
        if (specular)
            f0 = m.glossMap < 0 ? m.specColor.rgb : gloss.rgb;
        else if (m.glossMap >= 0)
            metallic = gloss.r;
        smoothness *= m.maps.w > 0 ? alpha : gloss.a;
    }
    if (m.occlusionMap >= 0)
        occlusion = lerp(1, SoftRead(_FB_SoftData, m.occlusionMap, uv, covered).g, m.occlusionStrength);
    uint flags = (uint)m.more.y;
    float3 emission = m.emissionColor.rgb;
    if (m.emissionMap >= 0)
        emission *= SoftRead(_FB_SoftColors, m.emissionMap, uv, covered).rgb;
    if (m.kind.x > 0)
    {
        emission = m.kind.z == 3 ? 0 : m.kind.z >= 2 ? base.rgb * (m.kind.z == 2 ? base.a : 1) / max(SoftCover(m, base), 1e-4) : base.rgb;
        base.rgb = f0 = 0;
        smoothness = 0;
        specular = true; // reflects nothing
        flags = NO_HIGHLIGHT | NO_REFLECTION;
    }
    p.albedoMetal = PackUnorm4(float4(sqrt(saturate(base.rgb)), metallic));
    p.smoothness = saturate(smoothness);
    #ifdef FB_COAT
    if (m.coat > 0)
    {
        float2 coat = (m.coatMap < 0 ? 1 : SoftRead(_FB_SoftData, m.coatMap, uv, covered).rg) * float2(m.coat, m.coatSmoothness);
        p.smoothness = PackCoat(coat.x, coat.y, smoothness);
    }
    #endif
    p.more = PackMore(emission, occlusion, flags | (specular ? SPECULAR : 0), f0);
}

#define SOFT_STACK 48
void SoftTrace(uint flags, uint mask, SoftRay ray, inout Payload p)
{
    p.t = -1;
    if (_FB_SoftRoot < 0)
        return;
    uint stack[SOFT_STACK];
    int top = 0, leave = 0;    // leave: when only this many boxes are left, we are done with this object
    uint node = _FB_SoftRoot, hitTriangle = 0, hitNumber = 0, number = 0;
    float2 hitAt = 0;
    float best = ray.TMax;
    bool hit = false, hitBack = false, inside = false; // inside: in the tree of one object
    float3 origin = ray.Origin, direction = ray.Direction, inverse = SoftInverse(direction);
    SoftObject object = (SoftObject)0;
    [loop]
    for (int step = 0; step < 2048; step++)
    {
        SoftNode n = _FB_SoftNodes[node];
        if (n.count == 0)
        {
            float a = SoftBox(_FB_SoftNodes[n.first], origin, inverse, ray.TMin, best), b = SoftBox(_FB_SoftNodes[n.first + 1], origin, inverse, ray.TMin, best);
            if (a < 1e30 || b < 1e30)
            {
                bool second = b < a;
                node = n.first + (second ? 1 : 0);
                if (a < 1e30 && b < 1e30 && top < SOFT_STACK)
                    stack[top++] = n.first + (second ? 0 : 1);
                continue;
            }
        }
        else if (!inside)
        {
            object = _FB_SoftObjects[n.first];
            if ((object.mask & mask) != 0)
            {
                number = n.first;
                inside = true;
                leave = top;
                origin = float3(dot(object.toObject[0], float4(ray.Origin, 1)), dot(object.toObject[1], float4(ray.Origin, 1)), dot(object.toObject[2], float4(ray.Origin, 1)));
                direction = float3(dot(object.toObject[0].xyz, ray.Direction), dot(object.toObject[1].xyz, ray.Direction), dot(object.toObject[2].xyz, ray.Direction));
                inverse = SoftInverse(direction);
                node = object.root;
                continue;
            }
        }
        else
        {
            for (uint i = 0; i < n.count; i++)
            {
                SoftTriangle tri = _FB_SoftTriangles[n.first + i];
                float3 p0 = asfloat(tri.corner[0].xyz), e1 = asfloat(tri.corner[1].xyz) - p0, e2 = asfloat(tri.corner[2].xyz) - p0;
                float3 q = cross(direction, e2);
                float det = dot(e1, q);
                bool back = (det < 0) != ((object.flags & OBJECT_FLIPPED) != 0);
                if (det == 0 || ((object.flags & OBJECT_TWO_SIDED) == 0 && (flags & (back ? RAY_FLAG_CULL_BACK_FACING_TRIANGLES : RAY_FLAG_CULL_FRONT_FACING_TRIANGLES)) != 0))
                    continue;
                float3 s = origin - p0, r = cross(s, e1);
                float2 at = float2(dot(s, q), dot(direction, r)) / det;
                float t = dot(e2, r) / det;
                if (at.x < -1e-5 || at.y < -1e-5 || at.x + at.y > 1.00001 || // a tiny bit more, or rays slip through between two triangles
                     t <= ray.TMin || t >= best)
                    continue;
                if ((object.flags & OBJECT_HOLES) != 0 && (flags & RAY_FLAG_FORCE_OPAQUE) == 0 && SoftHole(object, n.first + i, at, ray.TMin / RANDOM_TO_TMIN, number))
                    continue;
                hit = true;
                best = t;
                hitAt = at;
                hitBack = back;
                hitTriangle = n.first + i;
                hitNumber = number;
            }
            if (hit && (flags & RAY_FLAG_ACCEPT_FIRST_HIT_AND_END_SEARCH) != 0)
                break;
        }
        if (inside && top == leave)
        {
            inside = false;
            origin = ray.Origin;
            direction = ray.Direction;
            inverse = SoftInverse(direction);
        }
        if (top == 0)
            break;
        node = stack[--top];
    }
    if (!hit)
        return;
    p.t = 0;
    if ((flags & RAY_FLAG_SKIP_CLOSEST_HIT_SHADER) == 0)
        SoftSurface(p, _FB_SoftObjects[hitNumber], hitTriangle, hitAt, hitBack, best, ray.Direction);
}
#endif
