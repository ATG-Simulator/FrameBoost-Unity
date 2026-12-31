#if FRAMEBOOST_TERRAIN && (UNITY_STANDALONE_WIN || UNITY_EDITOR)
using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using RayTracingMode = UnityEngine.Experimental.Rendering.RayTracingMode;

namespace FrameBoost
{
    sealed class FrameBoostRayTerrain : FrameBoostRayScene.IExtra
    {
        // Bigger terrains use every 2nd or 4th point, or the mesh gets too big for the memory.
        const int MaxSamples = 1025;
        const int MaxLayers = 8, TreesPerFrame = 512, TreeTurns = 20, PatchesPerFrame = 8;

        struct Vertex
        {
            public Vector3 position, normal;
            public Vector2 uv;
        }

        struct Part
        {
            public Mesh mesh;
            public int sub, layer;
            public Material material;
            public Matrix4x4 local;
            public uint shadows;
        }

        sealed class TreeKind
        {
            public GameObject prefab;
            public LOD[] lods;
            public Part[][] parts;
            public float size;
            public Vector3 middle;
        }

        struct Tree
        {
            public TreeInstance instance;
            public Matrix4x4 matrix;
            public int lod;
            public int[] handles;
        }

        sealed class Tile
        {
            public Terrain terrain;
            public TerrainData data;
            public Mesh mesh;
            public Material material;
            public int handle = -1;
            public uint mask;
            public Vector3 position;
            public bool changed;
            public TreeKind[] kinds = Array.Empty<TreeKind>();
            public Tree[] trees = Array.Empty<Tree>();
            public Part[] grass = Array.Empty<Part>();
            public readonly List<Material> made = new();
            public readonly Dictionary<(int x, int y), List<int>> patches = new();
        }

        readonly FrameBoostRayScene _scene;
        readonly Shader _hitShader;
        readonly List<Tile> _tiles = new();
        readonly List<Terrain> _active = new();
        readonly List<(int x, int y)> _far = new();
        readonly List<Matrix4x4> _matrices = new();
        readonly List<Material> _list = new();
        Mesh _blade;
        int _frame;

        static readonly int s_control0 = Shader.PropertyToID("_FB_Control0"), s_control1 = Shader.PropertyToID("_FB_Control1"),
            s_st = Shader.PropertyToID("_FB_LayerST"), s_color = Shader.PropertyToID("_FB_LayerColor");
        static readonly int s_values = Shader.PropertyToID("_FB_LayerValues"), s_count = Shader.PropertyToID("_FB_LayerCount");
        static readonly int[] s_layer = Ids("_FB_Layer"), s_layerNormal = Ids("_FB_LayerNormal");
        readonly Vector4[] _st = new Vector4[MaxLayers], _color = new Vector4[MaxLayers], _values = new Vector4[MaxLayers];

        static int[] Ids(string name)
        {
            var ids = new int[MaxLayers];
            for (int i = 0; i < MaxLayers; i++)
                ids[i] = Shader.PropertyToID(name + i);
            return ids;
        }

        public FrameBoostRayTerrain(FrameBoostRayScene scene, Shader hitShader)
        {
            _scene = scene;
            _hitShader = hitShader;
            TerrainCallbacks.heightmapChanged += OnHeights;
            TerrainCallbacks.textureChanged += OnTexture;
        }

        public void Dispose()
        {
            TerrainCallbacks.heightmapChanged -= OnHeights;
            TerrainCallbacks.textureChanged -= OnTexture;
            foreach (Tile t in _tiles)
                Remove(t);
            _tiles.Clear();
            Object.Destroy(_blade);
        }

        // synched is true if the CPU can read the new heights already
        void OnHeights(Terrain terrain, RectInt region, bool synched) => Changed(terrain, synched);
        void OnTexture(Terrain terrain, string name, RectInt region, bool synched) => Changed(terrain, synched && name == TerrainData.HolesTextureName);

        void Changed(Terrain terrain, bool changed)
        {
            foreach (Tile t in _tiles)
                t.changed |= changed && t.data == terrain.terrainData;
        }

