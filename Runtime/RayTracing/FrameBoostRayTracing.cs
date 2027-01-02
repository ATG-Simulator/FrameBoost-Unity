#if UNITY_STANDALONE_WIN || UNITY_EDITOR || UNITY_WEBGL
// Ray tracing and path tracing for the camera with FrameBoostCamera, in three passes:
//   RaysPass      after the depth pass: trace and denoise
//   PublishPass   before lighting: pass shadows and ambient occlusion to URP
//   RestorePass   after opaques: composite the path traced image and clean up
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
#if UNITY_WEBGL && !UNITY_EDITOR
using RayTracingShader = FrameBoost.FrameBoostSoftRays;
#endif

#pragma warning disable UAL0010, UAL0013 // static values stay when Play mode starts again

namespace FrameBoost
{
    [Flags]
    enum RayEffects { None = 0, Shadows = 1, AmbientOcclusion = 2, GlobalIllumination = 4, Reflections = 8, PathTracing = 16 }

    sealed class FrameBoostRayTracing : IDisposable
    {
        const string Folder = "FrameBoost/RayTracing/";

        sealed class Signal
        {
            public RenderTexture raw, history, moments, oldMoments, result;
            public RTHandle handle;
            public RenderTexture amdIn, amdOut;
            public IntPtr pIn, pOut;
            public int frames;
            public float phi, clamp;
            public bool mirror, sharp;
        }

        Camera _camera;
        readonly RayTracingShader _rays;
        readonly LocalKeyword _fineKeyword, _maskKeyword, _denoiseMaskKeyword, _cookieKeyword, _glassKeyword, _coatKeyword, _insideKeyword;
        readonly ComputeShader _denoise;
        readonly Material _compose, _mix;
        readonly MaterialPropertyBlock _props = new();
        readonly int _temporal, _filter, _filterSmall, _finish, _amdGuides, _amdSignal, _calm;
        readonly RaysPass _raysPass;
        readonly PublishPass _publishPass;
        readonly RestorePass _restorePass;
        readonly GlassOffPass _glassOffPass;
        readonly Signal _shadow = new() { frames = 24, phi = 1, clamp = 1, sharp = true }, _diffuse = new() { frames = 32, phi = 3, clamp = 2 },
            _specular = new() { frames = 24, phi = 3, clamp = 2, mirror = true };
        FrameBoostRayScene _scene;
        RenderTexture _albedo, _normal, _emission, _specularAlbedo, _geoNormal, _oldNormal, _oldEmission, _swapA, _swapB, _glass, _focused, _coat, _inside;
        readonly RenderTexture[] _amd = new RenderTexture[5]; // AMD denoiser inputs: depth, motion, normals, specular albedo, diffuse albedo
        readonly IntPtr[] _pAmd = new IntPtr[5];
        Vector2Int _size;
        RayEffects _effects;
        int _frame, _lastRender = -1;
        bool _reset = true, _recorded, _sunShadows, _fast;
        Vector4? _shadowParams;
        Matrix4x4 _oldViewProj;
        Vector3 _oldEye;

        public static bool Supported => FrameBoostRuntime.RayTracingAvailable;

        public RayEffects Effects => _effects;
        internal FrameBoostRayScene Scene => _scene;
        internal static bool Denoise = true;
        internal bool Reconstruct;
        internal int RayLayers = ~0, OnlyForRays;
        bool _reconstructed;
        internal bool Regenerate;
        internal static bool RegenerateAnyway;
        internal Vector2Int Size => _size;
        internal FrameBoostMasks Masks;

        // Building the scene is slow. When the game switches cameras, the next camera takes over the one from the last camera.
        const int KeepFrames = 10;
        static FrameBoostRayTracing s_kept;
        static int s_keptAt;
        static bool s_quitting;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void NewSession()
        {
            s_quitting = false;
            Application.quitting -= Quit;
            Application.quitting += Quit;
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= Quit;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += Quit;
#endif
        }

        static void Quit()
        {
            s_quitting = true;
            TakeKept()?.Dispose();
        }

        /// <summary>Use this instead of Dispose if another camera may continue. Without one, it's disposed after a few frames.</summary>
        public void Keep()
        {
            TakeKept()?.Dispose();
            if (s_quitting)
            {
                Dispose();
                return;
            }
            s_kept = this;
            s_keptAt = Time.frameCount;
            RenderPipelineManager.endContextRendering += DropOld;
            SceneManager.sceneUnloaded += DropUnloaded;
        }

        static FrameBoostRayTracing TakeKept()
        {
            FrameBoostRayTracing kept = s_kept;
            s_kept = null;
            RenderPipelineManager.endContextRendering -= DropOld;
            SceneManager.sceneUnloaded -= DropUnloaded;
            return kept;
        }

        static void DropOld(ScriptableRenderContext context, List<Camera> cameras)
        {
            if (Time.frameCount - s_keptAt > KeepFrames)
                TakeKept()?.Dispose();
        }

        // Otherwise it would keep the materials of the old scene in memory.
        static void DropUnloaded(Scene scene) => TakeKept()?.Dispose();

        public static FrameBoostRayTracing Create(Camera camera)
        {
            FrameBoostRayTracing kept = TakeKept();
            if (kept != null && !kept._scene.MostlyLeftovers)
            {
                kept._camera = camera;
                kept._reset = true;
                return kept;
            }
            kept?.Dispose();
#if UNITY_WEBGL && !UNITY_EDITOR
            var soft = Resources.Load<ComputeShader>(Folder + "FrameBoostSoftRays");
            RayTracingShader rays = soft != null ? new FrameBoostSoftRays(soft) : null;
#else
            var rays = Resources.Load<RayTracingShader>(Folder + "FrameBoostRays");
#endif
            var hit = Resources.Load<Shader>(Folder + "FrameBoostRayHit");
            var denoise = Resources.Load<ComputeShader>(Folder + "FrameBoostDenoise");
            var compose = Resources.Load<Shader>(Folder + "FrameBoostRayCompose");
            var mix = Resources.Load<Shader>(Folder + "FrameBoostRayMix");
            if (rays != null && hit != null && denoise != null && compose != null && mix != null)
                return new FrameBoostRayTracing(camera, rays, hit, denoise, compose, mix);
            Debug.LogError("[FrameBoost] The shaders in Resources/FrameBoost/RayTracing are missing");
            return null;
        }

        FrameBoostRayTracing(Camera camera, RayTracingShader rays, Shader hit, ComputeShader denoise, Shader compose, Shader mix)
        {
            _camera = camera;
            _rays = rays;
            _fineKeyword = rays.keywordSpace.FindKeyword("FB_FINE");
            _cookieKeyword = rays.keywordSpace.FindKeyword("FB_COOKIES");
            _glassKeyword = rays.keywordSpace.FindKeyword("FB_GLASS");
            _coatKeyword = rays.keywordSpace.FindKeyword("FB_COAT");
            _insideKeyword = rays.keywordSpace.FindKeyword("FB_INSIDE");
            _maskKeyword = rays.keywordSpace.FindKeyword("FB_MASK");
            _denoise = denoise;
            _denoiseMaskKeyword = denoise.keywordSpace.FindKeyword("FB_MASK");
            _compose = new Material(compose) { hideFlags = HideFlags.HideAndDontSave };
            _mix = new Material(mix) { hideFlags = HideFlags.HideAndDontSave };
            _temporal = denoise.FindKernel("Temporal");
            _calm = denoise.FindKernel("Calm");
            _filter = denoise.FindKernel("Filter");
            _filterSmall = denoise.FindKernel("FilterSmall");
            _finish = denoise.FindKernel("Finish");
            _amdGuides = denoise.FindKernel("AmdGuides");
            _amdSignal = denoise.FindKernel("AmdSignal");
            _scene = new FrameBoostRayScene(hit, denoise, _mix);
            _raysPass = new RaysPass(this);
            _publishPass = new PublishPass(this);
            _restorePass = new RestorePass(this);
            _glassOffPass = new GlassOffPass();
        }

