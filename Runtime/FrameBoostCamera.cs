// Per-camera work, every frame:
//   Prepare         reduces the viewport and jitters the projection, before any OnPreCull
//   OnRenderImage   copies color, depth and motion, runs DLSS or FSR, shows the result, feeds Frame Generation
//   RestoreCamera   puts the camera's own values back
//
// Signs and directions are documented in Documentation~/CONVENTIONS.md. Read it before changing any.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

#pragma warning disable UAL0010, UAL0013 // static values stay when Play mode starts again

namespace FrameBoost
{
    /// <summary>
    /// Add this to your main camera, below the other image effects. Only one can be active at a time.
    /// With Post Processing v2 the FrameBoost volume effect adds it.
    ///
    /// The method (smaller viewport plus jitter in the Built-in Render Pipeline) is from ndepoel's FSR3Unity.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    [DisallowMultipleComponent]
    [AddComponentMenu("Rendering/FrameBoost Camera")]
    public sealed class FrameBoostCamera : MonoBehaviour
    {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR
        // pass order in FrameBoostBlit.shader
        enum Pass { Color = 0, Depth = 1, Motion = 2, Flip = 3, FlipEncodeSrgb = 4, EncodeSrgb = 5, Copy = 6, Dlss5 = 7, UiAlpha = 8, Alpha = 9 }

        static readonly int s_renderSizeId = Shader.PropertyToID("_FB_RenderSize");
        static readonly int s_upscaledId = Shader.PropertyToID("_FB_Upscaled");
        static readonly int s_hudlessId = Shader.PropertyToID("_FB_Hudless");
        static readonly int s_alphaId = Shader.PropertyToID("_FB_Alpha");
        // The render thread reads this later. 16 slots keep the data alive long enough.
        const int RingSize = 16;
        static IntPtr s_ring;      // allocated once, never freed
        static int s_ringSlot;
        static readonly Dictionary<Texture, float> s_originalMipBias = new Dictionary<Texture, float>();
        static float s_appliedMipBias; // NaN = has to be applied again
        static FrameBoostCamera s_owner; // only one camera can be active
        static readonly List<FrameBoostCamera> s_instances = new List<FrameBoostCamera>();

        Camera _cam;
        Material _mat;
        CommandBuffer _cmd;
        // _nonJitteredPinned: we set nonJitteredProjectionMatrix, and Unity doesn't update it itself anymore.
        Rect _originalRect;
        bool _rectModified, _projectionModified, _aspectModified, _nonJitteredPinned, _cameraStateApplied;
        bool _wasPhysical, _aspectWasAuto;
        float _savedAspect;
        DepthTextureMode _savedDepthMode;
        bool _savedMsaa;

        bool _active, _wasActive, _upscaling, _frameGen, _hdr;
        bool _warnedRect, _warnedOwner;
        Vector2Int _display, _render;
        bool _prepared;
        Vector2 _jitter;                // in render pixels, y goes up
        int _jitterIndex;
        Upscaler _lastUpscaler;
        UpscaleQuality _lastQuality;
        bool _reset = true;
        Matrix4x4 _prevViewProj;
        Matrix4x4 _nonJitteredProj;
        bool _havePrev;

        RenderTexture _color, _depth, _motion, _output, _hudless, _exposure, _dlss5, _final, _uiAlpha;
        IntPtr _frame;
        bool _uiMask;
        IntPtr _pColor, _pDepth, _pMotion, _pOutput, _pHudless, _pExposure, _pDlss5, _pUiAlpha;

        public Vector2Int RenderSize => _render;
        public Vector2Int DisplaySize => _display;
        public bool IsUpscaling => _active && _upscaling;

        void OnEnable()
        {
            _cam = GetComponent<Camera>();
            _originalRect = _cam.rect;
            CheckPostProcessLayer();
            Shader shader = Resources.Load<Shader>("FrameBoost/FrameBoostBlit");
            if (shader == null || !shader.isSupported)
            {
                Debug.LogError("[FrameBoost] Resources/FrameBoost/FrameBoostBlit.shader is missing or unsupported");
                enabled = false;
                return;
            }
            _mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            _cmd = new CommandBuffer { name = "FrameBoost" };
            if (s_ring == IntPtr.Zero)
                s_ring = Marshal.AllocHGlobal(Marshal.SizeOf<NativeFrame>() * RingSize);
            _reset = true;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Camera.onPreCull += RepinNonJittered;
            s_instances.Add(this);
        }

