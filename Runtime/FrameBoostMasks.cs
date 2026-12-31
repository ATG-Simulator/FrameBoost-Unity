#if UNITY_STANDALONE_WIN || UNITY_EDITOR || UNITY_WEBGL
// Draws all masks and "Rays up to" into two textures before the rays start. The textures say how much of each effect is off in a pixel.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RendererUtils;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

#pragma warning disable UAL0010, UAL0013 // these never change

namespace FrameBoost
{
    sealed class FrameBoostMasks : ScriptableRenderPass, IDisposable
    {
        // the order of the passes in FrameBoostMask.shader
        const int Volume = 0, ObjectsMore = 1, ObjectsLess = 2, Floor = 3, Limit = 4;
        const int SoftSteps = 8;
        const float SearchEvery = 1; // in seconds
        const float Keep = 1e4f; // bigger than any mask, so min() ignores it

        static readonly int s_rays = Shader.PropertyToID("_FB_MaskRays"), s_dlss5 = Shader.PropertyToID("_FB_MaskDlss5"),
            s_mvp = Shader.PropertyToID("_FB_MaskMvp"), s_viewProj = Shader.PropertyToID("_FB_MaskViewProj");
        static readonly int s_mirrored = Shader.PropertyToID("_FB_MaskMirrored"), s_linear = Shader.PropertyToID("_FB_MaskLinear"),
            s_depth = Shader.PropertyToID("_FB_MaskDepth");
        static readonly int s_toWorld = Shader.PropertyToID("_FB_MaskToWorld"), s_limit = Shader.PropertyToID("_FB_MaskLimit");
        static readonly List<ShaderTagId> s_tags = new() { new("UniversalForward"), new("UniversalForwardOnly"), new("SRPDefaultUnlit") };

        sealed class Found { public float time = float.NegativeInfinity; public string tag; public readonly List<Renderer> renderers = new(); }

        struct Item
        {
            public FrameBoostMask mask;
            public Vector4 rays;
            public float dlss5;
            public RendererListHandle list;
        }

        sealed class PassData
        {
            public FrameBoostMasks owner;
            public TextureHandle depth;
            public Matrix4x4 viewProj;
            public Vector4 linear, limit; // limit: xyz: camera, w: Rays up to, 0 = off
            public readonly List<Item> items = new();
        }

        readonly FrameBoostCamera _owner;
        readonly Shader _shader;
        readonly Material _material;
        readonly MaterialPropertyBlock _props = new();
        readonly Dictionary<FrameBoostMask, Found> _found = new();
        readonly List<Material> _list = new();
        readonly Plane[] _planes = new Plane[6];
        readonly RenderTargetIdentifier[] _targets = new RenderTargetIdentifier[2];
        RenderTexture _rays, _dlss5;

        /// <summary>x: shadows, y: bounce light, ambient occlusion or path tracing, z: reflections, w: noise filter. 0 = on, 1 = off</summary>
        public Texture Rays => _rays;
        public Texture Dlss5 => _dlss5;
        /// <summary>Which of the four numbers are used in this frame.</summary>
        public Vector4 RaysUsed { get; private set; }
        /// <summary>False if only "Rays up to" is in the textures. Its far pixels count as sky, so the noise filter doesn't have to read them.</summary>
        public bool AnyMask { get; private set; }
        public bool Dlss5Used { get; private set; }
        /// <summary>The texture is drawn with jitter, so add this when you read it.</summary>
        public Vector2 Jitter { get; private set; }

        public static FrameBoostMasks Create(FrameBoostCamera owner)
        {
            var shader = Resources.Load<Shader>("FrameBoost/FrameBoostMask");
            if (shader != null)
                return new FrameBoostMasks(owner, shader);
            Debug.LogError("[FrameBoost] Resources/FrameBoost/FrameBoostMask.shader is missing");
            return null;
        }

        FrameBoostMasks(FrameBoostCamera owner, Shader shader)
        {
            _owner = owner;
            _shader = shader;
            _material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            renderPassEvent = RenderPassEvent.BeforeRenderingGbuffer - 2; // before the rays
            ConfigureInput(ScriptableRenderPassInput.Depth);
        }

        public void Dispose()
        {
            Object.Destroy(_material);
            Release();
        }

        void Release()
        {
            foreach (RenderTexture t in new[] { _rays, _dlss5 })
            {
                if (t == null)
                    continue;
                t.Release();
                Object.Destroy(t);
            }
            _rays = _dlss5 = null;
        }

