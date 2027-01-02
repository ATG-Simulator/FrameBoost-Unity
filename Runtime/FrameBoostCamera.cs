// Per-camera work, every frame:
//   OnBeginCamera           selects our upscaler in URP and sets the render size
//   Record                  copies color, depth and motion, runs DLSS or FSR
//   RecordFrameGeneration   copies the final image before the UI, for Frame Generation
//   OnEndCamera             restores URP's settings
//
// Signs and directions are documented in Documentation~/CONVENTIONS.md. Read it before changing any.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

#pragma warning disable UAL0010, UAL0013 // static values stay when Play mode starts again

namespace FrameBoost
{
    /// <summary>Add this to your main camera. Only one can be active at a time.</summary>
    [RequireComponent(typeof(Camera))]
    [DisallowMultipleComponent]
    [AddComponentMenu("Rendering/FrameBoost Camera")]
    public sealed class FrameBoostCamera : MonoBehaviour
    {
        // Outside the #if, otherwise these values are lost when building for another platform.
        [Tooltip("Objects on other layers don't exist for the rays: no ray traced shadow, no reflection and no bounce light from them.")]
        public LayerMask rayLayers = ~0;
        [Tooltip("Objects on these layers show up in reflections and bounce light, also when the camera does not draw them. Good for a simple copy of something that the rays can't see.")]
        public LayerMask onlyForRays;
        [Tooltip("On: the game starts with the values below, until the player changes something. Off: FrameBoost's own defaults.")]
        public bool useStartSettings;
        public FrameBoostSettings startSettings = new FrameBoostSettings();

#if UNITY_STANDALONE_WIN || UNITY_EDITOR || UNITY_WEBGL
        // pass order in FrameBoostBlit.shader
        enum Pass { Inputs = 0, Scale = 1, Dlss5 = 2, Result = 3, Guides = 4, UiAlpha = 5, Sharpen = 6 }

        static readonly int s_colorId = Shader.PropertyToID("_FB_Color"), s_depthId = Shader.PropertyToID("_FB_Depth");
        static readonly int s_motionId = Shader.PropertyToID("_FB_Motion"), s_sizeId = Shader.PropertyToID("_FB_Size");
        static readonly int s_sharpenId = Shader.PropertyToID("_FB_Sharpen"), s_dlss5Id = Shader.PropertyToID("_FB_Dlss5");
        static readonly int s_uiId = Shader.PropertyToID("_FB_Ui"), s_maskId = Shader.PropertyToID("_FB_Mask"),
            s_maskJitterId = Shader.PropertyToID("_FB_MaskJitter");
        // The render thread reads this later. 16 slots keep the data alive long enough.
        const int RingSize = 16;
        static IntPtr s_ring;      // allocated once, never freed
        static int s_ringSlot;
        static FrameBoostCamera s_owner; // only one camera can be active
        static readonly List<FrameBoostCamera> s_tracing = new(); // cameras with _rays

        internal static FrameBoostCamera Rendering { get; private set; }

        Camera _cam;
        Material _mat;
        MaterialPropertyBlock _props;
        bool _active;
        bool _upscaling, _frameGen;
        FrameGenerationPass _frameGenPass;
        FrameBoostRayTracing _rays;
        bool _byScript; // a script renders this camera, its Camera component is off
        FrameBoostMasks _masks;
        IntPtr _frame;
        string _warned;
        string _previousUpscaler;
        bool _savedMsaa;
        Vector2Int _display, _render;
        Upscaler _lastUpscaler;
        UpscaleQuality _lastQuality;
        bool _hdr;
        bool _reset = true;
        Matrix4x4 _prevViewProj;

        RenderTexture _color, _depth, _motion, _exposure, _output, _dlss5, _hudless;
        IntPtr _pColor, _pDepth, _pMotion, _pExposure, _pOutput, _pDlss5, _pHudless, _pUiAlpha;
        RenderTexture _ui, _final, _uiAlpha;
        (Vector2Int, Vector2Int, bool) _targetsFor;
        RenderTargetIdentifier[] _inputs;
        // Ray Reconstruction inputs: albedo, specular albedo, normal + roughness, length of the reflected ray
        readonly RenderTexture[] _guides = new RenderTexture[4];
        readonly IntPtr[] _pGuides = new IntPtr[4];
        RenderTargetIdentifier[] _guideTargets;

        public Vector2Int RenderSize => _render;
        public Vector2Int DisplaySize => _display;
        public bool IsUpscaling => _active && _upscaling;