        public void Dispose()
        {
            _scene.Dispose();
            Object.Destroy(_compose);
            Object.Destroy(_mix);
            Release();
        }

        public static RayEffects Wanted(FrameBoostSettings s)
        {
            if (!Supported)
                return RayEffects.None;
            if (s.pathTracing)
                return RayEffects.PathTracing;
            RayEffects e = RayEffects.None;
            if (!FrameBoostRayTracingFeature.InBuild)
                return e;
            if (FrameBoostRules.Runs(s.rayShadows, nameof(s.rayShadows), s)) e |= RayEffects.Shadows;
            if (FrameBoostRules.Runs(s.rayGlobalIllumination, nameof(s.rayGlobalIllumination), s)) e |= RayEffects.GlobalIllumination;
            if (FrameBoostRules.Runs(s.rayAmbientOcclusion, nameof(s.rayAmbientOcclusion), s)) e |= RayEffects.AmbientOcclusion;
            if (FrameBoostRules.Runs(s.rayReflections, nameof(s.rayReflections), s)) e |= RayEffects.Reflections;
            return e;
        }

        public void Enqueue(ScriptableRenderer renderer, RayEffects effects)
        {
            if (effects != _effects)
                _reset = true;
            _effects = effects;
            _recorded = false;
            renderer.EnqueuePass(_raysPass);
            renderer.EnqueuePass(_publishPass);
            // The path traced image replaces everything drawn so far, so this has to run before all other passes at the same event.
            bool path = effects == RayEffects.PathTracing;
            _restorePass.renderPassEvent = path ? RenderPassEvent.AfterRenderingOpaques : RenderPassEvent.BeforeRenderingTransparents;
            if (path && s_passes != null)
                s_passes(renderer).Insert(0, _restorePass);
            else
                renderer.EnqueuePass(_restorePass);
            if (Glass)
                renderer.EnqueuePass(_glassOffPass);
        }

        static bool FocusedLight => FrameBoostRules.Runs(FrameBoostRuntime.Settings.rayFocusedLight, nameof(FrameBoostSettings.rayFocusedLight),
            FrameBoostRuntime.Settings);
        static bool Glass => FrameBoostRules.Runs(FrameBoostRuntime.Settings.rayGlass, nameof(FrameBoostSettings.rayGlass), FrameBoostRuntime.Settings);