        void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            Camera.onPreCull -= RepinNonJittered;
            s_instances.Remove(this);
            if (s_owner == this)
                FrameBoostRuntime.FrameGenerationOffNow();
            Deactivate();
            if (_nonJitteredPinned && _cam != null)
                _cam.nonJitteredProjectionMatrix = _cam.projectionMatrix;
            ReleaseTargets();
            if (_mat != null) Destroy(_mat);
            _cmd?.Release();
            _cmd = null;
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (s_owner == this)
            {
                float bias = s_appliedMipBias;
                s_appliedMipBias = float.NaN;
                SetMipBias(bias);
            }
            _reset = true;
        }

        void LateUpdate()
        {
            if (!_rectModified)
                _originalRect = _cam.rect;
        }

        // Has to run before any OnPreCull, because Post Processing v2 reads camera.pixelWidth there and needs the render size.
        internal static void PrepareAll()
        {
            for (int i = 0; i < s_instances.Count; i++)
            {
                FrameBoostCamera c = s_instances[i];
                if (c != null && c._cam != null && c._cam.isActiveAndEnabled)
                    c.Prepare();
            }
        }

        // for Camera.Render() calls from scripts
        void OnPreCull()
        {
            if (!_prepared)
                Prepare();
        }

        void Prepare()
        {
            PrepareCore();
            _prepared = true;
        }

        void PrepareCore()
        {
            FrameBoostSettings s = FrameBoostRuntime.Settings;
            Upscaler upscaler = FrameBoostRuntime.EffectiveUpscaler;
            _frameGen = FrameBoostRuntime.EffectiveFrameGeneration;
            _upscaling = upscaler != Upscaler.Off;
            bool wanted = FrameBoostRuntime.NativeReady && FrameBoostRuntime.RenderEventFunc != IntPtr.Zero && _cam.targetTexture == null &&
                          (_upscaling || _frameGen) && IsFullScreenRect() && ClaimOwnership();
            // A second camera must not change the settings. With Post Processing v2 the image is already tone mapped here, so it counts as LDR.
            if (s_owner == this || s_owner == null)
            {
                _hdr = s.hdrInputOverride >= 0 ? s.hdrInputOverride == 1 : _cam.allowHDR && !HasPostProcessLayer();
                FrameBoostRuntime.PushNative(_hdr);
            }
            if (!wanted)
            {
                Deactivate();
                return;
            }

            _active = true;
            if (!_wasActive)
                _reset = true;
            _wasActive = true;
            if (!_cameraStateApplied)
            {
                _savedDepthMode = _cam.depthTextureMode;
                _savedMsaa = _cam.allowMSAA;
                _cameraStateApplied = true;
            }
            _cam.depthTextureMode |= DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
            _cam.allowMSAA = false; // DLSS and FSR do the anti-aliasing, and MSAA flips the render targets
            _display = new Vector2Int(Mathf.Max(1, _cam.pixelWidth), Mathf.Max(1, _cam.pixelHeight));
            _render = _upscaling ? FrameBoostRuntime.GetRenderSize(upscaler, s.quality, _display) : _display;
            if (upscaler != _lastUpscaler || s.quality != _lastQuality || FrameBoostRuntime.ConsumeReset())
                _reset = true;
            _lastUpscaler = upscaler;
            _lastQuality = s.quality;
            EnsureTargets();
            // from AMD's guide: log2(render / display) - 1
            SetMipBias(_upscaling && s.applyMipBias ? Mathf.Log((float)_render.x / _display.x, 2f) - 1f : 0f);

            if (!_upscaling)
            {
                _jitter = Vector2.zero;
                if (_nonJitteredPinned)
                    _cam.nonJitteredProjectionMatrix = _cam.projectionMatrix;
                return;
            }

            // The rounded render size has a slightly different aspect ratio. Keep the original one.
            _savedAspect = _cam.aspect;
            _aspectWasAuto = Mathf.Abs(_savedAspect - (float)_display.x / _display.y) < 1e-4f;
            _cam.aspect = _savedAspect;
            _aspectModified = true;
            _cam.rect = new Rect(0f, 0f, (float)_render.x / _display.x, (float)_render.y / _display.y);
            _rectModified = true;

            // Halton sequence with 8 * scale^2 phases, as in the DLSS and FSR guides. Starts at 1, because index 0 is the corner of the pixel.
            float scale = (float)_display.x / _render.x;
            int phases = Mathf.Max(8, Mathf.CeilToInt(8f * scale * scale));
            _jitterIndex = (_jitterIndex + 1) % phases;
            _jitter = new Vector2(Halton(_jitterIndex + 1, 2) - 0.5f, Halton(_jitterIndex + 1, 3) - 0.5f);
            // A reset would remove the gate fit and lens shift of a physical camera.
            _wasPhysical = _cam.usePhysicalProperties;
            if (!_wasPhysical)
                _cam.ResetProjectionMatrix();
            Matrix4x4 proj = _cam.projectionMatrix;
            _cam.nonJitteredProjectionMatrix = proj;
            _nonJitteredProj = proj;
            _nonJitteredPinned = true;
            _cam.projectionMatrix = Matrix4x4.Translate(new Vector3(2f * _jitter.x / _render.x, 2f * _jitter.y / _render.y, 0f)) * proj;
            _projectionModified = true;
            _cam.useJitteredProjectionMatrixForTransparentRendering = true;
        }

