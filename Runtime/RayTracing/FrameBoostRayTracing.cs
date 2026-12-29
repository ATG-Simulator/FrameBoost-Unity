#if UNITY_STANDALONE_WIN || UNITY_EDITOR
// Ray tracing and path tracing for the camera with the FrameBoostCamera component. Per frame:
//   RaysPass     after URP's depth prepass: update the ray tracing scene, trace, remove the noise and hand bounce light and reflections to
//                URP's own shader inputs for screen space irradiance and reflections
//   PublishPass  before the light: the same for shadows and ambient occlusion. Later than RaysPass, because with Deferred URP's own ambient
//                occlusion comes in between and would win
//   RestorePass  after the opaque objects: put the path traced picture in, and switch those inputs off again
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

#pragma warning disable UAL0010, UAL0013 // Unity 6.7: these static values are kept between Play sessions on purpose

namespace FrameBoost
{
    [Flags]
    enum RayEffects { None = 0, Shadows = 1, AmbientOcclusion = 2, GlobalIllumination = 4, Reflections = 8, PathTracing = 16 }

    sealed class FrameBoostRayTracing : IDisposable
    {
        const string Folder = "FrameBoost/RayTracing/";
        const float MinSmoothness = 0.2f, FullSmoothness = 0.4f; // rougher surfaces keep URP's reflection probes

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

        readonly Camera _camera;
        readonly RayTracingShader _rays;
        readonly ComputeShader _denoise;
        readonly Material _compose;
        readonly int _temporal, _filter, _finish, _amdGuides, _amdSignal;
        readonly RaysPass _raysPass;
        readonly PublishPass _publishPass;
        readonly RestorePass _restorePass;
        readonly Signal _shadow = new() { frames = 24, phi = 1, clamp = 1, sharp = true }, _diffuse = new() { frames = 32, phi = 4, clamp = 2 }, _specular = new() { frames = 24, phi = 4, clamp = 2, mirror = true };
        FrameBoostRayScene _scene;
        RenderTexture _albedo, _normal, _emission, _specularAlbedo, _oldNormal, _oldEmission, _swapA, _swapB;
        readonly RenderTexture[] _amd = new RenderTexture[5]; // depth, motion, normals, specular and diffuse albedo
        readonly IntPtr[] _pAmd = new IntPtr[5];
        Vector2Int _size;
        RayEffects _effects;
        int _frame, _lastRender = -1;
        bool _reset = true, _recorded, _sunShadows;
        Vector4? _shadowParams;
        Matrix4x4 _oldViewProj;
        Vector3 _oldEye;

        public static bool Supported => FrameBoostRuntime.RayTracingAvailable;

        public RayEffects Effects => _effects;
        internal FrameBoostRayScene Scene => _scene;
        internal static bool Denoise = true;
        internal bool Reconstruct;
        bool _reconstructed;
        internal bool Regenerate;
        internal static bool RegenerateAnyway;
        internal Vector2Int Size => _size;

        public static FrameBoostRayTracing Create(Camera camera)
        {
            var rays = Resources.Load<RayTracingShader>(Folder + "FrameBoostRays");
            var hit = Resources.Load<Shader>(Folder + "FrameBoostRayHit");
            var denoise = Resources.Load<ComputeShader>(Folder + "FrameBoostDenoise");
            var compose = Resources.Load<Shader>(Folder + "FrameBoostRayCompose");
            if (rays != null && hit != null && denoise != null && compose != null)
                return new FrameBoostRayTracing(camera, rays, hit, denoise, compose);
            Debug.LogError("[FrameBoost] The shaders in Resources/FrameBoost/RayTracing are missing");
            return null;
        }

