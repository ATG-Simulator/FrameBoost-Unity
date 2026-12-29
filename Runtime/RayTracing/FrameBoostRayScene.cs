#if UNITY_STANDALONE_WIN || UNITY_EDITOR
// The scene as the rays see it. URP's shaders can't be hit by rays, so every material gets a twin with our hit shader and the same
// values, and every renderer is added with the twins.
using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Jobs;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace FrameBoost
{
    sealed class FrameBoostRayScene : IDisposable
    {
        // Instance masks, the same as in FrameBoostRays.raytrace.
        internal const uint Visible = 1, CastsShadows = 2, OnlyIndirect = 4, CastsShadowsTwoSided = 8;

        public bool TwoSidedShadows { get; private set; }

        internal uint ShadowMask(ShadowCastingMode mode)
        {
            TwoSidedShadows |= mode == ShadowCastingMode.TwoSided;
            return mode switch { ShadowCastingMode.Off => 0, ShadowCastingMode.TwoSided => CastsShadowsTwoSided, _ => CastsShadows };
        }
        // Searching in every frame costs too much in big scenes. New objects at the top of the Hierarchy are found at once, children of others
        // and lights up to 10 frames later.
        const int SearchEvery = 10;
        // Checking everything about every object is slow in big scenes, so only about this many get their turn per frame. In very big scenes
        // it is more, so that each one still gets a turn every SearchEvery frames. A job checks all of them for movement in every frame.
        const int ObjectsPerFrame = 256;
        const int MaxLights = 256;
        const int MaterialsPerFrame = 64;

        struct LightData
        {
            public Vector4 position, color, direction, attenuation, right;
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
            public bool hasBlock, dynamic, deforms;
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

        sealed class Skin
        {
            public GraphicsBuffer vertices, indices, source;
            public Vector4Int layout, layout2;
        }

        struct Vector4Int { public int x, y, z, w; }

        readonly RayTracingAccelerationStructure _structure;
        readonly Shader _hitShader;
        readonly ComputeShader _compute;
        readonly int _skinKernel;
        readonly HashSet<Renderer> _known = new();
        // _transforms and the two arrays below have the same order as _meshes.
        readonly List<Entry> _meshes = new(), _characters = new(), _now = new();
        readonly List<Entry> _again = new(); // got their first new shape in the last frame, where AMD chips still see the old one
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
        Material _default;
        int _frame, _nextMaterial, _search, _roots;

        public RayTracingAccelerationStructure Structure => _structure;
        public GraphicsBuffer Lights => _lightBuffer;
        public int LightCount { get; private set; }

        internal interface IExtra : IDisposable
        {
            void Update(Camera camera, bool search);
        }
        public int RendererCount => _known.Count;
        public int MaterialCount => _twins.Count;

        public FrameBoostRayScene(Shader hitShader, ComputeShader compute)
        {
            _hitShader = hitShader;
            _compute = compute;
            _skinKernel = compute.FindKernel("Skin");
            _default = new Material(hitShader) { hideFlags = HideFlags.HideAndDontSave };
            _structure = new RayTracingAccelerationStructure(new RayTracingAccelerationStructure.Settings(
                RayTracingAccelerationStructure.ManagementMode.Manual, RayTracingAccelerationStructure.RayTracingModeMask.Everything, ~0));
            _lightBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxLights, 80);
            _extras.Add(new FrameBoostRayEffects(this));
#if FRAMEBOOST_TERRAIN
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
            Object.Destroy(_default);
            _structure.Dispose();
            _lightBuffer.Dispose();
        }

        public void Update(CommandBuffer cmd, Camera camera, Light sun)
        {
            _frame++;
            // Before anything is added: when a mesh is destroyed, Unity gives the number of its instance to the next new one.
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
            bool search = --_search < 0 || roots != _roots;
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
            int turns = Mathf.Clamp(_meshes.Count / ObjectsPerFrame, 1, SearchEvery);
            for (int i = _frame % turns; i < _meshes.Count; i += turns)
                Update(cmd, _meshes[i], camera);
            new FindMoved { last = _last, moved = _moved }.ScheduleReadOnly(_transforms, 64).Complete();
            for (int i = 0; i < _meshes.Count; i++)
                if (_moved[i])
                    Move(_meshes[i]);
            foreach (IExtra e in _extras)
                e.Update(camera, search);
            UpdateMaterials();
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
            for (LODGroup g = r.GetComponentInParent<LODGroup>(); g != null && e.lodGroup == null; g = g.transform.parent != null ? g.transform.parent.GetComponentInParent<LODGroup>() : null)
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
                e.skin.vertices.Dispose();
                e.skin.indices.Dispose();
                e.skin.source?.Dispose();
                e.skin = null;
            }
        }

        void Update(CommandBuffer cmd, Entry e, Camera camera)
        {
            Renderer r = e.renderer;
            var skinned = r as SkinnedMeshRenderer;
            uint mask = 0;
            if (r.enabled && r.gameObject.activeInHierarchy && !r.forceRenderingOff && r.rayTracingMode != UnityEngine.Experimental.Rendering.RayTracingMode.Off && InLod(e, camera))
            {
                if (r.shadowCastingMode != ShadowCastingMode.ShadowsOnly && (camera.cullingMask & 1 << r.gameObject.layer) != 0)
                    mask |= Visible;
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
            bool same = e.mesh == mesh && e.materials.Count == _list.Count && e.hasBlock == block && e.dynamic == dynamic;
            for (int i = 0; same && i < _list.Count; i++)
                same = e.materials[i] == _list[i] && (_list[i] != null || e.materials[i] is null);
            if (!same || (e.handles.Count == 0 && skinned != null))
            {
                Remove(e);
                e.mesh = mesh;
                e.bounds = mesh.bounds;
                e.dynamic = dynamic;
                e.mask = mask;
                e.matrix = r.localToWorldMatrix;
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
        }

        void Move(Entry e)
        {
            Matrix4x4 matrix = e.renderer.localToWorldMatrix;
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
            return e.lod == Lod(e.lodGroup.GetLODs(), size, e.lodGroup.transform.TransformPoint(e.lodGroup.localReferencePoint), camera, QualitySettings.lodBias);
        }

        /// <summary>lods.Length: too small, not drawn at all.</summary>
        internal static int Lod(LOD[] lods, float size, Vector3 at, Camera camera, float bias)
        {
            float distance = Vector3.Distance(at, camera.transform.position);
            float height = camera.orthographic ? size / (2 * camera.orthographicSize) : size / Mathf.Max(1e-4f, 2 * distance * Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f));
            height *= bias;
            int lod = 0;
            while (lod < lods.Length && height < lods[lod].screenRelativeTransitionHeight)
                lod++;
            return lod;
        }

        static bool IsTransparent(Material m) => m.renderQueue >= (int)RenderQueue.Transparent;
        static bool IsCutOut(Material m) => m.IsKeywordEnabled("_ALPHATEST_ON") || (m.HasProperty("_AlphaClip") && m.GetFloat("_AlphaClip") > 0) || (m.renderQueue >= (int)RenderQueue.AlphaTest && m.renderQueue < (int)RenderQueue.GeometryLast);
        static bool IsTwoSided(Material m) => m.HasProperty("_Cull") && m.GetFloat("_Cull") == (float)CullMode.Off;

        /// <summary>URP draws see-through things over the picture, so the camera's own rays must not find them. The others do.</summary>
        static uint MaskFor(Material m, uint mask)
        {
            if (!IsTransparent(m))
                return mask;
            return ((mask & Visible) != 0 ? OnlyIndirect : 0) | (m.GetShaderPassEnabled("ShadowCaster") ? mask & (CastsShadows | CastsShadowsTwoSided) : 0);
        }

        internal RayTracingMeshInstanceConfig Config(Mesh mesh, int sub, Material m, uint mask, int layer, UnityEngine.Experimental.Rendering.RayTracingMode mode) => new(mesh, (uint)sub, TwinOf(m))
        {
            mask = MaskFor(m, mask),
            layer = layer,
            subMeshFlags = SubMesh(m),
            enableTriangleCulling = !IsTwoSided(m),
            rayTracingMode = mode,
        };

        static RayTracingSubMeshFlags SubMesh(Material m) =>
            IsCutOut(m) || IsTransparent(m) ? RayTracingSubMeshFlags.Enabled : RayTracingSubMeshFlags.Enabled | RayTracingSubMeshFlags.ClosestHitOnly;

        internal static bool IsUsable(Mesh mesh, int sub, Material m) => m != null && mesh.GetTopology(sub) == MeshTopology.Triangles && mesh.GetSubMesh(sub).indexCount > 0;

        void AddMesh(Entry e, MeshRenderer r, Mesh mesh)
        {
            for (int i = 0; i < e.materials.Count; i++)
            {
                Material m = e.materials[i];
                int sub = Mathf.Min(r.subMeshStartIndex + i, mesh.subMeshCount - 1);
                if (!IsUsable(mesh, sub, m))
                    continue;
                e.handles.Add(_structure.AddInstance(Config(mesh, sub, m, e.mask, r.gameObject.layer, e.dynamic ? UnityEngine.Experimental.Rendering.RayTracingMode.DynamicGeometry
                    : e.deforms ? UnityEngine.Experimental.Rendering.RayTracingMode.DynamicGeometryManualUpdate : UnityEngine.Experimental.Rendering.RayTracingMode.DynamicTransform), e.matrix));
                e.drawn.Add(m);
            }
        }

        static readonly VertexAttributeDescriptor[] s_skinLayout =
        {
            new(VertexAttribute.Position), new(VertexAttribute.Normal), new(VertexAttribute.Tangent, VertexAttributeFormat.Float32, 4), new(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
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
                layout = new Vector4Int { x = mesh.vertexCount, z = mesh.GetVertexBufferStride(stream), w = hasUv ? mesh.GetVertexAttributeOffset(VertexAttribute.TexCoord0) : 0 },
                layout2 = new Vector4Int { x = mesh.HasVertexAttribute(VertexAttribute.Normal) ? 1 : 0, y = mesh.HasVertexAttribute(VertexAttribute.Tangent) ? 1 : 0, z = uv == VertexAttributeFormat.Float16 ? 1 : 0, w = hasUv ? 1 : 0 },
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
                    enableTriangleCulling = !IsTwoSided(m),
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

        static readonly int s_baseMap = Shader.PropertyToID("_BaseMap"), s_mainTex = Shader.PropertyToID("_MainTex"), s_baseColor = Shader.PropertyToID("_BaseColor"), s_bumpMap = Shader.PropertyToID("_BumpMap"), s_bumpScale = Shader.PropertyToID("_BumpScale");
        static readonly int s_metallicMap = Shader.PropertyToID("_MetallicGlossMap"), s_specMap = Shader.PropertyToID("_SpecGlossMap"), s_specColor = Shader.PropertyToID("_SpecColor"), s_metallic = Shader.PropertyToID("_Metallic");
        static readonly int s_smoothness = Shader.PropertyToID("_Smoothness"), s_smoothnessChannel = Shader.PropertyToID("_SmoothnessTextureChannel"), s_workflow = Shader.PropertyToID("_WorkflowMode");
        static readonly int s_emissionMap = Shader.PropertyToID("_EmissionMap"), s_emissionColor = Shader.PropertyToID("_EmissionColor"), s_cutoff = Shader.PropertyToID("_Cutoff");
        static readonly int s_maps = Shader.PropertyToID("_FB_Maps"), s_kind = Shader.PropertyToID("_FB_Kind");

        static Texture Map(Material m, int id) => m.HasTexture(id) ? m.GetTexture(id) : null;
        static float Number(Material m, int id, float otherwise) => m.HasFloat(id) ? m.GetFloat(id) : otherwise;

        // Material.mainTexture does the same, but logs an error for a shader without a texture.
        static int MainMap(Shader shader)
        {
            for (int i = 0; i < shader.GetPropertyCount(); i++)
                if ((shader.GetPropertyFlags(i) & ShaderPropertyFlags.MainTexture) != 0)
                    return shader.GetPropertyNameId(i);
            return s_mainTex;
        }

        static void Copy(Material m, Twin copy)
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
            // URP switches emission off with a keyword and leaves the colour as it was.
            bool emits = m.HasColor(s_emissionColor) && m.IsKeywordEnabled("_EMISSION");
            Texture emission = emits ? Map(m, s_emissionMap) : null;
            if (emission != null)
                twin.SetTexture(s_emissionMap, emission);
            twin.SetColor(s_emissionColor, emits ? m.GetColor(s_emissionColor) : Color.black);
            twin.SetVector(s_maps, new Vector4(bump != null ? 1 : 0, gloss != null ? 1 : 0, emission != null ? 1 : 0, Number(m, s_smoothnessChannel, 0)));
            string name = shader.name;
            bool unlit = name.Contains("Unlit") || name.StartsWith("Sprites/") || name.StartsWith("Legacy Shaders/Particles/") || m.GetTag("UniversalMaterialType", false) == "Unlit";
            int seeThrough = !IsTransparent(m) ? 0 : Number(m, s_dstBlend, 0) == (float)BlendMode.One ? 2 : Number(m, s_srcBlend, 0) == (float)BlendMode.DstColor ? 3 : 1;
            // Particles have their colours in the vertices, Lit ignores them.
            twin.SetVector(s_kind, new Vector4(unlit ? 1 : 0, specular ? 1 : 0, seeThrough, name.Contains("Particles") || name.StartsWith("Sprites/") ? 1 : 0));
            if (!name.StartsWith("Universal Render Pipeline/") || !urpNames)
                copy.Draw(m, unlit);
        }

        static readonly int s_srcBlend = Shader.PropertyToID("_SrcBlend"), s_dstBlend = Shader.PropertyToID("_DstBlend");

        public static Color LightColor(Light l)
        {
            Color c = l.color.linear * l.intensity;
            return l.useColorTemperature && GraphicsSettings.lightsUseColorTemperature ? c * Mathf.CorrelatedColorTemperatureToRGB(l.colorTemperature) : c;
        }

        void UpdateLights(CommandBuffer cmd, Light sun, Camera camera)
        {
            LightCount = 0;
            if (_lights.Length > MaxLights)
            {
                if (_lightOrder.Length != _lights.Length)
                    _lightOrder = new float[_lights.Length];
                Vector3 eye = camera.transform.position;
                for (int i = 0; i < _lights.Length; i++)
                    _lightOrder[i] = _lights[i] == null || !_lights[i].isActiveAndEnabled ? float.MaxValue : _lights[i].type == LightType.Directional ? float.MinValue : Vector3.Distance(_lights[i].transform.position, eye) - _lights[i].range;
                Array.Sort(_lightOrder, _lights);
            }
            bool quadratic = GraphicsSettings.TryGetRenderPipelineSettings(out UnityEngine.Rendering.Universal.URPLightFalloffSettings falloff) && falloff.lightFalloffMode == UnityEngine.Rendering.Universal.LightFalloffMode.Quadratic;
            foreach (Light l in _lights)
            {
                if (l == null || l == sun || !l.isActiveAndEnabled || l.intensity <= 0 || LightCount == MaxLights)
                    continue;
                Transform t = l.transform;
                var d = new LightData { color = LightColor(l), attenuation = new Vector4(0, 0, 0, 1) };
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
                    d.attenuation.y = quadratic ? 1 / 0.36f : 0; // UniversalRenderPipelineCore.cs, GetPunctualLightDistanceAttenuation
                    if (l.type == LightType.Spot)
                    {
                        // As in UniversalRenderPipelineCore.cs, GetSpotAngleAttenuation.
                        float outer = Mathf.Cos(Mathf.Deg2Rad * Mathf.Max(l.spotAngle, 2.6f) * 0.5f), inner = Mathf.Cos(Mathf.Deg2Rad * l.innerSpotAngle * 0.5f);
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
                d.direction.w = l.bakingOutput.isBaked && l.bakingOutput.lightmapBakeType == LightmapBakeType.Baked ? 1 : 0;
                _lightData[LightCount++] = d;
            }
            cmd.SetBufferData(_lightBuffer, _lightData, 0, 0, Mathf.Max(1, LightCount));
        }
    }
}
#endif