        static readonly Func<ScriptableRenderer, List<ScriptableRenderPass>> s_passes = (Func<ScriptableRenderer,
            List<ScriptableRenderPass>>)typeof(ScriptableRenderer)
            .GetProperty("activeRenderPassQueue", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetMethod.CreateDelegate(typeof(Func<ScriptableRenderer, List<ScriptableRenderPass>>));

        public void ResetHistory() => _reset = true;

        bool Has(RayEffects e) => (_effects & e) != 0;

        RenderTexture Create(GraphicsFormat format, string name, bool mips = false)
        {
            var rt = new RenderTexture(new RenderTextureDescriptor(_size.x, _size.y, format, 0) { enableRandomWrite = true, msaaSamples = 1,
                useMipMap = mips, autoGenerateMips = false })
            {
                name = "FrameBoost " + name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave,
            };
            rt.Create();
            return rt;
        }

        static void Release(ref RenderTexture rt)
        {
            if (rt == null)
                return;
            rt.Release();
            Object.Destroy(rt);
            rt = null;
        }

        static void Release(Signal s)
        {
            Release(ref s.raw);
            Release(ref s.history);
            Release(ref s.moments);
            Release(ref s.oldMoments);
            Release(ref s.result);
            s.handle?.Release();
            s.handle = null;
            Release(ref s.amdIn);
            Release(ref s.amdOut);
        }

        void Release()
        {
            Release(ref _albedo);
            Release(ref _normal);
            Release(ref _emission);
            Release(ref _specularAlbedo);
            Release(ref _geoNormal);
            Release(ref _oldNormal);
            Release(ref _oldEmission);
            Release(ref _swapA);
            Release(ref _swapB);
            Release(ref _glass);
            Release(ref _focused);
            Release(ref _coat);
            Release(ref _inside);
#if UNITY_WEBGL && !UNITY_EDITOR
            Release(ref _rays.diffuseBefore);
            Release(ref _rays.specularBefore);
#endif
            Release(_shadow);
            Release(_diffuse);
            Release(_specular);
            for (int i = 0; i < _amd.Length; i++)
                Release(ref _amd[i]);
        }

        const GraphicsFormat Half4 = GraphicsFormat.R16G16B16A16_SFloat;

        void Ensure(Signal s, bool needed, string name)
        {
            if (needed == (s.raw != null))
                return;
            Release(s);
            if (!needed)
                return;
            s.raw = Create(Half4, name);
            s.history = Create(Half4, name + " history");
            s.moments = Create(Half4, name + " moments", !s.sharp);
            s.oldMoments = Create(Half4, name + " old moments", !s.sharp);
            s.result = Create(Half4, name + " result");
            s.handle = RTHandles.Alloc(s.result);
            _reset = true;
        }

        void Ensure(Vector2Int size)
        {
            if (size != _size)
            {
                Release();
                _size = size;
                _albedo = Create(Half4, "ray albedo"); // 8 bits aren't enough for dark colors
                _specularAlbedo = Create(Half4, "ray specular albedo");
                _geoNormal = Create(GraphicsFormat.R32_UInt, "ray surface direction");
                _normal = Create(Half4, "ray normal");
                _oldNormal = Create(Half4, "ray old normal");
                _emission = Create(GraphicsFormat.R32G32B32A32_SFloat, "ray emission");
                _oldEmission = Create(GraphicsFormat.R32G32B32A32_SFloat, "ray old emission");
                _swapA = Create(Half4, "ray filter A");
                _swapB = Create(Half4, "ray filter B");
#if UNITY_WEBGL && !UNITY_EDITOR
                _rays.diffuseBefore = Create(Half4, "ray diffuse before");
                _rays.specularBefore = Create(Half4, "ray specular before");
#endif
                _reset = true;
            }
            if (Reconstruct != _reconstructed)
                _reset = true;
            _reconstructed = Reconstruct;
            Ensure(_shadow, Has(RayEffects.Shadows), "ray shadow");
            Ensure(_diffuse, Has(RayEffects.AmbientOcclusion | RayEffects.GlobalIllumination | RayEffects.PathTracing), "ray diffuse");
            Ensure(_specular, Has(RayEffects.Reflections | RayEffects.PathTracing), "ray specular");
            EnsureAmd();
        }

        // The channels this mask affects right now.
        internal Vector4 MaskChannels(FrameBoostMask m) => new(
            m.shadows && Has(RayEffects.Shadows) ? 1 : 0,
            m.bounceLight && Has(RayEffects.GlobalIllumination) || m.ambientOcclusion && Has(RayEffects.AmbientOcclusion) || m.pathTracing
                && Has(RayEffects.PathTracing) ? 1 : 0,
            m.reflections && Has(RayEffects.Reflections) ? 1 : 0,
            m.noiseFilter && Denoise && !Reconstruct && !Amd ? 1 : 0);

        // Same for "Rays up to", which affects all of them.
        internal Vector4 Channels => new(Has(RayEffects.Shadows) ? 1 : 0,
            Has(RayEffects.GlobalIllumination | RayEffects.AmbientOcclusion | RayEffects.PathTracing) ? 1 : 0, Has(RayEffects.Reflections) ? 1 : 0);

        // AMD's denoiser can't do ambient occlusion alone.
        bool Amd => Regenerate && !Reconstruct && Denoise && Has(~RayEffects.AmbientOcclusion);

        void EnsureAmd()
        {
            if (Amd != (_amd[0] != null))
            {
                for (int i = 0; i < _amd.Length; i++)
                {
                    Release(ref _amd[i]);
                    if (Amd)
                        _amd[i] = Create(i switch { 0 => GraphicsFormat.R32_SFloat, 1 => Half4, 2 => GraphicsFormat.A2B10G10R10_UNormPack32,
                            _ => GraphicsFormat.R8G8B8A8_UNorm }, "AMD guide " + i);
                    _pAmd[i] = Amd ? _amd[i].GetNativeTexturePtr() : IntPtr.Zero;
                }
                _reset = true;
            }
            EnsureAmd(_shadow, GraphicsFormat.R16_SFloat);
            EnsureAmd(_diffuse, Has(RayEffects.AmbientOcclusion) ? GraphicsFormat.R16_SFloat : Half4);
            EnsureAmd(_specular, Half4);
        }

        void EnsureAmd(Signal s, GraphicsFormat format)
        {
            bool needed = Amd && s.raw != null;
            if (needed == (s.amdIn != null) && (!needed || s.amdIn.graphicsFormat == format))
                return;
            Release(ref s.amdIn);
            Release(ref s.amdOut);
            if (needed)
            {
                s.amdIn = Create(format, "AMD input");
                s.amdOut = Create(format, "AMD output");
                _reset = true;
            }
            s.pIn = needed ? s.amdIn.GetNativeTexturePtr() : IntPtr.Zero;
            s.pOut = needed ? s.amdOut.GetNativeTexturePtr() : IntPtr.Zero;
        }

        static readonly int s_scene = Shader.PropertyToID("_FB_Scene"), s_depth = Shader.PropertyToID("_FB_Depth"),
            s_clipToWorld = Shader.PropertyToID("_FB_ClipToWorld"), s_worldToView = Shader.PropertyToID("_FB_WorldToView");
        static readonly int s_twoSided = Shader.PropertyToID("_FB_TwoSidedShadows");
        static readonly int s_cam = Shader.PropertyToID("_FB_Camera"), s_frame = Shader.PropertyToID("_FB_Frame"),
            s_size = Shader.PropertyToID("_FB_Size"), s_fine = Shader.PropertyToID("_FB_Fine"), s_sunDir = Shader.PropertyToID("_FB_SunDir"),
            s_sunColor = Shader.PropertyToID("_FB_SunColor"), s_indirect = Shader.PropertyToID("_FB_Indirect");
        static readonly int s_ambientMode = Shader.PropertyToID("_FB_AmbientMode"), s_ambientSky = Shader.PropertyToID("_FB_AmbientSky"),
            s_ambientEquator = Shader.PropertyToID("_FB_AmbientEquator"), s_ambientGround = Shader.PropertyToID("_FB_AmbientGround");
        static readonly int s_sky = Shader.PropertyToID("_FB_Sky"), s_skyDecode = Shader.PropertyToID("_FB_SkyDecode"),
            s_lights = Shader.PropertyToID("_FB_Lights"), s_lightCount = Shader.PropertyToID("_FB_LightCount");
        static readonly int s_albedo = Shader.PropertyToID("_FB_Albedo"), s_normal = Shader.PropertyToID("_FB_Normal"),
            s_emission = Shader.PropertyToID("_FB_Emission"), s_specularAlbedo = Shader.PropertyToID("_FB_SpecularAlbedo");
        static readonly int s_diffuse = Shader.PropertyToID("_FB_Diffuse"), s_specular = Shader.PropertyToID("_FB_Specular");
        static readonly int s_oldLight = Shader.PropertyToID("_FB_OldLight"), s_oldNormal = Shader.PropertyToID("_FB_OldNormal"),
            s_oldEmission = Shader.PropertyToID("_FB_OldEmission"), s_oldWorldToClip = Shader.PropertyToID("_FB_OldWorldToClip"),
            s_oldKind = Shader.PropertyToID("_FB_OldKind");
        static readonly int s_cookies = Shader.PropertyToID("_FB_Cookies"), s_cookieArray = Shader.PropertyToID("_FB_CookieArray"),
            s_sunCookie = Shader.PropertyToID("_FB_SunCookie");
        static readonly int s_mask = Shader.PropertyToID("_FB_Mask"), s_maskPath = Shader.PropertyToID("_FB_MaskPath"),
            s_raysUpTo = Shader.PropertyToID("_FB_RaysUpTo"), s_ownOcclusion = Shader.PropertyToID("_FB_Occlusion"),
            s_maskChannel = Shader.PropertyToID("_FB_MaskChannel"), s_value = Shader.PropertyToID("_FB_Value"), s_raw = Shader.PropertyToID("_FB_Raw");
        static readonly int s_from = Shader.PropertyToID("_FB_From"), s_to = Shader.PropertyToID("_FB_To");
        static readonly int[] s_sky9 = { Shader.PropertyToID("_FB_SHAr"), Shader.PropertyToID("_FB_SHAg"), Shader.PropertyToID("_FB_SHAb"),
            Shader.PropertyToID("_FB_SHBr"), Shader.PropertyToID("_FB_SHBg"), Shader.PropertyToID("_FB_SHBb"), Shader.PropertyToID("_FB_SHC") };
        static readonly int s_fogColor = Shader.PropertyToID("_FB_FogColor"), s_fogParams = Shader.PropertyToID("_FB_FogParams");
        // names from URP's own shaders
        static readonly int s_urpShadow = Shader.PropertyToID("_ScreenSpaceShadowmapTexture"),
            s_urpOcclusion = Shader.PropertyToID("_ScreenSpaceOcclusionTexture"), s_urpOcclusionParam = Shader.PropertyToID("_AmbientOcclusionParam");
        static readonly int s_urpShadowParams = Shader.PropertyToID("_MainLightShadowParams");
        static readonly int s_urpReflectionParam = Shader.PropertyToID("_ScreenSpaceReflectionParam");
        static readonly int s_urpReflectionParam2 = Shader.PropertyToID("_ScreenSpaceReflectionParam2"),
            s_urpReflectionParam3 = Shader.PropertyToID("_ScreenSpaceReflectionParam3");
        static readonly GlobalKeyword s_shadows = GlobalKeyword.Create("_MAIN_LIGHT_SHADOWS"),
            s_shadowsCascade = GlobalKeyword.Create("_MAIN_LIGHT_SHADOWS_CASCADE"), s_shadowsScreen = GlobalKeyword.Create("_MAIN_LIGHT_SHADOWS_SCREEN");
        static readonly GlobalKeyword s_occlusion = GlobalKeyword.Create("_SCREEN_SPACE_OCCLUSION");

        sealed class PassData
        {
            public FrameBoostRayTracing owner;
            public TextureHandle depth, motion, occlusion;
            public Matrix4x4 viewProj, view, plainViewProj;
            public Vector2 jitter; // in pixels, y goes up
            public Light sun;
            public Vector4 sunDir, sunColor;
            public float shadowStrength;
            public Vector4 shadowParams;
            public bool cascades, mapShadows;
        }

        // URP uses our bounce light and reflections if these two textures are set. Their setters are internal, hence the delegates.
        static readonly Action<UniversalResourceData, TextureHandle> s_setIrradiance = Setter("set_irradianceTexture"),
            s_setReflection = Setter("set_ssrTexture");

        // URP's shadow parameters. Without them our shadows would stop at the Shadow Distance.
        static readonly Func<Light, UniversalCameraData, UniversalShadowData,
            Vector4> s_shadowParams = (Func<Light, UniversalCameraData, UniversalShadowData,
            Vector4>)typeof(UnityEngine.Rendering.Universal.Internal.MainLightShadowCasterPass)
            .GetMethod("ComputeShadowParamsForEmptyRendering",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)?.CreateDelegate(typeof(Func<Light,
                UniversalCameraData, UniversalShadowData, Vector4>));

        static Action<UniversalResourceData, TextureHandle> Setter(string name)
        {
            var method = typeof(UniversalResourceData).GetMethod(name,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            if (method != null)
                return (Action<UniversalResourceData, TextureHandle>)Delegate.CreateDelegate(typeof(Action<UniversalResourceData, TextureHandle>), method);
            Debug.LogError($"[FrameBoost] This version of URP has no {name}. Ray traced bounce light and reflections don't work with it, the rest does.");
            return (_, _) => { };
        }

        // Has to run before the G-buffer pass of Deferred, which writes bounce light and reflections.
        sealed class RaysPass : ScriptableRenderPass
        {
            readonly FrameBoostRayTracing _owner;

            public RaysPass(FrameBoostRayTracing owner)
            {
                _owner = owner;
                renderPassEvent = RenderPassEvent.BeforeRenderingGbuffer - 1;
                ConfigureInput(ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Motion);
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var urp = frameData.Get<UniversalResourceData>();
                if (!urp.cameraDepthTexture.IsValid() || !urp.motionVectorColor.IsValid())
                    return;
                var camera = frameData.Get<UniversalCameraData>();
                var lights = frameData.Get<UniversalLightData>();
                TextureDesc size = urp.cameraDepthTexture.GetDescriptor(graph);
                _owner.Ensure(new Vector2Int(size.width, size.height));
                using IUnsafeRenderGraphBuilder builder = graph.AddUnsafePass("FrameBoost Rays", out PassData d);
                d.owner = _owner;
                d.depth = urp.cameraDepthTexture;
                d.motion = urp.motionVectorColor;
                d.view = camera.GetViewMatrix();
                // false = no vertical flip, bottom row first
                d.viewProj = GL.GetGPUProjectionMatrix(camera.GetProjectionMatrix(), false) * d.view;
                d.plainViewProj = GL.GetGPUProjectionMatrix(_owner._camera.projectionMatrix, false) * d.view;
                Matrix4x4 plain = _owner._camera.projectionMatrix, shifted = camera.GetProjectionMatrix();
                d.jitter = new Vector2((plain.m02 - shifted.m02) * size.width, (plain.m12 - shifted.m12) * size.height) * 0.5f;
                d.sun = null;
                d.sunColor = Vector4.zero;
                d.sunDir = new Vector4(0, 1, 0, 1);
                d.shadowStrength = 1;
                if (lights.mainLightIndex >= 0)
                {
                    VisibleLight main = lights.visibleLights[lights.mainLightIndex];
                    d.sun = main.light;
                    Vector4 back = -main.localToWorldMatrix.GetColumn(2);
                    float radius = Mathf.Max(0, FrameBoostRuntime.Settings.raySunSize) * 0.5f * Mathf.Deg2Rad;
                    d.sunDir = new Vector4(back.x, back.y, back.z, Mathf.Cos(radius));
                    d.sunColor = main.finalColor;
                    d.sunColor.w = d.sun != null && d.sun.shadows != LightShadows.None ? 1 : 0;
                    d.shadowStrength = d.sun != null ? d.sun.shadowStrength : 1;
                }
                _owner._recorded = true;
                _owner._sunShadows = d.sun != null && d.sunColor.w > 0;
                builder.UseTexture(d.depth);
                builder.UseTexture(d.motion);
                if (_owner.MaskUsed.x > 0 && urp.mainShadowsTexture.IsValid())
                    builder.UseTexture(urp.mainShadowsTexture);
                // beyond "Rays up to", URP's own ambient occlusion is used
                d.occlusion = FrameBoostRuntime.Settings.rayLimit > 0 ? urp.ssaoTexture : TextureHandle.nullHandle;
                if (d.occlusion.IsValid())
                    builder.UseTexture(d.occlusion);
                if (_owner.Has(RayEffects.GlobalIllumination))
                    s_setIrradiance(urp, Written(graph, builder, _owner._diffuse));
                if (_owner.Has(RayEffects.Reflections))
                    s_setReflection(urp, Written(graph, builder, _owner._specular));
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (PassData p, UnsafeGraphContext c) => p.owner.Execute(p, CommandBufferHelpers.GetNativeCommandBuffer(c.cmd)));
            }
        }

        static TextureHandle Written(RenderGraph graph, IUnsafeRenderGraphBuilder builder, Signal s)
        {
            TextureHandle t = graph.ImportTexture(s.handle);
            builder.UseTexture(t, AccessFlags.Write);
            return t;
        }

        void Execute(PassData d, CommandBuffer cmd)
        {
            if (Time.renderedFrameCount - _lastRender > 2)
                _reset = true;
            _lastRender = Time.renderedFrameCount;
            _frame = (_frame + 1) & 0xffff;
            FrameBoostSettings s = FrameBoostRuntime.Settings;
            bool bounce = Has(RayEffects.GlobalIllumination | RayEffects.PathTracing);
            _fast = bounce && FrameBoostRules.Runs(s.rayFast, nameof(s.rayFast), s);
            int turns = FrameBoostRules.WhyNot(nameof(s.rayCount), s) == null ? s.rayCount : 1;
            float minSmoothness = Mathf.Clamp01(s.rayMinSmoothness); // rougher surfaces keep URP's reflection probes
            _scene.Layers = RayLayers;
            _scene.OnlyForRays = OnlyForRays;
            _scene.Glass = Glass;
            _scene.Update(cmd, _camera, d.sun);

            Vector3 eye = d.view.inverse.GetColumn(3);
            Matrix4x4 clipToWorld = d.viewProj.inverse;
            cmd.SetRayTracingShaderPass(_rays, "FrameBoostRays");
            cmd.SetRayTracingAccelerationStructure(_rays, s_scene, _scene.Structure);
            cmd.SetRayTracingTextureParam(_rays, s_depth, d.depth);
            cmd.SetRayTracingMatrixParam(_rays, s_clipToWorld, clipToWorld);
            cmd.SetRayTracingMatrixParam(_rays, s_worldToView, d.view);
            cmd.SetRayTracingVectorParam(_rays, s_cam, new Vector4(eye.x, eye.y, eye.z, 2 / (d.plainViewProj.GetRow(1).magnitude * _size.y)));
            var frame = new Vector4(_frame, Mathf.Clamp(s.rayBounces, 1, 8), Mathf.Max(0.01f, s.rayOcclusionRadius), minSmoothness);
            cmd.SetRayTracingVectorParam(_rays, s_frame, frame);
            cmd.SetRayTracingVectorParam(_rays, s_size, new Vector4(_size.x, _size.y, _fast ? 1 : 0));
            cmd.SetRayTracingVectorParam(_rays, s_fine,
                new Vector4(s.rayDistance, s.rayLength > 0 ? s.rayLength : 1e5f, s.raySolidLeaves ? 1 : 0, s.rayKnownLight ? 1 : 0));
            // Fast rays only applies to bounce light, not to reflections alone.
            cmd.SetKeyword(_rays, _fineKeyword, bounce && (_fast || s.raySolidLeaves || s.rayKnownLight || s.rayDistance > 0 || s.rayLength > 0));
            cmd.SetRayTracingVectorParam(_rays, s_sunDir, d.sunDir);
            cmd.SetRayTracingVectorParam(_rays, s_sunColor, d.sunColor);
            cmd.SetRayTracingVectorParam(_rays, s_indirect,
                new Vector4(FrameBoostRayScene.Indirect(d.sun), Has(RayEffects.PathTracing) ? _scene.LeastIndirect : _scene.LeastIndirectBaked));
            bool sky = RenderSettings.ambientMode == AmbientMode.Skybox && RenderSettings.skybox != null;
            bool flat = RenderSettings.ambientMode == AmbientMode.Flat;
            cmd.SetRayTracingVectorParam(_rays, s_ambientMode,
                new Vector4(sky ? 1 : 0, RenderSettings.ambientIntensity, RenderSettings.reflectionIntensity, d.shadowStrength));
            SphericalHarmonicsL2 around = RenderSettings.ambientProbe; // same as in URP's GlobalShaderVariablesUploader.cs
            cmd.SetRayTracingVectorParam(_rays, "_FB_FlatReflection",
                new Vector4(around[0, 0], around[1, 0], around[2, 0]) * RenderSettings.reflectionIntensity);
            // rough surfaces use the bounce light then, see Finish in FrameBoostDenoise.compute
            bool noProbes = minSmoothness <= 0 || Has(RayEffects.GlobalIllumination);
            cmd.SetRayTracingFloatParam(_rays, "_FB_CoatFrom", noProbes ? -1 : minSmoothness); // see Reflections() in FrameBoostRayPrograms.hlsl
            cmd.SetRayTracingVectorParam(_rays, s_ambientSky, RenderSettings.ambientSkyColor.linear);
            cmd.SetRayTracingVectorParam(_rays, s_ambientEquator, (flat ? RenderSettings.ambientSkyColor : RenderSettings.ambientEquatorColor).linear);
            cmd.SetRayTracingVectorParam(_rays, s_ambientGround, (flat ? RenderSettings.ambientSkyColor : RenderSettings.ambientGroundColor).linear);
            Texture custom = RenderSettings.defaultReflectionMode == DefaultReflectionMode.Custom ? RenderSettings.customReflectionTexture : null;
            Texture probe = custom != null ? custom : ReflectionProbe.defaultTexture;
            cmd.SetRayTracingTextureParam(_rays, s_sky, probe != null ? probe : CoreUtils.blackCubeTexture);
            cmd.SetRayTracingVectorParam(_rays, s_skyDecode, ReflectionProbe.defaultTextureHDRDecodeValues);
            cmd.SetRayTracingBufferParam(_rays, s_lights, _scene.Lights);
            cmd.SetRayTracingIntParam(_rays, s_lightCount, _scene.LightCount);
            if (bounce)
                _scene.FindGlow(eye);
            cmd.SetRayTracingIntParam(_rays, "_FB_GlowCount", bounce ? _scene.GlowCount : 0);
            // Aim fewer rays for NVIDIA's and AMD's denoisers. With more, they show dark dots next to bright lamps.
            cmd.SetRayTracingFloatParam(_rays, "_FB_GlowMost", Denoise && (Reconstruct || Amd) ? 0.1f : 0.5f);
            cmd.SetRayTracingVectorArrayParam(_rays, "_FB_Glow", _scene.Glow);
            cmd.SetRayTracingVectorArrayParam(_rays, "_FB_GlowGroup", _scene.GlowGroup);
            cmd.SetKeyword(_rays, _cookieKeyword, _scene.Cookies.Any);
            if (_scene.Cookies.Any)
            {
                cmd.SetRayTracingBufferParam(_rays, s_cookies, _scene.Cookies.Buffer);
                cmd.SetRayTracingTextureParam(_rays, s_cookieArray, _scene.Cookies.Array);
                cmd.SetRayTracingIntParam(_rays, s_sunCookie, _scene.SunCookie);
            }
            cmd.SetRayTracingIntParam(_rays, s_twoSided, _scene.TwoSidedShadows ? 1 : 0);
            cmd.SetRayTracingTextureParam(_rays, s_albedo, _albedo);
            cmd.SetRayTracingTextureParam(_rays, s_normal, _normal);
            cmd.SetRayTracingTextureParam(_rays, s_emission, _emission);
            cmd.SetRayTracingTextureParam(_rays, s_specularAlbedo, _specularAlbedo);
            cmd.SetRayTracingTextureParam(_rays, "_FB_GeoNormal", _geoNormal);
            // Set these for every effect, used or not. Otherwise a texture from the last frame is still bound.
            // _FB_OldLight is the lighting of the last frame here, the denoiser runs later.
            bool old = !_reset && _diffuse.result != null && !Has(RayEffects.AmbientOcclusion);
            cmd.SetRayTracingIntParam(_rays, s_oldKind, !old ? 0 : Has(RayEffects.PathTracing) ? 2 : 1);
            cmd.SetRayTracingTextureParam(_rays, s_oldLight, old ? _diffuse.result : Texture2D.blackTexture);
            cmd.SetRayTracingTextureParam(_rays, s_oldNormal, _oldNormal);
            cmd.SetRayTracingTextureParam(_rays, s_oldEmission, _oldEmission);
            cmd.SetRayTracingMatrixParam(_rays, s_oldWorldToClip, _oldViewProj);
            Vector4 masked = MaskUsed;
            bool pathMask = masked.y > 0 && Has(RayEffects.PathTracing);
            cmd.SetKeyword(_rays, _maskKeyword, masked != Vector4.zero);
            cmd.SetKeyword(_denoise, _denoiseMaskKeyword, masked != Vector4.zero && Masks.AnyMask);
            if (masked != Vector4.zero)
            {
                cmd.SetRayTracingTextureParam(_rays, s_mask, Masks.Rays);
                cmd.SetRayTracingFloatParam(_rays, s_maskPath, !pathMask ? 0 : Reconstruct ? 2 : 1);
                cmd.SetRayTracingFloatParam(_rays, s_raysUpTo, s.rayLimit > 0 ? s.rayLimit : 1e6f);
            }
            bool coat = _scene.HasCoat;
            cmd.SetKeyword(_rays, _coatKeyword, coat);
            if (coat)
            {
                if (_coat == null)
                    _coat = Create(GraphicsFormat.R8G8B8A8_UNorm, "ray coat");
                cmd.SetRenderTarget(_coat);
                cmd.ClearRenderTarget(false, true, Color.clear);
                cmd.SetRayTracingTextureParam(_rays, "_FB_Coat", _coat);
            }
            bool inside = _scene.HasInside && Has(RayEffects.GlobalIllumination | RayEffects.PathTracing | RayEffects.Reflections);
            cmd.SetKeyword(_rays, _insideKeyword, inside);
            if (inside)
            {
                if (_inside == null)
                    _inside = Create(GraphicsFormat.R32_UInt, "ray light inside");
                cmd.SetRayTracingTextureParam(_rays, "_FB_InsideNumber", _inside);
                cmd.SetRayTracingVectorArrayParam(_rays, "_FB_Inside", _scene.Inside);
            }
            Trace(cmd, "Guides");
            if (masked != Vector4.zero && Amd && !pathMask) // for AMD's denoiser, sky is the only way to say "no rays here"
                cmd.SetRayTracingTextureParam(_rays, s_mask, Texture2D.blackTexture);
            bool glass = Glass && _scene.HasGlass;
            cmd.SetKeyword(_rays, _glassKeyword, glass);
            if (glass)
            {
                if (_glass == null)
                    _glass = Create(Half4, "ray glass");
                cmd.SetRayTracingTextureParam(_rays, "_FB_GlassPicture", _glass);
                Color back = _camera.backgroundColor.linear;
                cmd.SetRayTracingVectorParam(_rays, "_FB_Background",
                    new Vector4(back.r, back.g, back.b, _camera.clearFlags == CameraClearFlags.Skybox ? 0 : 1));
                cmd.SetRayTracingVectorParam(_rays, s_fogColor, RenderSettings.fogColor.linear);
                cmd.SetRayTracingVectorParam(_rays, s_fogParams, FogParams);
                cmd.SetKeyword(_rays, _coatKeyword, false); // not needed here
                Focus(cmd, d, s);
                Trace(cmd, "CameraGlass");
                cmd.SetKeyword(_rays, _coatKeyword, coat);
                cmd.SetGlobalTexture("_FB_Glass", _glass);
                cmd.SetGlobalFloat(s_glassOn, 1);
            }
            for (int turn = 0; turn < turns; turn++)
            {
                frame.x = (_frame * turns + turn) & 0xffff;
                cmd.SetRayTracingVectorParam(_rays, s_frame, frame);
                cmd.SetRayTracingVectorParam(_rays, s_turn, new Vector4(1f / turns, turn == 0 ? 1 : 0));
                if (Has(RayEffects.Shadows))
                {
                    cmd.SetRayTracingTextureParam(_rays, s_diffuse, _shadow.raw);
                    Trace(cmd, "Shadows");
                }
                if (_diffuse.raw != null)
                    cmd.SetRayTracingTextureParam(_rays, s_diffuse, _diffuse.raw);
                if (_specular.raw != null)
                    cmd.SetRayTracingTextureParam(_rays, s_specular, _specular.raw);
                if (Has(RayEffects.PathTracing))
                    Trace(cmd, "PathTracing");
                if (_fast && Has(RayEffects.PathTracing))
                    TraceFast(cmd, "PathTracingFast");
                else if (glass && Has(RayEffects.PathTracing))
                    Trace(cmd, "PathTracingFast");
                if (Has(RayEffects.GlobalIllumination))
                    Trace(cmd, "GlobalIllumination");
                if (_fast && Has(RayEffects.GlobalIllumination))
                    TraceFast(cmd, "GlobalIlluminationFast");
                if (Has(RayEffects.AmbientOcclusion))
                    Trace(cmd, "AmbientOcclusion");
                if (Has(RayEffects.Reflections))
                    Trace(cmd, "Reflections");
            }

            cmd.SetComputeMatrixParam(_denoise, "_ClipToWorld", clipToWorld);
            cmd.SetComputeMatrixParam(_denoise, "_OldWorldToClip", _oldViewProj);
            cmd.SetComputeVectorParam(_denoise, "_Size", new Vector4(_size.x, _size.y, 1f / _size.x, 1f / _size.y));
            float sine = Mathf.Sqrt(1 - d.sunDir.w * d.sunDir.w);
            cmd.SetComputeVectorParam(_denoise, "_Camera", new Vector4(eye.x, eye.y, eye.z, sine * d.plainViewProj.GetRow(1).magnitude * _size.y));
            if (_amd[0] != null)
                CleanAmd(cmd, d, eye);
            else
            {
                Clean(cmd, d, _shadow, new Vector4(1, 0, 0, 0));
                Clean(cmd, d, _diffuse, pathMask ? Vector4.zero : new Vector4(0, 1, 0, 0)); // with the other effects, masked pixels already count as sky
                Clean(cmd, d, _specular, pathMask ? Vector4.zero : new Vector4(0, 0, 1, 0));
            }
            if (masked != Vector4.zero)
                Mix(cmd, d, clipToWorld, masked);
            if (Has(RayEffects.Reflections))
            {
                cmd.SetGlobalVector(s_urpReflectionParam, noProbes ? new Vector4(1, -2, -1, 0) : new Vector4(1, minSmoothness, minSmoothness + 0.2f, 0));
                cmd.SetGlobalVector(s_urpReflectionParam2, Vector4.zero); // mip levels would blur it
                cmd.SetGlobalVector(s_urpReflectionParam3, Vector4.zero);
            }
            _oldViewProj = d.plainViewProj;
            _oldEye = eye;
            _reset = false;
            (_normal, _oldNormal) = (_oldNormal, _normal);
            (_emission, _oldEmission) = (_oldEmission, _emission);
        }

        void Focus(CommandBuffer cmd, PassData d, FrameBoostSettings s)
        {
            int count = 0;
            if (FocusedLight && d.sunColor.w > 0)
            {
                _scene.FindFocus(d.view.inverse.GetColumn(3));
                count = _scene.FocusCount;
            }
            int width = count > 0 ? _size.x * 3 : 1; // the shader always needs a texture, even an empty one
            if (_focused == null || _focused.width != width)
            {
                Release(ref _focused);
                _focused = new RenderTexture(width, count > 0 ? _size.y : 1, 0, GraphicsFormat.R32_UInt) { name = "FrameBoost focused light",
                    enableRandomWrite = true, hideFlags = HideFlags.HideAndDontSave };
                _focused.Create();
            }
            cmd.SetRayTracingTextureParam(_rays, "_FB_Focused", _focused);
            cmd.SetRayTracingIntParam(_rays, "_FB_FocusCount", count);
            cmd.SetRayTracingVectorArrayParam(_rays, "_FB_FocusAt", _scene.FocusAt);
            cmd.SetRayTracingVectorArrayParam(_rays, "_FB_FocusSize", _scene.FocusSize);
            if (count == 0)
                return;
            cmd.SetRenderTarget(_focused);
            cmd.ClearRenderTarget(false, true, Color.clear);
            cmd.SetRayTracingMatrixParam(_rays, "_FB_WorldToClip", d.viewProj);
            var side = (uint)(Mathf.Clamp(s.rayFocusedLightRays, 128, 1024) / Mathf.Sqrt(count));
            cmd.DispatchRays(_rays, "FocusedLight", side, side, (uint)count, null);
        }

        // Don't pass the camera to DispatchRays. Unity would set _WorldSpaceCameraPos again, with a tiny rounding difference to URP's value.
        // Passes after this one then no longer match the depth prepass.
        void Trace(CommandBuffer cmd, string rays) => cmd.DispatchRays(_rays, rays, (uint)_size.x, (uint)_size.y, 1, null);
        void TraceFast(CommandBuffer cmd, string rays) => cmd.DispatchRays(_rays, rays, (uint)(_size.x + 1) / 2, (uint)(_size.y + 1) / 2, 1, null);

        Vector4 MaskUsed => Masks?.RaysUsed ?? Vector4.zero;

        // pass order in FrameBoostRayMix.shader
        enum MixPass { Value = 0, Sky = 1, ShadowMap = 2, Raw = 3 }

        void Mix(CommandBuffer cmd, PassData d, Matrix4x4 clipToWorld, Vector4 masked)
        {
            _props.SetTexture(s_mask, Masks.Rays);
            _props.SetTexture(s_normal, _normal);
            _props.SetTexture(s_emission, _emission);
            _props.SetTexture(s_depth, d.depth);
            _props.SetTexture(s_ownOcclusion, d.occlusion.IsValid() ? d.occlusion : Texture2D.whiteTexture);
            _props.SetMatrix(s_clipToWorld, clipToWorld);
            _props.SetVector(s_size, new Vector4(_size.x, _size.y));
            var sky = new SHCoefficients(RenderSettings.ambientProbe);
            _props.SetVector(s_sky9[0], sky.SHAr);
            _props.SetVector(s_sky9[1], sky.SHAg);
            _props.SetVector(s_sky9[2], sky.SHAb);
            _props.SetVector(s_sky9[3], sky.SHBr);
            _props.SetVector(s_sky9[4], sky.SHBg);
            _props.SetVector(s_sky9[5], sky.SHBb);
            _props.SetVector(s_sky9[6], sky.SHC);
            if (masked.w > 0)
            {
                Mix(cmd, _shadow, 3, MixPass.Raw);
                Mix(cmd, _diffuse, 3, MixPass.Raw);
                Mix(cmd, _specular, 3, MixPass.Raw);
            }
            if (masked.x > 0)
                Mix(cmd, _shadow, 0, MixPass.ShadowMap);
            if (masked.y > 0 && !Has(RayEffects.PathTracing))
                Mix(cmd, _diffuse, 1, Has(RayEffects.AmbientOcclusion) ? MixPass.Value : MixPass.Sky, 1);
            if (masked.z > 0)
                Mix(cmd, _specular, 2, MixPass.Value);
        }

        void Mix(CommandBuffer cmd, Signal s, int channel, MixPass pass, float value = 0)
        {
            if (s.raw == null)
                return;
            Vector4 one = Vector4.zero;
            one[channel] = 1;
            _props.SetVector(s_maskChannel, one);
            _props.SetVector(s_value, new Vector4(value, value, value));
            _props.SetTexture(s_raw, s.raw);
            cmd.SetRenderTarget(s.result);
            cmd.DrawProcedural(Matrix4x4.identity, _mix, (int)pass, MeshTopology.Triangles, 3, 1, _props);
        }

        void Clean(CommandBuffer cmd, PassData d, Signal s, Vector4 channel)
        {
            if (s.raw == null)
                return;
            cmd.SetComputeVectorParam(_denoise, "_MaskChannel", channel);
            RenderTexture last = s.raw;
            if (Denoise && !Reconstruct)
            {
                Bind(cmd, _temporal, s.raw, _swapA);
                cmd.SetComputeTextureParam(_denoise, _temporal, "_Motion", d.motion);
                cmd.SetComputeTextureParam(_denoise, _temporal, "_OldNormal", _oldNormal);
                cmd.SetComputeTextureParam(_denoise, _temporal, "_OldEmission", _oldEmission);
                cmd.SetComputeTextureParam(_denoise, _temporal, "_OldColor", s.history);
                cmd.SetComputeTextureParam(_denoise, _temporal, "_OldMoments", s.oldMoments);
                cmd.SetComputeTextureParam(_denoise, _temporal, "_Moments", s.moments);
                cmd.SetComputeVectorParam(_denoise, "_Set", new Vector4(s.frames, _reset ? 1 : 0, s.mirror ? 1 : s.sharp ? 2 : 0, s.clamp));
                Dispatch(cmd, _temporal);
                if (!s.sharp)
                    cmd.GenerateMips(s.moments);
                (s.moments, s.oldMoments) = (s.oldMoments, s.moments);
                // History for the next frame. Shadows use the unfiltered version because it's sharper.
                if (s.sharp)
                    (s.history, _swapA) = (_swapA, s.history);
                else
                    Blur(cmd, s, 0, _swapA, s.history);
                last = s.history;
                if (!s.sharp)
                {
                    Bind(cmd, _calm, last, _swapA);
                    cmd.SetComputeVectorParam(_denoise, "_Set", new Vector4(0, 0, s.mirror ? 1 : 0, 0));
                    Dispatch(cmd, _calm);
                    last = _swapA;
                }
                for (int i = s.sharp ? 0 : 1; i < (s.sharp ? 3 : 5); i++)
                {
                    RenderTexture target = last == _swapA ? _swapB : _swapA;
                    Blur(cmd, s, i, last, target);
                    last = target;
                }
            }
            Finish(cmd, last, s.result, Vector4.zero);
        }

        void Finish(CommandBuffer cmd, RenderTexture from, RenderTexture to, Vector4 set)
        {
            Bind(cmd, _finish, from, to);
            if (to == _specular.result && Has(RayEffects.Reflections))
            {
                set.z = Mathf.Clamp01(FrameBoostRuntime.Settings.rayMinSmoothness); // 0 = URP's own reflection
                set.w = Has(RayEffects.GlobalIllumination) ? 1 : 0;
            }
            cmd.SetComputeTextureParam(_denoise, _finish, "_BounceLight", set.w == 1 ? _diffuse.result : Texture2D.blackTexture);
            cmd.SetComputeVectorParam(_denoise, "_Set", set);
            Dispatch(cmd, _finish);
        }

        // Not tested on a Radeon RX 9000 yet.
        const int Slots = 8;
        static IntPtr s_slots; // read later by the render thread, so never freed
        static int s_slot;

        void CleanAmd(CommandBuffer cmd, PassData d, Vector3 eye)
        {
            Bind(cmd, _amdGuides, _albedo, null);
            cmd.SetComputeTextureParam(_denoise, _amdGuides, "_Motion", d.motion);
            cmd.SetComputeTextureParam(_denoise, _amdGuides, "_SpecularAlbedo", _specularAlbedo);
            cmd.SetComputeTextureParam(_denoise, _amdGuides, "_AmdDepth", _amd[0]);
            cmd.SetComputeTextureParam(_denoise, _amdGuides, "_AmdMotion", _amd[1]);
            cmd.SetComputeTextureParam(_denoise, _amdGuides, "_AmdNormals", _amd[2]);
            cmd.SetComputeTextureParam(_denoise, _amdGuides, "_AmdSpecular", _amd[3]);
            cmd.SetComputeTextureParam(_denoise, _amdGuides, "_AmdDiffuse", _amd[4]);
            cmd.SetComputeFloatParam(_denoise, "_Far", _camera.farClipPlane);
            Dispatch(cmd, _amdGuides);
            bool occlusion = Has(RayEffects.AmbientOcclusion);
            ToAmd(cmd, _shadow, 2);
            ToAmd(cmd, _diffuse, occlusion ? 3 : 0);
            ToAmd(cmd, _specular, Has(RayEffects.Reflections) ? 1 : 0);
            cmd.IssuePluginEventAndData(FrameBoostRuntime.RenderEventFunc, FrameBoostNative.EventDenoise, WriteDenoise(d, eye));
            FromAmd(cmd, _shadow, new Vector4(1, d.shadowStrength));
            FromAmd(cmd, _diffuse, occlusion ? Vector4.one : Vector4.zero);
            FromAmd(cmd, _specular, Vector4.zero);
        }

        void ToAmd(CommandBuffer cmd, Signal s, int kind)
        {
            if (s.raw == null)
                return;
            Bind(cmd, _amdSignal, s.raw, s.amdOut);
            cmd.SetComputeTextureParam(_denoise, _amdSignal, "_Moments", s.amdIn);
            cmd.SetComputeVectorParam(_denoise, "_Set", new Vector4(kind, 0));
            Dispatch(cmd, _amdSignal);
        }

        void FromAmd(CommandBuffer cmd, Signal s, Vector4 set)
        {
            if (s.raw != null)
                Finish(cmd, s.amdOut, s.result, set);
        }

        unsafe IntPtr WriteDenoise(PassData d, Vector3 eye)
        {
            if (s_slots == IntPtr.Zero)
                s_slots = Marshal.AllocHGlobal(sizeof(NativeDenoise) * Slots);
            s_slot = (s_slot + 1) % Slots;
            var n = (NativeDenoise*)s_slots + s_slot;
            *n = default;
            n->frameIndex = (uint)Time.renderedFrameCount;
            n->reset = _reset ? 1u : 0u;
            n->width = (uint)_size.x;
            n->height = (uint)_size.y;
            if (_shadow.raw != null) n->signals |= DenoiseSignals.Sun;
            if (_diffuse.raw != null) n->signals |= Has(RayEffects.AmbientOcclusion) ? DenoiseSignals.AmbientOcclusion : DenoiseSignals.IndirectDiffuse;
            if (_specular.raw != null) n->signals |= DenoiseSignals.IndirectSpecular;
            n->linearDepth = _pAmd[0];
            n->motion = _pAmd[1];
            n->normals = _pAmd[2];
            n->specularAlbedo = _pAmd[3];
            n->diffuseAlbedo = _pAmd[4];
            (n->shadowIn, n->diffuseIn, n->specularIn) = (_shadow.pIn, _diffuse.pIn, _specular.pIn);
            (n->shadowOut, n->diffuseOut, n->specularOut) = (_shadow.pOut, _diffuse.pOut, _specular.pOut);
            n->jitter = d.jitter;
            n->cameraDelta = _reset ? Vector3.zero : _oldEye - eye;
            n->sunDirection = -(Vector3)d.sunDir;
            n->sunColor = (Vector3)d.sunColor;
            n->sunRadius = Mathf.Acos(Mathf.Min(1, d.sunDir.w));
            n->farClip = _camera.farClipPlane;
            n->view = d.view;
            // AMD expects the top row first. Our textures are bottom row first, so flip the projection as well.
            Matrix4x4 projection = GL.GetGPUProjectionMatrix(_camera.projectionMatrix, false);
            projection.SetRow(1, -projection.GetRow(1));
            n->projection = projection;
            return (IntPtr)n;
        }

        void Blur(CommandBuffer cmd, Signal s, int step, RenderTexture from, RenderTexture to)
        {
            int filter = _fast ? _filterSmall : _filter;
            Bind(cmd, filter, from, to);
            cmd.SetComputeVectorParam(_denoise, "_Set", new Vector4(1 << step, s.phi, s.mirror ? 1 : 0, s.sharp ? 1 : 0));
            Dispatch(cmd, filter);
        }

        void Bind(CommandBuffer cmd, int kernel, RenderTexture from, RenderTexture to)
        {
            cmd.SetComputeTextureParam(_denoise, kernel, "_In", from);
            if (to != null)
                cmd.SetComputeTextureParam(_denoise, kernel, "_Out", to);
            cmd.SetComputeTextureParam(_denoise, kernel, "_Normal", _normal);
            cmd.SetComputeTextureParam(_denoise, kernel, "_Emission", _emission);
            if (MaskUsed != Vector4.zero)
                cmd.SetComputeTextureParam(_denoise, kernel, "_Mask", Masks.Rays);
        }

        void Dispatch(CommandBuffer cmd, int kernel) => cmd.DispatchCompute(_denoise, kernel, (_size.x + 7) / 8, (_size.y + 7) / 8, 1);

        sealed class PublishPass : ScriptableRenderPass
        {
            readonly FrameBoostRayTracing _owner;

            public PublishPass(FrameBoostRayTracing owner)
            {
                _owner = owner;
                renderPassEvent = RenderPassEvent.AfterRenderingDeferredLights - 1;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                if (!_owner._recorded)
                    return;
                var lights = frameData.Get<UniversalLightData>();
                using IUnsafeRenderGraphBuilder builder = graph.AddUnsafePass("FrameBoost Rays Publish", out PassData d);
                d.owner = _owner;
                _owner._shadowParams = _owner._sunShadows && s_shadowParams != null
                    ? s_shadowParams(lights.visibleLights[lights.mainLightIndex].light, frameData.Get<UniversalCameraData>(),
                        frameData.Get<UniversalShadowData>()) : null;
                d.shadowParams = _owner._shadowParams ?? default;
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (PassData p, UnsafeGraphContext c) => p.owner.Publish(p, CommandBufferHelpers.GetNativeCommandBuffer(c.cmd)));
            }
        }

