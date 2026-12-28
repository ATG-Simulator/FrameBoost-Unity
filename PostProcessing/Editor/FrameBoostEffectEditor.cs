// Inspector of the FrameBoost volume effect, and the Post Processing items in Tools > FrameBoost.
using UnityEditor;
using UnityEditor.Rendering.PostProcessing;
using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

namespace FrameBoost.PostProcessing
{
    [PostProcessEditor(typeof(FrameBoostEffect))]
    public sealed class FrameBoostEffectEditor : PostProcessEffectEditor<FrameBoostEffect>
    {
        public override void OnInspectorGUI()
        {
            EditorGUILayout.HelpBox("While this effect is on in an active volume, FrameBoost runs on the cameras the volume reaches. The effect " +
                                    "is only that switch and draws nothing. FrameBoost's values (upscaler, quality, frame generation, DLSS 5, ...) " +
                                    "are one set of saved settings (PlayerPrefs \"FrameBoost.Settings\"), edited in Play mode and in players by the " +
                                    "FrameBoost menu (Shift+F10) and the Post Processing panel (Shift+F11), or by code (FrameBoostRuntime.Settings).",
                                    MessageType.None);
            CameraCheck();
        }

        // A FrameBoost Camera placed by hand also runs without the effect, so offer to remove it.
        static void CameraCheck()
        {
            Camera cam = Camera.main;
            if (cam == null)
                return;
            if (cam.GetComponent<PostProcessLayer>() == null)
            {
                EditorGUILayout.HelpBox($"{cam.name} has no PostProcessLayer, so no volume reaches it.", MessageType.Warning);
                return;
            }
            var placed = cam.GetComponent<FrameBoostCamera>();
            if (placed == null)
            {
                EditorGUILayout.HelpBox($"{cam.name}: FrameBoost runs while this effect is active; the stack adds the camera component at run time.", MessageType.None);
                return;
            }
            EditorGUILayout.HelpBox($"{cam.name} also has a FrameBoost Camera placed by hand: it runs even without this effect. Remove it to let the " +
                                    "Post Processing stack decide.", MessageType.Info);
            if (GUILayout.Button("Remove the hand-placed FrameBoost Camera"))
                Undo.DestroyObjectImmediate(placed);
        }
    }

    static class FrameBoostPostProcessingMenu
    {
        /// <summary>
        /// Adds the effect to every profile used in the open scenes, as a hidden sub-asset like the "Add effect..." button does.
        /// Profiles that already have it stay as they are.
        /// </summary>
        [MenuItem("Tools/FrameBoost/Add FrameBoost to Post Processing Profiles in Scene", priority = 30)]
        public static void AddToProfilesInScene()
        {
            var done = new System.Collections.Generic.HashSet<PostProcessProfile>();
            var names = new System.Collections.Generic.List<string>();
#if UNITY_6000_4_OR_NEWER // FindObjectsSortMode is deprecated since 6000.4
            foreach (PostProcessVolume v in Object.FindObjectsByType<PostProcessVolume>(FindObjectsInactive.Include))
#else
            foreach (PostProcessVolume v in Object.FindObjectsByType<PostProcessVolume>(FindObjectsInactive.Include, FindObjectsSortMode.None))
#endif
            {
                PostProcessProfile profile = v.sharedProfile;
                if (profile == null || !done.Add(profile) || profile.HasSettings<FrameBoostEffect>() || !AssetDatabase.Contains(profile))
                    continue;
                Undo.RecordObject(profile, "Add FrameBoost effect");
                var effect = (FrameBoostEffect)ScriptableObject.CreateInstance(typeof(FrameBoostEffect));
                effect.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
                effect.name = nameof(FrameBoostEffect);
                effect.enabled.value = true;
                AssetDatabase.AddObjectToAsset(effect, profile);
                profile.settings.Add(effect);
                EditorUtility.SetDirty(profile);
                names.Add(profile.name);
            }
            AssetDatabase.SaveAssets();
            if (done.Count == 0)
                Debug.LogWarning("[FrameBoost] No Post Processing volume with a profile in the open scenes. Add one first, or use Tools > FrameBoost > Add to Main Camera.");
            else
                Debug.Log(names.Count == 0 ? "[FrameBoost] Every Post Processing profile in the open scenes already has the FrameBoost effect."
                                           : "[FrameBoost] FrameBoost effect added to: " + string.Join(", ", names));
        }

        [MenuItem("Tools/FrameBoost/Add Post Processing Panel to Scene", priority = 31)]
        public static void AddPanelToScene()
        {
            if (Object.FindAnyObjectByType<FrameBoostPostProcessPanel>() != null)
            {
                Debug.Log("[FrameBoost] The scene already has a Post Processing panel.");
                return;
            }
            var go = new GameObject("FrameBoost Post Processing Panel");
            go.AddComponent<FrameBoostPostProcessPanel>();
            Undo.RegisterCreatedObjectUndo(go, "Add FrameBoost Post Processing Panel");
            Selection.activeGameObject = go;
        }
    }
}