        void OnEnable()
        {
            _cam = GetComponent<Camera>();
            if (Application.platform == RuntimePlatform.WebGLPlayer && !FrameBoostRuntime.OnWeb)
            {
                enabled = false; // the menu reports that this browser has no WebGPU
                return;
            }
            Shader shader = Resources.Load<Shader>("FrameBoost/FrameBoostBlit");
            if (shader == null || !shader.isSupported)
            {
                Debug.LogError("[FrameBoost] Resources/FrameBoost/FrameBoostBlit.shader is missing or unsupported");
                enabled = false;
                return;
            }
            _mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            _props = new MaterialPropertyBlock();
            _frameGenPass = new FrameGenerationPass(this);
            if (s_ring == IntPtr.Zero)
                s_ring = Marshal.AllocHGlobal(Marshal.SizeOf<NativeFrame>() * RingSize);
            _reset = true;
            if (useStartSettings)
                FrameBoostRuntime.TakeStartSettings(startSettings, false);
            SceneManager.sceneLoaded += OnSceneLoaded;
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            RenderPipelineManager.endCameraRendering += OnEndCamera;
        }

#if UNITY_EDITOR
        void OnValidate()
        {
            if (Application.isPlaying && _mat != null && useStartSettings)
                FrameBoostRuntime.TakeStartSettings(startSettings, true);
        }

        [ContextMenu("Take over what is running")]
        void TakeOver()
        {
            UnityEditor.Undo.RecordObject(this, "Take over what is running");
            startSettings = FrameBoostRuntime.Settings.Clone();
            UnityEditor.EditorUtility.SetDirty(this);
        }

        [ContextMenu("Take over what is running", true)]
        bool CanTakeOver() => Application.isPlaying;
#endif

        void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            RenderPipelineManager.endCameraRendering -= OnEndCamera;
            if (s_owner == this)
                FrameBoostRuntime.FrameGenerationOffNow();
            Deactivate();
            ReleaseRays(true);
            _masks?.Dispose();
            _masks = null;
            ReleaseTargets();
            ReleaseHudless();
            if (_mat != null) Destroy(_mat);
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            _reset = true;
            _rays?.ResetHistory();
        }

        internal FrameBoostRayTracing Rays => _rays;
        internal float RayLimit => _rays != null ? FrameBoostRuntime.Settings.rayLimit : 0;
        internal bool Dlss5Wanted => _active && _upscaling && FrameBoostRuntime.Settings.dlss5 && FrameBoostRuntime.Dlss5Available;

        void UpdateMasks()
        {
            _masks?.NewFrame();
            if (RayLimit <= 0 && (FrameBoostMask.Active.Count == 0 || _rays == null && !FrameBoostRuntime.Dlss5Available))
                return;
            _masks ??= FrameBoostMasks.Create(this);
            if (_masks != null)
                _cam.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(_masks);
        }

        void OnBeginCamera(ScriptableRenderContext context, Camera cam)
        {
            if (cam != _cam)
                return;
            _byScript |= !cam.enabled;
            FrameBoostSettings s = FrameBoostRuntime.Settings;
            UpdateRays(s);
            UpdateMasks();
            if (_rays != null)
                _rays.Masks = _masks;
            Upscaler upscaler = FrameBoostRuntime.EffectiveUpscaler;
            var pipeline = RenderPipelineManager.currentPipeline as UniversalRenderPipeline;
            _frameGen = FrameBoostRuntime.EffectiveFrameGeneration;
            bool wanted = (upscaler != Upscaler.Off || _frameGen) && pipeline != null && cam.targetTexture == null && CanRun(ref upscaler) &&
                          ClaimOwnership();
            // a second camera must not change the settings
            if (s_owner == this || s_owner == null)
            {
                _hdr = s.hdrInputOverride >= 0 ? s.hdrInputOverride == 1 : cam.allowHDR && pipeline != null && UniversalRenderPipeline.asset.supportsHDR;
                FrameBoostRuntime.PushNative(_hdr);
            }
            if (!wanted)
            {
                Deactivate();
                return;
            }

            _upscaling = upscaler != Upscaler.Off;
            if (_upscaling)
            {
                _previousUpscaler = IdOf(pipeline.activeUpscalerName);
                if (!pipeline.SetUpscaler(FrameBoostUpscaler.Id))
                {
                    pipeline.SetUpscaler(_previousUpscaler);
                    WarnOnce("URP doesn't know the FrameBoost upscaler");
                    Deactivate();
                    return;
                }
                _savedMsaa = cam.allowMSAA;
                cam.allowMSAA = false; // DLSS and FSR do the anti-aliasing
                Rendering = this;
            }
            _display = new Vector2Int(cam.pixelWidth, cam.pixelHeight);
            _render = FrameBoostRuntime.GetRenderSize(upscaler, s.quality, _display);
            _frame = IntPtr.Zero;
            EnsureHudless();
            if (_frameGen)
                cam.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(_frameGenPass);
            if (!_active || upscaler != _lastUpscaler || s.quality != _lastQuality || FrameBoostRuntime.ConsumeReset())
                _reset = true;
            _lastUpscaler = upscaler;
            _lastQuality = s.quality;
            if (_rays != null)
                _rays.Reconstruct = upscaler == Upscaler.DLSS && FrameBoostRules.Runs(s.rayReconstruction, nameof(s.rayReconstruction), s)
                    && FrameBoostRuntime.RayReconstructionAvailable;
            _active = true;
        }

