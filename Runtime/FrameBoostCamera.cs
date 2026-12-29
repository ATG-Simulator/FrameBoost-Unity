// Turns FrameBoost on for one camera. Per frame:
//   OnBeginCamera  chooses our upscaler (FrameBoostUpscaler.cs) in URP and sets the render size
//   Record         called by URP: copy colour, depth and motion, run the upscaler, hand the result back
//   RecordFrameGeneration  after URP's last pass and before the UI: copy the finished picture, start Frame Generation
//   OnEndCamera    puts URP's upscaler and MSAA back
//
// The signs of the jitter, the motion vectors and the vertical flips belong together. Read Documentation~/CONVENTIONS.md before
// you change one of them.
using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

#pragma warning disable UAL0010, UAL0013 // Unity 6.7: these static values are kept between Play sessions on purpose

namespace FrameBoost
{
    /// <summary>
    /// Put this on the camera that draws the 3D scene to the full screen. Only one can be active, and it leaves the camera alone when
    /// it can't run.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    [DisallowMultipleComponent]
    [AddComponentMenu("Rendering/FrameBoost Camera")]
    public sealed class FrameBoostCamera : MonoBehaviour
    {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR
        // Pass numbers in FrameBoostBlit.shader.
        enum Pass { Inputs = 0, Scale = 1, Dlss5 = 2, Result = 3, Guides = 4, UiAlpha = 5 }

        static readonly int s_colorId = Shader.PropertyToID("_FB_Color"), s_depthId = Shader.PropertyToID("_FB_Depth");
        static readonly int s_motionId = Shader.PropertyToID("_FB_Motion"), s_sizeId = Shader.PropertyToID("_FB_Size");
        static readonly int s_sharpenId = Shader.PropertyToID("_FB_Sharpen"), s_dlss5Id = Shader.PropertyToID("_FB_Dlss5");
        static readonly int s_uiId = Shader.PropertyToID("_FB_Ui");
        // The render thread reads a slot later, so it has to get there before 16 more are written.
        const int RingSize = 16;
        static IntPtr s_ring;      // allocated once, never freed
        static int s_ringSlot;
        static FrameBoostCamera s_owner; // the plugin can only serve one camera

        internal static FrameBoostCamera Rendering { get; private set; }

        Camera _cam;
        Material _mat;
        MaterialPropertyBlock _props;
        bool _active;
        bool _upscaling, _frameGen;
        FrameGenerationPass _frameGenPass;
        FrameBoostRayTracing _rays;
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
        // Diffuse colour, specular colour, normal and roughness, length of the reflected ray.
        readonly RenderTexture[] _guides = new RenderTexture[4];
        readonly IntPtr[] _pGuides = new IntPtr[4];
        RenderTargetIdentifier[] _guideTargets;

        public Vector2Int RenderSize => _render;
        public Vector2Int DisplaySize => _display;
        public bool IsUpscaling => _active && _upscaling;

        void OnEnable()
        {
            _cam = GetComponent<Camera>();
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
            SceneManager.sceneLoaded += OnSceneLoaded;
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            RenderPipelineManager.endCameraRendering += OnEndCamera;
        }

        void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            RenderPipelineManager.endCameraRendering -= OnEndCamera;
            if (s_owner == this)
                FrameBoostRuntime.FrameGenerationOffNow();
            Deactivate();
            ReleaseRays();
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

        void OnBeginCamera(ScriptableRenderContext context, Camera cam)
        {
            if (cam != _cam)
                return;
            FrameBoostSettings s = FrameBoostRuntime.Settings;
            UpdateRays(s);
            Upscaler upscaler = FrameBoostRuntime.EffectiveUpscaler;
            var pipeline = RenderPipelineManager.currentPipeline as UniversalRenderPipeline;
            _frameGen = FrameBoostRuntime.EffectiveFrameGeneration;
            bool wanted = (upscaler != Upscaler.Off || _frameGen) && pipeline != null && cam.targetTexture == null && CanRun(ref upscaler) &&
                          ClaimOwnership();
            // Only the owner sends settings, or a second camera could overwrite its HDR choice.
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
                cam.allowMSAA = false; // the upscalers smooth the edges themselves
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
                _rays.Reconstruct = upscaler == Upscaler.DLSS && s.rayReconstruction && FrameBoostRuntime.RayReconstructionAvailable;
            _active = true;
        }

