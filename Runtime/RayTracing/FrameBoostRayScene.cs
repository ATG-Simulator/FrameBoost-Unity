#if UNITY_STANDALONE_WIN || UNITY_EDITOR || UNITY_WEBGL
// The acceleration structure for all rays, plus materials and lights.
// Every object is added with the twins of its materials, see FrameBoostRayMaterial.cs.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Jobs;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
#if UNITY_WEBGL && !UNITY_EDITOR
using RayTracingAccelerationStructure = FrameBoost.FrameBoostSoftScene;
#endif

namespace FrameBoost
{
    sealed class FrameBoostRayScene : IDisposable
    {
        // must match FrameBoostRayPrograms.hlsl
        internal const uint Visible = 1, CastsShadows = 2, OnlyIndirect = 4, CastsShadowsTwoSided = 8, GlassSeen = 16, GlassShadow = 32, StandIn = 64, NoRay = 128;

        bool _glass;
        // on: glass refracts, off: plain transparency
        internal bool Glass
        {
            get => _glass;
            set
            {
                if (_glass == value)
                    return;
                _glass = value;
                foreach (var t in _twins)
                    if (t.Key != null)
                        Copy(t.Key, t.Value);
                foreach (Entry e in _meshes)
                    e.mesh = null; // forces the copy to be rebuilt
                foreach (Entry e in _characters)
                    e.mesh = null;
            }
        }

        internal bool HasGlass
        {
            get
            {
                foreach (Twin t in _twins.Values)
                    if (t.glass)
                        return true;
                return false;
            }
        }

        internal const int MaxFocus = 4;
        internal int FocusCount { get; private set; }
        internal readonly Vector4[] FocusAt = new Vector4[MaxFocus], FocusSize = new Vector4[MaxFocus];

        // Finds the nearest glass objects that can cast caustics from the main light.
        internal void FindFocus(Vector3 eye)
        {
            FocusCount = 0;
            bool any = false;
            foreach (Twin t in _twins.Values)
                any |= t.focuses;
            if (!any)
                return;
            foreach (Entry e in _meshes)
                Focus(e, eye);
            foreach (Entry e in _characters)
                Focus(e, eye);
        }

        void Focus(Entry e, Vector3 eye)
        {
            if ((e.mask & Visible) == 0 || (e.mask & (CastsShadows | CastsShadowsTwoSided)) == 0)
                return;
            bool focuses = false;
            foreach (Material m in e.drawn)
                focuses |= m != null && _twins.TryGetValue(m, out Twin t) && t.focuses;
            if (!focuses)
                return;
            Bounds b = e.renderer.bounds;
            Vector4 at = b.center, size = b.extents * 1.01f + Vector3.one * 0.001f;
            at.w = b.SqrDistance(eye);
            if (FocusCount == MaxFocus && FocusAt[MaxFocus - 1].w <= at.w)
                return;
            int i = FocusCount < MaxFocus ? FocusCount++ : MaxFocus - 1;
            for (; i > 0 && FocusAt[i - 1].w > at.w; i--)
                (FocusAt[i], FocusSize[i]) = (FocusAt[i - 1], FocusSize[i - 1]);
            (FocusAt[i], FocusSize[i]) = (at, size);
        }

        internal const int MaxGlow = 128, GlowSize = 7;
        internal int GlowCount { get; private set; }
        internal readonly Vector4[] Glow = new Vector4[MaxGlow * GlowSize]; // _FB_Glow in FrameBoostRayPrograms.hlsl
        readonly float[] _glowOrder = new float[MaxGlow];
        readonly Vector4[] _found = new Vector4[MaxGlow * GlowSize];
        internal const int GroupSize = 8;
        internal readonly Vector4[] GlowGroup = new Vector4[MaxGlow / GroupSize * 2];
        readonly int[] _place = new int[MaxGlow];

        readonly Dictionary<(Mesh, int), List<Bounds>> _lamps = new();

        // String lights are often one big mesh that is mostly air. This splits it into one box per lamp.
        // The mesh is on the GPU, so the readback arrives a few frames later.
        // shortcut: each mesh is read only once. If a script changes it later, the boxes stay the same.
        List<Bounds> Lamps(Mesh mesh, int sub, float scale)
        {
            if (_lamps.TryGetValue((mesh, sub), out List<Bounds> lamps))
                return lamps;
            _lamps.Add((mesh, sub), lamps = new List<Bounds>());
            int stream = mesh.GetVertexAttributeStream(VertexAttribute.Position), at = mesh.GetVertexAttributeOffset(VertexAttribute.Position);
            SubMeshDescriptor part = mesh.GetSubMesh(sub);
            if (stream < 0 || mesh.GetVertexAttributeFormat(VertexAttribute.Position) != VertexAttributeFormat.Float32
                || part.topology != MeshTopology.Triangles || part.indexCount == 0)
                return lamps;
            int stride = mesh.GetVertexBufferStride(stream), wide = mesh.indexFormat == IndexFormat.UInt16 ? 2 : 4;
            GraphicsBuffer indices = mesh.GetIndexBuffer(), vertices = mesh.GetVertexBuffer(stream);
            AsyncGPUReadback.Request(indices, part.indexCount * wide, part.indexStart * wide, i =>
            {
                byte[] triangles = i.hasError ? null : i.GetData<byte>().ToArray();
                indices.Dispose();
                AsyncGPUReadback.Request(vertices, v =>
                {
                    if (triangles != null && !v.hasError)
                        Split(triangles, wide, part.baseVertex, v.GetData<byte>(), stride, at, LampCell / Mathf.Max(scale, 1e-6f), lamps);
                    vertices.Dispose();
                });
            });
            return lamps;
        }

        const float LampCell = 0.5f; // in meters
        const int MaxLamps = 1024;

        // Sorts the triangles into a grid. Each cell with triangles becomes one box.
        internal static void Split(byte[] triangles, int wide, int first, NativeArray<byte> vertices, int stride, int at, float cell, List<Bounds> lamps)
        {
            var cells = new Dictionary<Vector3Int, Bounds>();
            for (int t = 0; t + 3 * wide <= triangles.Length; t += 3 * wide)
            {
                Vector3 a = Corner(0), b = Corner(1), c = Corner(2);
                Vector3Int key = Vector3Int.FloorToInt((a + b + c) / (3 * cell));
                if (!cells.TryGetValue(key, out Bounds box))
                    box = new Bounds(a, Vector3.zero);
                box.Encapsulate(a);
                box.Encapsulate(b);
                box.Encapsulate(c);
                cells[key] = box;
                if (cells.Count > MaxLamps)
                    return; // an emissive landscape, not a lamp

                Vector3 Corner(int n) => MemoryMarshal.Read<Vector3>(vertices.AsReadOnlySpan().Slice((first
                    + (wide == 2 ? BitConverter.ToUInt16(triangles, t + n * 2) : BitConverter.ToInt32(triangles, t + n * 4))) * stride + at, 12));
            }
            lamps.AddRange(cells.Values);
        }