        // Without TAA, Post Processing v2 overwrites nonJitteredProjectionMatrix with the jittered matrix in its OnPreCull. The motion
        // vectors then contain the jitter and the image shakes. Camera.onPreCull runs after that, so restore the matrix here.
        void RepinNonJittered(Camera c)
        {
            if (c == _cam && _projectionModified)
                _cam.nonJitteredProjectionMatrix = _nonJitteredProj;
        }

        bool ClaimOwnership()
        {
            if (s_owner != null && s_owner != this && s_owner.isActiveAndEnabled && s_owner._active)
            {
                if (!_warnedOwner)
                {
                    _warnedOwner = true;
                    Debug.LogWarning($"[FrameBoost] {name}: '{s_owner.name}' already uses FrameBoost; only one FrameBoost Camera can be active.");
                }
                return false;
            }
            s_owner = this;
            return true;
        }

        void Deactivate()
        {
            RestoreCamera();
            if (_cam != null)
                _render = _display = new Vector2Int(Mathf.Max(1, _cam.pixelWidth), Mathf.Max(1, _cam.pixelHeight));
            if (_cameraStateApplied && _cam != null)
            {
                _cam.depthTextureMode = _savedDepthMode;
                _cam.allowMSAA = _savedMsaa;
                _cameraStateApplied = false;
            }
            if (s_owner == this)
            {
                SetMipBias(0f);
                s_owner = null;
            }
            _active = false;
            _wasActive = false;
        }

        bool IsFullScreenRect()
        {
            Rect r = _originalRect;
            bool full = Mathf.Abs(r.x) < 1e-4f && Mathf.Abs(r.y) < 1e-4f && Mathf.Abs(r.width - 1f) < 1e-4f && Mathf.Abs(r.height - 1f) < 1e-4f;
            if (!full && !_warnedRect)
            {
                _warnedRect = true;
                Debug.LogWarning($"[FrameBoost] {name}: camera viewport rect {r} is not full screen; upscaling and frame generation are disabled for this camera.");
            }
            return full;
        }

        void OnPostRender()
        {
            RestoreCamera();
        }