        public void Update(Camera camera, bool search)
        {
            _frame++;
            for (int i = _tiles.Count - 1; i >= 0; i--)
            {
                Tile t = _tiles[i];
                if (t.terrain != null && t.terrain.isActiveAndEnabled && _scene.Exists(t.terrain.gameObject.layer)
                    && t.terrain.terrainData == t.data && t.data != null)
                    continue;
                Remove(t);
                _tiles.RemoveAt(i);
            }
            if (search)
            {
                Terrain.GetActiveTerrains(_active);
                foreach (Terrain terrain in _active)
                    if (terrain.terrainData != null && _scene.Exists(terrain.gameObject.layer) && !_tiles.Exists(t => t.terrain == terrain))
                        _tiles.Add(new Tile { terrain = terrain, data = terrain.terrainData, changed = true, position = terrain.GetPosition() });
            }
            foreach (Tile t in _tiles)
            {
                Vector3 position = t.terrain.GetPosition();
                bool moved = position != t.position;
                t.position = position;
                Ground(t, camera, search, moved);
                if (search)
                    FindTrees(t, moved);
                Trees(t, camera);
                if (search || t.grass.Length > 0)
                    Grass(t, camera, search, moved);
            }
        }

        void Remove(Tile t)
        {
            if (t.handle >= 0)
                _scene.Structure.RemoveInstance(t.handle);
            t.handle = -1;
            RemoveTrees(t);
            RemoveGrass(t);
            Object.Destroy(t.mesh);
            Object.Destroy(t.material);
        }

        void Ground(Tile t, Camera camera, bool search, bool moved)
        {
            uint mask = 0;
            if (t.terrain.drawHeightmap && t.terrain.shadowCastingMode != ShadowCastingMode.ShadowsOnly
                && (camera.cullingMask & 1 << t.terrain.gameObject.layer) != 0)
                mask |= FrameBoostRayScene.Visible;
            if (t.terrain.drawHeightmap)
                mask |= _scene.ShadowMask(t.terrain.shadowCastingMode);
            if (t.material == null)
            {
                t.material = new Material(_hitShader) { hideFlags = HideFlags.HideAndDontSave };
                t.material.EnableKeyword("FB_TERRAIN");
                Layers(t);
            }
            else if (search)
                Layers(t);
            if (t.changed && search)
            {
                t.changed = false;
                if (t.handle >= 0)
                    _scene.Structure.RemoveInstance(t.handle);
                t.handle = -1;
                Object.Destroy(t.mesh);
                t.mesh = Build(t.data);
                if (t.mesh.GetIndexCount(0) > 0)
                    t.handle = _scene.Structure.AddInstance(new RayTracingMeshInstanceConfig(t.mesh, 0, t.material)
                    {
                        mask = t.mask = mask, layer = t.terrain.gameObject.layer, rayTracingMode = RayTracingMode.DynamicTransform,
                            enableTriangleCulling = true,
                        subMeshFlags = RayTracingSubMeshFlags.Enabled | RayTracingSubMeshFlags.ClosestHitOnly,
                    }, Matrix4x4.Translate(t.position));
            }
            if (t.handle < 0)
                return;
            if (moved)
                _scene.Structure.UpdateInstanceTransform(t.handle, Matrix4x4.Translate(t.position));
            if (mask != t.mask)
                _scene.Structure.UpdateInstanceMask(t.handle, t.mask = mask);
        }

        void Layers(Tile t)
        {
            TerrainLayer[] layers = t.data.terrainLayers;
            int count = 0;
            for (; count < layers.Length && count < MaxLayers; count++)
            {
                TerrainLayer l = layers[count];
                if (l == null)
                {
                    _color[count] = Vector4.zero;
                    continue;
                }
                Vector2 tile = new(1 / Mathf.Max(l.tileSize.x, 1e-3f), 1 / Mathf.Max(l.tileSize.y, 1e-3f));
                _st[count] = new Vector4(tile.x, tile.y, l.tileOffset.x * tile.x, l.tileOffset.y * tile.y);
                _color[count] = l.diffuseRemapMax - l.diffuseRemapMin;
                _values[count] = new Vector4(l.metallic, l.smoothness, (float)l.smoothnessSource, l.normalScale);
                t.material.SetTexture(s_layer[count], l.diffuseTexture != null ? l.diffuseTexture : Texture2D.whiteTexture);
                t.material.SetTexture(s_layerNormal[count], l.normalMapTexture != null ? l.normalMapTexture : Texture2D.normalTexture);
            }
            int maps = t.data.alphamapTextureCount;
            t.material.SetTexture(s_control0, maps > 0 ? t.data.GetAlphamapTexture(0) : Texture2D.blackTexture);
            t.material.SetTexture(s_control1, maps > 1 ? t.data.GetAlphamapTexture(1) : Texture2D.blackTexture);
            t.material.SetVectorArray(s_st, _st);
            t.material.SetVectorArray(s_color, _color);
            t.material.SetVectorArray(s_values, _values);
            t.material.SetFloat(s_count, count);
        }