        void UpdateRays(FrameBoostSettings s)
        {
            RayEffects effects = _cam.orthographic || RenderPipelineManager.currentPipeline is not UniversalRenderPipeline ? RayEffects.None
                : FrameBoostRayTracing.Wanted(s);
            if (FrameBoostRayTracing.Supported && !FrameBoostRayTracingFeature.InBuild && !s.pathTracing
                && (s.rayShadows || s.rayAmbientOcclusion || s.rayGlobalIllumination || s.rayReflections))
                WarnOnce("the renderer had no active FrameBoost Ray Tracing feature when the game was built", "Ray tracing");
            if (effects == RayEffects.None)
            {
                ReleaseRays();
                return;
            }
            if (_rays == null)
            {
                // Some games switch cameras by turning only the Camera component off. Then OnDisable isn't called.
                for (int i = s_tracing.Count - 1; i >= 0; i--)
                    if (!s_tracing[i]._cam.enabled && !s_tracing[i]._byScript)
                        s_tracing[i].ReleaseRays(true);
                _rays = FrameBoostRayTracing.Create(_cam);
                if (_rays == null)
                    return;
                s_tracing.Add(this);
            }
            _rays.Reconstruct = false;
            _rays.RayLayers = rayLayers;
            _rays.OnlyForRays = onlyForRays;
            _rays.Regenerate = FrameBoostRules.Runs(s.rayRegeneration, nameof(s.rayRegeneration), s)
                && FrameBoostRuntime.RayRegenerationAvailable || FrameBoostRayTracing.RegenerateAnyway;
            _rays.Enqueue(_cam.GetUniversalAdditionalCameraData().scriptableRenderer, effects);
        }

        // forNext: another camera may continue with them
        void ReleaseRays(bool forNext = false)
        {
            if (_rays == null)
                return;
            if (forNext)
                _rays.Keep();
            else
                _rays.Dispose();
            _rays = null;
            s_tracing.Remove(this);
        }

        void OnEndCamera(ScriptableRenderContext context, Camera cam)
        {
            if (cam != _cam || Rendering != this)
                return;
            Rendering = null;
            cam.allowMSAA = _savedMsaa;
            (RenderPipelineManager.currentPipeline as UniversalRenderPipeline)?.SetUpscaler(_previousUpscaler);
        }

        // URP looks up upscalers by name, "" means none
        static string IdOf(string name)
        {
            foreach (var entry in UpscalerRegistry.s_RegisteredUpscalers)
                if (entry.Value.DisplayName == name)
                    return entry.Key;
            return "";
        }

        // In these cases URP renders at low resolution and then skips the upscaler without a warning.
        bool CanRun(ref Upscaler upscaler)
        {
            Rect r = _cam.rect;
            string reason = null;
            UniversalAdditionalCameraData data = _cam.GetUniversalAdditionalCameraData();
            if (data.renderType == CameraRenderType.Overlay)
                reason = "this is an overlay camera";
            else if (data.cameraStack != null && data.cameraStack.Count > 0)
                reason = "this camera has overlay cameras in its stack";
            else if (_cam.allowDynamicResolution)
                reason = "Allow Dynamic Resolution is on";
            else if (UniversalRenderPipeline.asset.renderScale > 1f)
                reason = "the Render Scale in the URP asset is above 1";
            else if (upscaler == Upscaler.STP && !UniversalRenderPipeline.asset.isStpUsed)
                reason = "STP is not in the list of upscalers in the URP asset, so Unity left it out of this build";
            else if (r.x > 1e-4f || r.y > 1e-4f || r.width < 1f - 1e-4f || r.height < 1f - 1e-4f)
                reason = "the viewport is not the full screen";
            if (reason != null)
            {
                WarnOnce(reason);
                return false;
            }
            if (upscaler != Upscaler.Off && !data.renderPostProcessing)
            {
                upscaler = Upscaler.Off;
                WarnOnce("Post Processing is off on this camera", "Upscaling");
                return _frameGen;
            }
            _warned = null;
            return true;
        }