        // Has to be the last image effect on the camera.
        void OnRenderImage(RenderTexture src, RenderTexture dest)
        {
            RestoreCamera();
            if (!_active || _color == null || src == null)
            {
                Graphics.Blit(src, dest);
                return;
            }

            bool dlss5 = _upscaling && FrameBoostRuntime.Settings.dlss5 && FrameBoostRuntime.Dlss5Available;
            if (dlss5 != (_dlss5 != null))
            {
                Release(_dlss5);
                _dlss5 = null;
                if (dlss5)
                    _dlss5 = Create(_display, GraphicsFormat.R16G16B16A16_SFloat, true, "FrameBoost DLSS 5");
                _pDlss5 = dlss5 ? _dlss5.GetNativeTexturePtr() : IntPtr.Zero;
            }

            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            _uiMask = _frameGen && _uiAlpha != null && dest == null;
            IntPtr frame = _frame = WriteFrame();
            _cmd.Clear();
            _cmd.SetGlobalVector(s_renderSizeId, new Vector4(_render.x, _render.y, dlss5 && _hdr ? 1f : 0f, dlss5 && linear ? 1f : 0f));
            _cmd.Blit(src, _depth, _mat, (int)Pass.Depth);
            _cmd.Blit(src, _motion, _mat, (int)Pass.Motion);
            if (_upscaling)
            {
                _cmd.Blit(src, _color, _mat, (int)Pass.Color);
                _cmd.Blit(_color, _output); // plain scaling, in case DLSS or FSR fails
                // Nothing after us changes the brightness, so the exposure is 1. Without this texture DLSS guesses one for HDR input and thins
                // out bright details.
                _cmd.SetRenderTarget(_exposure);
                _cmd.ClearRenderTarget(false, true, Color.white);
            }
            Graphics.ExecuteCommandBuffer(_cmd);
            // On D3D12 the plugin's commands run before everything that Unity has recorded but not submitted yet. Without this flush the
            // upscaler would read the previous frame, and the plain copy above would overwrite its result.
            GL.Flush();
            if (_upscaling)
            {
                _cmd.Clear();
                _cmd.IssuePluginEventAndData(FrameBoostRuntime.RenderEventFunc, FrameBoostNative.EventUpscale, frame);
                if (dlss5)
                {
                    _cmd.Blit(_output, _dlss5, _mat, (int)Pass.Dlss5);
                    _cmd.IssuePluginEventAndData(FrameBoostRuntime.RenderEventFunc, FrameBoostNative.EventDlss5, frame);
                    _cmd.SetGlobalTexture(s_upscaledId, _output);
                }
                Graphics.ExecuteCommandBuffer(_cmd);
            }

            RenderTexture result = dlss5 ? _dlss5 : _output;
            if (_upscaling)
                Graphics.Blit(result, dest, _mat, (int)Pass.Flip);
            else
                Graphics.Blit(src, dest);

            if (FrameBoostRuntime.FrameGenAvailable)
            {
                _cmd.Clear();
                if (_frameGen && _hudless != null)
                {
                    if (_upscaling)
                    {
                        // Streamline expects this texture in the color space of the back buffer. In Linear projects that's sRGB, and _hudless has
                        // no sRGB view that would convert it.
                        if (linear) _cmd.Blit(result, _hudless, _mat, (int)Pass.EncodeSrgb);
                        else _cmd.Blit(result, _hudless, _mat, (int)Pass.Copy);
                    }
                    else
                    {
                        _cmd.Blit(src, _hudless, _mat, (int)(linear ? Pass.FlipEncodeSrgb : Pass.Flip));
                    }
                    // Flush again, otherwise the copy runs after the plugin's commands and the texture is still in the RENDER_TARGET state.
                    Graphics.ExecuteCommandBuffer(_cmd);
                    GL.Flush();
                    _cmd.Clear();
                }
                _cmd.IssuePluginEventAndData(FrameBoostRuntime.RenderEventFunc, FrameBoostNative.EventFrameGeneration, frame);
                Graphics.ExecuteCommandBuffer(_cmd);
                if (_uiMask)
                {
                    Shader.SetGlobalFloat(s_alphaId, 0f);
                    Graphics.Blit(Texture2D.blackTexture, dest, _mat, (int)Pass.Alpha);
                }
                FrameBoostRuntime.NoteFrameGenerationEvent(_frameGen);
            }
            _reset = false;
        }

        internal static void FinishUi(CommandBuffer cmd)
        {
            FrameBoostCamera c = s_owner;
            if (c == null || !c._uiMask || c._uiAlpha == null)
                return;
            cmd.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            cmd.Blit(BuiltinRenderTextureType.CameraTarget, c._final);
            cmd.SetGlobalTexture(s_hudlessId, c._hudless);
            cmd.Blit(c._final, c._uiAlpha, c._mat, (int)Pass.UiAlpha);
            cmd.SetGlobalFloat(s_alphaId, 1f);
            cmd.Blit(Texture2D.blackTexture, BuiltinRenderTextureType.CameraTarget, c._mat, (int)Pass.Alpha);
            cmd.IssuePluginEventAndData(FrameBoostRuntime.RenderEventFunc, FrameBoostNative.EventUiAlpha, c._frame);
        }