        // Finds the brightest emitters around the camera, so that rays can be aimed at them.
        internal void FindGlow(Vector3 eye)
        {
            GlowCount = 0;
            foreach (Entry e in _meshes)
                if (e.glows)
                    AddGlow(e, eye);
            foreach (Entry e in _characters)
                if (e.glows)
                    AddGlow(e, eye);
            GroupGlow();
        }

        // Groups lamps that are close to each other.
        void GroupGlow()
        {
            for (int i = 0; i < GlowCount; i++)
                _place[i] = i;
            SortGlow(0, GlowCount);
            for (int i = 0; i < GlowCount; i++)
                Array.Copy(_found, _place[i] * GlowSize, Glow, i * GlowSize, GlowSize);
            Array.Clear(Glow, GlowCount * GlowSize, Glow.Length - GlowCount * GlowSize); // the last group can have empty slots
            for (int first = 0; first < GlowCount; first += GroupSize)
            {
                int end = Mathf.Min(first + GroupSize, GlowCount);
                Vector3 center = default;
                float power = 0, size = 0, radius = 0;
                for (int i = first; i < end; i++)
                {
                    Vector4 lamp = Glow[i * GlowSize];
                    center += (Vector3)lamp * lamp.w;
                    power += lamp.w;
                }
                center /= power;
                for (int i = first; i < end; i++)
                {
                    Vector4 lamp = Glow[i * GlowSize];
                    float away = ((Vector3)lamp - center).magnitude, lampSize = Glow[i * GlowSize + 2].w;
                    size += (away * away + lampSize) * lamp.w / power;
                    radius = Mathf.Max(radius, away + Mathf.Sqrt(lampSize));
                }
                GlowGroup[first / GroupSize * 2] = V(center, power);
                GlowGroup[first / GroupSize * 2 + 1] = new Vector4(size, radius * 1.001f);
            }
        }

        // Splits the lamps in half along their longest axis, recursively.
        void SortGlow(int first, int count)
        {
            if (count <= GroupSize)
                return;
            Vector3 low = Vector3.positiveInfinity, high = Vector3.negativeInfinity;
            for (int i = first; i < first + count; i++)
            {
                Vector3 at = _found[_place[i] * GlowSize];
                low = Vector3.Min(low, at);
                high = Vector3.Max(high, at);
            }
            Vector3 wide = high - low;
            int axis = wide.x >= wide.y && wide.x >= wide.z ? 0 : wide.y >= wide.z ? 1 : 2;
            for (int i = first; i < first + count; i++)
                _glowOrder[i] = _found[_place[i] * GlowSize][axis];
            Array.Sort(_glowOrder, _place, first, count);
            int half = (count / GroupSize + 1) / 2 * GroupSize;
            SortGlow(first, half);
            SortGlow(first + half, count - half);
        }

        void AddGlow(Entry e, Vector3 eye)
        {
            if (e.renderer == null || e.mesh == null || (e.mask & (Visible | StandIn)) == 0)
                return;
            var r = e.renderer as MeshRenderer;
            for (int i = 0; i < e.materials.Count; i++)
            {
                Material m = e.materials[i];
                if (m == null || !_twins.TryGetValue(m, out Twin t) || t.glow <= 0)
                    continue;
                int sub = r == null ? 0 : Mathf.Min(r.subMeshStartIndex + i, e.mesh.subMeshCount - 1);
                if (!AddGlow(t.glow, r == null ? e.renderer.bounds : e.mesh.GetSubMesh(sub).bounds, r == null ? Matrix4x4.identity : e.matrix,
                    eye) && r != null)
                    foreach (Bounds lamp in Lamps(e.mesh, sub, e.matrix.lossyScale.magnitude / Mathf.Sqrt(3)))
                        AddGlow(t.glow, lamp, e.matrix, eye);
            }
        }

        // Returns false if the object is too big to aim at.
        bool AddGlow(float glow, Bounds b, Matrix4x4 place, Vector3 eye)
        {
            Vector3 at = place.MultiplyPoint3x4(b.center), x = place.GetColumn(0) * b.extents.x, y = place.GetColumn(1) * b.extents.y,
                z = place.GetColumn(2) * b.extents.z;
            float least = Mathf.Max(x.magnitude, Mathf.Max(y.magnitude, z.magnitude)) * 0.01f + 1e-4f; // flat objects need some thickness
            if (x.magnitude < least) x = Vector3.Cross(y, z).normalized * least;
            if (y.magnitude < least) y = Vector3.Cross(z, x).normalized * least;
            if (z.magnitude < least) z = Vector3.Cross(x, y).normalized * least;
            float volume = Vector3.Dot(x, Vector3.Cross(y, z));
            if (volume == 0)
                return true;
            if (Mathf.Abs(volume) > 2.5f)
                return false; // over 20 cubic meters, most of that is air
            Vector3 rowX = Vector3.Cross(y, z) / volume, rowY = Vector3.Cross(z, x) / volume, rowZ = Vector3.Cross(x, y) / volume, to = eye - at;
            if (Mathf.Abs(Vector3.Dot(rowX, to)) < 1 && Mathf.Abs(Vector3.Dot(rowY, to)) < 1 && Mathf.Abs(Vector3.Dot(rowZ, to)) < 1)
                return true; // the camera is inside, as with a sky dome, so aiming doesn't help
            float size = x.sqrMagnitude + y.sqrMagnitude + z.sqrMagnitude;
            float power = glow * 2 * (Vector3.Cross(x, y).magnitude + Vector3.Cross(y, z).magnitude + Vector3.Cross(z, x).magnitude),
                order = power / (to.sqrMagnitude + size);
            if (GlowCount == MaxGlow && _glowOrder[MaxGlow - 1] >= order)
                return true;
            int last = GlowCount < MaxGlow ? GlowCount++ : MaxGlow - 1, n = last;
            while (n > 0 && _glowOrder[n - 1] < order)
                n--;
            Array.Copy(_glowOrder, n, _glowOrder, n + 1, last - n);
            Array.Copy(_found, n * GlowSize, _found, (n + 1) * GlowSize, (last - n) * GlowSize);
            _glowOrder[n] = order;
            n *= GlowSize;
            _found[n] = V(at, power);
            _found[n + 1] = V(x, 1 / (24 * Mathf.Abs(volume)));
            _found[n + 2] = V(y, size);
            _found[n + 3] = z;
            _found[n + 4] = V(rowX, -Vector3.Dot(rowX, at));
            _found[n + 5] = V(rowY, -Vector3.Dot(rowY, at));
            _found[n + 6] = V(rowZ, -Vector3.Dot(rowZ, at));
            return true;
        }

        static Vector4 V(Vector3 v, float w) => new(v.x, v.y, v.z, w);

        internal const int MaxInside = 31; // the shader has 5 bits for this index
        internal readonly Vector4[] Inside = new Vector4[(MaxInside + 1) * 2];
        internal bool HasInside { get; private set; }
        bool _toldInside;