        bool ClaimOwnership()
        {
            if (s_owner != null && s_owner != this && s_owner.isActiveAndEnabled && s_owner._active)
            {
                WarnOnce($"'{s_owner.name}' already uses it, and only one camera can");
                return false;
            }
            s_owner = this;
            return true;
        }

        void WarnOnce(string reason, string what = "FrameBoost")
        {
            if (_warned == reason)
                return;
            _warned = reason;
            Debug.LogWarning($"[FrameBoost] {what} is off for '{name}': {reason}.", this);
        }

        void Deactivate()
        {
            _render = _display = new Vector2Int(_cam.pixelWidth, _cam.pixelHeight);
            _active = false;
            if (s_owner == this)
                s_owner = null;
        }

        class PassData
        {
            public FrameBoostCamera owner;
            public TextureHandle color, depth, motion, result;
            public IntPtr frame;
            public float exposure, sharpness;
            public bool dlss5, squeeze, guides, mask;
        }

        // for the web, see FrameBoostUpscaler.cs
        internal void BeforeStp(UpscalingIO io)
        {
            io.resetHistory |= _reset;
            _reset = false;
        }

        internal void Sharpen(RenderGraph graph, UpscalingIO io)
        {
            if (FrameBoostRuntime.Settings.fsrSharpness <= 0f)
                return;
            TextureDesc desc = io.cameraColor.GetDescriptor(graph);
            desc.name = "FrameBoost Result";
            desc.enableRandomWrite = false;
            using IUnsafeRenderGraphBuilder builder = graph.AddUnsafePass("FrameBoost Sharpen", out PassData data);
            data.owner = this;
            data.color = io.cameraColor;
            data.result = graph.CreateTexture(desc);
            data.sharpness = FrameBoostRuntime.Settings.fsrSharpness;
            data.exposure = Exposure;
            builder.UseTexture(data.color);
            builder.UseTexture(data.result, AccessFlags.WriteAll);
            builder.SetRenderFunc(static (PassData d, UnsafeGraphContext c) =>
            {
                CommandBuffer cmd = CommandBufferHelpers.GetNativeCommandBuffer(c.cmd);
                d.owner.SetSharpness(d);
                d.owner._props.SetTexture(s_dlss5Id, d.color);
                cmd.SetRenderTarget(d.result);
                d.owner.Draw(cmd, d.color, d.owner._display, Pass.Sharpen);
            });
            io.cameraColor = data.result;
        }

        // same exposure as URP's tone mapping
        static float Exposure => Mathf.Pow(2f, VolumeManager.instance.stack.GetComponent<ColorAdjustments>().postExposure.value);

        // x: sharpness as in FSR 3.1, 0 = off. y: exposure
        void SetSharpness(PassData d) =>
            _props.SetVector(s_sharpenId, new Vector4(d.sharpness > 0f ? Mathf.Pow(2f, 2f * d.sharpness - 2f) : 0f, d.exposure));