        void UpdateRays(FrameBoostSettings s)
        {
            RayEffects effects = _cam.orthographic || RenderPipelineManager.currentPipeline is not UniversalRenderPipeline ? RayEffects.None : FrameBoostRayTracing.Wanted(s);
            if (FrameBoostRayTracing.Supported && !FrameBoostRayTracingFeature.InBuild && !s.pathTracing && (s.rayShadows || s.rayAmbientOcclusion || s.rayGlobalIllumination || s.rayReflections))
                WarnOnce("the renderer had no active FrameBoost Ray Tracing feature when the game was built", "Ray tracing");
            if (effects == RayEffects.None)
            {
                ReleaseRays();
                return;
            }
            _rays ??= FrameBoostRayTracing.Create(_cam);
            if (_rays == null)
                return;
            _rays.Reconstruct = false;
            _rays.Regenerate = s.rayRegeneration && FrameBoostRuntime.RayRegenerationAvailable || FrameBoostRayTracing.RegenerateAnyway;
            _rays.Enqueue(_cam.GetUniversalAdditionalCameraData().scriptableRenderer, effects);
        }

        void ReleaseRays()
        {
            _rays?.Dispose();
            _rays = null;
        }

        void OnEndCamera(ScriptableRenderContext context, Camera cam)
        {
            if (cam != _cam || Rendering != this)
                return;
            Rendering = null;
            cam.allowMSAA = _savedMsaa;
            (RenderPipelineManager.currentPipeline as UniversalRenderPipeline)?.SetUpscaler(_previousUpscaler);
        }

        // URP only tells the name of the active upscaler. "" turns it off.
        static string IdOf(string name)
        {
            foreach (var entry in UpscalerRegistry.s_RegisteredUpscalers)
                if (entry.Value.DisplayName == name)
                    return entry.Key;
            return "";
        }

        // In these cases URP would render at the small size and then skip the upscaler without a word (UpscalerPostProcessPass.cs and
        // UniversalCameraData.IsTemporalAAEnabled).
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
            public bool dlss5, squeeze, guides;
        }

