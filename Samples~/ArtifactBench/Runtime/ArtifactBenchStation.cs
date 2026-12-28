using UnityEngine;

namespace FrameBoost.Samples
{
    /// <summary>Its transform is the camera position.</summary>
    [AddComponentMenu("FrameBoost/Samples/Artifact Bench Station")]
    public sealed class ArtifactBenchStation : MonoBehaviour
    {
        public string title = "Station";
        [TextArea(2, 6)] public string lookFor = "";
        public ArtifactBench.CameraMotion defaultMotion = ArtifactBench.CameraMotion.Still;
        [Tooltip("Distance from the camera to the orbit pivot / subject, metres.")]
        public float focusDistance = 10f;

        void OnDrawGizmos()
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(transform.position, 0.3f);
            Gizmos.DrawLine(transform.position, transform.position + transform.forward * focusDistance);
        }
    }
}