        unsafe IntPtr WriteFrame()
        {
            IntPtr slot = s_ring + Marshal.SizeOf<NativeFrame>() * s_ringSlot;
            s_ringSlot = (s_ringSlot + 1) % RingSize;
            var f = (NativeFrame*)slot;
            *f = default;

            // false = no vertical flip, our textures are top row first
            Matrix4x4 proj = GL.GetGPUProjectionMatrix(_upscaling ? _cam.nonJitteredProjectionMatrix : _cam.projectionMatrix, false);
            Matrix4x4 viewProj = proj * _cam.worldToCameraMatrix;
            bool reset = _reset || !_havePrev;
            Matrix4x4 clipToPrevClip = (reset ? viewProj : _prevViewProj) * viewProj.inverse;
            _prevViewProj = viewProj;
            _havePrev = true;

            FrameFlags flags = FrameFlags.None;
            if (reset) flags |= FrameFlags.Reset;
            if (FrameBoostRuntime.GameplayFrames) flags |= FrameFlags.Gameplay;
            if (SystemInfo.usesReversedZBuffer) flags |= FrameFlags.DepthInverted;
            if (_frameGen) flags |= FrameFlags.GenerateFrames; // read now, the render thread must not touch the settings
            f->frameIndex = FrameBoostRuntime.FrameIndex;
            f->flags = (uint)flags;
            f->upscaler = (int)_lastUpscaler;
            f->quality = (int)_lastQuality;
            f->color = _pColor;
            f->depth = _pDepth;
            f->motion = _pMotion;
            f->output = _pOutput;
            f->exposure = _pExposure;
            f->dlss5 = _pDlss5;
            f->hudless = _frameGen ? _pHudless : IntPtr.Zero;
            f->uiAlpha = _uiMask ? _pUiAlpha : IntPtr.Zero;
            f->renderWidth = (uint)_render.x;
            f->renderHeight = (uint)_render.y;
            f->outputWidth = (uint)_display.x;
            f->outputHeight = (uint)_display.y;
            // y points down in FSR and DLSS, up in Unity
            f->jitterX = _jitter.x;
            f->jitterY = -_jitter.y;
            // Unity's motion is current minus previous with y up. The plugin wants previous minus current with y down.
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

        void RestoreCamera()
        {
            _prepared = false;
            if (_cam == null)
                return;
            if (_rectModified)
            {
                _cam.rect = _originalRect;
                _rectModified = false;
            }
            if (_aspectModified)
            {
                // Assigning aspect turns off the automatic aspect ratio, so turn it back on if it was on.
                if (_aspectWasAuto) _cam.ResetAspect();
                else _cam.aspect = _savedAspect;
                _aspectModified = false;
            }
            if (_projectionModified)
            {
                // Assigning projectionMatrix turns off usePhysicalProperties.
                if (_wasPhysical) _cam.usePhysicalProperties = true;
                else _cam.ResetProjectionMatrix();
                _projectionModified = false;
            }
        }

        void EnsureTargets()
        {
            // Don't check GameplayFrames here, or the textures are reallocated every time a menu opens.
            bool needHudless = FrameBoostRuntime.FrameGenAvailable && FrameBoostRuntime.Settings.frameGeneration && HudlessSupported();
            if (_color != null && _color.width == _render.x && _color.height == _render.y && _output.width == _display.x &&
                _output.height == _display.y && (_hudless != null) == needHudless)
                return;
            if (s_owner == this)
                FrameBoostRuntime.FrameGenerationOffNow();
            ReleaseTargets();
            _color = Create(_render, GraphicsFormat.R16G16B16A16_SFloat, false, "FrameBoost Color");
            _depth = Create(_render, GraphicsFormat.R32_SFloat, false, "FrameBoost Depth");
            _motion = Create(_render, GraphicsFormat.R16G16_SFloat, false, "FrameBoost Motion");
            _exposure = Create(Vector2Int.one, GraphicsFormat.R32_SFloat, false, "FrameBoost Exposure");
            _output = Create(_display, GraphicsFormat.R16G16B16A16_SFloat, true, "FrameBoost Output");
            _hudless = needHudless ? Create(_display, GraphicsFormat.R8G8B8A8_UNorm, false, "FrameBoost Hudless") : null;
            if (needHudless && FrameBoostRuntime.DlssgAvailable)
            {
                _final = Create(_display, GraphicsFormat.R8G8B8A8_UNorm, false, "FrameBoost Final");
                _uiAlpha = Create(_display, GraphicsFormat.R8_UNorm, false, "FrameBoost UI Alpha");
            }
            // GetNativeTexturePtr is slow, only call it for new textures.
            _pColor = _color.GetNativeTexturePtr();
            _pDepth = _depth.GetNativeTexturePtr();
            _pMotion = _motion.GetNativeTexturePtr();
            _pOutput = _output.GetNativeTexturePtr();
            _pExposure = _exposure.GetNativeTexturePtr();
            _pHudless = _hudless != null ? _hudless.GetNativeTexturePtr() : IntPtr.Zero;
            _pUiAlpha = _uiAlpha != null ? _uiAlpha.GetNativeTexturePtr() : IntPtr.Zero;
            _reset = true;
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
            foreach (RenderTexture rt in new[] { _color, _depth, _motion, _output, _hudless, _exposure, _dlss5, _final, _uiAlpha })
                Release(rt);
            _color = _depth = _motion = _output = _hudless = _exposure = _dlss5 = _final = _uiAlpha = null;
            _pColor = _pDepth = _pMotion = _pOutput = _pHudless = _pExposure = _pDlss5 = _pUiAlpha = IntPtr.Zero;
        }

        static void Release(RenderTexture rt)
        {
            if (rt == null)
                return;
            rt.Release();
            Destroy(rt);
        }

        // 8-bit back buffers only: 28 = R8G8B8A8, 87 = B8G8R8A8. FSR accepts an RGBA8 texture with a BGRA8 back buffer.
        static bool HudlessSupported()
        {
            int format = FrameBoostRuntime.Caps.backbufferFormat;
            return format == 28 || format == 87;
        }

        // by name, because Post Processing v2 may not be installed
        static readonly List<MonoBehaviour> s_behaviours = new List<MonoBehaviour>();
        bool HasPostProcessLayer()
        {
            GetComponents(s_behaviours);
            foreach (MonoBehaviour b in s_behaviours)
                if (b != null && b.enabled && b.GetType().FullName == "UnityEngine.Rendering.PostProcessing.PostProcessLayer")
                    return true;
            return false;
        }

        void CheckPostProcessLayer()
        {
            foreach (MonoBehaviour b in GetComponents<MonoBehaviour>())
            {
                if (b == null || b.GetType().FullName != "UnityEngine.Rendering.PostProcessing.PostProcessLayer")
                    continue;
                if (b.GetType().GetField("finalBlitToCameraTarget")?.GetValue(b) is bool direct && direct)
                    Debug.LogWarning($"[FrameBoost] {name}: PostProcessLayer 'Directly to Camera Target' is on; it discards FrameBoost's output. Turn it off.", this);
            }
        }

        static float Halton(int index, int radix)
        {
            float result = 0f, fraction = 1f / radix;
            while (index > 0)
            {
                result += (index % radix) * fraction;
                index /= radix;
                fraction /= radix;
            }
            return result;
        }

        // Only affects textures that are loaded now, so OnSceneLoaded applies it again. 0 restores the original values.
        static void SetMipBias(float bias)
        {
            if (Mathf.Approximately(bias, s_appliedMipBias))
                return;
            s_appliedMipBias = bias;
            foreach (Texture2D tex in Resources.FindObjectsOfTypeAll<Texture2D>())
            {
                if (tex == null || tex.mipmapCount <= 1)
                    continue;
                if (!s_originalMipBias.TryGetValue(tex, out float original))
                {
                    if (bias == 0f)
                        continue;
                    original = tex.mipMapBias;
                    s_originalMipBias[tex] = original;
                }
                tex.mipMapBias = original + bias;
            }
            if (bias == 0f)
                s_originalMipBias.Clear();
        }
#else
        public Vector2Int RenderSize => DisplaySize;
        public Vector2Int DisplaySize => Vector2Int.RoundToInt(GetComponent<Camera>().pixelRect.size);
        public bool IsUpscaling => false;
#endif
    }
}
