using System;
using UnityEngine.Rendering.PostProcessing;

namespace FrameBoost.PostProcessing
{
    /// <summary>
    /// On/off switch for Post Processing v2 volumes. FrameBoost runs on every camera that an active volume with this effect reaches.
    /// All other settings are in <see cref="FrameBoostRuntime.Settings"/>.
    /// </summary>
    [Serializable]
    [PostProcess(typeof(FrameBoostEffectRenderer), PostProcessEvent.AfterStack, "FrameBoost/FrameBoost", false)]
    public sealed class FrameBoostEffect : PostProcessEffectSettings
    {
        /// <summary>False, so that Post Processing v2 blends this effect but doesn't render it.</summary>
        public override bool IsEnabledAndSupported(PostProcessRenderContext context) => false;
    }

    /// <summary>Required by the PostProcess attribute, never called.</summary>
    public sealed class FrameBoostEffectRenderer : PostProcessEffectRenderer<FrameBoostEffect>
    {
        public override void Render(PostProcessRenderContext context) { }
    }
}