        internal void Record(RenderGraph graph, UpscalingIO io)
        {
            // no motion vectors, can't upscale this frame
            if (!io.motionVectorColor.IsValid())
            {
                WarnOnce("URP has no motion vectors for it");
                _reset = true;
                return;
            }
            EnsureTargets(io.preUpscaleResolution, io.postUpscaleResolution);
            float exposure = Exposure;
            bool dlss5 = FrameBoostRuntime.Settings.dlss5 && FrameBoostRuntime.Dlss5Available;
            if (dlss5 != (_dlss5 != null))
            {
                Release(ref _dlss5);
                if (dlss5)
                    _dlss5 = Create(_display, GraphicsFormat.R16G16B16A16_SFloat, true, "FrameBoost DLSS 5");
                _pDlss5 = dlss5 ? _dlss5.GetNativeTexturePtr() : IntPtr.Zero;
                _reset = true;
            }
            if (io.resetHistory)
                _reset = true;
            bool guides = _rays != null && _rays.Reconstruct && _rays.Size == _render;
            EnsureGuides(guides);

            TextureDesc desc = io.cameraColor.GetDescriptor(graph);
            desc.name = "FrameBoost Result";
            desc.width = _display.x;
            desc.height = _display.y;
            desc.clearBuffer = false;
            // URP's 32-bit HDR format loses precision with every copy, mostly in blue.
            if (desc.format == GraphicsFormat.B10G11R11_UFloatPack32)
                desc.format = GraphicsFormat.R16G16B16A16_SFloat;
            using IUnsafeRenderGraphBuilder builder = graph.AddUnsafePass("FrameBoost", out PassData data);
            data.owner = this;
            data.color = io.cameraColor;
            data.depth = io.cameraDepth;
            data.motion = io.motionVectorColor;
            data.result = graph.CreateTexture(desc);
            data.frame = _frame = WriteFrame(io.subpixelJitter);
            data.exposure = exposure;
            // FSR has its own sharpening, DLSS doesn't
            data.sharpness = _lastUpscaler == Upscaler.DLSS ? FrameBoostRuntime.Settings.fsrSharpness : 0f;
            data.dlss5 = dlss5;
            data.squeeze = dlss5 && _hdr;
            data.guides = guides;
            data.mask = dlss5 && _masks != null && _masks.Dlss5Used;
            builder.UseTexture(data.color);
            builder.UseTexture(data.depth);
            builder.UseTexture(data.motion);
            builder.UseTexture(data.result, AccessFlags.WriteAll);
            builder.SetRenderFunc(static (PassData d, UnsafeGraphContext c) => d.owner.Execute(d, CommandBufferHelpers.GetNativeCommandBuffer(c.cmd)));
            io.cameraColor = data.result;
        }

        void Execute(PassData d, CommandBuffer cmd)
        {
            CopyInputs(d, cmd);
            if (d.guides)
            {
                _rays.SetGuides(_props);
                cmd.SetRenderTarget(_guideTargets, _guideTargets[0]);
                Draw(cmd, _color, _render, Pass.Guides);
            }
            cmd.SetRenderTarget(_exposure);
            cmd.ClearRenderTarget(false, true, new Color(d.exposure, 0f, 0f));
            // plain scaling, in case DLSS or FSR fails
            cmd.SetRenderTarget(_output);
            Draw(cmd, _color, _display, Pass.Scale);
            cmd.IssuePluginEventAndData(FrameBoostRuntime.RenderEventFunc, FrameBoostNative.EventUpscale, d.frame);
            // DLSS 5 breaks colors above 1, see Color in CONVENTIONS.md
            float squeeze = d.squeeze ? d.exposure : 0f;
            if (d.dlss5)
            {
                cmd.SetRenderTarget(_dlss5);
                Draw(cmd, _output, _display, Pass.Dlss5, squeeze, true);
                cmd.IssuePluginEventAndData(FrameBoostRuntime.RenderEventFunc, FrameBoostNative.EventDlss5, d.frame);
            }
            SetSharpness(d);
            _props.SetTexture(s_dlss5Id, d.dlss5 ? _dlss5 : _output);
            CoreUtils.SetKeyword(_mat, "FB_MASK", d.mask);
            if (d.mask)
            {
                _props.SetTexture(s_maskId, _masks.Dlss5);
                _props.SetVector(s_maskJitterId, _masks.Jitter);
            }
            cmd.SetRenderTarget(d.result);
            Draw(cmd, _output, _display, Pass.Result, squeeze, d.dlss5);
        }

        void CopyInputs(PassData d, CommandBuffer cmd)
        {
            _props.SetTexture(s_depthId, d.depth);
            _props.SetTexture(s_motionId, d.motion);
            cmd.SetRenderTarget(_inputs, _inputs[0]);
            Draw(cmd, d.color.IsValid() ? d.color : Texture2D.blackTexture, _render, Pass.Inputs);
        }

        sealed class FrameGenerationPass : ScriptableRenderPass
        {
            readonly FrameBoostCamera _owner;

            public FrameGenerationPass(FrameBoostCamera owner)
            {
                _owner = owner;
                renderPassEvent = RenderPassEvent.AfterRendering;
                ConfigureInput(ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Motion);
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData) =>
                _owner.RecordFrameGeneration(graph, frameData.Get<UniversalResourceData>(), frameData.Get<UniversalCameraData>());
        }

