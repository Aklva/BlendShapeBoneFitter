using System.Linq;
using nadena.dev.ndmf.preview;
using UnityEditor;
using UnityEngine;

namespace Aklva.BlendShapeBoneFitter
{
    [CustomEditor(typeof(BlendShapeBoneFitter))]
    internal sealed class FitterInspector : Editor
    {
        ComputeContext validation;
        string error;

        void OnDisable()
        {
            validation?.Invalidate();
            validation = null;
        }

        internal static string Validate(BlendShapeBoneFitter f, ComputeContext context)
        {
            var root = context.GetAvatarRoot(f.gameObject) ?? f.transform.root.gameObject;
            FitPreview.ObserveInputs(context, root);
            return f.enabled ? Fit.Calculate(f, root.transform, out _) : null;
        }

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
            if (serializedObject.ApplyModifiedProperties() || validation == null || validation.IsInvalidated)
            {
                validation?.Invalidate();
                validation = new ComputeContext("BlendShape Bone Fitter Inspector");
                validation.InvokeOnInvalidate(this, inspector => { if (inspector) inspector.Repaint(); });
                error = Validate((BlendShapeBoneFitter)target, validation);
            }
            if (error != null) EditorGUILayout.HelpBox(error, MessageType.Error);
        }
    }
}