        void Publish(PassData d, CommandBuffer cmd)
        {
            if (Has(RayEffects.Shadows) && _sunShadows)
            {
                cmd.SetGlobalTexture(s_urpShadow, _shadow.result);
                cmd.SetKeyword(s_shadows, false);
                cmd.SetKeyword(s_shadowsCascade, false);
                cmd.SetKeyword(s_shadowsScreen, true);
                // Rays have no distance limit, so the shadows don't need to fade out.
                if (d.shadowParams != Vector4.zero)
                    cmd.SetGlobalVector(s_urpShadowParams, new Vector4(d.shadowParams.x, d.shadowParams.y, 0, 0));
            }
            // URP resets this every frame.
            if (Has(RayEffects.GlobalIllumination))
                cmd.SetKeyword(s_occlusion, false);
            if (Has(RayEffects.AmbientOcclusion))
            {
                cmd.SetGlobalTexture(s_urpOcclusion, _diffuse.result);
                cmd.SetGlobalVector(s_urpOcclusionParam, new Vector4(1, 0, 0, 0)); // on, indirect light only
                cmd.SetKeyword(s_occlusion, true);
            }
        }

        sealed class RestorePass : ScriptableRenderPass
        {
            readonly FrameBoostRayTracing _owner;

            public RestorePass(FrameBoostRayTracing owner)
            {
                _owner = owner;
                requiresIntermediateTexture = true;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var urp = frameData.Get<UniversalResourceData>();
                var shadows = frameData.Get<UniversalShadowData>();
                using IRasterRenderGraphBuilder builder = graph.AddRasterRenderPass("FrameBoost Rays Restore", out PassData d);
                d.owner = _owner;
                if (_owner.Has(RayEffects.GlobalIllumination))
                    s_setIrradiance(urp, TextureHandle.nullHandle);
                if (_owner.Has(RayEffects.Reflections))
                    s_setReflection(urp, TextureHandle.nullHandle);
                d.mapShadows = shadows.supportsMainLightShadows;
                d.cascades = shadows.mainLightShadowCascadesCount > 1;
                d.shadowParams = _owner._shadowParams ?? default;
                builder.SetRenderAttachment(urp.activeColorTexture, 0);
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (PassData p, RasterGraphContext c) => p.owner.Restore(p, c.cmd));
            }
        }

