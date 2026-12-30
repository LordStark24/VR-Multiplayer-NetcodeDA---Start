using System;
using System.Collections.Generic;
using System.Linq;
using Unity.LiveCapture.ARKitFaceCapture.DefaultMapper;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace QFS
{
    internal sealed class LiveCaptureExportExtension : ICharacterPrefabExportExtension
    {
        public IEnumerable<Object> SharedInputs(CharacterAssembly source) => Array.Empty<Object>();

        public void Export(CharacterPrefabExport export)
        {
            if (!export.Options.LiveCaptureMapper) return;
            var animator = export.Root.GetComponentInChildren<Animator>(true);
            if (animator == null) return;
            var renderers = export.Root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(renderer => renderer.sharedMesh != null && Enumerable.Range(0, FaceCaptureShapes.ArKitCount).Any(shape => renderer.sharedMesh.GetBlendShapeIndex(FaceCaptureShapes.NameOf(shape)) >= 0))
                .ToList();
            if (renderers.Count == 0) return;
            string leftEye = BonePath(animator, HumanBodyBones.LeftEye);
            string rightEye = BonePath(animator, HumanBodyBones.RightEye);
            bool shapeGaze = export.Options.EyeRotationShapes;
            if (shapeGaze)
            {
                leftEye = string.Empty;
                rightEye = string.Empty;
            }
            var mapper = ScriptableObject.CreateInstance<DefaultFaceMapper>();
            var serialized = new SerializedObject(mapper);
            var maps = serialized.FindProperty("m_Maps");
            maps.arraySize = renderers.Count;
            for (int index = 0; index < renderers.Count; index++)
            {
                var map = maps.GetArrayElementAtIndex(index);
                map.FindPropertyRelative("m_Path").stringValue = AnimationUtility.CalculateTransformPath(renderers[index].transform, animator.transform);
                var shapes = Enumerable.Range(0, FaceCaptureShapes.ArKitCount)
                    .Select(shape => (Location: shape, Index: renderers[index].sharedMesh.GetBlendShapeIndex(FaceCaptureShapes.NameOf(shape))))
                    .Where(pair => pair.Index >= 0).ToList();
                var bindings = map.FindPropertyRelative("m_Bindings");
                bindings.arraySize = shapes.Count;
                for (int binding = 0; binding < shapes.Count; binding++)
                {
                    var element = bindings.GetArrayElementAtIndex(binding);
                    element.FindPropertyRelative("m_Location").intValue = shapes[binding].Location;
                    element.FindPropertyRelative("m_ShapeIndex").intValue = shapes[binding].Index;
                    var config = element.FindPropertyRelative("m_Config");
                    config.FindPropertyRelative("m_OverrideSmoothing").boolValue = false;
                    config.FindPropertyRelative("m_Smoothing").floatValue = 0.1f;
                    config.FindPropertyRelative("m_EvaluatorPreset").objectReferenceValue = null;
                    config.FindPropertyRelative("m_Type").intValue = 0;
                    var simple = config.FindPropertyRelative("m_SimpleEvaluator");
                    simple.FindPropertyRelative("m_Multiplier").floatValue = 100f;
                    simple.FindPropertyRelative("m_Offset").floatValue = 0f;
                    simple.FindPropertyRelative("m_Max").floatValue = 100f;
                    simple.FindPropertyRelative("m_Clamping").intValue = 0;
                }
            }
            var limits = export.GazeLimits();
            serialized.FindProperty("m_EyeMovementDriver").intValue = shapeGaze ? 1 : 0;
            serialized.FindProperty("m_LeftEye").stringValue = leftEye;
            serialized.FindProperty("m_RightEye").stringValue = rightEye;
            serialized.FindProperty("m_HeadRotation").stringValue = BonePath(animator, HumanBodyBones.Head);
            serialized.FindProperty("m_HeadPosition").stringValue = string.Empty;
            serialized.FindProperty("m_EyeAngleRange").vector2Value = new Vector2(limits.x, Mathf.Max(limits.y, limits.z));
            serialized.FindProperty("m_EyeAngleOffset").vector2Value = Vector2.zero;
            serialized.FindProperty("m_EyeSmoothing").floatValue = 0.1f;
            serialized.FindProperty("m_HeadSmoothing").floatValue = 0.1f;
            serialized.FindProperty("m_BlendShapeSmoothing").floatValue = 0.1f;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            string path = export.NewAssetPath(export.Name + " Face Mapper.asset");
            AssetDatabase.CreateAsset(mapper, path);
            export.Notes.Add("Live Capture: add a Face Actor to " + animator.name + ", assign " + path + " as its mapper and a Face Device to drive it.");
        }

        private static string BonePath(Animator animator, HumanBodyBones bone)
        {
            var entry = animator.avatar.humanDescription.human.FirstOrDefault(item => item.humanName == HumanTrait.BoneName[(int)bone]);
            var transform = string.IsNullOrEmpty(entry.boneName) ? null : animator.GetComponentsInChildren<Transform>(true).FirstOrDefault(candidate => candidate.name == entry.boneName);
            if (transform == null && (bone == HumanBodyBones.LeftEye || bone == HumanBodyBones.RightEye))
            {
                var head = animator.GetBoneTransform(HumanBodyBones.Head);
                transform = head != null ? head.Find(bone == HumanBodyBones.LeftEye ? "LeftEye" : "RightEye") : null;
            }
            return transform != null ? AnimationUtility.CalculateTransformPath(transform, animator.transform) : string.Empty;
        }
    }
}
