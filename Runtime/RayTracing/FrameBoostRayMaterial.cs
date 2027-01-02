#if UNITY_STANDALONE_WIN || UNITY_EDITOR || UNITY_WEBGL
// Converts materials for the hit shader. The converted copy is called a "twin".
// For URP's Lit the values are copied. Any other shader is rendered onto a quad, and the twin uses the resulting textures.
// Lit shaders render their G-buffer pass, which has everything. The fallback is the Meta pass, which only has color and emission.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace FrameBoost
{
    sealed class Twin : IDisposable
    {
        const int MinSize = 256, MaxSize = 1024, EmissionSize = 256;
        const int ManySurfaces = 64; // above this many materials, some of the textures get half the size to save memory

        // Camera-dependent features that would end up in the baked textures.
        // FrameBoostRayTracingBuild.cs keeps the matching variants in builds.
        internal static readonly string[] CameraKeywords =
        {
            "_GBUFFER_NORMALS_OCT", "_DBUFFER_MRT1", "_DBUFFER_MRT2", "_DBUFFER_MRT3", "_SCREEN_SPACE_REFLECTION", "_SCREEN_SPACE_IRRADIANCE",
                "_RENDER_PASS_ENABLED", "_WRITE_RENDERING_LAYERS",
            "_MAIN_LIGHT_SHADOWS_SCREEN", "_SHADOWS_SOFT", "_SHADOWS_SOFT_LOW", "_SHADOWS_SOFT_MEDIUM", "_SHADOWS_SOFT_HIGH", "LIGHTMAP_ON",
                "DYNAMICLIGHTMAP_ON", "DIRLIGHTMAP_COMBINED", "LIGHTMAP_SHADOW_MIXING",
            "SHADOWS_SHADOWMASK", "LOD_FADE_CROSSFADE", "INSTANCING_ON", "DOTS_INSTANCING_ON", "DEBUG_DISPLAY", "_FOVEATED_RENDERING_NON_UNIFORM_RASTER",
        };
        internal static readonly ShaderTagId LightMode = new("LightMode");
        // True for shaders that can be read directly. Autodesk Interactive is a Shader Graph, so it doesn't count.
        // FrameBoost/Material uses URP's passes and property names.
        internal static bool IsUrps(Shader s) => s.name.StartsWith("FrameBoost/Material") || s.name.StartsWith("Universal Render Pipeline/")
            && !s.name.StartsWith("Universal Render Pipeline/Autodesk Interactive");
        internal const string SurfacePass = "UniversalGBuffer";

        public Material material;
        public bool glass, focuses, coat;
        // light inside, same indices as in FrameBoostRayPrograms.hlsl, 0 = off
        public Vector4 through, scatter;
        public int number;
        string _inside = "";
        // average brightness of the emission
        public float glow;
        float _mapGlow;
        Texture _glowMap;
        RenderTexture _color, _emission, _surface, _normal;
        int _crc;
        static int s_surfaces;

        static Mesh s_square;
        static MaterialPropertyBlock s_props;
        static readonly int[] s_scratch = { Shader.PropertyToID("_FB_Scratch0"), Shader.PropertyToID("_FB_Scratch1"),
            Shader.PropertyToID("_FB_Scratch2"), Shader.PropertyToID("_FB_Scratch3") };
        static readonly int s_baseMap = Shader.PropertyToID("_BaseMap"), s_baseColor = Shader.PropertyToID("_BaseColor"),
            s_emissionMap = Shader.PropertyToID("_EmissionMap"), s_emissionColor = Shader.PropertyToID("_EmissionColor");
        static readonly int s_maps = Shader.PropertyToID("_FB_Maps"), s_kind = Shader.PropertyToID("_FB_Kind"), s_cutoff = Shader.PropertyToID("_Cutoff");
        static readonly int s_vertexControl = Shader.PropertyToID("unity_MetaVertexControl"),
            s_fragmentControl = Shader.PropertyToID("unity_MetaFragmentControl"), s_boost = Shader.PropertyToID("unity_OneOverOutputBoost");
        static readonly int s_maximum = Shader.PropertyToID("unity_MaxOutputValue"), s_linear = Shader.PropertyToID("unity_UseLinearSpace");
        static readonly int s_metallicMap = Shader.PropertyToID("_MetallicGlossMap"), s_bumpMap = Shader.PropertyToID("_BumpMap"),
            s_more = Shader.PropertyToID("_FB_More");

        public void Dispose()
        {
            Object.Destroy(material);
            Release(ref _color);
            Release(ref _emission);
            ReleaseSurface();
        }

        void ReleaseSurface()
        {
            if (_surface != null)
                s_surfaces--;
            Release(ref _surface);
            Release(ref _normal);
        }

        static void Release(ref RenderTexture rt)
        {
            if (rt == null)
                return;
            rt.Release();
            Object.Destroy(rt);
            rt = null;
        }

        public void FindInside(string tag)
        {
            if (tag == _inside)
                return;
            _inside = tag;
            FrameBoostMaterial f = FrameBoostMaterial.Parse(tag);
            Color t = f.translucencyColor.linear * f.translucency, s = f.scatteringColor * (f.scatteringDistance * 0.001f);
            through = new Vector4(t.r, t.g, t.b, f.translucency);
            scatter = new Vector4(s.r, s.g, s.b);
        }

        // The textures are on the GPU, so the readback arrives a few frames later.
        public void FindGlow(bool unlit)
        {
            Color c = material.GetColor(unlit ? s_baseColor : s_emissionColor);
            Texture map = unlit ? material.GetTexture(s_baseMap) : material.GetVector(s_maps).z > 0 ? material.GetTexture(s_emissionMap) : null;
            glow = Brightness(c);
            if (map == null || map == Texture2D.whiteTexture || glow <= 0)
                return;
            if (map != _glowMap)
            {
                _glowMap = map;
                _mapGlow = 0;
                RenderTexture small = RenderTexture.GetTemporary(new RenderTextureDescriptor(64, 64, GraphicsFormat.R16G16B16A16_SFloat,
                    0) { useMipMap = true, autoGenerateMips = false });
                using var cmd = new CommandBuffer { name = "FrameBoost glow" };
                cmd.Blit(map, small);
                cmd.GenerateMips(small);
                cmd.RequestAsyncReadback(small, 6, TextureFormat.RGBAFloat, r => _mapGlow = r.hasError ? 1 : Brightness(r.GetData<Color>()[0]));
                Graphics.ExecuteCommandBuffer(cmd);
                RenderTexture.ReleaseTemporary(small);
            }
            glow *= _mapGlow;
        }

        static float Brightness(Color c) => Mathf.Max(0, 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b);

        static int s_firstFrame = -1;

        public void Draw(Material m, bool unlit)
        {
            // Unity skips the draw if a buffer of URP's lighting is missing (urp_ZBins). In the first frame, URP sets them after this.
            if (s_firstFrame < 0)
                s_firstFrame = Time.frameCount;
            if (Time.frameCount == s_firstFrame)
                return;
            // builds only have these passes if the renderer feature is present
            bool built = FrameBoostRayTracingFeature.InBuild;
            int surface = unlit || !built || IsUrps(m.shader) ? -1 : Pass(m, SurfacePass);
            int pass = unlit ? Pass(m, "UniversalForward", "UniversalForwardOnly", "SRPDefaultUnlit", "") : surface >= 0 ? surface : built
                ? m.FindPass("Meta") : -1;
            if (pass < 0)
                return;
            int crc = m.ComputeCRC();
            if (_color == null || crc != _crc)
            {
                _crc = crc;
                _glowMap = null;
                int size = 0;
                foreach (int id in m.GetTexturePropertyNameIDs())
                    if (m.GetTexture(id) is Texture2D t && t != null)
                        size = Mathf.Max(size, Mathf.Max(t.width, t.height));
                // No texture means a procedural pattern of unknown detail, so use the full size.
                size = size == 0 ? MaxSize : Mathf.Clamp(Mathf.NextPowerOfTwo(size), MinSize, MaxSize);
                Make(ref _color, size, unlit ? GraphicsFormat.R16G16B16A16_SFloat : GraphicsFormat.R8G8B8A8_SRGB);
                Draw(m, pass, new Vector4(1, 0), _color);
                if (!unlit)
                {
                    Make(ref _emission, EmissionSize, GraphicsFormat.R16G16B16A16_SFloat);
                    Draw(m, pass, new Vector4(0, 1), surface >= 0 ? null : _emission, null, null, surface >= 0 ? _emission : null);
                }
                if (surface < 0)
                    ReleaseSurface();
                else
                {
                    if (_surface == null)
                        s_surfaces++;
                    size = s_surfaces > ManySurfaces ? Mathf.Max(size / 2, MinSize) : size;
                    Make(ref _surface, size, GraphicsFormat.R8G8B8A8_UNorm);
                    Make(ref _normal, size, SystemInfo.IsFormatSupported(GraphicsFormat.R8G8B8A8_SNorm, GraphicsFormatUsage.Render)
                        ? GraphicsFormat.R8G8B8A8_SNorm : GraphicsFormat.R16G16B16A16_SFloat); // browsers can't render to SNorm
                    Draw(m, pass, Vector4.zero, null, _surface, _normal);
                }
            }
            material.SetTexture(s_baseMap, _color);
            material.SetTextureScale(s_baseMap, Vector2.one);
            material.SetTextureOffset(s_baseMap, Vector2.zero);
            material.SetFloat(s_cutoff, 0.5f);
            Vector4 kind = material.GetVector(s_kind), maps = material.GetVector(s_maps);
            // These textures already have the opacity multiplied in, the ones from Meta passes don't.
            float alpha = !unlit && kind.z > 0 ? material.GetColor(s_baseColor).a : 1;
            if (unlit && kind.z is 1 or 2)
                kind.z += 3;
            material.SetVector(s_kind, kind);
            material.SetColor(s_baseColor, new Color(1, 1, 1, alpha));
            maps.w = -1;
            if (!unlit)
            {
                material.SetTexture(s_emissionMap, _emission);
                material.SetColor(s_emissionColor, Color.white);
                maps.z = 1;
            }
            if (surface >= 0)
            {
                material.SetTexture(s_metallicMap, _surface);
                material.SetTexture(s_bumpMap, _normal);
                maps.x = maps.y = 2;
                Vector4 more = material.GetVector(s_more);
                more.x = 0;
                material.SetVector(s_more, more);
            }
            material.DisableKeyword("FB_DETAIL"); // already baked in
            material.SetVector(s_maps, maps);
        }

        static int Pass(Material m, params string[] modes)
        {
            for (int i = 0; i < m.passCount; i++)
                if (Array.IndexOf(modes, m.shader.FindPassTagValue(i, LightMode).name) >= 0)
                    return i;
            return -1;
        }

        static void Make(ref RenderTexture rt, int size, GraphicsFormat format)
        {
            if (rt != null && rt.width != size)
                Release(ref rt);
            if (rt == null)
                rt = new RenderTexture(size, size, 0, format) { name = "FrameBoost ray material", wrapMode = TextureWrapMode.Repeat,
                    useMipMap = true, autoGenerateMips = false, hideFlags = HideFlags.HideAndDontSave };
        }

        // A G-buffer pass always writes four targets: albedo, metallic + occlusion, normal + smoothness, lighting.
        // Unused ones go to a dummy texture. Pixels that stay empty are holes, hence the clear alpha of 1 for the color.
        static readonly Color[] s_empty = { new(0, 0, 0, 1), new(0.04f, 0, 0, 1), new(0, 0, -1, 0), Color.clear };

        static void Draw(Material m, int pass, Vector4 what, RenderTexture color, RenderTexture surface = null, RenderTexture normal = null,
            RenderTexture light = null)
        {
            bool gbuffer = m.shader.FindPassTagValue(pass, LightMode).name == SurfacePass;
            if (s_square == null)
            {
                s_square = new Mesh { name = "FrameBoost square", hideFlags = HideFlags.HideAndDontSave };
                s_square.SetVertices(new Vector3[] { new(-1, -1), new(-1, 1), new(1, 1), new(1, -1) });
                var uv = new Vector2[] { new(0, 0), new(0, 1), new(1, 1), new(1, 0) };
                for (int i = 0; i < 4; i++)
                    s_square.SetUVs(i, uv);
                s_square.SetNormals(new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back });
                s_square.SetTangents(new Vector4[] { new(1, 0, 0, -1), new(1, 0, 0, -1), new(1, 0, 0, -1), new(1, 0, 0, -1) });
                s_square.SetColors(new[] { Color.white, Color.white, Color.white, Color.white });
                s_square.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
                s_props = new MaterialPropertyBlock();
                s_props.SetVector(s_vertexControl, Vector4.zero);
                s_props.SetFloat(s_boost, 1);
                s_props.SetFloat(s_maximum, 1);
                s_props.SetFloat(s_linear, QualitySettings.activeColorSpace == ColorSpace.Linear ? 1 : 0);
                // The lighting target also contains ambient light. Only the emission is needed, so turn ambient off.
                // In browsers, unity_SHAr only stays 0 if the two lightmap vectors are set as well.
                foreach (string sh in new[] { "unity_SHAr", "unity_SHAg", "unity_SHAb", "unity_SHBr", "unity_SHBg", "unity_SHBb", "unity_SHC",
                    "unity_LightmapST", "unity_DynamicLightmapST", "_GlossyEnvironmentColor", "unity_SpecCube0_HDR", "_GlossyEnvironmentCubeMap_HDR" })
                    s_props.SetVector(sh, Vector4.zero);
                s_props.SetTexture("unity_SpecCube0", CoreUtils.blackCubeTexture);
                s_props.SetTexture("_GlossyEnvironmentCubeMap", CoreUtils.blackCubeTexture);
            }
            s_props.SetVector(s_fragmentControl, what);
            // camera right on top of the quad, so there's no fog
            var projection = new Matrix4x4 { m00 = 1, m11 = 1, m23 = -1, m33 = 1 };
            using var cmd = new CommandBuffer { name = "FrameBoost ray material" };
            var on = new List<string>();
            RenderTexture any = color != null ? color : surface != null ? surface : light;
            if (gbuffer)
            {
                RenderTargetIdentifier Target(RenderTexture rt, int i)
                {
                    if (rt != null)
                        return rt;
                    cmd.GetTemporaryRT(s_scratch[i], any.width, any.height, 0, FilterMode.Point, GraphicsFormat.R8G8B8A8_UNorm);
                    return s_scratch[i];
                }
                cmd.SetRenderTarget(new[] { Target(color, 0), Target(surface, 1), Target(normal, 2), Target(light, 3) }, any);
                cmd.ClearRenderTarget(RTClearFlags.Color, s_empty);
                foreach (string keyword in CameraKeywords)
                    if (Shader.IsKeywordEnabled(keyword))
                    {
                        on.Add(keyword);
                        cmd.DisableShaderKeyword(keyword);
                    }
            }
            else
            {
                cmd.SetRenderTarget(any);
                cmd.ClearRenderTarget(false, true, Color.clear);
            }
            cmd.SetViewProjectionMatrices(Matrix4x4.identity, projection);
#if UNITY_EDITOR
            UnityEditor.ShaderUtil.SetAsyncCompilation(cmd, false); // otherwise this can bake Unity's "still compiling" shader
#endif
            // far away from the scene, out of reach of any light probe
            cmd.DrawMesh(s_square, Matrix4x4.Translate(light != null ? Vector3.forward * 1e5f : Vector3.zero), m, 0, pass, s_props);
            foreach (string keyword in on)
                cmd.EnableShaderKeyword(keyword);
            foreach (RenderTexture rt in new[] { color, surface, normal, light })
                if (rt != null)
                    cmd.GenerateMips(rt);
            Graphics.ExecuteCommandBuffer(cmd);
        }
    }
}
#endif
