using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    internal static class RigShellCompiler
    {
        public static CompiledBody Compile(CharacterCompilationSession session, CharacterCatalogSO catalog, BodyDefinitionSO body, int bodyOrdinal)
        {
            string identity = "body:" + body.Id;
            GameObject contents = PrefabUtility.LoadPrefabContents(AssetDatabase.GetAssetPath(body.PrefabTemplate));
            try
            {
                var compiled = ScriptableObject.CreateInstance<CompiledBody>();
                compiled.DefinitionId = body.Id;
                compiled.BodyOrdinal = bodyOrdinal;

                var animator = contents.GetComponentInChildren<Animator>(true);
                compiled.SourceAvatar = animator != null ? animator.avatar : null;
                compiled.BodyController = animator != null ? animator.runtimeAnimatorController : null;

                var hips = animator != null ? animator.GetBoneTransform(HumanBodyBones.Hips) : null;
                var rigTransforms = SourceRigBones(contents);

                compiled.BoneNames = rigTransforms.Select(t => t.name).ToList();
                compiled.HipsIndex = IndexOf(rigTransforms, hips);
                compiled.HeadIndex = BoneIndex(animator, rigTransforms, HumanBodyBones.Head);
                compiled.NeckIndex = BoneIndex(animator, rigTransforms, HumanBodyBones.Neck);
                compiled.LeftFootIndex = BoneIndex(animator, rigTransforms, HumanBodyBones.LeftFoot);
                compiled.RightFootIndex = BoneIndex(animator, rigTransforms, HumanBodyBones.RightFoot);
                compiled.LeftShoulderIndex = BoneIndex(animator, rigTransforms, HumanBodyBones.LeftShoulder);
                compiled.RightShoulderIndex = BoneIndex(animator, rigTransforms, HumanBodyBones.RightShoulder);
                compiled.HeightAdjustBoneIndex = compiled.HipsIndex;
                compiled.HeadSizeBoneIndex = compiled.HeadIndex;
                compiled.UsesBangs = body.UsesBangs;

                foreach (var slot in body.Slots)
                {
                    var cut = new BodyCutSet { Slot = (int)slot.BodySlot };
                    foreach (string anchorName in slot.SlotAnchorNames ?? new List<string>())
                    {
                        int anchorIndex = compiled.AnchorPaths.IndexOf(anchorName);
                        if (anchorIndex < 0)
                        {
                            anchorIndex = compiled.AnchorPaths.Count;
                            compiled.AnchorPaths.Add(anchorName);
                        }
                        cut.AnchorIndices.Add(anchorIndex);
                    }
                    compiled.BodyCuts.Add(cut);

                }

                if (body.EyesTemplate != null)
                    compiled.EyeTemplatePrefab = body.EyesTemplate;

                BuildShellPrefab(session, contents, rigTransforms, compiled, identity);
                return compiled;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        private static void BuildShellPrefab(CharacterCompilationSession session, GameObject contents, List<Transform> rigTransforms, CompiledBody compiled, string identity)
        {
            GameObject shellContents = contents;
            var animator = contents.GetComponentInChildren<Animator>(true);
            var animatedTargets = new List<Transform>();
            if (animator != null && animator.runtimeAnimatorController != null)
                foreach (var clip in animator.runtimeAnimatorController.animationClips)
                    foreach (var binding in AnimationUtility.GetCurveBindings(clip).Concat(AnimationUtility.GetObjectReferenceCurveBindings(clip)))
                        if (typeof(Renderer).IsAssignableFrom(binding.type))
                        {
                            var target = string.IsNullOrEmpty(binding.path) ? animator.transform : animator.transform.Find(binding.path);
                            if (target == null) throw new InvalidOperationException(compiled.DefinitionId + ": missing animated renderer path " + binding.path);
                            animatedTargets.Add(target);
                        }
            foreach (var redundant in contents.GetComponentsInChildren<Animator>(true))
                if (redundant != animator) UnityEngine.Object.DestroyImmediate(redundant);
            foreach (var renderer in shellContents.GetComponentsInChildren<Renderer>(true).ToArray())
                UnityEngine.Object.DestroyImmediate(renderer);
            foreach (var collider in shellContents.GetComponentsInChildren<Collider>(true))
                UnityEngine.Object.DestroyImmediate(collider);

            foreach (var cloth in shellContents.GetComponentsInChildren<MonoBehaviour>(true).ToArray())
            {
                if (cloth is RigDefinitionBuilder)
                    continue;
                UnityEngine.Object.DestroyImmediate(cloth);
            }

            var childRoots = new List<Transform>();
            foreach (Transform child in shellContents.transform)
                childRoots.Add(child);
            foreach (Transform child in childRoots)
            {
                bool isRig = false;
                foreach (var bone in rigTransforms)
                {
                    if (IsOrContains(child, bone))
                    {
                        isRig = true;
                        break;
                    }
                }
                if (!isRig && !animatedTargets.Any(target => IsOrContains(child, target)))
                    UnityEngine.Object.DestroyImmediate(child.gameObject);
            }

            string folder = session.CreateStagingFolder("RigShells");
            compiled.BoneChildPaths = rigTransforms.Select(t => new CompiledBonePath
            {
                Indices = ParseChildIndexPath(ChildIndexPath(shellContents.transform, t))
            }).ToList();
            string path = folder + "/" + identity.Replace(':', '_') + ".prefab";
            PrefabUtility.SaveAsPrefabAsset(shellContents, path, out bool savedSuccessfully);
            if (!savedSuccessfully) throw new InvalidOperationException("Cannot save rig shell " + path);
            var saved = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            compiled.RigShellPrefab = saved;
        }

        private static bool IsOrContains(Transform ancestor, Transform target)
        {
            Transform current = target;
            while (current != null)
            {
                if (current == ancestor)
                    return true;
                current = current.parent;
            }
            return false;
        }

        private static void CollectDescendants(Transform root, List<Transform> output)
        {
            foreach (Transform child in root)
            {
                output.Add(child);
                CollectDescendants(child, output);
            }
        }

        internal static List<Transform> SourceRigBones(GameObject contents)
        {
            var animator = contents.GetComponentInChildren<Animator>(true);
            var hips = animator != null ? animator.GetBoneTransform(HumanBodyBones.Hips) : null;
            var result = new List<Transform>();
            CollectDescendants(hips != null ? hips.parent : contents.transform, result);
            return result;
        }

        private static int BoneIndex(Animator animator, List<Transform> transforms, HumanBodyBones bone)
        {
            if (animator == null)
                return -1;
            var boneTransform = animator.GetBoneTransform(bone);
            return IndexOf(transforms, boneTransform);
        }

        private static int IndexOf(List<Transform> transforms, Transform target)
        {
            if (target == null)
                return -1;
            for (int i = 0; i < transforms.Count; i++)
            {
                if (transforms[i] == target)
                    return i;
            }
            return -1;
        }

        private static string ChildIndexPath(Transform root, Transform target)
        {
            var segments = new List<int>();
            Transform current = target;
            while (current != null && current != root)
            {
                segments.Add(current.GetSiblingIndex());
                current = current.parent;
            }
            segments.Reverse();
            return string.Join(".", segments);
        }

        private static List<int> ParseChildIndexPath(string path)
        {
            var result = new List<int>();
            if (string.IsNullOrEmpty(path))
                return result;
            foreach (string segment in path.Split('.'))
                result.Add(int.Parse(segment));
            return result;
        }

        private static string RelativePath(Transform root, Transform target)
        {
            var names = new List<string>();
            Transform current = target;
            while (current != null && current != root)
            {
                names.Add(current.name);
                current = current.parent;
            }
            names.Reverse();
            return string.Join("/", names);
        }
    }
}
