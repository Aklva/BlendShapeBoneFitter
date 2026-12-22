using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Aklva.BlendShapeBoneFitter
{
    [CustomEditor(typeof(BlendShapeBoneFitter))]
    internal sealed class FitterInspector : Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var renderer = serializedObject.FindProperty("target");
            EditorGUILayout.PropertyField(renderer, new GUIContent("Skinned Mesh Renderer"));
            var r = renderer.objectReferenceValue as SkinnedMeshRenderer;
            if (r && r.sharedMesh)
            {
                var mesh = r.sharedMesh;
                var names = Enumerable.Range(0, mesh.blendShapeCount).Select(mesh.GetBlendShapeName).ToArray();
                var shape = serializedObject.FindProperty("blendShape");
                int index = EditorGUILayout.Popup("BlendShape", System.Array.IndexOf(names, shape.stringValue), names);
                if (index >= 0) shape.stringValue = names[index];
            }
            EditorGUILayout.PropertyField(serializedObject.FindProperty("rootBone"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("endBone"));
            serializedObject.ApplyModifiedProperties();
            var f = (BlendShapeBoneFitter)target;
            var error = Fit.Calculate(f, f.transform.root, out _, validateOnly: true);
            if (error != null) EditorGUILayout.HelpBox(error, MessageType.Error);
        }
    }
}