        FrameBoostRayTracing(Camera camera, RayTracingShader rays, Shader hit, ComputeShader denoise, Shader compose)
        {
            _camera = camera;
            _rays = rays;
            _denoise = denoise;
            _compose = new Material(compose) { hideFlags = HideFlags.HideAndDontSave };
            _temporal = denoise.FindKernel("Temporal");
            _filter = denoise.FindKernel("Filter");
            _finish = denoise.FindKernel("Finish");
            _amdGuides = denoise.FindKernel("AmdGuides");
            _amdSignal = denoise.FindKernel("AmdSignal");
            _scene = new FrameBoostRayScene(hit, denoise);
            _raysPass = new RaysPass(this);
            _publishPass = new PublishPass(this);
            _restorePass = new RestorePass(this);
        }

        public void Dispose()
        {
            _scene.Dispose();
            Object.Destroy(_compose);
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
            if (s.rayShadows) e |= RayEffects.Shadows;
            // The bounce light already has the occlusion in it.
            if (s.rayGlobalIllumination) e |= RayEffects.GlobalIllumination;
            else if (s.rayAmbientOcclusion) e |= RayEffects.AmbientOcclusion;
            if (s.rayReflections) e |= RayEffects.Reflections;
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
            // Right after the opaque objects, so that what other passes draw there stays on top of the path traced picture. URP sorts by event and
            // keeps the order otherwise, so the first place in its list comes before passes that were added earlier.
            bool path = effects == RayEffects.PathTracing;
            _restorePass.renderPassEvent = path ? RenderPassEvent.AfterRenderingOpaques : RenderPassEvent.BeforeRenderingTransparents;
            if (path && s_passes != null)
                s_passes(renderer).Insert(0, _restorePass);
            else
                renderer.EnqueuePass(_restorePass);
        }