        void RecordFrameGeneration(RenderGraph graph, UniversalResourceData urp, UniversalCameraData camera)
        {
            if (!urp.motionVectorColor.IsValid() || !urp.cameraDepthTexture.IsValid())
                return;
            if (_ui != null)
                RecordUi(graph, camera);
            using IUnsafeRenderGraphBuilder builder = graph.AddUnsafePass("FrameBoost Frame Generation", out PassData data);
            data.owner = this;
            data.color = data.depth = data.motion = TextureHandle.nullHandle;
            if (_frame == IntPtr.Zero)
            {
                TextureDesc size = urp.motionVectorColor.GetDescriptor(graph);
                EnsureTargets(new Vector2Int(size.width, size.height), _display);
                _frame = WriteFrame(Vector2.zero);
                data.depth = urp.cameraDepthTexture;
                data.motion = urp.motionVectorColor;
                builder.UseTexture(data.depth);
                builder.UseTexture(data.motion);
            }
            data.frame = _frame;
            builder.UseTexture(urp.backBufferColor);
            builder.AllowPassCulling(false);
            builder.SetRenderFunc(static (PassData d, UnsafeGraphContext c) =>
                d.owner.ExecuteFrameGeneration(d, CommandBufferHelpers.GetNativeCommandBuffer(c.cmd)));
            FrameBoostRuntime.NoteFrameGenerationEvent();
        }

        sealed class UiData
        {
            public FrameBoostCamera owner;
            public RendererListHandle list;
            public bool any;
        }

        // Draws the UI again into an empty texture, which tells Frame Generation where it is.
        void RecordUi(RenderGraph graph, UniversalCameraData camera)
        {
            using IUnsafeRenderGraphBuilder builder = graph.AddUnsafePass("FrameBoost UI", out UiData data);
            data.owner = this;
            data.any = camera.rendersOverlayUI;
            if (data.any)
            {
                data.list = graph.CreateUIOverlayRendererList(camera.camera, UISubset.UIToolkit_UGUI);
                builder.UseRendererList(data.list);
            }
            builder.UseAllGlobalTextures(true); // UI can use any shader
            builder.AllowPassCulling(false);
            builder.SetRenderFunc(static (UiData d, UnsafeGraphContext c) =>
            {
                c.cmd.SetRenderTarget(d.owner._ui);
                c.cmd.ClearRenderTarget(true, true, Color.clear);
                if (d.any)
                    c.cmd.DrawRendererList(d.list);
            });
        }

        internal static void FinishUi(CommandBuffer cmd)
        {
            FrameBoostCamera c = s_owner;
            if (c == null || c._uiAlpha == null || c._frame == IntPtr.Zero)
                return;
            cmd.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            cmd.Blit(BuiltinRenderTextureType.CameraTarget, c._final);
            c._props.SetTexture(s_uiId, c._ui);
            c._props.SetTexture(s_dlss5Id, c._hudless);
            cmd.SetRenderTarget(c._uiAlpha);
            c.Draw(cmd, c._final, c._display, Pass.UiAlpha);
            cmd.IssuePluginEventAndData(FrameBoostRuntime.RenderEventFunc, FrameBoostNative.EventUiAlpha, c._frame);
        }

        void ExecuteFrameGeneration(PassData d, CommandBuffer cmd)
        {
            if (d.depth.IsValid())
                CopyInputs(d, cmd);
            if (_hudless != null)
            {
                // Unity copies the active render texture, so set it first.
                cmd.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
                cmd.Blit(BuiltinRenderTextureType.CameraTarget, _hudless);
            }
            cmd.IssuePluginEventAndData(FrameBoostRuntime.RenderEventFunc, FrameBoostNative.EventFrameGeneration, d.frame);
        }

        void Draw(CommandBuffer cmd, Texture source, Vector2Int targetSize, Pass pass, float squeeze = 0f, bool dlss5 = false)
        {
            _props.SetTexture(s_colorId, source);
            _props.SetVector(s_sizeId, new Vector4(targetSize.x, targetSize.y, squeeze, dlss5
                && QualitySettings.activeColorSpace == ColorSpace.Linear ? 1f : 0f));
            cmd.DrawProcedural(Matrix4x4.identity, _mat, (int)pass, MeshTopology.Triangles, 3, 1, _props);
        }

