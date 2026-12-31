// Some settings need another setting, or don't work together. All of these rules are in this file.
// The menu, the Inspector and the game ask here. What the PC can do is not checked here, see FrameBoostRuntime.
using UnityEngine;

namespace FrameBoost
{
    public static class FrameBoostRules
    {
        internal const string ReflexNote = "DLSS Frame Generation needs Reflex. On NVIDIA cards the game switches it on.";

        /// <summary>
        /// Returns a text that says why a setting does nothing right now, or null if it works.
        /// field is the name of a field in <see cref="FrameBoostSettings"/>. dlssFrameGeneration is true if DLSS makes the extra frames.
        /// </summary>
        public static string WhyNot(string field, FrameBoostSettings s, bool dlssFrameGeneration = false)
        {
            const string path = "Path tracing does this already.";
            bool bounce = s.pathTracing || s.rayGlobalIllumination;
            if (FrameBoostRuntime.OnWeb && field is nameof(s.rayGlass) or nameof(s.rayFocusedLight) or nameof(s.rayFast))
                return "Not in the browser.";
            switch (field)
            {
                case nameof(s.frameGeneration): return dlssFrameGeneration && s.reflex == ReflexMode.Off ? "Switch Reflex on first." : null;
                // Reflex can't be off here
                case nameof(s.reflex): return dlssFrameGeneration && s.frameGeneration
                    ? "DLSS Frame Generation needs Reflex. Switch Frame Generation off first." : null;
                case nameof(s.frameGenMultiplier): return s.frameGenDynamic ? "Dynamic Multiplier chooses it." : null;
                case nameof(s.frameGenDynamicTargetFps): return !s.frameGenDynamic ? "Needs Dynamic Multiplier." : QualitySettings.vSyncCount > 0
                    ? "VSync is on, so the display sets the target." : null;
                case nameof(s.dlss5): return !s.autoUpscaler && s.upscaler == Upscaler.Off ? "Needs an upscaler." : null;
                case nameof(s.rayShadows):
                case nameof(s.rayGlobalIllumination):
                case nameof(s.rayReflections): return s.pathTracing ? path : null;
                case nameof(s.rayAmbientOcclusion): return s.pathTracing ? path : s.rayGlobalIllumination ? "Bounce light already has it." : null;
                case nameof(s.rayReconstruction): return s.rayFast && bounce ? "Not with Fast rays." : !s.autoUpscaler
                    && s.upscaler != Upscaler.DLSS ? "Needs DLSS as the upscaler." : null;
                case nameof(s.rayRegeneration): return s.rayFast && bounce ? "Not with Fast rays." : null;
                case nameof(s.rayBounces): return bounce || s.rayReflections ? null : "Needs Bounce light, Reflections or Path tracing.";
                case nameof(s.rayCount): return s.rayFast && bounce ? "Not with Fast rays." : bounce || s.rayReflections || s.rayShadows
                    || s.rayAmbientOcclusion ? null : "Needs a ray tracing effect.";
                case nameof(s.rayLimit): return bounce || s.rayReflections || s.rayShadows || s.rayAmbientOcclusion ? null : "Needs a ray tracing effect.";
                case nameof(s.rayFast):
                case nameof(s.raySolidLeaves):
                case nameof(s.rayDistance):
                case nameof(s.rayLength): return bounce ? null : "Needs Bounce light or Path tracing.";
                case nameof(s.rayGlass): return bounce ? null : "Needs Bounce light or Path tracing."; // things behind the glass would be black in the shade
                // without ray traced shadows, the light of the sun would be there twice
                case nameof(s.rayFocusedLight): return !bounce || !s.rayGlass ? "Needs Glass." : s.pathTracing || s.rayShadows ? null
                    : "Needs Shadows or Path tracing.";
                case nameof(s.rayFocusedLightRays): return WhyNot(nameof(s.rayFocusedLight), s) ?? (s.rayFocusedLight ? null : "Needs Focused light.");
                case nameof(s.rayKnownLight): return s.pathTracing ? null : "Needs Path tracing.";
                case nameof(s.raySunSize): return s.pathTracing || s.rayShadows ? null : "Needs Shadows or Path tracing.";
                case nameof(s.rayOcclusionRadius): return WhyNot(nameof(s.rayAmbientOcclusion), s) ?? (s.rayAmbientOcclusion ? null
                    : "Needs Ambient occlusion.");
                case nameof(s.rayMinSmoothness): return s.pathTracing ? "Path tracing does all reflections." : s.rayReflections ? null : "Needs Reflections.";
                default: return null;
            }
        }

        // on, and nothing is in the way
        internal static bool Runs(bool on, string field, FrameBoostSettings s, bool dlssFrameGeneration = false) => on
            && WhyNot(field, s, dlssFrameGeneration) == null;

        // Returns true if it had to turn Reflex on for DLSS Frame Generation.
        internal static bool MakeValid(FrameBoostSettings s, bool dlssFrameGeneration)
        {
            s.frameGenMultiplier = Mathf.Clamp(s.frameGenMultiplier, 2, 6);
            s.fsrSharpness = Mathf.Clamp01(s.fsrSharpness);
            s.frameLimitFps = Mathf.Max(0f, s.frameLimitFps);
            s.rayCount = Mathf.Clamp(s.rayCount, 1, 8);
            s.rayLimit = Mathf.Max(0f, s.rayLimit);
            s.rayDistance = Mathf.Max(0f, s.rayDistance);
            s.rayLength = Mathf.Max(0f, s.rayLength);
            s.rayMinSmoothness = Mathf.Clamp01(s.rayMinSmoothness);
            s.rayFocusedLightRays = Mathf.Clamp(s.rayFocusedLightRays, 128, 1024);
            if (!s.frameGeneration || WhyNot(nameof(s.frameGeneration), s, dlssFrameGeneration) == null)
                return false;
            s.reflex = ReflexMode.On;
            return true;
        }
    }
}
