using System.Collections.Generic;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace FrameBoost.Editor
{
    [CustomEditor(typeof(FrameBoostMask))]
    sealed class FrameBoostMaskEditor : UnityEditor.Editor
    {
        Mesh _checked;
        int _open;

        [MenuItem("GameObject/FrameBoost/Mask", false, 10)]
        static void Create(MenuCommand command)
        {
            var go = new GameObject("FrameBoost Mask", typeof(FrameBoostMask));
            go.transform.localScale = Vector3.one * 5;
            GameObjectUtility.SetParentAndAlign(go, command.context as GameObject);
            Undo.RegisterCreatedObjectUndo(go, "Create FrameBoost Mask");
            Selection.activeGameObject = go;
        }

        public override void OnInspectorGUI()
        {
            var m = (FrameBoostMask)target;
            serializedObject.Update();
            var hidden = new List<string> { "m_Script" };
            if (m.where != FrameBoostMask.Where.Volume) { hidden.Add(nameof(m.mesh)); hidden.Add(nameof(m.softEdge)); }
            if (m.where != FrameBoostMask.Where.Layers) hidden.Add(nameof(m.layers));
            if (m.where != FrameBoostMask.Where.Tag) hidden.Add(nameof(m.objectTag));
            hidden.Add(nameof(m.dlss5));
            DrawPropertiesExcluding(serializedObject, hidden.ToArray());
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(m.dlss5)), new GUIContent("DLSS 5"));
            serializedObject.ApplyModifiedProperties();

            if (m.where == FrameBoostMask.Where.Volume && m.mesh != null)
            {
                if (_checked != m.mesh)
                {
                    _checked = m.mesh;
                    _open = OpenEdges(m.mesh);
                }
                if (_open > 0)
                    EditorGUILayout.HelpBox($"This mesh has holes ({_open} open edges). A volume needs a closed mesh.", MessageType.Warning);
            }
            if (m.where != FrameBoostMask.Where.Volume)
                EditorGUILayout.HelpBox("Not for terrains and particles. Use a volume for them.", MessageType.Info);
            if (m.noiseFilter)
                EditorGUILayout.HelpBox("Noise Filter only counts with FrameBoost's own filter, not with DLSS Ray Reconstruction or FSR Ray Regeneration.", MessageType.Info);
            if (!(m.shadows || m.bounceLight || m.ambientOcclusion || m.reflections || m.pathTracing || m.noiseFilter || m.dlss5))
                EditorGUILayout.HelpBox("Tick at least one effect.", MessageType.Info);
        }

        // In a closed mesh, every edge belongs to two triangles. This counts the edges that don't, so we can warn about holes.
        internal static int OpenEdges(Mesh mesh)
        {
            var numbers = new Dictionary<Vector3, int>();
            var edges = new Dictionary<(int, int), int>();
            using Mesh.MeshDataArray all = MeshUtility.AcquireReadOnlyMeshData(mesh);
            Mesh.MeshData data = all[0];
            using var places = new NativeArray<Vector3>(data.vertexCount, Allocator.Temp);
            data.GetVertices(places);
            var same = new int[places.Length];
            for (int i = 0; i < same.Length; i++)
                if (!numbers.TryGetValue(places[i], out same[i]))
                    numbers[places[i]] = same[i] = i;
            for (int s = 0; s < data.subMeshCount; s++)
            {
                if (data.GetSubMesh(s).topology != MeshTopology.Triangles)
                    continue;
                using var indices = new NativeArray<int>(data.GetSubMesh(s).indexCount, Allocator.Temp);
                data.GetIndices(indices, s);
                for (int i = 0; i < indices.Length; i++)
                {
                    int a = same[indices[i]], b = same[indices[i % 3 == 2 ? i - 2 : i + 1]];
                    if (a == b)
                        continue;
                    var edge = a < b ? (a, b) : (b, a);
                    edges.TryGetValue(edge, out int sum);
                    edges[edge] = sum + (a < b ? 1 : -1);
                }
            }
            int open = 0;
            foreach (int sum in edges.Values)
                open += Mathf.Abs(sum);
            return open;
        }
    }
}
