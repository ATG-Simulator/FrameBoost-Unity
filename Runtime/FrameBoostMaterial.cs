using System.Globalization;
using UnityEngine;

namespace FrameBoost
{
    /// <summary>
    /// Translucency and subsurface scattering for ray tracing and path tracing.
    /// Translucency is for thin things like leaves, cloth and paper, scattering for solid ones like skin, wax and marble.
    /// Works with every opaque URP material. Also available in the material's Inspector.
    /// </summary>
    public struct FrameBoostMaterial
    {
        public const string Tag = "FrameBoostInside";

        /// <summary>0 to 1: how much light passes through to the other side.</summary>
        public float translucency;
        /// <summary>Tint of that light, multiplied with the Base Map.</summary>
        public Color translucencyColor;
        /// <summary>How far light travels inside, in millimeters. 0 = off. Same values as in HDRP's Diffusion Profiles.</summary>
        public float scatteringDistance;
        /// <summary>Fraction of that distance for red, green and blue, 0 to 1. In skin, red travels farthest.</summary>
        public Color scatteringColor;

        /// <summary>Everything off.</summary>
        public static FrameBoostMaterial None => new() { translucencyColor = Color.white, scatteringColor = new Color(0.757f, 0.325f, 0.202f) };

        public static FrameBoostMaterial Of(Material material) => Parse(material.GetTag(Tag, false, ""));

        /// <summary>Writes the values to the material.</summary>
        public void ApplyTo(Material material)
        {
            string s = "";
            if (translucency > 0 || scatteringDistance > 0)
                foreach (float f in new[] { Mathf.Clamp01(translucency), translucencyColor.r, translucencyColor.g, translucencyColor.b,
                    Mathf.Max(0, scatteringDistance), scatteringColor.r, scatteringColor.g, scatteringColor.b })
                    s += (s == "" ? "" : " ") + f.ToString("R", CultureInfo.InvariantCulture);
            material.SetOverrideTag(Tag, s);
        }

        internal static FrameBoostMaterial Parse(string tag)
        {
            FrameBoostMaterial m = None;
            string[] parts = tag.Split(' ');
            var f = new float[8];
            if (parts.Length != f.Length)
                return m;
            for (int i = 0; i < f.Length; i++)
                if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out f[i]) || !(f[i] >= 0) || float.IsInfinity(f[i]))
                    return m;
            return new FrameBoostMaterial { translucency = Mathf.Min(f[0], 1), translucencyColor = new Color(f[1], f[2], f[3]),
                scatteringDistance = f[4], scatteringColor = new Color(f[5], f[6], f[7]) };
        }
    }
}