        unsafe IntPtr WriteFrame(Vector2 jitter)
        {
            IntPtr slot = s_ring + Marshal.SizeOf<NativeFrame>() * s_ringSlot;
            s_ringSlot = (s_ringSlot + 1) % RingSize;
            var f = (NativeFrame*)slot;
            *f = default;

            // No jitter in this matrix. false = no vertical flip, our textures are top row first.
            Matrix4x4 proj = GL.GetGPUProjectionMatrix(_cam.projectionMatrix, false);
            Matrix4x4 viewProj = proj * _cam.worldToCameraMatrix;
            Matrix4x4 clipToPrevClip = (_reset ? viewProj : _prevViewProj) * viewProj.inverse;
            _prevViewProj = viewProj;

            FrameFlags flags = FrameFlags.None;
            if (_reset) flags |= FrameFlags.Reset;
            if (FrameBoostRuntime.GameplayFrames) flags |= FrameFlags.Gameplay;
            if (SystemInfo.usesReversedZBuffer) flags |= FrameFlags.DepthInverted;
            if (_frameGen) flags |= FrameFlags.GenerateFrames; // read now, the render thread must not touch the settings
            _reset = false;
            f->frameIndex = FrameBoostRuntime.FrameIndex;
            f->flags = (uint)flags;
            f->upscaler = (int)_lastUpscaler;
            f->quality = (int)_lastQuality;
            f->color = _pColor;
            f->depth = _pDepth;
            f->motion = _pMotion;
            f->exposure = _pExposure;
            f->output = _pOutput;
            f->dlss5 = _pDlss5;
            f->hudless = _pHudless;
            f->uiAlpha = _pUiAlpha;
            f->albedo = _pGuides[0];
            f->specularAlbedo = _pGuides[1];
            f->normalRoughness = _pGuides[2];
            f->specularHit = _pGuides[3];
            f->renderWidth = (uint)_render.x;
            f->renderHeight = (uint)_render.y;
            f->outputWidth = (uint)_display.x;
            f->outputHeight = (uint)_display.y;
            // y points down in FSR and DLSS, up in Unity
            f->jitterX = jitter.x;
            f->jitterY = -jitter.y;
            // Unity's motion is current minus previous, the plugin wants previous minus current.
            f->mvScaleX = -1f;
            f->mvScaleY = 1f;
            f->frameTimeMs = Time.unscaledDeltaTime * 1000f;
            f->cameraNear = _cam.nearClipPlane;
            f->cameraFar = _cam.farClipPlane;
            f->cameraFovY = _cam.fieldOfView * Mathf.Deg2Rad;
            f->cameraAspect = (float)_display.x / _display.y;
            f->preExposure = 1f;
            // Streamline uses row vectors
            WriteTransposed(f->viewToClip, proj);
            WriteTransposed(f->clipToView, proj.inverse);
            WriteTransposed(f->clipToPrevClip, clipToPrevClip);
            WriteTransposed(f->prevClipToClip, clipToPrevClip.inverse);
            WriteTransposed(f->worldToView, _cam.worldToCameraMatrix);
            WriteTransposed(f->viewToWorld, _cam.cameraToWorldMatrix);
            Transform t = _cam.transform;
            Write3(f->cameraPos, t.position);
            Write3(f->cameraUp, t.up);
            Write3(f->cameraRight, t.right);
            Write3(f->cameraFwd, t.forward);
            return slot;
        }