        struct Heights : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float> heights;
            [NativeDisableParallelForRestriction, WriteOnly] public NativeArray<Vertex> vertices;
            public int samples, width, step;
            public Vector3 scale;

            float At(int x, int y) => heights[Mathf.Clamp(y, 0, samples - 1) * samples + Mathf.Clamp(x, 0, samples - 1)] * scale.y;

            public void Execute(int row)
            {
                int y = row * step;
                for (int column = 0; column < width; column++)
                {
                    int x = column * step;
                    // Sobel filter
                    float dx = At(x + 1, y - 1) + 2 * At(x + 1, y) + At(x + 1, y + 1) - At(x - 1, y - 1) - 2 * At(x - 1, y) - At(x - 1, y + 1);
                    float dy = At(x - 1, y + 1) + 2 * At(x, y + 1) + At(x + 1, y + 1) - At(x - 1, y - 1) - 2 * At(x, y - 1) - At(x + 1, y - 1);
                    vertices[row * width + column] = new Vertex
                    {
                        position = new Vector3(x * scale.x, At(x, y), y * scale.z),
                        normal = new Vector3(-dx / (8 * scale.x), 1, -dy / (8 * scale.z)).normalized,
                        uv = new Vector2(x / (samples - 1f), y / (samples - 1f)),
                    };
                }
            }
        }

        static unsafe Mesh Build(TerrainData data)
        {
            int samples = data.heightmapResolution, step = 1;
            while ((samples - 1) / step + 1 > MaxSamples)
                step *= 2;
            int width = (samples - 1) / step + 1;
            float[,] all = data.GetHeights(0, 0, samples, samples);
            bool[,] solid = data.GetHoles(0, 0, samples - 1, samples - 1);
            using var heights = new NativeArray<float>(samples * samples, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            fixed (float* from = all)
                UnsafeUtility.MemCpy(heights.GetUnsafePtr(), from, (long)samples * samples * sizeof(float));
            using var vertices = new NativeArray<Vertex>(width * width, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            new Heights { heights = heights, vertices = vertices, samples = samples, width = width, step = step,
                scale = data.heightmapScale }.Schedule(width, 8).Complete();
            var indices = new NativeArray<int>((width - 1) * (width - 1) * 6, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            int n = 0;
            for (int y = 0; y < width - 1; y++)
                for (int x = 0; x < width - 1; x++)
                {
                    if (!solid[y * step, x * step])
                        continue;
                    int a = y * width + x, b = a + width; // Unity cuts the squares in the same direction
                    indices[n++] = a; indices[n++] = b + 1; indices[n++] = a + 1;
                    indices[n++] = a; indices[n++] = b; indices[n++] = b + 1;
                }
            var mesh = new Mesh { name = "FrameBoost terrain", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertexBufferParams(vertices.Length, new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.Normal),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2));
            mesh.SetVertexBufferData(vertices, 0, 0, vertices.Length);
            mesh.SetIndexBufferParams(n, IndexFormat.UInt32);
            mesh.SetIndexBufferData(indices, 0, 0, n);
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, n));
            mesh.UploadMeshData(true);
            return mesh;
        }

        void RemoveTrees(Tile t)
        {
            for (int i = 0; i < t.trees.Length; i++)
                Remove(ref t.trees[i]);
            t.trees = Array.Empty<Tree>();
        }

        void Remove(ref Tree tree)
        {
            foreach (int h in tree.handles)
                _scene.Structure.RemoveInstance(h);
            tree.handles = Array.Empty<int>();
            tree.lod = -1;
        }

        void FindTrees(Tile t, bool moved)
        {
            bool on = t.terrain.drawTreesAndFoliage;
            int count = on ? t.data.treeInstanceCount : 0;
            TreePrototype[] prototypes = count > 0 ? t.data.treePrototypes : Array.Empty<TreePrototype>();
            bool same = count == t.trees.Length && prototypes.Length == t.kinds.Length && !moved;
            for (int i = 0; same && i < prototypes.Length; i++)
                same = prototypes[i].prefab == t.kinds[i].prefab;
            if (same)
                return;
            RemoveTrees(t);
            t.kinds = Array.ConvertAll(prototypes, p => Kind(t.terrain, p.prefab));
            t.trees = new Tree[count];
            for (int i = 0; i < count; i++)
                Place(t, i, t.data.GetTreeInstance(i));
        }