        // Each distinct setting gets an index. Materials with the same setting share it.
        void NumberInside()
        {
            int count = 0;
            foreach (Twin t in _twins.Values)
            {
                int i = 0;
                if (t.through.w > 0 || t.scatter.sqrMagnitude > 0)
                {
                    for (i = 1; i <= count && !(Inside[i * 2].Equals(t.through) && Inside[i * 2 + 1].Equals(t.scatter)); i++) { }
                    if (i > MaxInside)
                    {
                        if (!_toldInside)
                            Debug.LogWarning($"FrameBoost: more than {MaxInside} different settings of light inside materials, the others look ordinary to the rays.");
                        _toldInside = true;
                        i = 0;
                    }
                    else if (i > count)
                    {
                        count = i;
                        Inside[i * 2] = t.through;
                        Inside[i * 2 + 1] = t.scatter;
                    }
                }
                if (t.number == i)
                    continue;
                t.number = i;
                Vector4 more = t.material.GetVector(s_more);
                more.y = more.y % 16 + i * 16;
                t.material.SetVector(s_more, more);
            }
            HasInside = count > 0;
        }

        internal bool HasCoat
        {
            get
            {
                foreach (Twin t in _twins.Values)
                    if (t.coat)
                        return true;
                return false;
            }
        }

        bool IsGlass(Material m) => _glass && m.HasFloat(s_ior);

        internal int Layers = ~0; // rays ignore objects on other layers
        internal int OnlyForRays; // hidden from the camera, visible in reflections and bounce light
        internal bool Exists(int layer) => (Layers & 1 << layer) != 0;

        public bool TwoSidedShadows { get; private set; }

        internal uint ShadowMask(ShadowCastingMode mode)
        {
            TwoSidedShadows |= mode == ShadowCastingMode.TwoSided;
            return mode switch { ShadowCastingMode.Off => 0, ShadowCastingMode.TwoSided => CastsShadowsTwoSided, _ => CastsShadows };
        }
        // Searching for new objects every frame is too slow in big scenes.
        // Most are found right away, but children of other objects and lights can take up to 10 frames.
        const int SearchEvery = 10;
        // Objects checked per frame. Big scenes check more, so that every object gets its turn in time.
        // Movement is separate: a job checks all objects every frame.
        const int ObjectsPerFrame = 256;
        const int MaxLights = 256;
        const int MaterialsPerFrame = 64;

        struct LightData
        {
            public Vector4 position, color, direction, attenuation, right;
            public float indirect;
        }

        sealed class Entry
        {
            public Renderer renderer;
            public MeshFilter filter;
            public Mesh mesh;
            public LODGroup lodGroup;
            public int lod;
            public readonly List<int> handles = new();
            public readonly List<Material> drawn = new();
            public readonly List<Material> materials = new();
            public Matrix4x4 matrix;
            public Bounds bounds;
            public uint mask;
            public bool hasBlock, dynamic, deforms, mirrored, glows;
            public Skin skin;
        }

        struct FindMoved : IJobParallelForTransform
        {
            public NativeArray<Matrix4x4> last;
            [WriteOnly] public NativeArray<bool> moved;

            public void Execute(int i, TransformAccess t)
            {
                Matrix4x4 now = t.isValid ? t.localToWorldMatrix : last[i];
                moved[i] = now != last[i];
                if (now != last[i])
                    last[i] = now;
            }
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        sealed class Skin
        {
            public readonly Mesh pose = new() { name = "FrameBoost character", hideFlags = HideFlags.HideAndDontSave };
        }
#else
        sealed class Skin
        {
            public GraphicsBuffer vertices, indices, source;
            public Vector4Int layout, layout2;
        }
#endif

        struct Vector4Int { public int x, y, z, w; }

        readonly RayTracingAccelerationStructure _structure;
        readonly Shader _hitShader;
        readonly ComputeShader _compute;
        readonly int _skinKernel;
        readonly HashSet<Renderer> _known = new();
        // _transforms and the two arrays below use the same order as _meshes
        readonly List<Entry> _meshes = new(), _characters = new(), _now = new();
        readonly List<Entry> _again = new(); // characters that just got their first pose, AMD cards need them built a second time
        readonly TransformAccessArray _transforms = new(256);
        NativeArray<Matrix4x4> _last = new(256, Allocator.Persistent);
        NativeArray<bool> _moved = new(256, Allocator.Persistent);
        readonly Dictionary<Material, Twin> _twins = new();
        readonly List<Material> _originals = new(), _list = new();
        readonly MaterialPropertyBlock _block = new();
        readonly LightData[] _lightData = new LightData[MaxLights];
        readonly List<IExtra> _extras = new();
        Light[] _lights = Array.Empty<Light>();
        float[] _lightOrder = Array.Empty<float>();
        GraphicsBuffer _lightBuffer;
        // every keyword combination we use with FrameBoostRayHit.shader
        internal static readonly string[] s_kinds = { "", "FB_COAT", "FB_DETAIL", "FB_DETAIL FB_COAT", "FB_GLASS", "FB_TERRAIN" };
        readonly Material[] _kinds = new Material[s_kinds.Length];
        readonly Mesh _hidden;
        int _frame, _nextMaterial, _search, _roots;
        Camera _viewer;

        public RayTracingAccelerationStructure Structure => _structure;
        public GraphicsBuffer Lights => _lightBuffer;
        public int LightCount { get; private set; }
        // Smallest Indirect Multiplier of all lights, at most 1.
        public float LeastIndirectBaked { get; private set; }
        public float LeastIndirect { get; private set; }

        internal interface IExtra : IDisposable
        {
            void Update(Camera camera, bool search);
        }
        public int RendererCount => _known.Count;
        public int MaterialCount => _twins.Count;

        // Materials that nothing uses anymore stay until they are deleted. True if most are like that, so that a new scene is better.
        internal bool MostlyLeftovers
        {
            get
            {
                var used = new HashSet<Material>();
                foreach (List<Entry> list in new[] { _meshes, _characters })
                    foreach (Entry e in list)
                        if (e.renderer != null)
                            used.UnionWith(e.drawn);
                return _twins.Count > used.Count * 2 + 16;
            }
        }

        public FrameBoostRayCookies Cookies { get; }
        public int SunCookie { get; private set; }

        public FrameBoostRayScene(Shader hitShader, ComputeShader compute, Material mix)
        {
            Cookies = new FrameBoostRayCookies(mix, MaxLights + 1);
            _hitShader = hitShader;
            _compute = compute;
            _skinKernel = compute.FindKernel("Skin");
#if UNITY_WEBGL && !UNITY_EDITOR
            _structure = new FrameBoostSoftScene();
#else
            _structure = new RayTracingAccelerationStructure(new RayTracingAccelerationStructure.Settings(
                RayTracingAccelerationStructure.ManagementMode.Manual, RayTracingAccelerationStructure.RayTracingModeMask.Everything, ~0));
#endif
            // One hidden triangle per kind of material, so that the set of kinds in a ray tracing pipeline never changes.
            // If it does, AMD's driver picks the wrong version of the pipeline. See Pitfalls in ARCHITECTURE.md.
            _hidden = new Mesh { hideFlags = HideFlags.HideAndDontSave, vertices = new[] { Vector3.zero, Vector3.up, Vector3.right }, triangles = new[] { 0, 1, 2 } };
            for (int i = 0; i < _kinds.Length; i++)
            {
                _kinds[i] = new Material(hitShader) { hideFlags = HideFlags.HideAndDontSave };
                foreach (string keyword in s_kinds[i].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    _kinds[i].EnableKeyword(keyword);
                _structure.AddInstance(new RayTracingMeshInstanceConfig(_hidden, 0, _kinds[i]) { mask = NoRay }, Matrix4x4.identity);
            }
            _lightBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxLights, 84);
            _extras.Add(new FrameBoostRayEffects(this));
#if FRAMEBOOST_TERRAIN && (UNITY_STANDALONE_WIN || UNITY_EDITOR)
            _extras.Add(new FrameBoostRayTerrain(this, hitShader));
#endif
        }

