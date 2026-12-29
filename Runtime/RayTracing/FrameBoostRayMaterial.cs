#if UNITY_STANDALONE_WIN || UNITY_EDITOR
// The copy of a material that the rays use (its "twin"). Only a shader itself knows how it computes its colours, so shaders that are not
// URP's own draw them once onto a square with the texture coordinates 0 to 1. They do that in the "Meta" pass, like for Unity's lightmapper.
// Unlit shaders draw their normal pass.
using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace FrameBoost
{
    sealed class Twin : IDisposable
    {
        const int MinSize = 256, MaxSize = 1024, EmissionSize = 256;

        public Material material;
        RenderTexture _color, _emission;
        int _crc;

        static Mesh s_square;
        static MaterialPropertyBlock s_props;
        static readonly int s_baseMap = Shader.PropertyToID("_BaseMap"), s_baseColor = Shader.PropertyToID("_BaseColor"), s_emissionMap = Shader.PropertyToID("_EmissionMap"), s_emissionColor = Shader.PropertyToID("_EmissionColor");
        static readonly int s_maps = Shader.PropertyToID("_FB_Maps"), s_kind = Shader.PropertyToID("_FB_Kind"), s_cutoff = Shader.PropertyToID("_Cutoff");
        static readonly int s_vertexControl = Shader.PropertyToID("unity_MetaVertexControl"), s_fragmentControl = Shader.PropertyToID("unity_MetaFragmentControl"), s_boost = Shader.PropertyToID("unity_OneOverOutputBoost");
        static readonly int s_maximum = Shader.PropertyToID("unity_MaxOutputValue"), s_linear = Shader.PropertyToID("unity_UseLinearSpace");
        static readonly ShaderTagId s_lightMode = new("LightMode");

        public void Dispose()
        {
            Object.Destroy(material);
            Release(ref _color);
            Release(ref _emission);
        }

        static void Release(ref RenderTexture rt)
        {
            if (rt == null)
                return;
            rt.Release();
            Object.Destroy(rt);
            rt = null;
        }

        public void Draw(Material m, bool unlit)
        {
            // Builds have the Meta pass only with the renderer feature.
            int pass = unlit ? ForwardPass(m) : FrameBoostRayTracingFeature.InBuild ? m.FindPass("Meta") : -1;
            if (pass < 0)
                return;
            int crc = m.ComputeCRC();
            if (_color == null || crc != _crc)
            {
                _crc = crc;
                int size = 0;
                foreach (int id in m.GetTexturePropertyNameIDs())
                    if (m.GetTexture(id) is Texture2D t && t != null)
                        size = Mathf.Max(size, Mathf.Max(t.width, t.height));
                // Without any texture the shader calculates a pattern, and we can't know how fine it is.
                Draw(ref _color, m, pass, size == 0 ? MaxSize : Mathf.Clamp(Mathf.NextPowerOfTwo(size), MinSize, MaxSize), unlit ? GraphicsFormat.R16G16B16A16_SFloat : GraphicsFormat.R8G8B8A8_SRGB, new Vector4(1, 0));
                if (!unlit)
                    Draw(ref _emission, m, pass, EmissionSize, GraphicsFormat.R16G16B16A16_SFloat, new Vector4(0, 1));
            }
            material.SetTexture(s_baseMap, _color);
            material.SetTextureScale(s_baseMap, Vector2.one);
            material.SetTextureOffset(s_baseMap, Vector2.zero);
            material.SetFloat(s_cutoff, 0.5f);
            Vector4 kind = material.GetVector(s_kind), maps = material.GetVector(s_maps);
            // The pictures of see-through shaders already have the colour multiplied with the opacity. Meta passes know no opacity.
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
            material.SetVector(s_maps, maps);
        }

        static int ForwardPass(Material m)
        {
            for (int i = 0; i < m.passCount; i++)
                if (m.shader.FindPassTagValue(i, s_lightMode).name is "UniversalForward" or "UniversalForwardOnly" or "SRPDefaultUnlit" or "")
                    return i;
            return -1;
        }

        static void Draw(ref RenderTexture to, Material m, int pass, int size, GraphicsFormat format, Vector4 what)
        {
            if (to != null && to.width != size)
                Release(ref to);
            if (to == null)
                to = new RenderTexture(size, size, 0, format) { name = "FrameBoost ray material", wrapMode = TextureWrapMode.Repeat, useMipMap = true, autoGenerateMips = false, hideFlags = HideFlags.HideAndDontSave };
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
            }
            s_props.SetVector(s_fragmentControl, what);
            // x and y as they are, and the depth of the near plane, where there is no fog.
            var projection = new Matrix4x4 { m00 = 1, m11 = 1, m23 = -1, m33 = 1 };
            using var cmd = new CommandBuffer { name = "FrameBoost ray material" };
            cmd.SetRenderTarget(to);
            cmd.ClearRenderTarget(false, true, Color.clear);
            cmd.SetViewProjectionMatrices(Matrix4x4.identity, projection);
#if UNITY_EDITOR
            UnityEditor.ShaderUtil.SetAsyncCompilation(cmd, false); // or the first picture is the "still compiling" one
#endif
            cmd.DrawMesh(s_square, Matrix4x4.identity, m, 0, pass, s_props);
            cmd.GenerateMips(to);
            Graphics.ExecuteCommandBuffer(cmd);
        }
    }
}
#endif