        void Restore(PassData d, RasterCommandBuffer cmd)
        {
            if (Has(RayEffects.PathTracing) && _diffuse.result != null)
            {
                // Execute has already swapped these two.
                _compose.SetTexture(s_normal, _oldNormal);
                _compose.SetTexture(s_emission, _oldEmission);
                _compose.SetTexture(s_albedo, _albedo);
                _compose.SetTexture(s_specularAlbedo, _specularAlbedo);
                _compose.SetTexture(s_diffuse, _diffuse.result);
                _compose.SetTexture(s_specular, _specular.result);
                _compose.SetVector(s_fogColor, RenderSettings.fogColor.linear);
                _compose.SetVector(s_fogParams, FogParams);
                bool masked = MaskUsed.y > 0;
                CoreUtils.SetKeyword(_compose, "FB_MASK", masked);
                _compose.SetFloat(s_from, (float)(masked ? BlendMode.SrcAlpha : BlendMode.One));
                _compose.SetFloat(s_to, (float)(masked ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero));
                _compose.SetTexture(s_mask, masked ? Masks.Rays : Texture2D.blackTexture);
                cmd.DrawProcedural(Matrix4x4.identity, _compose, 0, MeshTopology.Triangles, 3);
            }
            if (Has(RayEffects.Shadows))
            {
                cmd.SetKeyword(s_shadowsScreen, false);
                cmd.SetKeyword(s_shadows, d.mapShadows && !d.cascades);
                cmd.SetKeyword(s_shadowsCascade, d.mapShadows && d.cascades);
                if (d.shadowParams != Vector4.zero)
                    cmd.SetGlobalVector(s_urpShadowParams, d.shadowParams);
            }
            if (Has(RayEffects.AmbientOcclusion)) cmd.SetKeyword(s_occlusion, false);
        }

