using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JunkLite.Rendering
{
    public enum PixelateDebugView { None, CharacterMask, LowResOnly }

    [Serializable]
    public sealed class PixelateDebugViewParameter : VolumeParameter<PixelateDebugView>
    {
        public PixelateDebugViewParameter(PixelateDebugView value, bool overrideState = false) : base(value, overrideState) { }
    }

    /// <summary>
    /// Settings for <see cref="PixelateWorldFeature"/>. Off unless a Volume enables it, so each level opts in
    /// and tunes its own look. Read-only config: no runtime state lives here.
    /// </summary>
    [Serializable, VolumeComponentMenu("JunkLite/Pixelate World")]
    [SupportedOnRenderPipeline(typeof(UniversalRenderPipelineAsset))]
    public sealed class PixelateWorldVolume : VolumeComponent, IPostProcessComponent
    {
        [Tooltip("Turns the world pixelation on. Characters (Player/Enemies depth) stay full resolution.")]
        public BoolParameter enabled = new BoolParameter(false);

        [Tooltip("Vertical resolution of the pixel grid. Lower = chunkier. Match it to the characters' on-screen texel size.")]
        public ClampedIntParameter targetHeight = new ClampedIntParameter(360, 120, 1080);

        [Tooltip("0 = average the whole block (smooth light, least shimmer). 1 = block centre only (crisp, more crawl).")]
        public ClampedFloatParameter sharpness = new ClampedFloatParameter(0.35f, 0f, 1f);

        [Tooltip("Brightness bands for the retro posterize. 0 = off.")]
        public ClampedIntParameter colorSteps = new ClampedIntParameter(12, 0, 64);

        [Tooltip("Ordered (Bayer) dither between bands. 0 = hard banding.")]
        public ClampedFloatParameter ditherStrength = new ClampedFloatParameter(0.6f, 0f, 1f);

        [Tooltip("Pixels brighter than this (HDR) skip the posterize so neon and emissives still feed Bloom smoothly.")]
        public MinFloatParameter highlightThreshold = new MinFloatParameter(1f, 0f);

        [Tooltip("Depth-edge pixel outline: darkens silhouettes behind edges, lightens front edges. 0 = off.")]
        public ClampedFloatParameter outlineStrength = new ClampedFloatParameter(0.35f, 0f, 1f);

        [Tooltip("Debug views for tuning.")]
        public PixelateDebugViewParameter debugView = new PixelateDebugViewParameter(PixelateDebugView.None);

        public bool IsActive() => enabled.value && targetHeight.value > 0;
    }
}