        internal void Record(RenderGraph graph, UpscalingIO io)
        {
            // URP makes no motion vectors when its temporal part is off for a reason that CanRun doesn't know.
            if (!io.motionVectorColor.IsValid())
            {
                WarnOnce("URP has no motion vectors for it");
                _reset = true;
                return;
            }
            EnsureTargets(io.preUpscaleResolution, io.postUpscaleResolution);
            // The same number as in URP's UberPostProcessPass. DLSS and FSR want what the tone mapper uses.
            float exposure = Mathf.Pow(2f, VolumeManager.instance.stack.GetComponent<ColorAdjustments>().postExposure.value);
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
            // URP's 32-bit HDR format rounds down on every write, blue by up to 3 %.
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
            // FSR sharpens itself. DLSS has no sharpening any more, so it gets the same one from us.
            data.sharpness = _lastUpscaler == Upscaler.DLSS ? FrameBoostRuntime.Settings.fsrSharpness : 0f;
            data.dlss5 = dlss5;
            data.squeeze = dlss5 && _hdr;
            data.guides = guides;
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
            // Plain scaling, in case the upscaler fails.
            cmd.SetRenderTarget(_output);
            Draw(cmd, _color, _display, Pass.Scale);
            cmd.IssuePluginEventAndData(FrameBoostRuntime.RenderEventFunc, FrameBoostNative.EventUpscale, d.frame);
            // DLSS 5 gives wrong colours for values above 1 (CONVENTIONS.md, section 6), and it can't be told the exposure.
            float squeeze = d.squeeze ? d.exposure : 0f;
            if (d.dlss5)
            {
                cmd.SetRenderTarget(_dlss5);
                Draw(cmd, _output, _display, Pass.Dlss5, squeeze, true);
                cmd.IssuePluginEventAndData(FrameBoostRuntime.RenderEventFunc, FrameBoostNative.EventDlss5, d.frame);
            }
            // x: the strength as FSR 3.1 calculates it from the same slider, 0 = off. y: the exposure.
            _props.SetVector(s_sharpenId, new Vector4(d.sharpness > 0f ? Mathf.Pow(2f, 2f * d.sharpness - 2f) : 0f, d.exposure));
            _props.SetTexture(s_dlss5Id, d.dlss5 ? _dlss5 : _output);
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

        // The same UI that URP draws onto the picture afterwards, but on nothing, to know how solid it is.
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
            builder.UseAllGlobalTextures(true); // UI can have shaders of its own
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
                // An exact copy of the back buffer: sRGB values and top-down. Unity copies what is bound, so bind it first.
                cmd.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
                cmd.Blit(BuiltinRenderTextureType.CameraTarget, _hudless);
            }
            cmd.IssuePluginEventAndData(FrameBoostRuntime.RenderEventFunc, FrameBoostNative.EventFrameGeneration, d.frame);
        }

        void Draw(CommandBuffer cmd, Texture source, Vector2Int targetSize, Pass pass, float squeeze = 0f, bool dlss5 = false)
        {
            _props.SetTexture(s_colorId, source);
            _props.SetVector(s_sizeId, new Vector4(targetSize.x, targetSize.y, squeeze, dlss5 && QualitySettings.activeColorSpace == ColorSpace.Linear ? 1f : 0f));
            cmd.DrawProcedural(Matrix4x4.identity, _mat, (int)pass, MeshTopology.Triangles, 3, 1, _props);
        }

        unsafe IntPtr WriteFrame(Vector2 jitter)
        {
            IntPtr slot = s_ring + Marshal.SizeOf<NativeFrame>() * s_ringSlot;
            s_ringSlot = (s_ringSlot + 1) % RingSize;
            var f = (NativeFrame*)slot;
            *f = default;

            // URP keeps its jitter out of the camera, so this matrix has none. false: our textures are top-down like the back buffer,
            // so no render texture flip.
            Matrix4x4 proj = GL.GetGPUProjectionMatrix(_cam.projectionMatrix, false);
            Matrix4x4 viewProj = proj * _cam.worldToCameraMatrix;
            Matrix4x4 clipToPrevClip = (_reset ? viewProj : _prevViewProj) * viewProj.inverse;
            _prevViewProj = viewProj;

            FrameFlags flags = FrameFlags.None;
            if (_reset) flags |= FrameFlags.Reset;
            if (FrameBoostRuntime.GameplayFrames) flags |= FrameFlags.Gameplay;
            if (SystemInfo.usesReversedZBuffer) flags |= FrameFlags.DepthInverted;
            if (_frameGen) flags |= FrameFlags.GenerateFrames; // copied now, the render thread must not read the settings
            _reset = false;
            f->frameIndex = FrameBoostRuntime.FrameIndex;
            f->flags = (uint)flags;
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
            // FSR and DLSS count y downwards, Unity upwards.
            f->jitterX = jitter.x;
            f->jitterY = -jitter.y;
            // URP stores current minus previous with y up. The plugin wants previous minus current with y down.
            f->mvScaleX = -1f;
            f->mvScaleY = 1f;
            f->frameTimeMs = Time.unscaledDeltaTime * 1000f;
            f->cameraNear = _cam.nearClipPlane;
            f->cameraFar = _cam.farClipPlane;
            f->cameraFovY = _cam.fieldOfView * Mathf.Deg2Rad;
            f->cameraAspect = (float)_display.x / _display.y;
            f->preExposure = 1f;
            // Streamline uses row vectors: Unity's matrices, transposed.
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
            // GetNativeTexturePtr waits for the render thread, so ask only once.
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

        // Depends on the setting and not on GameplayFrames, or every menu would recreate the texture.
        void EnsureHudless()
        {
            // Only for 8-bit back buffers. HDR screens use another format, and there Frame Generation runs without this texture.
            int format = FrameBoostRuntime.Caps.backbufferFormat; // 28: R8G8B8A8, 87: B8G8R8A8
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
            _ui = new RenderTexture(_display.x, _display.y, GraphicsFormat.R8G8B8A8_SRGB, SystemInfo.GetGraphicsFormat(DefaultFormat.DepthStencil)) { name = "FrameBoost UI", hideFlags = HideFlags.HideAndDontSave };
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