        static readonly int s_glassOn = Shader.PropertyToID("_FB_GlassOn"), s_turn = Shader.PropertyToID("_FB_Turn");
        static Vector4 FogParams => new(RenderSettings.fog ? (int)RenderSettings.fogMode : 0, RenderSettings.fogDensity,
            RenderSettings.fogStartDistance, RenderSettings.fogEndDistance);

        // Other cameras must not draw this camera's glass.
        sealed class GlassOffPass : ScriptableRenderPass
        {
            sealed class Data { }

            public GlassOffPass() => renderPassEvent = RenderPassEvent.AfterRenderingTransparents;

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                using IUnsafeRenderGraphBuilder builder = graph.AddUnsafePass("FrameBoost Glass Off", out Data _);
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (Data _, UnsafeGraphContext c) => c.cmd.SetGlobalFloat(s_glassOn, 0));
            }
        }

        internal void SetGuides(MaterialPropertyBlock props)
        {
            props.SetTexture(s_albedo, _albedo);
            props.SetTexture(s_specularAlbedo, _specularAlbedo);
            props.SetTexture(s_normal, _oldNormal);
            props.SetTexture(s_specular, _specular.raw != null ? _specular.raw : Texture2D.blackTexture);
        }

        internal static unsafe NativeDenoise LastDenoise => ((NativeDenoise*)s_slots)[s_slot];
        internal RenderTexture Texture(string name) => name switch
        {
            "mask" => Masks?.Rays as RenderTexture, "glass" => _glass, "albedo" => _albedo, "normal" => _oldNormal, "emission" => _oldEmission,
                "specularAlbedo" => _specularAlbedo,
            "shadow" => _shadow.result, "shadowMoments" => _shadow.oldMoments, "diffuse" => _diffuse.result, "specular" => _specular.result,
            "amdDepth" => _amd[0], "amdMotion" => _amd[1], "amdNormals" => _amd[2], "amdSpecular" => _amd[3], "amdDiffuse" => _amd[4],
            "amdShadowIn" => _shadow.amdIn, "amdDiffuseIn" => _diffuse.amdIn, "amdSpecularIn" => _specular.amdIn,
            "shadowRaw" => _shadow.raw, "diffuseRaw" => _diffuse.raw, "specularRaw" => _specular.raw, _ => null,
        };
    }
}
#endif