        static void Place(Tile t, int i, TreeInstance instance)
        {
            t.trees[i] = new Tree
            {
                instance = instance, lod = -1, handles = Array.Empty<int>(),
                matrix = Matrix4x4.TRS(t.position + Vector3.Scale(instance.position, t.data.size),
                    Quaternion.AngleAxis(instance.rotation * Mathf.Rad2Deg, Vector3.up),
                    new Vector3(instance.widthScale, instance.heightScale, instance.widthScale)),
            };
        }

        TreeKind Kind(Terrain terrain, GameObject prefab)
        {
            var kind = new TreeKind { prefab = prefab, parts = Array.Empty<Part[]>() };
            if (prefab == null)
                return kind;
            if (prefab.TryGetComponent(out LODGroup group))
            {
                kind.lods = group.GetLODs();
                kind.size = group.size;
                kind.middle = group.localReferencePoint;
                kind.parts = Array.ConvertAll(kind.lods, l => Parts(terrain, prefab, l.renderers));
            }
            else if (prefab.TryGetComponent(out MeshRenderer r))
                kind.parts = new[] { Parts(terrain, prefab, r) };
            return kind;
        }

        Part[] Parts(Terrain terrain, GameObject prefab, params Renderer[] renderers)
        {
            var parts = new List<Part>();
            foreach (Renderer r in renderers)
            {
                if (r is not MeshRenderer || !r.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null)
                    continue;
                r.GetSharedMaterials(_list);
                for (int i = 0; i < _list.Count; i++)
                {
                    int sub = Mathf.Min(i, filter.sharedMesh.subMeshCount - 1);
                    if (FrameBoostRayScene.IsUsable(filter.sharedMesh, sub, _list[i]))
                        parts.Add(new Part
                        {
                            mesh = filter.sharedMesh, sub = sub, material = _list[i],
                                local = prefab.transform.worldToLocalMatrix * r.transform.localToWorldMatrix, shadows = _scene.ShadowMask(r.shadowCastingMode),
                            layer = terrain.preserveTreePrototypeLayers ? prefab.layer : terrain.gameObject.layer,
                        });
                }
            }
            return parts.ToArray();
        }

        void Trees(Tile t, Camera camera)
        {
            int turns = Mathf.Clamp(t.trees.Length / TreesPerFrame, 1, TreeTurns);
            Vector3 eye = camera.transform.position;
            float bias = QualitySettings.lodBias * t.terrain.treeLODBiasMultiplier, far = t.terrain.treeDistance;
            for (int i = _frame % turns; i < t.trees.Length && t.trees.Length == t.data.treeInstanceCount; i += turns)
            {
                ref Tree tree = ref t.trees[i];
                TreeInstance now = t.data.GetTreeInstance(i);
                if (now.position != tree.instance.position || now.rotation != tree.instance.rotation
                    || now.widthScale != tree.instance.widthScale || now.heightScale != tree.instance.heightScale
                    || now.prototypeIndex != tree.instance.prototypeIndex)
                {
                    Remove(ref tree);
                    Place(t, i, now);
                }
                TreeKind kind = t.kinds[now.prototypeIndex];
                Vector3 at = tree.matrix.GetColumn(3);
                int lod = Vector3.Distance(at, eye) > far ? kind.parts.Length : kind.lods == null ? 0
                    : FrameBoostRayScene.Lod(kind.lods, kind.size * Mathf.Max(now.widthScale, now.heightScale),
                        tree.matrix.MultiplyPoint3x4(kind.middle), camera, bias);
                if (lod == tree.lod)
                    continue;
                Remove(ref tree);
                tree.lod = lod;
                if (lod >= kind.parts.Length)
                    continue;
                Part[] parts = kind.parts[lod];
                tree.handles = new int[parts.Length];
                for (int k = 0; k < parts.Length; k++)
                    tree.handles[k] = _scene.Structure.AddInstance(Config(parts[k], FrameBoostRayScene.Visible | parts[k].shadows),
                        tree.matrix * parts[k].local);
            }
        }

        RayTracingMeshInstanceConfig Config(Part p, uint mask) => _scene.Config(p.mesh, p.sub, p.material, mask, p.layer, RayTracingMode.DynamicTransform);