        public void Dispose()
        {
            foreach (Entry e in _meshes)
                Remove(e);
            foreach (Entry e in _characters)
                Remove(e);
            foreach (IExtra e in _extras)
                e.Dispose();
            _transforms.Dispose();
            _last.Dispose();
            _moved.Dispose();
            foreach (Twin t in _twins.Values)
                t.Dispose();
            _twins.Clear();
            _structure.Dispose();
            foreach (Material m in _kinds)
                Object.Destroy(m);
            Object.Destroy(_hidden);
            _lightBuffer.Dispose();
            Cookies.Dispose();
        }

        public void Update(CommandBuffer cmd, Camera camera, Light sun)
        {
            _frame++;
            bool cut = _viewer is not null && _viewer != camera; // another camera has other layers and LODs, so check everything now
            _viewer = camera;
            // Remove old objects before adding new ones. Unity can reuse the id of a destroyed object.
            for (int i = _meshes.Count - 1; i >= 0; i--)
            {
                if (!IsGone(_meshes[i]))
                    continue;
                int end = _meshes.Count - 1;
                if (i < end)
                    _now.Add(_meshes[end]);
                _meshes[i] = _meshes[end];
                _last[i] = _last[end];
                _meshes.RemoveAt(end);
                _transforms.RemoveAtSwapBack(i);
            }
            _characters.RemoveAll(IsGone);
            int roots = 0;
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isLoaded)
                    roots += SceneManager.GetSceneAt(i).rootCount;
            bool search = --_search < 0 || roots != _roots || cut;
            if (search)
            {
                _roots = roots;
                _search = SearchEvery;
                foreach (MeshRenderer r in Object.FindObjectsByType<MeshRenderer>())
                    Add(r);
                foreach (SkinnedMeshRenderer r in Object.FindObjectsByType<SkinnedMeshRenderer>())
                    Add(r);
                _lights = Object.FindObjectsByType<Light>();
            }
            foreach (Entry e in _again)
                foreach (int h in e.handles)
                    _structure.UpdateInstanceGeometry(h);
            _again.Clear();
            foreach (Entry e in _characters)
                Update(cmd, e, camera);
            foreach (Entry e in _now)
                Update(cmd, e, camera);
            _now.Clear();
            int turns = cut ? 1 : Mathf.Clamp(_meshes.Count / ObjectsPerFrame, 1, SearchEvery);
            for (int i = _frame % turns; i < _meshes.Count; i += turns)
                Update(cmd, _meshes[i], camera);
            new FindMoved { last = _last, moved = _moved }.ScheduleReadOnly(_transforms, 64).Complete();
            for (int i = 0; i < _meshes.Count; i++)
                if (_moved[i])
                    Move(_meshes[i]);
            foreach (IExtra e in _extras)
                e.Update(camera, search);
            UpdateMaterials();
            NumberInside();
            UpdateLights(cmd, sun, camera);
            cmd.BuildRayTracingAccelerationStructure(_structure);
        }

        void Add(Renderer r)
        {
            if (_known.Contains(r))
                return;
            var e = new Entry { renderer = r, filter = r.GetComponent<MeshFilter>(), lod = -1 };
            if (e.filter == null && r is not SkinnedMeshRenderer)
                return;
            for (LODGroup g = r.GetComponentInParent<LODGroup>(); g != null && e.lodGroup == null; g = g.transform.parent != null
                ? g.transform.parent.GetComponentInParent<LODGroup>() : null)
            {
                LOD[] lods = g.GetLODs();
                for (int i = 0; i < lods.Length && e.lodGroup == null; i++)
                    if (Array.IndexOf(lods[i].renderers, r) >= 0)
                    {
                        e.lodGroup = g;
                        e.lod = i;
                    }
            }
            _known.Add(r);
            if (r is SkinnedMeshRenderer)
            {
                _characters.Add(e);
                return;
            }
            _now.Add(e);
            _meshes.Add(e);
            _transforms.Add(r.transform);
            if (_meshes.Count > _last.Length)
            {
                var last = new NativeArray<Matrix4x4>(_last.Length * 2, Allocator.Persistent);
                last.GetSubArray(0, _last.Length).CopyFrom(_last);
                _last.Dispose();
                _last = last;
                _moved.Dispose();
                _moved = new NativeArray<bool>(last.Length, Allocator.Persistent);
            }
        }

        bool IsGone(Entry e)
        {
            if (e.renderer == null)
            {
                Remove(e);
                _known.Remove(e.renderer);
                return true;
            }
            if (e.mesh == null && e.handles.Count > 0)
            {
                Remove(e);
                _now.Add(e);
            }
            return false;
        }

        void Remove(Entry e)
        {
            foreach (int h in e.handles)
                _structure.RemoveInstance(h);
            e.handles.Clear();
            e.drawn.Clear();
            if (e.skin != null)
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                Object.Destroy(e.skin.pose);
#else
                e.skin.vertices.Dispose();
                e.skin.indices.Dispose();
                e.skin.source?.Dispose();
#endif
                e.skin = null;
            }
        }

