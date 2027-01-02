#if UNITY_WEBGL || UNITY_EDITOR
// WebGPU has no access to ray tracing hardware, so this builds a BVH over all triangles
// and FrameBoostSoftRays.hlsl traverses it. The functions have the same names as in Unity's RayTracingAccelerationStructure,
// so FrameBoostRayScene.cs works with both.
using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace FrameBoost
{
    // Array with a copy on the GPU. Ranges can be allocated and returned.
    // Large data is in native memory here, because on the web the garbage collector doesn't free large arrays.
    sealed class SoftTable<T> : IDisposable where T : struct
    {
        public NativeArray<T> data = new(256, Allocator.Persistent);
        readonly List<(int at, int size)> _free = new(), _changed = new();
        GraphicsBuffer _buffer;
        int _end;

        public int Take(int size)
        {
            for (int i = 0; i < _free.Count; i++)
            {
                (int at, int free) = _free[i];
                if (free < size)
                    continue;
                if (free == size)
                    _free.RemoveAt(i);
                else
                    _free[i] = (at + size, free - size);
                return at;
            }
            _end += size;
            if (_end > data.Length)
            {
                var bigger = new NativeArray<T>(Mathf.Max(_end, data.Length + data.Length / 2), Allocator.Persistent);
                NativeArray<T>.Copy(data, bigger, data.Length);
                data.Dispose();
                data = bigger;
            }
            return _end - size;
        }

        public void Give(int at, int size)
        {
            if (size == 0)
                return;
            int i = _free.FindIndex(f => f.at > at);
            i = i < 0 ? _free.Count : i;
            _free.Insert(i, (at, size));
            if (i + 1 < _free.Count && at + size == _free[i + 1].at)
            {
                _free[i] = (at, size + _free[i + 1].size);
                _free.RemoveAt(i + 1);
            }
            if (i > 0 && _free[i - 1].at + _free[i - 1].size == at)
            {
                _free[i - 1] = (_free[i - 1].at, _free[i - 1].size + _free[i].size);
                _free.RemoveAt(i);
            }
        }

        public void Changed(int at, int size) => _changed.Add((at, size));

        public GraphicsBuffer Upload(CommandBuffer cmd)
        {
            if (_buffer == null || _buffer.count < data.Length)
            {
                _buffer?.Dispose();
                _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, data.Length, UnsafeUtility.SizeOf<T>());
                cmd.SetBufferData(_buffer, data);
            }
            else
                foreach ((int at, int size) in _changed)
                    if (size > 0)
                        cmd.SetBufferData(_buffer, data, at, at, size);
            _changed.Clear();
            return _buffer;
        }

        public void Dispose()
        {
            _buffer?.Dispose();
            data.Dispose();
        }
    }

    sealed class FrameBoostSoftScene : IDisposable
    {
        // Must match FrameBoostSoftRays.hlsl.
        internal struct Node { public Vector3 low; public int first; public Vector3 high; public int count; }
        struct Rows { public Vector4 x, y, z; }
        struct Thing { public Rows toWorld, toObject; public int root, material; public uint mask, flags; }
        struct Look
        {
            public Vector4 baseMapST, baseColor, specColor, emissionColor, maps, kind, more;
            public float bumpScale, metallic, smoothness, cutoff, occlusionStrength, coat, coatSmoothness, unused;
            public int baseMap, bumpMap, glossMap, emissionMap, occlusionMap, coatMap, unused1, unused2;
        }
        const uint TwoSided = 1, Flipped = 2, Holes = 4;
        const int MostTriangles = 1500000; // more can exhaust the memory of a web page and crash the game

        // the triangles of one mesh
        sealed class Shape
        {
            public Mesh mesh;
            public int sub, users, nodes, nodeCount, triangles, triangleCount;
            public NativeArray<int> order; // the triangle of the mesh at each position
            public bool waiting;
        }

        sealed class Item
        {
            public Shape shape;
            public Material material;
            public Matrix4x4 matrix;
            public uint mask, flags;
            public int look;
            public bool ownLook;
        }

        readonly List<Item> _items = new();
        readonly Stack<int> _emptyItems = new();
        readonly Dictionary<(Mesh, int), Shape> _shapes = new();
        readonly List<Shape> _late = new(); // meshes whose readback just finished
        readonly SoftTable<Node> _nodes = new();
        readonly SoftTable<Rows> _triangles = new();
        readonly SoftTable<Rows> _corners = new(); // same offsets as in _triangles
        readonly SoftTable<Thing> _things = new();
        readonly SoftTable<Look> _looks = new();
        readonly Dictionary<Material, (int look, int users)> _shared = new();
        readonly SoftPictures _colors, _data;
        readonly ComputeShader _reader = Resources.Load<ComputeShader>("FrameBoost/RayTracing/FrameBoostSoftRead");
        bool _changed = true, _full;
        int _root = -1, _rootSize, _count, _next, _triangleCount;

        public FrameBoostSoftScene()
        {
            var copy = Resources.Load<Shader>("FrameBoost/RayTracing/FrameBoostSoftCopy");
            _colors = new SoftPictures(copy, GraphicsFormat.R8G8B8A8_SRGB);
            _data = new SoftPictures(copy, GraphicsFormat.R8G8B8A8_UNorm);
        }

        public void Dispose()
        {
            foreach (Shape s in _shapes.Values)
                s.order.Dispose();
            _nodes.Dispose();
            _triangles.Dispose();
            _corners.Dispose();
            _things.Dispose();
            _looks.Dispose();
            _colors.Dispose();
            _data.Dispose();
        }

        public int AddInstance(in RayTracingMeshInstanceConfig config, Matrix4x4 matrix)
        {
            var key = (config.mesh, (int)config.subMeshIndex);
            if (!_shapes.TryGetValue(key, out Shape shape))
            {
                _shapes.Add(key, shape = new Shape { mesh = config.mesh, sub = key.Item2 });
                Read(shape);
            }
            shape.users++;
            var item = new Item
            {
                shape = shape, material = config.material, matrix = matrix, mask = config.mask,
                flags = (config.enableTriangleCulling ? 0 : TwoSided) | (config.frontTriangleCounterClockwise ? Flipped : 0)
                    | ((config.subMeshFlags & RayTracingSubMeshFlags.ClosestHitOnly) == 0 ? Holes : 0),
            };
            if (_shared.TryGetValue(item.material, out var look))
                _shared[item.material] = (look.look, look.users + 1);
            else
            {
                look.look = _looks.Take(1);
                _shared.Add(item.material, (look.look, 1));
                Describe(look.look, item.material, null);
            }
            item.look = look.look;
            _changed = true;
            int handle = _emptyItems.Count > 0 ? _emptyItems.Pop() : _items.Count;
            if (handle == _items.Count)
                _items.Add(item);
            else
                _items[handle] = item;
            return handle;
        }

        public void RemoveInstance(int handle)
        {
            Item item = _items[handle];
            _items[handle] = null;
            _emptyItems.Push(handle);
            _changed = true;
            if (item.ownLook)
                _looks.Give(item.look, 1);
            var shared = _shared[item.material];
            if (shared.users == 1)
            {
                _shared.Remove(item.material);
                _looks.Give(shared.look, 1);
            }
            else
                _shared[item.material] = (shared.look, shared.users - 1);
            if (--item.shape.users > 0)
                return;
            _shapes.Remove((item.shape.mesh, item.shape.sub));
            Empty(item.shape);
        }

        public void UpdateInstanceTransform(int handle, Matrix4x4 matrix)
        {
            _items[handle].matrix = matrix;
            _changed = true;
        }

        public void UpdateInstanceMask(int handle, uint mask)
        {
            _items[handle].mask = mask;
            _changed = true;
        }

        public void UpdateInstanceGeometry(int handle) => Read(_items[handle].shape);

        public void UpdateInstancePropertyBlock(int handle, MaterialPropertyBlock block)
        {
            Item item = _items[handle];
            if (!item.ownLook)
            {
                item.ownLook = true;
                item.look = _looks.Take(1);
                _changed = true;
            }
            Describe(item.look, item.material, block);
        }

        void Empty(Shape s)
        {
            _nodes.Give(s.nodes, s.nodeCount);
            _triangles.Give(s.triangles, s.triangleCount);
            _corners.Give(s.triangles, s.triangleCount);
            _triangleCount -= s.triangleCount;
            s.nodeCount = s.triangleCount = 0;
            s.order.Dispose();
        }

        static readonly VertexAttribute[] s_wanted = { VertexAttribute.Position, VertexAttribute.Normal, VertexAttribute.Tangent, VertexAttribute.TexCoord0, VertexAttribute.Color };

        // Most meshes only exist on the GPU. In that case the readback arrives a few frames later.
        void Read(Shape s)
        {
            if (s.waiting)
                return;
            Mesh mesh = s.mesh;
            if (mesh.isReadable)
            {
                using Mesh.MeshDataArray all = Mesh.AcquireReadOnlyMeshData(mesh);
                var streams = new NativeArray<byte>[mesh.vertexBufferCount];
                for (int i = 0; i < streams.Length; i++)
                    streams[i] = all[0].GetVertexData<byte>(i);
                Fill(s, all[0].GetIndexData<byte>(), streams);
                return;
            }
            s.waiting = true;
            int left = mesh.vertexBufferCount + 1;
            var parts = new NativeArray<byte>[left];
            bool failed = false;
            for (int i = 0; i < parts.Length; i++)
            {
                int part = i;
                using GraphicsBuffer from = i == 0 ? mesh.GetIndexBuffer() : mesh.GetVertexBuffer(i - 1);
                int count = (from.count * from.stride + 3) / 4;
                var copy = new GraphicsBuffer(GraphicsBuffer.Target.Raw | GraphicsBuffer.Target.CopySource, count, 4);
                _reader.SetBuffer(0, "_From", from);
                _reader.SetBuffer(0, "_To", copy);
                _reader.SetInt("_Count", count);
                _reader.Dispatch(0, Mathf.Min(1024, (count + 63) / 64), (count + 65535) / 65536, 1);
                AsyncGPUReadback.Request(copy, r =>
                {
                    failed |= r.hasError;
                    if (!r.hasError)
                        parts[part] = new NativeArray<byte>(r.GetData<byte>(), Allocator.Persistent);
                    copy.Dispose();
                    if (--left > 0)
                        return;
                    s.waiting = false;
                    if (s.users > 0 && s.mesh != null && !failed)
                        Fill(s, parts[0], parts.AsSpan(1).ToArray());
                    foreach (NativeArray<byte> p in parts)
                        p.Dispose();
                });
            }
        }

        static unsafe float Number(byte* p, VertexAttributeFormat format, int i) => format switch
        {
            VertexAttributeFormat.Float32 => ((float*)p)[i],
            VertexAttributeFormat.Float16 => Mathf.HalfToFloat(((ushort*)p)[i]),
            VertexAttributeFormat.SNorm8 => Mathf.Max(-1, ((sbyte*)p)[i] / 127f),
            VertexAttributeFormat.UNorm8 => p[i] / 255f,
            VertexAttributeFormat.SNorm16 => Mathf.Max(-1, ((short*)p)[i] / 32767f),
            VertexAttributeFormat.UNorm16 => ((ushort*)p)[i] / 65535f,
            _ => 0,
        };

        unsafe void Fill(Shape s, NativeArray<byte> indices, NativeArray<byte>[] streams)
        {
            Mesh mesh = s.mesh;
            SubMeshDescriptor part = mesh.GetSubMesh(s.sub);
            int count = part.indexCount / 3;
            var from = stackalloc byte*[5];
            var stride = stackalloc int[5];
            var size = stackalloc int[5];
            var format = stackalloc VertexAttributeFormat[5];
            for (int i = 0; i < 5; i++)
            {
                int stream = mesh.GetVertexAttributeStream(s_wanted[i]);
                if (stream < 0)
                    continue;
                from[i] = (byte*)streams[stream].GetUnsafeReadOnlyPtr() + mesh.GetVertexAttributeOffset(s_wanted[i]);
                stride[i] = mesh.GetVertexBufferStride(stream);
                format[i] = mesh.GetVertexAttributeFormat(s_wanted[i]);
                size[i] = mesh.GetVertexAttributeDimension(s_wanted[i]);
            }
            if (from[0] == null)
                return;
            Vector4 Get(int what, int vertex)
            {
                Vector4 v = default;
                for (int i = 0; from[what] != null && i < size[what]; i++)
                    v[i] = Number(from[what] + vertex * stride[what], format[what], i);
                return v;
            }
            byte* index = (byte*)indices.GetUnsafeReadOnlyPtr();
            bool wide = mesh.indexFormat == IndexFormat.UInt32;
            int Vertex(int triangle, int corner)
            {
                int i = part.indexStart + triangle * 3 + corner;
                return part.baseVertex + (wide ? ((int*)index)[i] : ((ushort*)index)[i]);
            }

            bool same = s.order.IsCreated && s.triangleCount == count;
            if (!same)
            {
                Empty(s);
                if (_triangleCount + count > MostTriangles)
                {
                    if (!_full)
                        Debug.LogWarning($"[FrameBoost] The rays can see {MostTriangles} triangles on a web page, and this scene has more. Some objects have no ray traced shadows and are missing in mirrors. With Ray Layers you choose what the rays see.");
                    _full = true;
                    return;
                }
                _triangleCount += count;
                s.triangles = _triangles.Take(count);
                _corners.Take(count);
                s.triangleCount = count;
                using var low = new NativeArray<Vector3>(count, Allocator.Persistent);
                using var high = new NativeArray<Vector3>(count, Allocator.Persistent);
                Span<Vector3> lows = low.AsSpan(), highs = high.AsSpan();
                for (int i = 0; i < count; i++)
                {
                    Vector3 a = Get(0, Vertex(i, 0)), b = Get(0, Vertex(i, 1)), c = Get(0, Vertex(i, 2));
                    lows[i] = Vector3.Min(a, Vector3.Min(b, c));
                    highs[i] = Vector3.Max(a, Vector3.Max(b, c));
                }
                using NativeArray<Node> tree = Split(lows, highs, count, 4, out s.order, out s.nodeCount);
                s.nodes = _nodes.Take(s.nodeCount);
                for (int i = 0; i < s.nodeCount; i++)
                {
                    Node n = tree[i];
                    n.first += n.count > 0 ? s.triangles : s.nodes;
                    _nodes.data[s.nodes + i] = n;
                }
            }
            for (int i = 0; i < count; i++)
            {
                int t = s.order[i], v0 = Vertex(t, 0), v1 = Vertex(t, 1), v2 = Vertex(t, 2);
                Vector3 a = Get(0, v0), b = Get(0, v1), c = Get(0, v2), n0 = Get(1, v0), n1 = Get(1, v1), n2 = Get(1, v2);
                Vector4 t0 = Get(2, v0), t1 = Get(2, v1), t2 = Get(2, v2);
                Vector2 u0 = Get(3, v0), u1 = Get(3, v1), u2 = Get(3, v2);
                // some meshes have no normals or tangents
                if (n0 == Vector3.zero)
                    n0 = n1 = n2 = Vector3.Cross(b - a, c - a);
                if ((Vector3)t0 == Vector3.zero)
                {
                    Vector2 d0 = u1 - u0, d1 = u2 - u0;
                    float turn = d0.x * d1.y - d0.y * d1.x < 0 ? -1 : 1;
                    Vector3 along = ((b - a) * d1.y - (c - a) * d0.y) * turn, up = ((c - a) * d0.x - (b - a) * d1.x) * turn;
                    if (along == Vector3.zero)
                        along = b - a;
                    t0 = t1 = t2 = new Vector4(along.x, along.y, along.z, Vector3.Dot(Vector3.Cross(n0, along), up) < 0 ? -1 : 1);
                }
                _triangles.data[s.triangles + i] = new Rows { x = Color(a, v0), y = Color(b, v1), z = Color(c, v2) };
                _corners.data[s.triangles + i] = new Rows { x = Pack(n0, t0, u0), y = Pack(n1, t1, u1), z = Pack(n2, t2, u2) };
            }
            Vector4 Color(Vector3 at, int vertex)
            {
                Vector4 c = from[4] == null ? Vector4.one : Get(4, vertex);
                uint u = Byte(c.x) | Byte(c.y) << 8 | Byte(c.z) << 16 | Byte(c.w) << 24;
                return new Vector4(at.x, at.y, at.z, *(float*)&u);
            }
            if (same) // e.g. an animated character: keep the tree and only refit the boxes
                for (int i = s.nodes + s.nodeCount - 1; i >= s.nodes; i--)
                {
                    Node n = _nodes.data[i];
                    n.low = Vector3.positiveInfinity;
                    n.high = Vector3.negativeInfinity;
                    for (int k = n.first; k < n.first + n.count; k++)
                    {
                        Rows r = _triangles.data[k];
                        n.low = Vector3.Min(n.low, Vector3.Min(r.x, Vector3.Min(r.y, r.z)));
                        n.high = Vector3.Max(n.high, Vector3.Max(r.x, Vector3.Max(r.y, r.z)));
                    }
                    for (int k = n.first; n.count == 0 && k < n.first + 2; k++)
                    {
                        n.low = Vector3.Min(n.low, _nodes.data[k].low);
                        n.high = Vector3.Max(n.high, _nodes.data[k].high);
                    }
                    _nodes.data[i] = n;
                }
            _nodes.Changed(s.nodes, s.nodeCount);
            _triangles.Changed(s.triangles, count);
            _corners.Changed(s.triangles, count);
            _changed = true;
        }

        static uint Byte(float f) => (uint)(Mathf.Clamp01(f) * 255 + 0.5f);

        static unsafe Vector4 Pack(Vector3 normal, Vector4 tangent, Vector2 uv)
        {
            uint n = Direction(normal), t = Direction(tangent) & ~1u | (tangent.w < 0 ? 1u : 0);
            return new Vector4(*(float*)&n, *(float*)&t, uv.x, uv.y);
        }

        // same as PackDirection in FrameBoostRays.hlsl
        static uint Direction(Vector3 n)
        {
            float sum = Mathf.Abs(n.x) + Mathf.Abs(n.y) + Mathf.Abs(n.z);
            if (sum == 0)
                return 0x7fff7fff;
            n /= sum;
            Vector2 p = n.z >= 0 ? n : new Vector2((1 - Mathf.Abs(n.y)) * (n.x >= 0 ? 1 : -1), (1 - Mathf.Abs(n.x)) * (n.y >= 0 ? 1 : -1));
            return (uint)(Mathf.Clamp01(p.x * 0.5f + 0.5f) * 65535 + 0.5f) | (uint)(Mathf.Clamp01(p.y * 0.5f + 0.5f) * 65535 + 0.5f) << 16;
        }

        const int Bins = 12, DeepEnough = 22;

        // Builds the BVH top down with the surface area heuristic.
        // The caller has to dispose both arrays.
        internal static NativeArray<Node> Split(ReadOnlySpan<Vector3> low, ReadOnlySpan<Vector3> high, int count, int leaf, out NativeArray<int> orders, out int nodeCount)
        {
            orders = new NativeArray<int>(count, Allocator.Persistent);
            var all = new NativeArray<Node>(Mathf.Max(1, count * 2), Allocator.Persistent);
            Span<int> order = orders.AsSpan();
            Span<Node> nodes = all.AsSpan();
            for (int i = 0; i < count; i++)
                order[i] = i;
            var todo = new Stack<(int node, int from, int count, int depth)>();
            todo.Push((0, 0, count, 0));
            nodeCount = 1;
            Span<Bounds> bins = new Bounds[Bins];
            Span<int> amount = stackalloc int[Bins];
            Span<float> right = stackalloc float[Bins];
            while (todo.Count > 0)
            {
                (int node, int from, int size, int depth) = todo.Pop();
                Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity, minAt = min, maxAt = max;
                for (int i = from; i < from + size; i++)
                {
                    Vector3 l = low[order[i]], h = high[order[i]], at = l + h;
                    min = Vector3.Min(min, l);
                    max = Vector3.Max(max, h);
                    minAt = Vector3.Min(minAt, at);
                    maxAt = Vector3.Max(maxAt, at);
                }
                nodes[node] = new Node { low = min, high = max, first = from, count = size };
                if (size <= 1)
                    continue;
                Vector3 wide = maxAt - minAt;
                int axis = wide.x > wide.y ? wide.x > wide.z ? 0 : 2 : wide.y > wide.z ? 1 : 2, middle = from + size / 2;
                if (wide[axis] > 0 && depth < DeepEnough)
                {
                    float scale = Bins * 0.9999f / wide[axis], start = minAt[axis];
                    amount.Clear();
                    for (int i = from; i < from + size; i++)
                    {
                        int b = Bin(low[order[i]][axis] + high[order[i]][axis] - start, scale);
                        if (amount[b]++ == 0)
                            bins[b].SetMinMax(low[order[i]], high[order[i]]);
                        else
                            bins[b].SetMinMax(Vector3.Min(bins[b].min, low[order[i]]), Vector3.Max(bins[b].max, high[order[i]]));
                    }
                    Bounds box = default;
                    int n = 0;
                    for (int b = Bins - 1; b > 0; b--)
                    {
                        Grow(ref box, ref n, bins[b], amount[b]);
                        right[b] = n * Area(box, n);
                    }
                    n = 0;
                    float best = float.MaxValue;
                    int cut = 1;
                    for (int b = 1; b < Bins; b++)
                    {
                        Grow(ref box, ref n, bins[b - 1], amount[b - 1]);
                        float cost = n * Area(box, n) + right[b];
                        if (cost < best && n > 0 && n < size)
                        {
                            best = cost;
                            cut = b;
                        }
                    }
                    var whole = new Bounds();
                    whole.SetMinMax(min, max);
                    if (size <= leaf && best + Area(whole, 1) >= size * Area(whole, 1))
                        continue;
                    int a = from, z = from + size - 1;
                    while (a <= z)
                        if (Bin(low[order[a]][axis] + high[order[a]][axis] - start, scale) < cut)
                            a++;
                        else
                        {
                            (order[a], order[z]) = (order[z], order[a]);
                            z--;
                        }
                    if (a > from && a < from + size)
                        middle = a;
                }
                else if (size <= leaf)
                    continue;
                nodes[node].first = nodeCount;
                nodes[node].count = 0;
                todo.Push((nodeCount, from, middle - from, depth + 1));
                todo.Push((nodeCount + 1, middle, from + size - middle, depth + 1));
                nodeCount += 2;
            }
            return all;
        }

        // Rounding can produce one bin too many.
        static int Bin(float at, float scale) => Mathf.Clamp((int)(at * scale), 0, Bins - 1);

        static void Grow(ref Bounds all, ref int n, Bounds b, int count)
        {
            if (count == 0)
                return;
            if (n == 0)
                all = b;
            else
                all.Encapsulate(b);
            n += count;
        }

        static float Area(Bounds b, int n) => n == 0 ? 0 : b.size.x * b.size.y + b.size.y * b.size.z + b.size.z * b.size.x;

        static readonly int s_baseMap = Shader.PropertyToID("_BaseMap"), s_baseMapST = Shader.PropertyToID("_BaseMap_ST"), s_baseColor = Shader.PropertyToID("_BaseColor"),
            s_specColor = Shader.PropertyToID("_SpecColor"), s_emissionColor = Shader.PropertyToID("_EmissionColor"), s_maps = Shader.PropertyToID("_FB_Maps"),
            s_kind = Shader.PropertyToID("_FB_Kind"), s_more = Shader.PropertyToID("_FB_More"), s_bumpScale = Shader.PropertyToID("_BumpScale"),
            s_metallic = Shader.PropertyToID("_Metallic"), s_smoothness = Shader.PropertyToID("_Smoothness"), s_cutoff = Shader.PropertyToID("_Cutoff"),
            s_occlusionStrength = Shader.PropertyToID("_OcclusionStrength"), s_coat = Shader.PropertyToID("_ClearCoatMask"),
            s_coatSmoothness = Shader.PropertyToID("_ClearCoatSmoothness"), s_bumpMap = Shader.PropertyToID("_BumpMap"),
            s_metallicMap = Shader.PropertyToID("_MetallicGlossMap"), s_specMap = Shader.PropertyToID("_SpecGlossMap"), s_emissionMap = Shader.PropertyToID("_EmissionMap"),
            s_occlusionMap = Shader.PropertyToID("_OcclusionMap"), s_coatMap = Shader.PropertyToID("_ClearCoatMap");

        // Reads the values from the material's twin (see FrameBoostRayMaterial.cs). A MaterialPropertyBlock takes priority.
        void Describe(int at, Material m, MaterialPropertyBlock block)
        {
            float Float(int id) => block != null && block.HasFloat(id) ? block.GetFloat(id) : m.GetFloat(id);
            Vector4 Color(int id) => (block != null && block.HasColor(id) ? block.GetColor(id) : m.GetColor(id)).linear;
            Texture Map(int id) => block != null && block.HasTexture(id) ? block.GetTexture(id) : m.GetTexture(id);
            Vector4 maps = m.GetVector(s_maps), kind = m.GetVector(s_kind), more = m.GetVector(s_more);
            Vector2 scale = m.GetTextureScale(s_baseMap), offset = m.GetTextureOffset(s_baseMap);
            float coat = Float(s_coat);
            var look = new Look
            {
                baseMapST = block != null && block.HasVector(s_baseMapST) ? block.GetVector(s_baseMapST) : new Vector4(scale.x, scale.y, offset.x, offset.y),
                baseColor = Color(s_baseColor), specColor = Color(s_specColor),
                emissionColor = block != null && block.HasColor(s_emissionColor) ? block.GetColor(s_emissionColor) : m.GetColor(s_emissionColor), // HDR colors are linear already
                maps = maps, kind = kind, more = more,
                bumpScale = Float(s_bumpScale), metallic = Float(s_metallic), smoothness = Float(s_smoothness), cutoff = Float(s_cutoff),
                occlusionStrength = Float(s_occlusionStrength), coat = coat, coatSmoothness = Float(s_coatSmoothness),
                baseMap = _colors.Place(Map(s_baseMap)),
                bumpMap = maps.x > 0 ? _data.Place(Map(s_bumpMap), maps.x > 1) : -1,
                glossMap = maps.y > 0 ? _data.Place(Map(maps.y <= 1 && kind.y > 0 ? s_specMap : s_metallicMap)) : -1,
                emissionMap = maps.z > 0 ? _colors.Place(Map(s_emissionMap)) : -1,
                occlusionMap = more.x > 0 ? _data.Place(Map(s_occlusionMap)) : -1,
                coatMap = coat > 0 ? _data.Place(Map(s_coatMap)) : -1,
            };
            if (EqualityComparer<Look>.Default.Equals(look, _looks.data[at]))
                return;
            _looks.data[at] = look;
            _looks.Changed(at, 1);
        }

        const int LooksPerFrame = 64;
        readonly List<Material> _materials = new();

        public void Build(CommandBuffer cmd)
        {
            _materials.Clear();
            _materials.AddRange(_shared.Keys);
            for (int i = Mathf.Min(LooksPerFrame, _materials.Count); i > 0; i--)
            {
                _next = (_next + 1) % _materials.Count;
                Describe(_shared[_materials[_next]].look, _materials[_next], null);
            }
            _colors.Draw(cmd);
            _data.Draw(cmd);
            if (_changed)
                BuildTop();
            _changed = false;
        }

        // top-level tree over all objects
        void BuildTop()
        {
            if (_root >= 0)
            {
                _nodes.Give(_root, _rootSize);
                _things.Give(0, _count);
            }
            _root = -1;
            _count = 0;
            foreach (Item item in _items)
                if (item != null && item.shape.nodeCount > 0)
                    _count++;
            if (_count == 0)
                return;
            _things.Take(_count);
            using var low = new NativeArray<Vector3>(_count, Allocator.Persistent);
            using var high = new NativeArray<Vector3>(_count, Allocator.Persistent);
            Span<Vector3> lows = low.AsSpan(), highs = high.AsSpan();
            int n = 0;
            foreach (Item item in _items)
            {
                if (item == null || item.shape.nodeCount == 0)
                    continue;
                Node box = _nodes.data[item.shape.nodes];
                Vector3 center = item.matrix.MultiplyPoint3x4((box.low + box.high) * 0.5f), half = (box.high - box.low) * 0.5f, size = default;
                for (int k = 0; k < 3; k++)
                    size[k] = Mathf.Abs(item.matrix[k, 0]) * half.x + Mathf.Abs(item.matrix[k, 1]) * half.y + Mathf.Abs(item.matrix[k, 2]) * half.z + 1e-5f;
                (lows[n], highs[n]) = (center - size, center + size);
                Matrix4x4 back = item.matrix.inverse;
                _things.data[n++] = new Thing
                {
                    toWorld = new Rows { x = item.matrix.GetRow(0), y = item.matrix.GetRow(1), z = item.matrix.GetRow(2) },
                    toObject = new Rows { x = back.GetRow(0), y = back.GetRow(1), z = back.GetRow(2) },
                    root = item.shape.nodes, material = item.look, mask = item.mask,
                    flags = item.matrix.determinant < 0 ? item.flags ^ Flipped : item.flags,
                };
            }
            using NativeArray<Node> tree = Split(lows, highs, _count, 1, out NativeArray<int> order, out _rootSize);
            _root = _nodes.Take(_rootSize);
            for (int i = 0; i < _rootSize; i++)
            {
                Node box = tree[i];
                box.first = box.count > 0 ? order[box.first] : box.first + _root;
                _nodes.data[_root + i] = box;
            }
            order.Dispose();
            _nodes.Changed(_root, _rootSize);
            _things.Changed(0, _count);
        }

        static readonly int s_nodes = Shader.PropertyToID("_FB_SoftNodes"), s_triangles = Shader.PropertyToID("_FB_SoftTriangles"), s_corners = Shader.PropertyToID("_FB_SoftCorners"),
            s_objects = Shader.PropertyToID("_FB_SoftObjects"), s_materials = Shader.PropertyToID("_FB_SoftMaterials"), s_colors = Shader.PropertyToID("_FB_SoftColors"),
            s_data = Shader.PropertyToID("_FB_SoftData"), s_root = Shader.PropertyToID("_FB_SoftRoot");

        public void Bind(CommandBuffer cmd, FrameBoostSoftRays rays)
        {
            cmd.SetRayTracingIntParam(rays, s_root, _root);
            cmd.SetRayTracingBufferParam(rays, s_nodes, _nodes.Upload(cmd));
            cmd.SetRayTracingBufferParam(rays, s_triangles, _triangles.Upload(cmd));
            cmd.SetRayTracingBufferParam(rays, s_corners, _corners.Upload(cmd));
            cmd.SetRayTracingBufferParam(rays, s_objects, _things.Upload(cmd));
            cmd.SetRayTracingBufferParam(rays, s_materials, _looks.Upload(cmd));
            cmd.SetRayTracingTextureParam(rays, s_colors, _colors.Array);
            cmd.SetRayTracingTextureParam(rays, s_data, _data.Array);
        }
    }

    // All textures of the scene in one texture array. WebGPU shaders can't index into hundreds of separate textures.
    sealed class SoftPictures : IDisposable
    {
        const int Size = 512, Mips = 10;
        readonly Dictionary<(Texture, bool), int> _places = new();
        readonly List<(Texture texture, bool signed, uint version)> _list = new();
        readonly List<int> _new = new();
        readonly Material _copy;
        readonly MaterialPropertyBlock _props = new();
        readonly GraphicsFormat _format;
        static readonly int s_from = Shader.PropertyToID("_FB_From"), s_set = Shader.PropertyToID("_FB_Set");

        public RenderTexture Array { get; private set; }

        public SoftPictures(Shader copy, GraphicsFormat format)
        {
            _copy = new Material(copy) { hideFlags = HideFlags.HideAndDontSave };
            _format = format;
            Make(8);
        }

        public void Dispose()
        {
            Object.Destroy(_copy);
            Array.Release();
            Object.Destroy(Array);
        }

        void Make(int layers)
        {
            if (Array != null)
            {
                Array.Release();
                Object.Destroy(Array);
            }
            Array = new RenderTexture(new RenderTextureDescriptor(Size, Size, _format, 0, Mips) { dimension = TextureDimension.Tex2DArray, volumeDepth = layers, useMipMap = true, autoGenerateMips = false })
            {
                name = "FrameBoost ray textures", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, hideFlags = HideFlags.HideAndDontSave,
            };
            Array.Create();
        }

        // Returns the layer of this texture. signed: it contains negative values.
        // shortcut: layers of deleted textures stay allocated until the scene is unloaded
        public int Place(Texture t, bool signed = false)
        {
            if (t == null || t == Texture2D.whiteTexture)
                return -1;
            if (!_places.TryGetValue((t, signed), out int place))
            {
                place = _list.Count;
                _places.Add((t, signed), place);
                _list.Add((t, signed, t.updateCount));
                _new.Add(place);
            }
            else if (_list[place].version != t.updateCount)
            {
                _list[place] = (t, signed, t.updateCount);
                _new.Add(place);
            }
            return place;
        }

        public void Draw(CommandBuffer cmd)
        {
            if (_new.Count == 0)
                return;
            if (_list.Count > Array.volumeDepth)
            {
                Make(Mathf.NextPowerOfTwo(_list.Count));
                _new.Clear();
                for (int i = 0; i < _list.Count; i++)
                    _new.Add(i);
            }
            foreach (int layer in _new)
            {
                (Texture t, bool signed, _) = _list[layer];
                if (t == null)
                    continue;
                _props.SetTexture(s_from, t);
                for (int mip = 0; mip < Mips; mip++)
                {
                    int size = Size >> mip;
                    _props.SetVector(s_set, new Vector4(1f / size, Mathf.Max(0, Mathf.Log(Mathf.Max(t.width, t.height) / (float)size, 2)), signed ? 1 : 0));
                    cmd.SetRenderTarget(new RenderTargetIdentifier(Array, mip, CubemapFace.Unknown, layer));
                    cmd.DrawProcedural(Matrix4x4.identity, _copy, 0, MeshTopology.Triangles, 3, 1, _props);
                }
            }
            _new.Clear();
        }
    }
}
#endif
