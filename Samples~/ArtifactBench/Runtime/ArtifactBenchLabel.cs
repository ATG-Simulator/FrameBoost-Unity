using UnityEngine;

namespace FrameBoost.Samples
{
    // The font creates a new texture when it needs more glyphs, so the material has to be updated.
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