        void Update(CommandBuffer cmd, Entry e, Camera camera)
        {
            Renderer r = e.renderer;
            var skinned = r as SkinnedMeshRenderer;
            uint mask = 0;
            if (r.enabled && r.gameObject.activeInHierarchy && !r.forceRenderingOff
                && r.rayTracingMode != UnityEngine.Experimental.Rendering.RayTracingMode.Off && Exists(r.gameObject.layer) && InLod(e, camera))
            {
                int layer = 1 << r.gameObject.layer;
                if (r.shadowCastingMode != ShadowCastingMode.ShadowsOnly)
                    mask |= (camera.cullingMask & layer) != 0 ? Visible : (OnlyForRays & layer) != 0 ? StandIn : 0;
                mask |= ShadowMask(r.shadowCastingMode);
            }
            Mesh mesh = skinned != null ? skinned.sharedMesh : e.filter != null ? e.filter.sharedMesh : null;
            if (mask == 0 || mesh == null)
            {
                if (e.handles.Count > 0)
                    Remove(e);
                e.mesh = null;
                return;
            }
            r.GetSharedMaterials(_list);
            bool block = r.HasPropertyBlock();
            bool dynamic = r.rayTracingMode is UnityEngine.Experimental.Rendering.RayTracingMode.DynamicGeometry or UnityEngine.Experimental.Rendering.RayTracingMode.DynamicGeometryManualUpdate;
            if (e.mesh != mesh)
                e.deforms = false;
            else if (skinned == null && !dynamic && e.bounds != mesh.bounds)
            {
                if (e.deforms)
                    foreach (int h in e.handles)
                        _structure.UpdateInstanceGeometry(h);
                else
                {
                    e.mesh = null;
                    _again.Add(e);
                }
                e.deforms = true;
                e.bounds = mesh.bounds;
            }
            bool mirrored = skinned != null && mesh.bindposeCount > 0 && Root(skinned).localToWorldMatrix.determinant < 0;
            bool same = e.mesh == mesh && e.mirrored == mirrored && e.materials.Count == _list.Count && e.hasBlock == block && e.dynamic == dynamic;
            for (int i = 0; same && i < _list.Count; i++)
                same = e.materials[i] == _list[i] && (_list[i] != null || e.materials[i] is null);
            if (!same || (e.handles.Count == 0 && skinned != null))
            {
                Remove(e);
                e.mesh = mesh;
                e.bounds = mesh.bounds;
                e.dynamic = dynamic;
                e.mask = mask;
                e.mirrored = mirrored;
                e.matrix = Place(r);
                e.hasBlock = block;
                e.materials.Clear();
                e.materials.AddRange(_list);
                if (skinned != null)
                    AddSkinned(e, skinned, mesh);
                else
                    AddMesh(e, (MeshRenderer)r, mesh);
            }
            if (skinned != null && e.skin != null)
                UpdateSkin(cmd, e, skinned);
            Move(e);
            if (e.mask != mask)
                for (int i = 0; i < e.handles.Count; i++)
                    _structure.UpdateInstanceMask(e.handles[i], MaskFor(e.drawn[i], mask));
            if (block)
            {
                r.GetPropertyBlock(_block);
                foreach (int h in e.handles)
                    _structure.UpdateInstancePropertyBlock(h, _block);
            }
            e.mask = mask;
            e.glows = false;
            foreach (Material m in e.drawn)
                e.glows |= m != null && _twins.TryGetValue(m, out Twin t) && t.glow > 0;
        }

        static Transform Root(SkinnedMeshRenderer r) => r.rootBone != null ? r.rootBone : r.transform;