        static unsafe void WriteTransposed(float* dst, Matrix4x4 m)
        {
            for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++)
                    dst[r * 4 + c] = m[c, r];
        }

        static unsafe void Write3(float* dst, Vector3 v)
        {
            dst[0] = v.x;
            dst[1] = v.y;
            dst[2] = v.z;
        }

        void EnsureTargets(Vector2Int render, Vector2Int display)
        {
            _render = render;
            _display = display;
            if (_depth != null && _targetsFor == (render, display, _upscaling))
                return;
            FrameBoostRuntime.FrameGenerationOffNow();
            ReleaseTargets();
            _targetsFor = (render, display, _upscaling);
            _depth = Create(render, GraphicsFormat.R32_SFloat, false, "FrameBoost Depth");
            _motion = Create(render, GraphicsFormat.R16G16_SFloat, false, "FrameBoost Motion");
            _inputs = new RenderTargetIdentifier[] { _depth, _motion };
            // GetNativeTexturePtr is slow, only call it for new textures.
            _pDepth = _depth.GetNativeTexturePtr();
            _pMotion = _motion.GetNativeTexturePtr();
            if (_upscaling)
            {
                _color = Create(render, GraphicsFormat.R16G16B16A16_SFloat, false, "FrameBoost Color");
                _exposure = Create(Vector2Int.one, GraphicsFormat.R32_SFloat, false, "FrameBoost Exposure");
                _output = Create(display, GraphicsFormat.R16G16B16A16_SFloat, true, "FrameBoost Output");
                _inputs = new RenderTargetIdentifier[] { _depth, _motion, _color };
                _pColor = _color.GetNativeTexturePtr();
                _pExposure = _exposure.GetNativeTexturePtr();
                _pOutput = _output.GetNativeTexturePtr();
            }
            _reset = true;
        }

        void EnsureGuides(bool needed)
        {
            if (needed == (_guides[0] != null))
                return;
            ReleaseGuides();
            _reset = true;
            if (!needed)
                return;
            _guides[0] = Create(_render, GraphicsFormat.R8G8B8A8_UNorm, false, "FrameBoost Guide Albedo");
            _guides[1] = Create(_render, GraphicsFormat.R16G16B16A16_SFloat, false, "FrameBoost Guide Specular");
            _guides[2] = Create(_render, GraphicsFormat.R16G16B16A16_SFloat, false, "FrameBoost Guide Normal");
            _guides[3] = Create(_render, GraphicsFormat.R16_SFloat, false, "FrameBoost Guide Hit");
            _guideTargets = new RenderTargetIdentifier[4];
            for (int i = 0; i < 4; i++)
            {
                _pGuides[i] = _guides[i].GetNativeTexturePtr();
                _guideTargets[i] = _guides[i];
            }
        }

        void ReleaseGuides()
        {
            for (int i = 0; i < 4; i++)
            {
                Release(ref _guides[i]);
                _pGuides[i] = IntPtr.Zero;
            }
        }

        // Don't check GameplayFrames here, or the texture is reallocated every time a menu opens.
        void EnsureHudless()
        {
            // 8-bit back buffers only. On HDR displays Frame Generation runs without this texture.
            int format = FrameBoostRuntime.Caps.backbufferFormat; // 28 = R8G8B8A8, 87 = B8G8R8A8
            bool need = FrameBoostRuntime.FrameGenAvailable && FrameBoostRuntime.Settings.frameGeneration && (format == 28 || format == 87);
            if (need == (_hudless != null) && (!need || (_hudless.width == _display.x && _hudless.height == _display.y)))
                return;
            FrameBoostRuntime.FrameGenerationOffNow();
            ReleaseHudless();
            if (!need)
                return;
            _hudless = Create(_display, GraphicsFormat.R8G8B8A8_UNorm, false, "FrameBoost Hudless");
            _pHudless = _hudless.GetNativeTexturePtr();
            if (FrameBoostRuntime.Caps.fgProviderActive != (int)FrameGenProvider.DLSSG)
                return;
            _ui = new RenderTexture(_display.x, _display.y, GraphicsFormat.R8G8B8A8_SRGB,
                SystemInfo.GetGraphicsFormat(DefaultFormat.DepthStencil)) { name = "FrameBoost UI", hideFlags = HideFlags.HideAndDontSave };
            _final = Create(_display, GraphicsFormat.R8G8B8A8_UNorm, false, "FrameBoost Final");
            _uiAlpha = Create(_display, GraphicsFormat.R8_UNorm, false, "FrameBoost UI Alpha");
            _pUiAlpha = _uiAlpha.GetNativeTexturePtr();
        }

        void ReleaseHudless()
        {
            Release(ref _hudless);
            Release(ref _ui);
            Release(ref _final);
            Release(ref _uiAlpha);
            _pHudless = _pUiAlpha = IntPtr.Zero;
        }

        static RenderTexture Create(Vector2Int size, GraphicsFormat format, bool uav, string name)
        {
            var rt = new RenderTexture(new RenderTextureDescriptor(size.x, size.y, format, 0) { enableRandomWrite = uav, msaaSamples = 1, useMipMap = false })
            {
                name = name,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            rt.Create();
            return rt;
        }

        void ReleaseTargets()
        {
            Release(ref _color);
            Release(ref _depth);
            Release(ref _motion);
            Release(ref _exposure);
            Release(ref _output);
            Release(ref _dlss5);
            ReleaseGuides();
            _pColor = _pExposure = _pOutput = _pDlss5 = IntPtr.Zero;
        }

        static void Release(ref RenderTexture rt)
        {
            if (rt == null)
                return;
            rt.Release();
            Destroy(rt);
            rt = null;
        }
#else
        public Vector2Int RenderSize => DisplaySize;
        public Vector2Int DisplaySize => Vector2Int.RoundToInt(GetComponent<Camera>().pixelRect.size);
        public bool IsUpscaling => false;
#endif
    }
}
