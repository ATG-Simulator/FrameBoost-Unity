#if UNITY_WEBGL || UNITY_EDITOR
// On the web, rays run in a compute shader. These functions have the same names as Unity's ray tracing API,
// so FrameBoostRayTracing.cs works with both.
using UnityEngine;
using UnityEngine.Rendering;

namespace FrameBoost
{
    sealed class FrameBoostSoftRays
    {
        public readonly ComputeShader shader;
        public readonly int[] kernels;
        public RenderTexture diffuseBefore, specularBefore;

        public LocalKeywordSpace keywordSpace => shader.keywordSpace;

        // WebGPU limits. Desktop cards are fine, but some phones support less.
        internal static bool Supported => FrameBoostRuntime.OnWeb && SystemInfo.supportsComputeShaders
            && SystemInfo.supportedRandomWriteTargetCount >= 5 && SystemInfo.maxComputeBufferInputsCompute >= 6;

        public FrameBoostSoftRays(ComputeShader shader)
        {
            this.shader = shader;
            kernels = System.Array.ConvertAll(new[] { "Guides", "Shadows", "AmbientOcclusion", "GlobalIllumination", "Reflections", "PathTracing" },
                k => shader.FindKernel("Soft" + k));
        }
    }

    static class SoftRayCommands
    {
        static readonly int s_diffuse = Shader.PropertyToID("_FB_Diffuse"), s_specular = Shader.PropertyToID("_FB_Specular"),
            s_diffuseBefore = Shader.PropertyToID("_FB_DiffuseBefore"), s_specularBefore = Shader.PropertyToID("_FB_SpecularBefore");

        public static void SetRayTracingShaderPass(this CommandBuffer cmd, FrameBoostSoftRays r, string pass) { }
        public static void SetRayTracingIntParam(this CommandBuffer cmd, FrameBoostSoftRays r, int id, int v) => cmd.SetComputeIntParam(r.shader, id, v);
        public static void SetRayTracingIntParam(this CommandBuffer cmd, FrameBoostSoftRays r, string id, int v) => cmd.SetComputeIntParam(r.shader, id, v);
        public static void SetRayTracingFloatParam(this CommandBuffer cmd, FrameBoostSoftRays r, int id, float v) => cmd.SetComputeFloatParam(r.shader, id, v);
        public static void SetRayTracingFloatParam(this CommandBuffer cmd, FrameBoostSoftRays r, string id, float v) => cmd.SetComputeFloatParam(r.shader, id, v);
        public static void SetRayTracingVectorParam(this CommandBuffer cmd, FrameBoostSoftRays r, int id, Vector4 v) => cmd.SetComputeVectorParam(r.shader, id, v);
        public static void SetRayTracingVectorParam(this CommandBuffer cmd, FrameBoostSoftRays r, string id, Vector4 v) => cmd.SetComputeVectorParam(r.shader, id, v);
        public static void SetRayTracingVectorArrayParam(this CommandBuffer cmd, FrameBoostSoftRays r, string id, Vector4[] v) => cmd.SetComputeVectorArrayParam(r.shader, id, v);
        public static void SetRayTracingMatrixParam(this CommandBuffer cmd, FrameBoostSoftRays r, int id, Matrix4x4 v) => cmd.SetComputeMatrixParam(r.shader, id, v);
        public static void SetRayTracingMatrixParam(this CommandBuffer cmd, FrameBoostSoftRays r, string id, Matrix4x4 v) => cmd.SetComputeMatrixParam(r.shader, id, v);

        public static void SetRayTracingBufferParam(this CommandBuffer cmd, FrameBoostSoftRays r, int id, GraphicsBuffer v)
        {
            foreach (int k in r.kernels)
                cmd.SetComputeBufferParam(r.shader, k, id, v);
        }

        public static void SetRayTracingTextureParam(this CommandBuffer cmd, FrameBoostSoftRays r, string id, RenderTargetIdentifier v) =>
            cmd.SetRayTracingTextureParam(r, Shader.PropertyToID(id), v);

        public static void SetRayTracingTextureParam(this CommandBuffer cmd, FrameBoostSoftRays r, int id, RenderTargetIdentifier v)
        {
            foreach (int k in r.kernels)
                cmd.SetComputeTextureParam(r.shader, k, id, v);
            // With several rays per pixel the shader accumulates. WebGPU can't read and write the same texture, so it reads a copy.
            int before = id == s_diffuse ? s_diffuseBefore : id == s_specular ? s_specularBefore : 0;
            if (before == 0)
                return;
            RenderTexture copy = before == s_diffuseBefore ? r.diffuseBefore : r.specularBefore;
            cmd.CopyTexture(v, copy);
            cmd.SetRayTracingTextureParam(r, before, copy);
        }

        public static void SetKeyword(this CommandBuffer cmd, FrameBoostSoftRays r, LocalKeyword k, bool on)
        {
            if (k.isValid) // the shader for the web has fewer keywords
                cmd.SetKeyword(r.shader, k, on);
        }

        public static void SetRayTracingAccelerationStructure(this CommandBuffer cmd, FrameBoostSoftRays r, int id, FrameBoostSoftScene scene) => scene.Bind(cmd, r);
        public static void BuildRayTracingAccelerationStructure(this CommandBuffer cmd, FrameBoostSoftScene scene) => scene.Build(cmd);

        public static void DispatchRays(this CommandBuffer cmd, FrameBoostSoftRays r, string name, uint width, uint height, uint depth, Camera camera) =>
            cmd.DispatchCompute(r.shader, r.shader.FindKernel("Soft" + name), ((int)width + 7) / 8, ((int)height + 7) / 8, 1);
    }
}
#endif
