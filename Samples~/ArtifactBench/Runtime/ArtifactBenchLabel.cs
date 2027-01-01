using UnityEngine;

namespace FrameBoost.Samples
{
    /// <summary>
    /// Dynamic fonts replace their texture when they need new letters. The labels use their own material, so it has to be updated.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(TextMesh))]
    [AddComponentMenu("FrameBoost/Samples/Artifact Bench Label")]
    public sealed class ArtifactBenchLabel : MonoBehaviour
    {
        void OnEnable()
        {
            Font.textureRebuilt += OnRebuilt;
            Bind();
        }

        void OnDisable() => Font.textureRebuilt -= OnRebuilt;

        void OnRebuilt(Font f)
        {
            if (f == GetComponent<TextMesh>().font) Bind();
        }

        void Bind()
        {
            Font font = GetComponent<TextMesh>().font;
            Material m = GetComponent<MeshRenderer>().sharedMaterial;
            if (font != null && m != null && m.mainTexture != font.material.mainTexture)
                m.mainTexture = font.material.mainTexture;
        }
    }
}