        // Grass is only for reflections and bounce light. It has no shadow, like in Unity, and it doesn't move in the wind.
        void Grass(Tile t, Camera camera, bool search, bool moved)
        {
            DetailPrototype[] prototypes = null;
            if (search)
            {
                prototypes = t.terrain.drawTreesAndFoliage ? t.data.detailPrototypes : Array.Empty<DetailPrototype>();
                if (prototypes.Length != t.grass.Length || moved)
                {
                    RemoveGrass(t);
                    t.grass = Array.ConvertAll(prototypes, p => Blade(t, p));
                }
            }
            if (t.grass.Length == 0)
                return;
            float far = t.terrain.detailObjectDistance;
            int count = t.data.detailPatchCount, added = 0;
            if (count == 0)
                return;
            Vector3 eye = camera.transform.position - t.position, size = t.data.size / count;
            bool Near(int x, int y)
            {
                float dx = Mathf.Max(0, Mathf.Abs(eye.x - (x + 0.5f) * size.x) - size.x / 2),
                    dz = Mathf.Max(0, Mathf.Abs(eye.z - (y + 0.5f) * size.z) - size.z / 2);
                return dx * dx + dz * dz < far * far;
            }
            _far.Clear();
            foreach ((int x, int y) p in t.patches.Keys)
                if (!Near(p.x, p.y))
                    _far.Add(p);
            foreach ((int x, int y) p in _far)
            {
                foreach (int h in t.patches[p])
                    _scene.Structure.RemoveInstance(h);
                t.patches.Remove(p);
            }
            int x0 = Mathf.Max(0, (int)((eye.x - far) / size.x)), x1 = Mathf.Min(count - 1, (int)((eye.x + far) / size.x)),
                y0 = Mathf.Max(0, (int)((eye.z - far) / size.z)), y1 = Mathf.Min(count - 1, (int)((eye.z + far) / size.z));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    if (t.patches.ContainsKey((x, y)) || !Near(x, y))
                        continue;
                    if (++added > PatchesPerFrame)
                        return;
                    var handles = new List<int>();
                    t.patches.Add((x, y), handles);
                    for (int i = 0; i < t.grass.Length; i++)
                    {
                        Part p = t.grass[i];
                        if (p.mesh == null)
                            continue;
                        _matrices.Clear();
                        foreach (DetailInstanceTransform d in t.data.ComputeDetailInstanceTransforms(x, y, i, t.terrain.detailObjectDensity, out _))
                            _matrices.Add(Matrix4x4.TRS(t.position + new Vector3(d.posX, d.posY, d.posZ),
                                Quaternion.AngleAxis(d.rotationY * Mathf.Rad2Deg, Vector3.up), new Vector3(d.scaleXZ, d.scaleY, d.scaleXZ)) * p.local);
                        if (_matrices.Count == 0)
                            continue;
                        RayTracingMeshInstanceConfig config = Config(p, 0);
                        config.mask = FrameBoostRayScene.OnlyIndirect;
                        config.enableTriangleCulling = false;
                        handles.Add(_scene.Structure.AddInstances(config, _matrices));
                    }
                }
        }

        void RemoveGrass(Tile t)
        {
            foreach (List<int> handles in t.patches.Values)
                foreach (int h in handles)
                    _scene.Structure.RemoveInstance(h);
            t.patches.Clear();
            t.grass = Array.Empty<Part>();
            foreach (Material m in t.made)
                Object.Destroy(m);
            t.made.Clear();
        }

        Part Blade(Tile t, DetailPrototype p)
        {
            var part = new Part { local = Matrix4x4.identity, layer = t.terrain.gameObject.layer };
            if (p.usePrototypeMesh)
            {
                if (p.prototype == null || !p.prototype.TryGetComponent(out MeshFilter filter)
                    || !p.prototype.TryGetComponent(out MeshRenderer r) || filter.sharedMesh == null
                    || !FrameBoostRayScene.IsUsable(filter.sharedMesh, 0, r.sharedMaterial))
                    return part;
                part.mesh = filter.sharedMesh;
                part.material = r.sharedMaterial;
                return part;
            }
            if (_blade == null)
            {
                _blade = new Mesh { name = "FrameBoost grass", hideFlags = HideFlags.HideAndDontSave };
                _blade.SetVertices(new Vector3[] { new(-0.5f, 0), new(-0.5f, 1), new(0.5f, 1), new(0.5f, 0) });
                _blade.SetNormals(new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up }); // grass gets its light like the ground below, same as in Unity
                _blade.SetUVs(0, new Vector2[] { new(0, 0), new(0, 1), new(1, 1), new(1, 0) });
                _blade.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            }
            part.mesh = _blade;
            part.material = new Material(_hitShader) { hideFlags = HideFlags.HideAndDontSave, renderQueue = (int)RenderQueue.AlphaTest };
            part.material.SetTexture("_BaseMap", p.prototypeTexture);
            part.material.SetColor("_BaseColor", Color.Lerp(p.dryColor, p.healthyColor, 0.5f));
            t.made.Add(part.material);
            return part;
        }
    }
}
#endif
