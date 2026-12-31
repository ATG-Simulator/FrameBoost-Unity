// Turns ray tracing effects off (or on) in one part of the picture.
using System.Collections.Generic;
using UnityEngine;

#pragma warning disable UAL0010, UAL0013 // the masks remove themselves from the list

namespace FrameBoost
{
    /// <summary>You can use several masks. Where they overlap, they add up.</summary>
    [AddComponentMenu("Rendering/FrameBoost Mask")]
    public sealed class FrameBoostMask : MonoBehaviour
    {
        public enum Where { Volume, ThisObject, Layers, Tag }

        [Tooltip("Volume: everything inside a closed mesh. This Object: this object and its children. Layers, Tag: all objects that have them.")] public Where where;
        [Tooltip("Any closed mesh. Empty = Unity's cube. The Transform moves, turns and scales it.")] public Mesh mesh;
        public LayerMask layers;
        [Tooltip("Objects with this tag and their children. New ones are found within a second.")] public string objectTag = "Untagged";
        [Tooltip("Off: the ticked effects are off inside. On: they are only on inside.")] public bool onlyInside;
        [Range(0, 1)] public float strength = 1f;
        [Tooltip("In meters, measured inwards. 0 = a hard edge.")] [Min(0)] public float softEdge;

        [Header("Switch off")]
        [Tooltip("URP's own shadow map takes over.")] public bool shadows;
        [Tooltip("The ambient light of the sky takes over. Lightmaps don't come back.")] public bool bounceLight;
        public bool ambientOcclusion;
        [Tooltip("URP's reflection probes take over.")] public bool reflections;
        [Tooltip("URP's own picture takes over.")] public bool pathTracing;
        [Tooltip("Shows the rays as they are. Only counts with FrameBoost's own noise filter.")] public bool noiseFilter;
        public bool dlss5;

        internal static readonly List<FrameBoostMask> Active = new List<FrameBoostMask>();
        internal static Mesh Cube => Resources.GetBuiltinResource<Mesh>("Cube.fbx");

        void OnEnable() => Active.Add(this);
        void OnDisable() => Active.Remove(this);

#if UNITY_EDITOR
        void OnDrawGizmos() => Lines(0.35f);
        void OnDrawGizmosSelected() => Lines(1f);

        void Lines(float alpha)
        {
            if (where != Where.Volume || !enabled)
                return;
            Gizmos.color = new Color(1f, 0.6f, 0.1f, alpha);
            Gizmos.matrix = transform.localToWorldMatrix;
            if (mesh == null)
                Gizmos.DrawWireCube(Vector3.zero, Vector3.one);
            else
                Gizmos.DrawWireMesh(mesh);
        }
#endif
    }
}
