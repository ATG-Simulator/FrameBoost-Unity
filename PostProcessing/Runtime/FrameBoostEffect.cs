// The FrameBoost effect for Post Processing v2. Only compiled when com.unity.postprocessing is installed.
using System;
using UnityEngine.Rendering.PostProcessing;

namespace FrameBoost.PostProcessing
{
    /// <summary>
    /// An on/off switch: FrameBoost runs on every camera that an active volume with this effect reaches. All other values are in
    /// <see cref="FrameBoostRuntime.Settings"/>, the same ones the in-game menu shows. The switching is done in
    /// <see cref="FrameBoostVolumes"/>.
    /// </summary>
    [Serializable]
    [PostProcess(typeof(FrameBoostEffectRenderer), PostProcessEvent.AfterStack, "FrameBoost/FrameBoost", false)]
    public sealed class FrameBoostEffect : PostProcessEffectSettings
    {
        /// <summary>False, so Post Processing v2 blends the effect but never tries to draw it.</summary>
        public override bool IsEnabledAndSupported(PostProcessRenderContext context) => false;
    }

    /// <summary>The PostProcess attribute needs a renderer. This one is never called.</summary>
    public sealed class FrameBoostEffectRenderer : PostProcessEffectRenderer<FrameBoostEffect>
    {
        public override void Render(PostProcessRenderContext context) { }
    }
}