        public void NewFrame()
        {
            RaysUsed = Vector4.zero;
            Dlss5Used = false;
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
        {
            var urp = frameData.Get<UniversalResourceData>();
            if (!urp.cameraDepthTexture.IsValid())
                return;
            var camera = frameData.Get<UniversalCameraData>();
            var rendering = frameData.Get<UniversalRenderingData>();
            Vector4 used = Vector4.zero;
            using IUnsafeRenderGraphBuilder builder = graph.AddUnsafePass("FrameBoost Masks", out PassData d);
            d.items.Clear();
            foreach (FrameBoostMask m in FrameBoostMask.Active)
            {
                var item = new Item { mask = m, rays = (_owner.Rays?.MaskChannels(m) ?? Vector4.zero) * m.strength, dlss5 = m.dlss5
                    && _owner.Dlss5Wanted ? m.strength : 0 };
                if (item.rays == Vector4.zero && item.dlss5 == 0)
                    continue;
                if (m.where == FrameBoostMask.Where.Layers)
                {
                    item.list = graph.CreateRendererList(new RendererListDesc(s_tags.ToArray(), rendering.cullResults, camera.camera)
                    {
                        renderQueueRange = RenderQueueRange.opaque, layerMask = m.layers, overrideShader = _shader,
                            overrideShaderPassIndex = m.onlyInside ? ObjectsLess : ObjectsMore,
                    });
                    builder.UseRendererList(item.list);
                }
                used = Vector4.Max(used, item.rays);
                Dlss5Used |= item.dlss5 > 0;
                d.items.Add(item);
            }
            AnyMask = used != Vector4.zero;
            float limit = _owner.RayLimit;
            if (limit > 0)
                used = Vector4.Max(used, _owner.Rays.Channels);
            RaysUsed = used;
            if (d.items.Count == 0 && limit <= 0)
                return;
            TextureDesc size = urp.cameraDepthTexture.GetDescriptor(graph);
            if (_rays == null || _rays.width != size.width || _rays.height != size.height)
            {
                Release();
                _rays = Create(size, GraphicsFormat.R16G16B16A16_SFloat, "FrameBoost Mask Rays");
                _dlss5 = Create(size, GraphicsFormat.R16_SFloat, "FrameBoost Mask DLSS 5");
                (_targets[0], _targets[1]) = (_rays, _dlss5);
            }
            d.owner = this;
            d.depth = urp.cameraDepthTexture;
            // has to be the same matrix as in FrameBoostRayTracing
            Matrix4x4 projection = GL.GetGPUProjectionMatrix(camera.GetProjectionMatrix(), false),
                plain = GL.GetGPUProjectionMatrix(camera.camera.projectionMatrix, false);
            Jitter = new Vector2(plain.m02 - projection.m02, plain.m12 - projection.m12) * 0.5f;
            d.viewProj = projection * camera.GetViewMatrix();
            d.linear = new Vector4(1 / projection.m23, projection.m22 / projection.m23);
            d.limit = camera.GetViewMatrix().inverse.GetColumn(3);
            d.limit.w = limit;
            builder.UseTexture(d.depth);
            builder.AllowPassCulling(false);
            builder.AllowGlobalStateModification(true);
            builder.SetRenderFunc(static (PassData p, UnsafeGraphContext c) => p.owner.Execute(p, CommandBufferHelpers.GetNativeCommandBuffer(c.cmd)));
        }

        static RenderTexture Create(TextureDesc size, GraphicsFormat format, string name)
        {
            var t = new RenderTexture(new RenderTextureDescriptor(size.width, size.height, format, 0) { msaaSamples = 1 }) { name = name,
                filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            t.Create();
            return t;
        }

        void Execute(PassData d, CommandBuffer cmd)
        {
            // First the masks with "Only inside": they start with everything off. Then all others add to it.
            Vector4 rays = Vector4.zero;
            float dlss5 = 0;
            bool more = false, less = false;
            foreach (Item i in d.items)
            {
                more |= !i.mask.onlyInside;
                if (!i.mask.onlyInside)
                    continue;
                less = true;
                rays = Vector4.Max(rays, i.rays);
                dlss5 = Mathf.Max(dlss5, i.dlss5);
            }
            cmd.SetRenderTarget(_dlss5);
            cmd.ClearRenderTarget(false, true, new Color(dlss5, 0, 0));
            cmd.SetRenderTarget(_rays);
            cmd.ClearRenderTarget(false, true, rays);
            cmd.SetRenderTarget(_targets, _targets[0]);
            cmd.SetGlobalTexture(s_depth, d.depth);
            cmd.SetGlobalMatrix(s_viewProj, d.viewProj);
            cmd.SetGlobalVector(s_linear, d.linear);
            GeometryUtility.CalculateFrustumPlanes(d.viewProj, _planes);
            if (less)
            {
                Volumes(d, cmd, true);
                Objects(d, cmd, true, rays, dlss5);
                if (more)
                    cmd.DrawProcedural(Matrix4x4.identity, _material, Floor, MeshTopology.Triangles, 3);
            }
            if (more)
            {
                Volumes(d, cmd, false);
                Objects(d, cmd, false, rays, dlss5);
            }
            if (d.limit.w > 0)
            {
                cmd.SetGlobalMatrix(s_toWorld, d.viewProj.inverse);
                cmd.SetGlobalVector(s_limit, d.limit);
                cmd.DrawProcedural(Matrix4x4.identity, _material, Limit, MeshTopology.Triangles, 3);
            }
        }

        void Volumes(PassData d, CommandBuffer cmd, bool less)
        {
            foreach (Item i in d.items)
            {
                FrameBoostMask m = i.mask;
                if (m.where != FrameBoostMask.Where.Volume || m.onlyInside != less)
                    continue;
                Mesh mesh = m.mesh != null ? m.mesh : FrameBoostMask.Cube;
                Matrix4x4 at = m.transform.localToWorldMatrix;
                Vector3 size = Vector3.Scale(mesh.bounds.size, m.transform.lossyScale), middle = mesh.bounds.center;
                int steps = m.softEdge > 0 ? SoftSteps : 1;
                float share = (less ? -1f : 1f) / steps;
                _props.SetVector(s_rays, i.rays * share);
                _props.SetFloat(s_dlss5, i.dlss5 * share);
                _props.SetFloat(s_mirrored, at.determinant < 0 ? 1 : 0);
                for (int k = 0; k < steps; k++)
                {
                    float shrink = steps == 1 ? 0 : (k + 0.5f) / steps * m.softEdge * 2;
                    var scale = new Vector3(Smaller(size.x, shrink), Smaller(size.y, shrink), Smaller(size.z, shrink));
                    _props.SetMatrix(s_mvp, d.viewProj * at * Matrix4x4.Translate(middle) * Matrix4x4.Scale(scale) * Matrix4x4.Translate(-middle));
                    for (int sub = 0; sub < mesh.subMeshCount; sub++)
                        cmd.DrawMesh(mesh, Matrix4x4.identity, _material, sub, Volume, _props);
                }
            }
        }

        static float Smaller(float size, float by) => size == 0 ? 0 : Mathf.Max(0, 1 - by / Mathf.Abs(size));

        void Objects(PassData d, CommandBuffer cmd, bool less, Vector4 start, float startDlss5)
        {
            foreach (Item i in d.items)
            {
                FrameBoostMask m = i.mask;
                if (m.where == FrameBoostMask.Where.Volume || m.onlyInside != less)
                    continue;
                Vector4 rays = i.rays;
                for (int c = 0; less && c < 4; c++)
                    rays[c] = rays[c] > 0 ? start[c] - rays[c] : Keep;
                cmd.SetGlobalVector(s_rays, rays);
                cmd.SetGlobalFloat(s_dlss5, !less ? i.dlss5 : i.dlss5 > 0 ? startDlss5 - i.dlss5 : Keep);
                if (m.where == FrameBoostMask.Where.Layers)
                {
                    cmd.DrawRendererList(i.list);
                    continue;
                }
                foreach (Renderer r in RenderersOf(m))
                {
                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || !GeometryUtility.TestPlanesAABB(_planes, r.bounds))
                        continue;
                    r.GetSharedMaterials(_list);
                    for (int sub = 0; sub < _list.Count; sub++)
                        cmd.DrawRenderer(r, _material, sub, less ? ObjectsLess : ObjectsMore);
                }
            }
        }

        List<Renderer> RenderersOf(FrameBoostMask m)
        {
            if (!_found.TryGetValue(m, out Found f))
                _found[m] = f = new Found();
            string tag = m.where == FrameBoostMask.Where.Tag ? m.objectTag : null;
            if (Time.unscaledTime - f.time < SearchEvery && f.tag == tag)
                return f.renderers;
            f.time = Time.unscaledTime;
            f.tag = tag;
            f.renderers.Clear();
            if (tag == null)
                Add(m.gameObject, f.renderers);
            else
                try
                {
                    foreach (GameObject g in GameObject.FindGameObjectsWithTag(tag))
                        Add(g, f.renderers);
                }
                catch (UnityException)
                {
                    Debug.LogWarning($"[FrameBoost] The mask '{m.name}' looks for the tag '{tag}', which this project does not have.", m);
                    f.time = float.PositiveInfinity;
                }
            return f.renderers;
        }

        static void Add(GameObject g, List<Renderer> to)
        {
            to.AddRange(g.GetComponentsInChildren<MeshRenderer>(true));
            to.AddRange(g.GetComponentsInChildren<SkinnedMeshRenderer>(true));
        }
    }
}
#endif