        static readonly Func<ScriptableRenderer, List<ScriptableRenderPass>> s_passes = (Func<ScriptableRenderer, List<ScriptableRenderPass>>)typeof(ScriptableRenderer)
            .GetProperty("activeRenderPassQueue", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetMethod.CreateDelegate(typeof(Func<ScriptableRenderer, List<ScriptableRenderPass>>));

        public void ResetHistory() => _reset = true;

        bool Has(RayEffects e) => (_effects & e) != 0;

        RenderTexture Create(GraphicsFormat format, string name)
        {
            var rt = new RenderTexture(new RenderTextureDescriptor(_size.x, _size.y, format, 0) { enableRandomWrite = true, msaaSamples = 1 })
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
            Release(ref _oldNormal);
            Release(ref _oldEmission);
            Release(ref _swapA);
            Release(ref _swapB);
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
            s.moments = Create(Half4, name + " moments");
            s.oldMoments = Create(Half4, name + " old moments");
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
                _albedo = Create(Half4, "ray albedo"); // linear, 8 bits are too few for dark colours
                _specularAlbedo = Create(Half4, "ray specular albedo");
                _normal = Create(Half4, "ray normal");
                _oldNormal = Create(Half4, "ray old normal");
                _emission = Create(GraphicsFormat.R32G32B32A32_SFloat, "ray emission");
                _oldEmission = Create(GraphicsFormat.R32G32B32A32_SFloat, "ray old emission");
                _swapA = Create(Half4, "ray filter A");
                _swapB = Create(Half4, "ray filter B");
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

        // AMD doesn't take ambient occlusion alone.
        bool Amd => Regenerate && !Reconstruct && Denoise && Has(~RayEffects.AmbientOcclusion);

        void EnsureAmd()
        {
            if (Amd != (_amd[0] != null))
            {
                for (int i = 0; i < _amd.Length; i++)
                {
                    Release(ref _amd[i]);
                    if (Amd)
                        _amd[i] = Create(i switch { 0 => GraphicsFormat.R32_SFloat, 1 => Half4, 2 => GraphicsFormat.A2B10G10R10_UNormPack32, _ => GraphicsFormat.R8G8B8A8_UNorm }, "AMD guide " + i);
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

        static readonly int s_scene = Shader.PropertyToID("_FB_Scene"), s_depth = Shader.PropertyToID("_FB_Depth"), s_clipToWorld = Shader.PropertyToID("_FB_ClipToWorld"), s_worldToView = Shader.PropertyToID("_FB_WorldToView");
        static readonly int s_twoSided = Shader.PropertyToID("_FB_TwoSidedShadows");
        static readonly int s_cam = Shader.PropertyToID("_FB_Camera"), s_frame = Shader.PropertyToID("_FB_Frame"), s_sunDir = Shader.PropertyToID("_FB_SunDir"), s_sunColor = Shader.PropertyToID("_FB_SunColor");
        static readonly int s_ambientMode = Shader.PropertyToID("_FB_AmbientMode"), s_ambientSky = Shader.PropertyToID("_FB_AmbientSky"), s_ambientEquator = Shader.PropertyToID("_FB_AmbientEquator"), s_ambientGround = Shader.PropertyToID("_FB_AmbientGround");
        static readonly int s_sky = Shader.PropertyToID("_FB_Sky"), s_skyDecode = Shader.PropertyToID("_FB_SkyDecode"), s_lights = Shader.PropertyToID("_FB_Lights"), s_lightCount = Shader.PropertyToID("_FB_LightCount");
        static readonly int s_albedo = Shader.PropertyToID("_FB_Albedo"), s_normal = Shader.PropertyToID("_FB_Normal"), s_emission = Shader.PropertyToID("_FB_Emission"), s_specularAlbedo = Shader.PropertyToID("_FB_SpecularAlbedo");
        static readonly int s_diffuse = Shader.PropertyToID("_FB_Diffuse"), s_specular = Shader.PropertyToID("_FB_Specular");
        static readonly int s_oldLight = Shader.PropertyToID("_FB_OldLight"), s_oldNormal = Shader.PropertyToID("_FB_OldNormal"), s_oldEmission = Shader.PropertyToID("_FB_OldEmission"), s_oldWorldToClip = Shader.PropertyToID("_FB_OldWorldToClip"), s_oldKind = Shader.PropertyToID("_FB_OldKind");
        static readonly int s_fogColor = Shader.PropertyToID("_FB_FogColor"), s_fogParams = Shader.PropertyToID("_FB_FogParams");
        // URP's own names, from ScreenSpaceShadows.cs, AmbientOcclusion.hlsl, GlobalIllumination.hlsl and SampleScreenSpaceReflection.hlsl.
        static readonly int s_urpShadow = Shader.PropertyToID("_ScreenSpaceShadowmapTexture"), s_urpOcclusion = Shader.PropertyToID("_ScreenSpaceOcclusionTexture"), s_urpOcclusionParam = Shader.PropertyToID("_AmbientOcclusionParam");
        static readonly int s_urpShadowParams = Shader.PropertyToID("_MainLightShadowParams");
        static readonly int s_urpReflectionParam = Shader.PropertyToID("_ScreenSpaceReflectionParam");
        static readonly int s_urpReflectionParam2 = Shader.PropertyToID("_ScreenSpaceReflectionParam2"), s_urpReflectionParam3 = Shader.PropertyToID("_ScreenSpaceReflectionParam3");
        static readonly GlobalKeyword s_shadows = GlobalKeyword.Create("_MAIN_LIGHT_SHADOWS"), s_shadowsCascade = GlobalKeyword.Create("_MAIN_LIGHT_SHADOWS_CASCADE"), s_shadowsScreen = GlobalKeyword.Create("_MAIN_LIGHT_SHADOWS_SCREEN");
        static readonly GlobalKeyword s_occlusion = GlobalKeyword.Create("_SCREEN_SPACE_OCCLUSION");

        sealed class PassData
        {
            public FrameBoostRayTracing owner;
            public TextureHandle depth, motion;
            public Matrix4x4 viewProj, view, plainViewProj;
            public Vector2 jitter; // pixels, y up
            public Light sun;
            public Vector4 sunDir, sunColor;
            public float shadowStrength;
            public Vector4 shadowParams;
            public bool cascades, mapShadows;
        }

        // URP switches on its inputs for bounce light and reflections when these two textures are set. The setters are internal.
        static readonly Action<UniversalResourceData, TextureHandle> s_setIrradiance = Setter("set_irradianceTexture"), s_setReflection = Setter("set_ssrTexture");

        // What URP itself puts into _MainLightShadowParams. Without it the shadows end at the Shadow Distance.
        static readonly Func<Light, UniversalCameraData, UniversalShadowData, Vector4> s_shadowParams = (Func<Light, UniversalCameraData, UniversalShadowData, Vector4>)typeof(UnityEngine.Rendering.Universal.Internal.MainLightShadowCasterPass)
            .GetMethod("ComputeShadowParamsForEmptyRendering", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)?.CreateDelegate(typeof(Func<Light, UniversalCameraData, UniversalShadowData, Vector4>));

        static Action<UniversalResourceData, TextureHandle> Setter(string name)
        {
            var method = typeof(UniversalResourceData).GetMethod(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            if (method != null)
                return (Action<UniversalResourceData, TextureHandle>)Delegate.CreateDelegate(typeof(Action<UniversalResourceData, TextureHandle>), method);
            Debug.LogError($"[FrameBoost] This version of URP has no {name}. Ray traced bounce light and reflections don't work with it, the rest does.");
            return (_, _) => { };
        }

        // The last place before Deferred draws the material textures, which already contain bounce light and reflections.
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
                // Without a render texture flip: the first row of URP's textures is the bottom of the picture.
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
            _scene.Update(cmd, _camera, d.sun);

            Vector3 eye = d.view.inverse.GetColumn(3);
            Matrix4x4 clipToWorld = d.viewProj.inverse;
            cmd.SetRayTracingShaderPass(_rays, "FrameBoostRays");
            cmd.SetRayTracingAccelerationStructure(_rays, s_scene, _scene.Structure);
            cmd.SetRayTracingTextureParam(_rays, s_depth, d.depth);
            cmd.SetRayTracingMatrixParam(_rays, s_clipToWorld, clipToWorld);
            cmd.SetRayTracingMatrixParam(_rays, s_worldToView, d.view);
            cmd.SetRayTracingVectorParam(_rays, s_cam, new Vector4(eye.x, eye.y, eye.z, 2 / (d.plainViewProj.GetRow(1).magnitude * _size.y)));
            cmd.SetRayTracingVectorParam(_rays, s_frame, new Vector4(_frame, Mathf.Clamp(s.rayBounces, 1, 8), Mathf.Max(0.01f, s.rayOcclusionRadius), MinSmoothness));
            cmd.SetRayTracingVectorParam(_rays, s_sunDir, d.sunDir);
            cmd.SetRayTracingVectorParam(_rays, s_sunColor, d.sunColor);
            bool sky = RenderSettings.ambientMode == AmbientMode.Skybox && RenderSettings.skybox != null;
            bool flat = RenderSettings.ambientMode == AmbientMode.Flat;
            cmd.SetRayTracingVectorParam(_rays, s_ambientMode, new Vector4(sky ? 1 : 0, RenderSettings.ambientIntensity, RenderSettings.reflectionIntensity, d.shadowStrength));
            cmd.SetRayTracingVectorParam(_rays, s_ambientSky, RenderSettings.ambientSkyColor.linear);
            cmd.SetRayTracingVectorParam(_rays, s_ambientEquator, (flat ? RenderSettings.ambientSkyColor : RenderSettings.ambientEquatorColor).linear);
            cmd.SetRayTracingVectorParam(_rays, s_ambientGround, (flat ? RenderSettings.ambientSkyColor : RenderSettings.ambientGroundColor).linear);
            Texture custom = RenderSettings.defaultReflectionMode == DefaultReflectionMode.Custom ? RenderSettings.customReflectionTexture : null;
            Texture probe = custom != null ? custom : ReflectionProbe.defaultTexture;
            cmd.SetRayTracingTextureParam(_rays, s_sky, probe != null ? probe : CoreUtils.blackCubeTexture);
            cmd.SetRayTracingVectorParam(_rays, s_skyDecode, ReflectionProbe.defaultTextureHDRDecodeValues);
            cmd.SetRayTracingBufferParam(_rays, s_lights, _scene.Lights);
            cmd.SetRayTracingIntParam(_rays, s_lightCount, _scene.LightCount);
            cmd.SetRayTracingIntParam(_rays, s_twoSided, _scene.TwoSidedShadows ? 1 : 0);
            cmd.SetRayTracingTextureParam(_rays, s_albedo, _albedo);
            cmd.SetRayTracingTextureParam(_rays, s_normal, _normal);
            cmd.SetRayTracingTextureParam(_rays, s_emission, _emission);
            cmd.SetRayTracingTextureParam(_rays, s_specularAlbedo, _specularAlbedo);
            // Set these before the first Trace, also for effects that don't use them. Otherwise the textures of the last frame stay bound, and one of
            // them is written now. _FB_OldLight still holds the light of the last frame, because the denoiser runs later.
            bool old = !_reset && _diffuse.result != null && !Has(RayEffects.AmbientOcclusion);
            cmd.SetRayTracingIntParam(_rays, s_oldKind, !old ? 0 : Has(RayEffects.PathTracing) ? 2 : 1);
            cmd.SetRayTracingTextureParam(_rays, s_oldLight, old ? _diffuse.result : Texture2D.blackTexture);
            cmd.SetRayTracingTextureParam(_rays, s_oldNormal, _oldNormal);
            cmd.SetRayTracingTextureParam(_rays, s_oldEmission, _oldEmission);
            cmd.SetRayTracingMatrixParam(_rays, s_oldWorldToClip, _oldViewProj);
            Trace(cmd, "Guides");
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
            if (Has(RayEffects.GlobalIllumination))
                Trace(cmd, "GlobalIllumination");
            if (Has(RayEffects.AmbientOcclusion))
                Trace(cmd, "AmbientOcclusion");
            if (Has(RayEffects.Reflections))
                Trace(cmd, "Reflections");

            cmd.SetComputeMatrixParam(_denoise, "_ClipToWorld", clipToWorld);
            cmd.SetComputeMatrixParam(_denoise, "_OldWorldToClip", _oldViewProj);
            cmd.SetComputeVectorParam(_denoise, "_Size", new Vector4(_size.x, _size.y, 1f / _size.x, 1f / _size.y));
            float sine = Mathf.Sqrt(1 - d.sunDir.w * d.sunDir.w);
            cmd.SetComputeVectorParam(_denoise, "_Camera", new Vector4(eye.x, eye.y, eye.z, sine * d.plainViewProj.GetRow(1).magnitude * _size.y));
            if (_amd[0] != null)
                CleanAmd(cmd, d, eye);
            else
            {
                Clean(cmd, d, _shadow);
                Clean(cmd, d, _diffuse);
                Clean(cmd, d, _specular);
            }
            if (Has(RayEffects.Reflections))
            {
                cmd.SetGlobalVector(s_urpReflectionParam, new Vector4(1, MinSmoothness, FullSmoothness, 0));
                cmd.SetGlobalVector(s_urpReflectionParam2, Vector4.zero); // no blur from mip levels
                cmd.SetGlobalVector(s_urpReflectionParam3, Vector4.zero);
            }
            _oldViewProj = d.plainViewProj;
            _oldEye = eye;
            _reset = false;
            (_normal, _oldNormal) = (_oldNormal, _normal);
            (_emission, _oldEmission) = (_oldEmission, _emission);
        }

        void Trace(CommandBuffer cmd, string rays) => cmd.DispatchRays(_rays, rays, (uint)_size.x, (uint)_size.y, 1, _camera);

        void Clean(CommandBuffer cmd, PassData d, Signal s)
        {
            if (s.raw == null)
                return;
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
                (s.moments, s.oldMoments) = (s.oldMoments, s.moments);
                // What the next frame starts from: the first step of the filter, or for shadows the picture before it, which is sharper.
                if (s.sharp)
                    (s.history, _swapA) = (_swapA, s.history);
                else
                    Blur(cmd, s, 0, _swapA, s.history);
                last = s.history;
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
            cmd.SetComputeVectorParam(_denoise, "_Set", set);
            Dispatch(cmd, _finish);
        }

        // AMD's denoiser. Not tested on a Radeon RX 9000 yet.
        const int Slots = 8;
        static IntPtr s_slots; // The render thread reads them later, so they are never freed.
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
            // The first row of our textures is the bottom of the picture, for AMD it is the top. So the picture is upside down for
            // AMD's code, and the projection has to say so.
            Matrix4x4 projection = GL.GetGPUProjectionMatrix(_camera.projectionMatrix, false);
            projection.SetRow(1, -projection.GetRow(1));
            n->projection = projection;
            return (IntPtr)n;
        }

        void Blur(CommandBuffer cmd, Signal s, int step, RenderTexture from, RenderTexture to)
        {
            Bind(cmd, _filter, from, to);
            cmd.SetComputeVectorParam(_denoise, "_Set", new Vector4(1 << step, s.phi, s.mirror ? 1 : 0, s.sharp ? 1 : 0));
            Dispatch(cmd, _filter);
        }

        void Bind(CommandBuffer cmd, int kernel, RenderTexture from, RenderTexture to)
        {
            cmd.SetComputeTextureParam(_denoise, kernel, "_In", from);
            if (to != null)
                cmd.SetComputeTextureParam(_denoise, kernel, "_Out", to);
            cmd.SetComputeTextureParam(_denoise, kernel, "_Normal", _normal);
            cmd.SetComputeTextureParam(_denoise, kernel, "_Emission", _emission);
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
                    ? s_shadowParams(lights.visibleLights[lights.mainLightIndex].light, frameData.Get<UniversalCameraData>(), frameData.Get<UniversalShadowData>()) : null;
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
                // No fading out in the distance: the rays see everything.
                if (d.shadowParams != Vector4.zero)
                    cmd.SetGlobalVector(s_urpShadowParams, new Vector4(d.shadowParams.x, d.shadowParams.y, 0, 0));
            }
            // URP sets this again in every frame.
            if (Has(RayEffects.GlobalIllumination))
                cmd.SetKeyword(s_occlusion, false);
            if (Has(RayEffects.AmbientOcclusion))
            {
                cmd.SetGlobalTexture(s_urpOcclusion, _diffuse.result);
                cmd.SetGlobalVector(s_urpOcclusionParam, new Vector4(1, 0, 0, 0)); // on, and only for indirect light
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
                _compose.SetVector(s_fogParams, new Vector4(RenderSettings.fog ? (int)RenderSettings.fogMode : 0, RenderSettings.fogDensity, RenderSettings.fogStartDistance, RenderSettings.fogEndDistance));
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
            "albedo" => _albedo, "normal" => _oldNormal, "emission" => _oldEmission, "specularAlbedo" => _specularAlbedo,
            "shadow" => _shadow.result, "shadowMoments" => _shadow.oldMoments, "diffuse" => _diffuse.result, "specular" => _specular.result,
            "amdDepth" => _amd[0], "amdMotion" => _amd[1], "amdNormals" => _amd[2], "amdSpecular" => _amd[3], "amdDiffuse" => _amd[4],
            "amdShadowIn" => _shadow.amdIn, "amdDiffuseIn" => _diffuse.amdIn, "amdSpecularIn" => _specular.amdIn,
            "shadowRaw" => _shadow.raw, "diffuseRaw" => _diffuse.raw, "specularRaw" => _specular.raw, _ => null,
        };
    }
}
#endif