        // Skinned vertices are relative to the root bone, without its scale.
        // Renderer.localToWorldMatrix would be wrong here, unless the character has no bones.
        static Matrix4x4 Place(Renderer r)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (r is SkinnedMeshRenderer)
                return r.transform.localToWorldMatrix; // matches BakeMesh
#endif
            if (r is not SkinnedMeshRenderer s || s.sharedMesh == null || s.sharedMesh.bindposeCount == 0)
                return r.localToWorldMatrix;
            Transform root = Root(s);
            return Matrix4x4.TRS(root.position, root.rotation, Vector3.one);
        }

        void Move(Entry e)
        {
            Matrix4x4 matrix = Place(e.renderer);
            if (e.matrix == matrix)
                return;
            foreach (int h in e.handles)
                _structure.UpdateInstanceTransform(h, matrix);
            e.matrix = matrix;
        }

        static bool InLod(Entry e, Camera camera)
        {
            if (e.lodGroup == null || !e.lodGroup.enabled)
                return true;
            Vector3 scale = e.lodGroup.transform.lossyScale;
            float size = e.lodGroup.size * Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            return e.lod == Lod(e.lodGroup.GetLODs(), size, e.lodGroup.transform.TransformPoint(e.lodGroup.localReferencePoint), camera,
                QualitySettings.lodBias);
        }

        // Returns the LOD index. lods.Length means culled.
        internal static int Lod(LOD[] lods, float size, Vector3 at, Camera camera, float bias)
        {
            float distance = Vector3.Distance(at, camera.transform.position);
            float height = camera.orthographic ? size / (2 * camera.orthographicSize)
                : size / Mathf.Max(1e-4f, 2 * distance * Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f));
            height *= bias;
            int lod = 0;
            while (lod < lods.Length && height < lods[lod].screenRelativeTransitionHeight)
                lod++;
            return lod;
        }

        static bool IsTransparent(Material m) => m.renderQueue >= (int)RenderQueue.Transparent;
        static bool IsCutOut(Material m) => m.IsKeywordEnabled("_ALPHATEST_ON") || (m.HasProperty("_AlphaClip") && m.GetFloat("_AlphaClip") > 0)
            || (m.renderQueue >= (int)RenderQueue.AlphaTest && m.renderQueue < (int)RenderQueue.GeometryLast);
        static bool IsTwoSided(Material m) => m.HasProperty("_Cull") && m.GetFloat("_Cull") == (float)CullMode.Off;
        bool OnlyBack(Material m) => m.HasProperty("_Cull") && m.GetFloat("_Cull") == (float)CullMode.Front && !IsGlass(m);

        // The camera draws transparents later, so primary rays have to skip them. All other rays see them.
        uint MaskFor(Material m, uint mask)
        {
            if (IsGlass(m))
                return ((mask & Visible) != 0 ? GlassSeen : 0) | ((mask & StandIn) != 0 ? OnlyIndirect
                    : 0) | ((mask & (CastsShadows | CastsShadowsTwoSided)) != 0 ? GlassShadow : 0);
            if (!IsTransparent(m))
                return mask;
            return ((mask & (Visible | StandIn)) != 0 ? OnlyIndirect : 0) | (m.GetShaderPassEnabled("ShadowCaster")
                ? mask & (CastsShadows | CastsShadowsTwoSided) : 0);
        }

        internal RayTracingMeshInstanceConfig Config(Mesh mesh, int sub, Material m, uint mask, int layer,
            UnityEngine.Experimental.Rendering.RayTracingMode mode) => new(mesh, (uint)sub, TwinOf(m))
        {
            mask = MaskFor(m, mask),
            layer = layer,
            subMeshFlags = SubMesh(m),
            enableTriangleCulling = !IsTwoSided(m) && !IsGlass(m),
            frontTriangleCounterClockwise = OnlyBack(m),
            rayTracingMode = mode,
        };

        RayTracingSubMeshFlags SubMesh(Material m) =>
            !IsGlass(m) && (IsCutOut(m) || IsTransparent(m)) ? RayTracingSubMeshFlags.Enabled
                : RayTracingSubMeshFlags.Enabled | RayTracingSubMeshFlags.ClosestHitOnly;

        internal static bool IsUsable(Mesh mesh, int sub, Material m) => m != null && mesh.GetTopology(sub) == MeshTopology.Triangles
            && mesh.GetSubMesh(sub).indexCount > 0;

        void AddMesh(Entry e, MeshRenderer r, Mesh mesh)
        {
            for (int i = 0; i < e.materials.Count; i++)
            {
                Material m = e.materials[i];
                int sub = Mathf.Min(r.subMeshStartIndex + i, mesh.subMeshCount - 1);
                if (!IsUsable(mesh, sub, m))
                    continue;
                e.handles.Add(_structure.AddInstance(Config(mesh, sub, m, e.mask, r.gameObject.layer, e.dynamic
                    ? UnityEngine.Experimental.Rendering.RayTracingMode.DynamicGeometry
                    : e.deforms ? UnityEngine.Experimental.Rendering.RayTracingMode.DynamicGeometryManualUpdate
                        : UnityEngine.Experimental.Rendering.RayTracingMode.DynamicTransform), e.matrix));
                e.drawn.Add(m);
            }
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        // On the web, rays need the triangles in CPU memory, so Unity calculates the pose there.
        void AddSkinned(Entry e, SkinnedMeshRenderer r, Mesh mesh)
        {
            e.skin = new Skin();
            r.BakeMesh(e.skin.pose, true);
            for (int i = 0; i < e.materials.Count; i++)
            {
                Material m = e.materials[i];
                int sub = Mathf.Min(i, mesh.subMeshCount - 1);
                if (!IsUsable(e.skin.pose, sub, m))
                    continue;
                e.handles.Add(_structure.AddInstance(Config(e.skin.pose, sub, m, e.mask, r.gameObject.layer,
                    UnityEngine.Experimental.Rendering.RayTracingMode.DynamicGeometry), e.matrix));
                e.drawn.Add(m);
            }
        }

        void UpdateSkin(CommandBuffer cmd, Entry e, SkinnedMeshRenderer r)
        {
            r.BakeMesh(e.skin.pose, true);
            foreach (int h in e.handles)
                _structure.UpdateInstanceGeometry(h);
        }
#else
        static readonly VertexAttributeDescriptor[] s_skinLayout =
        {
            new(VertexAttribute.Position), new(VertexAttribute.Normal), new(VertexAttribute.Tangent, VertexAttributeFormat.Float32, 4),
                new(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
        };

        void AddSkinned(Entry e, SkinnedMeshRenderer r, Mesh mesh)
        {
            r.vertexBufferTarget |= GraphicsBuffer.Target.Raw;
            mesh.vertexBufferTarget |= GraphicsBuffer.Target.Raw;
            mesh.indexBufferTarget |= GraphicsBuffer.Target.Raw;
            if (mesh.GetVertexAttributeFormat(VertexAttribute.Position) != VertexAttributeFormat.Float32)
                return;
            bool hasUv = mesh.HasVertexAttribute(VertexAttribute.TexCoord0);
            VertexAttributeFormat uv = hasUv ? mesh.GetVertexAttributeFormat(VertexAttribute.TexCoord0) : VertexAttributeFormat.Float32;
            if (uv != VertexAttributeFormat.Float32 && uv != VertexAttributeFormat.Float16)
                hasUv = false;
            int stream = hasUv ? mesh.GetVertexAttributeStream(VertexAttribute.TexCoord0) : 0;
            e.skin = new Skin
            {
                vertices = new GraphicsBuffer(GraphicsBuffer.Target.Raw | GraphicsBuffer.Target.Vertex, mesh.vertexCount, 48),
                indices = mesh.GetIndexBuffer(),
                source = mesh.GetVertexBuffer(stream),
                layout = new Vector4Int { x = mesh.vertexCount, z = mesh.GetVertexBufferStride(stream), w = hasUv
                    ? mesh.GetVertexAttributeOffset(VertexAttribute.TexCoord0) : 0 },
                layout2 = new Vector4Int { x = mesh.HasVertexAttribute(VertexAttribute.Normal) ? 1 : 0,
                    y = mesh.HasVertexAttribute(VertexAttribute.Tangent) ? 1 : 0, z = uv == VertexAttributeFormat.Float16 ? 1 : 0, w = hasUv ? 1 : 0 },
            };
            for (int i = 0; i < e.materials.Count; i++)
            {
                Material m = e.materials[i];
                SubMeshDescriptor sub = mesh.GetSubMesh(Mathf.Min(i, mesh.subMeshCount - 1));
                if (m == null || sub.topology != MeshTopology.Triangles || sub.indexCount == 0)
                    continue;
                var config = new RayTracingGeometryInstanceConfig
                {
                    vertexBuffer = e.skin.vertices,
                    vertexCount = mesh.vertexCount,
                    vertexStart = (uint)sub.baseVertex,
                    vertexAttributes = s_skinLayout,
                    indexBuffer = e.skin.indices,
                    indexStart = (uint)sub.indexStart,
                    indexCount = sub.indexCount,
                    material = TwinOf(m),
                    mask = MaskFor(m, e.mask),
                    layer = r.gameObject.layer,
                    subMeshFlags = SubMesh(m),
                    enableTriangleCulling = !IsTwoSided(m) && !IsGlass(m),
                    frontTriangleCounterClockwise = OnlyBack(m) != e.mirrored, // mirroring flips the winding
                    rayTracingMode = UnityEngine.Experimental.Rendering.RayTracingMode.DynamicGeometry,
                };
                e.handles.Add(_structure.AddInstance(config, e.matrix));
                e.drawn.Add(m);
            }
        }

        void UpdateSkin(CommandBuffer cmd, Entry e, SkinnedMeshRenderer r)
        {
            using GraphicsBuffer animated = r.GetVertexBuffer();
            if (animated == null)
                return;
            Skin s = e.skin;
            s.layout.y = animated.stride;
            cmd.SetComputeIntParams(_compute, "_Layout", s.layout.x, s.layout.y, s.layout.z, s.layout.w);
            cmd.SetComputeIntParams(_compute, "_Layout2", s.layout2.x, s.layout2.y, s.layout2.z, s.layout2.w);
            cmd.SetComputeBufferParam(_compute, _skinKernel, "_Skinned", animated);
            cmd.SetComputeBufferParam(_compute, _skinKernel, "_Static", s.source);
            cmd.SetComputeBufferParam(_compute, _skinKernel, "_Vertices", s.vertices);
            cmd.DispatchCompute(_compute, _skinKernel, (s.layout.x + 63) / 64, 1, 1);
            foreach (int h in e.handles)
                _structure.UpdateInstanceGeometry(h);
        }
#endif

        internal Material TwinOf(Material m)
        {
            if (!_twins.TryGetValue(m, out Twin twin))
            {
                twin = new Twin { material = new Material(_hitShader) { hideFlags = HideFlags.HideAndDontSave } };
                _twins.Add(m, twin);
                _originals.Add(m);
                Copy(m, twin);
            }
            return twin.material;
        }

        void UpdateMaterials()
        {
            for (int i = Mathf.Min(MaterialsPerFrame, _originals.Count); i > 0; i--)
            {
                _nextMaterial = (_nextMaterial + 1) % _originals.Count;
                Material m = _originals[_nextMaterial];
                if (m != null)
                {
                    Copy(m, _twins[m]);
                    continue;
                }
                _twins[m].Dispose();
                _twins.Remove(m);
                _originals.RemoveAt(_nextMaterial);
                if (_originals.Count == 0)
                    return;
            }
        }

        static readonly int s_baseMap = Shader.PropertyToID("_BaseMap"), s_mainTex = Shader.PropertyToID("_MainTex"),
            s_baseColor = Shader.PropertyToID("_BaseColor"), s_bumpMap = Shader.PropertyToID("_BumpMap"), s_bumpScale = Shader.PropertyToID("_BumpScale");
        static readonly int s_metallicMap = Shader.PropertyToID("_MetallicGlossMap"), s_specMap = Shader.PropertyToID("_SpecGlossMap"),
            s_specColor = Shader.PropertyToID("_SpecColor"), s_metallic = Shader.PropertyToID("_Metallic");
        static readonly int s_smoothness = Shader.PropertyToID("_Smoothness"), s_workflow = Shader.PropertyToID("_WorkflowMode");
        static readonly int s_emissionMap = Shader.PropertyToID("_EmissionMap"), s_emissionColor = Shader.PropertyToID("_EmissionColor"),
            s_cutoff = Shader.PropertyToID("_Cutoff");
        static readonly int s_ior = Shader.PropertyToID("_Ior"), s_thin = Shader.PropertyToID("_Thin"),
            s_glassDepth = Shader.PropertyToID("_ATDistance"), s_caustics = Shader.PropertyToID("_Caustics");
        static readonly int s_coat = Shader.PropertyToID("_ClearCoatMask"), s_coatSmoothness = Shader.PropertyToID("_ClearCoatSmoothness"),
            s_coatMap = Shader.PropertyToID("_ClearCoatMap");
        static readonly int s_maps = Shader.PropertyToID("_FB_Maps"), s_kind = Shader.PropertyToID("_FB_Kind"), s_more = Shader.PropertyToID("_FB_More");
        static readonly int s_occlusionMap = Shader.PropertyToID("_OcclusionMap"), s_occlusionStrength = Shader.PropertyToID("_OcclusionStrength");

        static readonly int s_detail = Shader.PropertyToID("_FB_Detail"), s_detailMask = Shader.PropertyToID("_DetailMask"),
            s_detailMap = Shader.PropertyToID("_DetailAlbedoMap"), s_detailScale = Shader.PropertyToID("_DetailAlbedoMapScale");
        static readonly int s_detailNormal = Shader.PropertyToID("_DetailNormalMap"),
            s_detailNormalScale = Shader.PropertyToID("_DetailNormalMapScale"), s_parallaxMap = Shader.PropertyToID("_ParallaxMap"),
            s_parallax = Shader.PropertyToID("_Parallax");

        static Texture Map(Material m, int id) => m.HasTexture(id) ? m.GetTexture(id) : null;
        static float Number(Material m, int id, float otherwise) => m.HasFloat(id) ? m.GetFloat(id) : otherwise;

        // like Material.mainTexture, but without an error if there is none
        static int MainMap(Shader shader)
        {
            for (int i = 0; i < shader.GetPropertyCount(); i++)
                if ((shader.GetPropertyFlags(i) & ShaderPropertyFlags.MainTexture) != 0)
                    return shader.GetPropertyNameId(i);
            return s_mainTex;
        }

        void Copy(Material m, Twin copy)
        {
            Shader shader = m.shader;
            Material twin = copy.material;
            bool urpNames = m.HasProperty(s_baseMap);
            int map = urpNames ? s_baseMap : MainMap(shader);
            bool hasMap = m.HasTexture(map);
            Texture baseMap = hasMap ? m.GetTexture(map) : null;
            twin.SetTexture(s_baseMap, baseMap != null ? baseMap : Texture2D.whiteTexture);
            twin.SetTextureScale(s_baseMap, hasMap ? m.GetTextureScale(map) : Vector2.one);
            twin.SetTextureOffset(s_baseMap, hasMap ? m.GetTextureOffset(map) : Vector2.zero);
            twin.SetColor(s_baseColor, m.HasColor(s_baseColor) ? m.GetColor(s_baseColor) : m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white);
            Texture bump = Map(m, s_bumpMap);
            if (bump != null)
                twin.SetTexture(s_bumpMap, bump);
            twin.SetFloat(s_bumpScale, Number(m, s_bumpScale, 1));
            bool specular = m.HasFloat(s_workflow) && m.GetFloat(s_workflow) == 0;
            Texture gloss = Map(m, specular ? s_specMap : s_metallicMap);
            if (gloss != null)
                twin.SetTexture(specular ? s_specMap : s_metallicMap, gloss);
            if (m.HasColor(s_specColor))
                twin.SetColor(s_specColor, m.GetColor(s_specColor));
            twin.SetFloat(s_metallic, Number(m, s_metallic, 0));
            twin.SetFloat(s_smoothness, Number(m, s_smoothness, 0));
            twin.SetFloat(s_cutoff, Number(m, s_cutoff, 0.5f));
            // URP turns emission off with a keyword, the color can still be set
            bool emits = m.HasColor(s_emissionColor) && m.IsKeywordEnabled("_EMISSION");
            Texture emission = emits ? Map(m, s_emissionMap) : null;
            if (emission != null)
                twin.SetTexture(s_emissionMap, emission);
            twin.SetColor(s_emissionColor, emits ? m.GetColor(s_emissionColor) : Color.black);
            twin.SetVector(s_maps, new Vector4(bump != null ? 1 : 0, gloss != null ? 1 : 0, emission != null ? 1 : 0,
                m.IsKeywordEnabled("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A") || m.IsKeywordEnabled("_GLOSSINESS_FROM_BASE_ALPHA") ? 1 : 0));
            Texture occlusion = m.IsKeywordEnabled("_OCCLUSIONMAP") ? Map(m, s_occlusionMap) : null;
            if (occlusion != null)
                twin.SetTexture(s_occlusionMap, occlusion);
            twin.SetFloat(s_occlusionStrength, Number(m, s_occlusionStrength, 1));
            // same bits as in FrameBoostRays.hlsl
            int switches = (m.IsKeywordEnabled("_SPECULARHIGHLIGHTS_OFF") ? 1 : 0) + (m.IsKeywordEnabled("_ENVIRONMENTREFLECTIONS_OFF") ? 2 : 0)
                + (m.IsKeywordEnabled("_RECEIVE_SHADOWS_OFF") ? 4 : 0);
            twin.SetVector(s_more, new Vector4(occlusion != null ? 1 : 0, switches + copy.number * 16, OnlyBack(m) ? 1 : 0));
            string name = shader.name;
            bool unlit = name.Contains("Unlit") || name.StartsWith("Sprites/") || name.StartsWith("Legacy Shaders/Particles/")
                || m.GetTag("UniversalMaterialType", false) == "Unlit";
            int seeThrough = !IsTransparent(m) ? 0 : Number(m, s_dstBlend, 0) == (float)BlendMode.One ? 2
                : Number(m, s_srcBlend, 0) == (float)BlendMode.DstColor ? 3 : 1;
            // particles have their color in the mesh, URP's Lit ignores vertex colors
            twin.SetVector(s_kind, new Vector4(unlit ? 1 : 0, specular ? 1 : 0, seeThrough, name.Contains("Particles") || name.StartsWith("Sprites/") ? 1 : 0));
            CopyDetail(m, twin);
            copy.glass = IsGlass(m);
            copy.focuses = copy.glass && Number(m, s_caustics, 0) > 0 && Number(m, s_thin, 0) <= 0;
            CoreUtils.SetKeyword(twin, "FB_GLASS", copy.glass);
            copy.FindInside(copy.glass || unlit ? "" : m.GetTag(FrameBoostMaterial.Tag, false, ""));
            bool coatMap = m.IsKeywordEnabled("_CLEARCOATMAP");
            copy.coat = !copy.glass && !unlit && (coatMap || m.IsKeywordEnabled("_CLEARCOAT")) && Number(m, s_coat, 0) > 0;
            CoreUtils.SetKeyword(twin, "FB_COAT", copy.coat);
            if (copy.coat)
            {
                twin.SetTexture(s_coatMap, Or(coatMap ? Map(m, s_coatMap) : null, Texture2D.whiteTexture));
                twin.SetFloat(s_coat, m.GetFloat(s_coat));
                twin.SetFloat(s_coatSmoothness, Number(m, s_coatSmoothness, 1));
            }
            if (copy.glass)
            {
                CoreUtils.SetKeyword(twin, "FB_DETAIL", false);
                twin.SetFloat(s_ior, m.GetFloat(s_ior));
                twin.SetFloat(s_thin, Number(m, s_thin, 0));
                twin.SetFloat(s_glassDepth, Number(m, s_glassDepth, 0.1f));
                twin.SetFloat(s_caustics, copy.focuses ? 1 : 0);
                twin.SetFloat(s_smoothness, Number(m, s_smoothness, 1));
                return;
            }
            if (!Twin.IsUrps(shader) || !urpNames)
                copy.Draw(m, unlit);
            copy.FindGlow(unlit);
        }

        // Only copy what is enabled in the Inspector of URP's Lit.
        static void CopyDetail(Material m, Material twin)
        {
            bool scaled = m.IsKeywordEnabled("_DETAIL_SCALED"), detail = scaled || m.IsKeywordEnabled("_DETAIL_MULX2");
            Texture height = m.IsKeywordEnabled("_PARALLAXMAP") ? Map(m, s_parallaxMap) : null;
            bool any = m.HasTexture(s_detailMap) && (detail || height != null);
            CoreUtils.SetKeyword(twin, "FB_DETAIL", any);
            if (!any)
                return;
            twin.SetTexture(s_detailMask, Or(Map(m, s_detailMask), Texture2D.whiteTexture));
            twin.SetTexture(s_detailMap, Or(m.GetTexture(s_detailMap), Texture2D.linearGrayTexture));
            twin.SetTextureScale(s_detailMap, m.GetTextureScale(s_detailMap));
            twin.SetTextureOffset(s_detailMap, m.GetTextureOffset(s_detailMap));
            twin.SetTexture(s_detailNormal, Or(Map(m, s_detailNormal), Texture2D.normalTexture));
            twin.SetTexture(s_parallaxMap, Or(height, Texture2D.blackTexture));
            twin.SetVector(s_detail, new Vector4(detail ? 1 : 0, scaled ? Number(m, s_detailScale, 1) : 1, Number(m, s_detailNormalScale, 1),
                height != null ? Number(m, s_parallax, 0) : 0));
        }

        static Texture Or(Texture map, Texture otherwise) => map != null ? map : otherwise;

        static readonly int s_srcBlend = Shader.PropertyToID("_SrcBlend"), s_dstBlend = Shader.PropertyToID("_DstBlend");

        public static Color LightColor(Light l)
        {
            Color c = l.color.linear * l.intensity;
            return l.useColorTemperature && GraphicsSettings.lightsUseColorTemperature ? c * Mathf.CorrelatedColorTemperatureToRGB(l.colorTemperature) : c;
        }

        public static float Indirect(Light l) => l != null ? Mathf.Max(0, l.bounceIntensity) : 1;

        void UpdateLights(CommandBuffer cmd, Light sun, Camera camera)
        {
            LightCount = 0;
            Cookies.Begin();
            SunCookie = Cookies.Add(sun, true, cmd);
            LeastIndirectBaked = 1;
            LeastIndirect = Mathf.Min(1, Indirect(sun));
            if (_lights.Length > MaxLights)
            {
                if (_lightOrder.Length != _lights.Length)
                    _lightOrder = new float[_lights.Length];
                Vector3 eye = camera.transform.position;
                for (int i = 0; i < _lights.Length; i++)
                    _lightOrder[i] = _lights[i] == null || !_lights[i].isActiveAndEnabled ? float.MaxValue
                        : _lights[i].type == LightType.Directional ? float.MinValue : Vector3.Distance(_lights[i].transform.position, eye) - _lights[i].range;
                Array.Sort(_lightOrder, _lights);
            }
            bool quadratic = GraphicsSettings.TryGetRenderPipelineSettings(out UnityEngine.Rendering.Universal.URPLightFalloffSettings falloff)
                && falloff.lightFalloffMode == UnityEngine.Rendering.Universal.LightFalloffMode.Quadratic;
            foreach (Light l in _lights)
            {
                if (l == null || l == sun || !l.isActiveAndEnabled || l.intensity <= 0 || LightCount == MaxLights)
                    continue;
                Transform t = l.transform;
                var d = new LightData { color = LightColor(l), attenuation = new Vector4(0, 0, 0, 1), indirect = Indirect(l) };
                d.color.w = l.shadows != LightShadows.None ? 1 : 0;
                Vector3 back = -t.forward;
                if (l.type == LightType.Directional)
                    d.position = back;
                else if (l.type is LightType.Point or LightType.Spot)
                {
                    d.position = t.position;
                    d.position.w = 1;
                    d.direction = back;
                    d.attenuation.x = 1f / Mathf.Max(0.0001f, l.range * l.range);
                    d.attenuation.y = quadratic ? 1 / 0.36f : 0; // same as GetPunctualLightDistanceAttenuation in UniversalRenderPipelineCore.cs
                    if (l.type == LightType.Spot)
                    {
                        // same as GetSpotAngleAttenuation in UniversalRenderPipelineCore.cs
                        float outer = Mathf.Cos(Mathf.Deg2Rad * Mathf.Max(l.spotAngle, 2.6f) * 0.5f),
                            inner = Mathf.Cos(Mathf.Deg2Rad * l.innerSpotAngle * 0.5f);
                        float scale = 1f / Mathf.Max(0.001f, inner - outer);
                        d.attenuation.z = scale;
                        d.attenuation.w = -outer * scale;
                    }
                }
                else if (l.type is LightType.Rectangle or LightType.Disc)
                {
                    d.position = t.position;
                    d.position.w = l.type == LightType.Rectangle ? 2 : 3;
                    d.direction = back;
                    d.right = t.right * (l.areaSize.x * (l.type == LightType.Rectangle ? 0.5f : 1));
                    d.right.w = l.type == LightType.Rectangle ? l.areaSize.y * 0.5f : l.areaSize.x;
                }
                else
                    continue;
                if (l.type is not (LightType.Rectangle or LightType.Disc))
                    d.right.w = Cookies.Add(l, false, cmd);
                d.direction.w = l.bakingOutput.isBaked && l.bakingOutput.lightmapBakeType == LightmapBakeType.Baked ? 1 : 0;
                LeastIndirect = Mathf.Min(LeastIndirect, d.indirect);
                if (d.direction.w > 0)
                    LeastIndirectBaked = Mathf.Min(LeastIndirectBaked, d.indirect);
                _lightData[LightCount++] = d;
            }
            Cookies.End(cmd);
            // Don't remove. With exactly one light, that light goes out after a while on an RTX 4090. A second black light fixes it.
            if (LightCount == 1)
                _lightData[LightCount++] = default;
            cmd.SetBufferData(_lightBuffer, _lightData, 0, 0, Mathf.Max(1, LightCount));
        }
    }
}
#endif
