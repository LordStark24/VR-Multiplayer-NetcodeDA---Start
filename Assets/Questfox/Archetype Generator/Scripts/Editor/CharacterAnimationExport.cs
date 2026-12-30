using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

namespace QFS
{
    internal sealed class CharacterAnimationExport
    {
        private readonly CharacterPrefabExport _export;
        private readonly Dictionary<SkinnedMeshRenderer, Dictionary<string, int>> _expressionChannels = new Dictionary<SkinnedMeshRenderer, Dictionary<string, int>>();
        private readonly float[] _expressionWeights = new float[16];
        internal bool HasNativeExpressions { get; private set; }
        // The project's own files the exported controllers use (scripts on states and what they refer to, objects given
        // to animation events). Only for prefabs that stay in this project.
        internal readonly HashSet<string> ProjectFiles = new HashSet<string>(StringComparer.Ordinal);
        // Keyed by the path the controller's clips were authored against; the export may rename the renderers later.
        private readonly List<(Animator Animator, RuntimeAnimatorController Controller, Dictionary<string, List<Counterpart>> Paths)> _animators
            = new List<(Animator, RuntimeAnimatorController, Dictionary<string, List<Counterpart>>)>();

        // A renderer a source curve is copied to, with the property it drives there (the source itself maps unchanged).
        private sealed class Counterpart
        {
            internal Transform Renderer;
            internal Func<string, string> Property;
        }

        internal CharacterAnimationExport(CharacterPrefabExport export)
        {
            _export = export;
            var catalog = CharacterContent.LoadCatalog();
            SkinnedMeshRenderer expressionRenderer = null;
            bool multipleExpressionRenderers = false;
            bool hasCustomController = export.Root.GetComponentsInChildren<Animator>(true)
                .Any(item => item.runtimeAnimatorController != null && item.runtimeAnimatorController != export.Source.Body.BodyController);
            foreach (var pair in export.ExportedRenderers)
            {
                if (!hasCustomController) break;
                var group = pair.Key;
                if (group.Plan.LevelIndex != 0 || !group.Plan.Sources.Any(source => catalog.Parts[source.PartIndex].ExpressionBearing)) continue;
                if (!group.Renderer.sharedMaterials.Any(material => material != null && material.IsKeywordEnabled(SkinDetailBinding.Keyword))) continue;
                var channels = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var channel in group.Artifact.LiveChannels)
                {
                    if (channel.MorphIndex < 0 || channel.MorphIndex >= catalog.Morphs.Count) continue;
                    int slot = catalog.Morphs[channel.MorphIndex].ExpressionSlot;
                    if (slot < 0 || slot >= _expressionWeights.Length) continue;
                    channels.Add("blendShape." + group.Renderer.sharedMesh.GetBlendShapeName(channel.MeshChannelIndex), slot);
                    _expressionWeights[slot] = group.Renderer.GetBlendShapeWeight(channel.MeshChannelIndex) * .01f;
                }
                if (channels.Count == 0) continue;
                if (expressionRenderer != null && expressionRenderer != pair.Value)
                    multipleExpressionRenderers = true;
                expressionRenderer = pair.Value;
                _expressionChannels.Add(pair.Value, channels);
            }
            foreach (var animator in export.Root.GetComponentsInChildren<Animator>(true))
            {
                var controller = animator.runtimeAnimatorController;
                if (controller == null || controller == export.Source.Body.BodyController) continue;
                var paths = new Dictionary<string, List<Counterpart>>(StringComparer.Ordinal);
                var set = new CharacterRenderSet();
                foreach (var pair in export.ExportedRenderers)
                    set.Add(new RenderGroupInstance { Plan = pair.Key.Plan, Artifact = pair.Key.Artifact, Renderer = pair.Value });
                var mapping = new CharacterRendererAnimation();
                mapping.Rebuild(set);
                var sources = mapping.Bindings.SelectMany(binding => binding.Sources.Select(source => (Source: source.Group, Binding: binding))).Distinct()
                    .ToLookup(entry => entry.Source);
                foreach (var group in set.Groups)
                {
                    var primary = group.Renderer;
                    if (!primary.transform.IsChildOf(animator.transform)) continue;
                    string path = AnimationUtility.CalculateTransformPath(primary.transform, animator.transform);
                    var targets = new List<Counterpart> { new Counterpart { Renderer = primary.transform, Property = property => property } };
                    foreach (var entry in sources[group])
                        targets.Add(new Counterpart { Renderer = entry.Binding.Target.Renderer.transform,
                            Property = property => entry.Binding.TargetProperty(entry.Source, property) });
                    paths.Add(path, targets);
                }
                _animators.Add((animator, controller, paths));
                foreach (var clip in controller.animationClips)
                foreach (var binding in AnimationUtility.GetCurveBindings(clip))
                {
                    if (!typeof(SkinnedMeshRenderer).IsAssignableFrom(binding.type)) continue;
                    var renderer = paths.TryGetValue(binding.path, out var targets) ? targets[0].Renderer.GetComponent<SkinnedMeshRenderer>() : null;
                    if (renderer != null && _expressionChannels.TryGetValue(renderer, out var channels) && channels.ContainsKey(binding.propertyName))
                        HasNativeExpressions = true;
                }
            }
            if (HasNativeExpressions && multipleExpressionRenderers)
                throw new InvalidOperationException("Script-free skin expression export requires all evaluated face expression channels on one renderer.");
        }

        internal void ConfigureSkinMaterial(Material material)
        {
            if (!HasNativeExpressions || !material.IsKeywordEnabled(SkinDetailBinding.Keyword) || !material.HasProperty("_SkinExpression")) return;
            var expression = material.GetVector("_SkinExpression");
            expression.w = -1f - expression.w;
            material.SetVector("_SkinExpression", expression);
            for (int slot = 0; slot < _expressionWeights.Length; slot++)
                material.SetFloat("_SkinExpressionWeight" + slot, _expressionWeights[slot]);
        }

        internal IEnumerable<Material> MaterialInputs() => _animators.SelectMany(item => item.Controller.animationClips)
            .Distinct().SelectMany(clip => AnimationUtility.GetObjectReferenceCurveBindings(clip)
                .SelectMany(binding => AnimationUtility.GetObjectReferenceCurve(clip, binding)).Select(frame => frame.value)
                .Concat(AnimationUtility.GetAnimationEvents(clip).Select(animationEvent => animationEvent.objectReferenceParameter)))
            .OfType<Material>().Distinct();

        internal void Save()
        {
            var leftOut = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var item in _animators)
            {
                var copies = new Dictionary<Object, Object>();
                Object Copy(Object source)
                {
                    if (source == null) return null;
                    if (source is Material material) return _export.AnimationMaterial(material);
                    if (copies.TryGetValue(source, out var existing)) return existing;
                    var behaviour = source as StateMachineBehaviour;
                    if (behaviour != null && !_export.StaysInProject)
                    {
                        // A package holds no scripts, and the other project may not have this one.
                        leftOut.Add(source.GetType().Name);
                        return null;
                    }
                    if (behaviour == null && !(source is RuntimeAnimatorController) && !(source is AnimationClip) && !(source is BlendTree)
                        && !(source is AnimatorState) && !(source is AnimatorStateMachine) && !(source is AnimatorTransitionBase) && !(source is AvatarMask))
                    {
                        if (!_export.StaysInProject)
                            throw new InvalidOperationException("An animation in your Animator Controller uses " + source.GetType().Name + " '" + source.name
                                + "', which can't go into a package. Use Export as Prefab, or take it out of the animation event first.");
                        ProjectFiles.UnionWith(AssetDatabase.GetDependencies(AssetDatabase.GetAssetPath(source), true));
                        return source;
                    }
                    // Unity's Instantiate remapper asserts on the strong object references of states, state machines and transitions.
                    bool strong = source is AnimatorState || source is AnimatorStateMachine || source is AnimatorTransitionBase;
                    var copy = source is AnimatorOverrideController ? new AnimatorOverrideController()
                        : strong ? (Object)Activator.CreateInstance(source.GetType()) : Object.Instantiate(source);
                    if (strong) EditorUtility.CopySerialized(source, copy);
                    copy.name = source.name; copy.hideFlags = HideFlags.None;
                    copies.Add(source, copy);
                    AssetDatabase.CreateAsset(copy, _export.NewAssetPath("Animation/" + copies.Count + ".asset"));
                    if (behaviour != null)
                    {
                        // Its settings and what they refer to stay as they are.
                        ProjectFiles.UnionWith(AssetDatabase.GetDependencies(AssetDatabase.GetAssetPath(source), true));
                        return copy;
                    }
                    if (copy is AnimatorOverrideController overrides)
                    {
                        var original = (AnimatorOverrideController)source;
                        overrides.runtimeAnimatorController = (RuntimeAnimatorController)Copy(original.runtimeAnimatorController);
                        var clips = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                        original.GetOverrides(clips);
                        overrides.ApplyOverrides(clips.Select(pair => new KeyValuePair<AnimationClip, AnimationClip>((AnimationClip)Copy(pair.Key), (AnimationClip)Copy(pair.Value))).ToList());
                    }
                    else if (copy is AnimationClip clip)
                    {
                        foreach (var binding in AnimationUtility.GetCurveBindings(clip))
                        {
                            if (!item.Paths.TryGetValue(binding.path, out var targets)) continue;
                            var curve = AnimationUtility.GetEditorCurve(clip, binding);
                            if (typeof(Renderer).IsAssignableFrom(binding.type))
                            {
                                AnimationUtility.SetEditorCurve(clip, binding, null);
                                var renderer = targets[0].Renderer.GetComponent<SkinnedMeshRenderer>();
                                int expressionSlot = -1;
                                if (renderer != null && _expressionChannels.TryGetValue(renderer, out var channels)
                                    && channels.TryGetValue(binding.propertyName, out int slot)) expressionSlot = slot;
                                foreach (var target in Retarget(binding, targets, item.Animator))
                                {
                                    AnimationUtility.SetEditorCurve(clip, target, curve);
                                    if (expressionSlot < 0) continue;
                                    var materialTarget = target;
                                    materialTarget.propertyName = "material._SkinExpressionWeight" + expressionSlot;
                                    AnimationUtility.SetEditorCurve(clip, materialTarget, Normalized(curve));
                                }
                            }
                            else if (binding.type == typeof(GameObject) && binding.propertyName == "m_IsActive")
                            {
                                AnimationUtility.SetEditorCurve(clip, binding, null);
                                foreach (var counterpart in targets)
                                {
                                    var target = binding;
                                    target.path = AnimationUtility.CalculateTransformPath(counterpart.Renderer, item.Animator.transform);
                                    AnimationUtility.SetEditorCurve(clip, target, curve);
                                }
                            }
                        }
                        foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                        {
                            var frames = AnimationUtility.GetObjectReferenceCurve(clip, binding);
                            for (int index = 0; index < frames.Length; index++) frames[index].value = Copy(frames[index].value);
                            if (typeof(Renderer).IsAssignableFrom(binding.type) && item.Paths.TryGetValue(binding.path, out var targets))
                            {
                                AnimationUtility.SetObjectReferenceCurve(clip, binding, null);
                                foreach (var target in Retarget(binding, targets, item.Animator)) AnimationUtility.SetObjectReferenceCurve(clip, target, frames);
                            }
                            else AnimationUtility.SetObjectReferenceCurve(clip, binding, frames);
                        }
                        var events = AnimationUtility.GetAnimationEvents(clip);
                        foreach (var animationEvent in events) animationEvent.objectReferenceParameter = Copy(animationEvent.objectReferenceParameter);
                        AnimationUtility.SetAnimationEvents(clip, events);
                    }
                    else
                    {
                        using var original = new SerializedObject(source);
                        using var serialized = new SerializedObject(copy);
                        var property = serialized.GetIterator();
                        while (property.Next(true))
                            if (property.propertyType == SerializedPropertyType.ObjectReference && property.objectReferenceValue != null)
                                property.objectReferenceValue = Copy(original.FindProperty(property.propertyPath).objectReferenceValue);
                        serialized.ApplyModifiedPropertiesWithoutUndo();
                        if (copy is AnimatorState state) state.behaviours = state.behaviours.Where(script => script != null).ToArray();
                        else if (copy is AnimatorStateMachine machine) machine.behaviours = machine.behaviours.Where(script => script != null).ToArray();
                    }
                    EditorUtility.SetDirty(copy);
                    return copy;
                }
                item.Animator.runtimeAnimatorController = (RuntimeAnimatorController)Copy(item.Controller);
            }
            if (leftOut.Count > 0)
                _export.Notes.Add("The scripts on your Animator Controller's states (" + string.Join(", ", leftOut)
                    + ") are not in the package. In the other project, add the scripts and put them on the states again.");
        }

        internal void ExportFacePerformance()
        {
            var playback = PerformancePlayback(_export.Source);
            var performance = playback != null ? playback.Performance : null;
            if (performance == null) return;
            if (!performance.Validate(out string error))
                throw new InvalidOperationException("The face performance on " + playback.name + " can't be exported: " + error);
            if (!performance.HasLogicalTracks)
                throw new InvalidOperationException("The face performance on " + playback.name + " stores only an evaluated reference; export needs its recorded logical tracks.");
            var animator = FaceAnimator();
            if (animator == null) throw new InvalidOperationException("The character has no Animator to play its face performance.");
            var target = FaceCaptureClipTarget.FromExport(animator.gameObject, performance.Policy);
            target.SetEyeBoneDriver(!_export.Options.EyeRotationShapes);
            RegisterInteractions(target, animator);
            var clip = FaceCaptureClips.BuildPortable(performance, target);
            RemapCompanionPaths(clip, animator);
            RemapCompanionMaterials(clip);
            string path = _export.NewAssetPath("Animation/" + _export.Name + " Face Performance.asset");
            AssetDatabase.CreateAsset(clip, path);
            AttachController(animator, clip);
            _export.Notes.RemoveAll(note => note.StartsWith("The Animator has no Animator Controller", StringComparison.Ordinal));
            _export.Notes.Add("Face capture: the face performance plays from the exported Animator layer 'Face Performance' (" + path + ").");
        }

        internal static FaceCapturePlayback PerformancePlayback(CharacterAssembly source)
        {
            var owner = source.Owner;
            if (owner == null) return null;
            foreach (var playback in owner.transform.root.GetComponentsInChildren<FaceCapturePlayback>(true))
                if (playback.GetComponentInParent<CharacterFaceCapture>()?.Assembly == source) return playback;
            var local = owner.GetComponentInChildren<FaceCapturePlayback>(true);
            return local != null ? local : owner.GetComponentInParent<FaceCapturePlayback>(true);
        }

        private Animator FaceAnimator()
        {
            Animator fallback = null;
            foreach (var animator in _export.Root.GetComponentsInChildren<Animator>(true))
            {
                fallback ??= animator;
                foreach (var renderer in _export.ExportedRenderers.Values)
                {
                    if (!renderer.transform.IsChildOf(animator.transform) || renderer.sharedMesh == null) continue;
                    for (int output = 0; output < FaceCaptureShapes.ArKitCount; output++)
                        if (renderer.sharedMesh.GetBlendShapeIndex(FaceCaptureShapes.NameOf(output)) >= 0) return animator;
                }
            }
            return fallback;
        }

        private void RegisterInteractions(FaceCaptureClipTarget target, Animator animator)
        {
            foreach (var group in _export.Source.RenderSet.Groups)
            {
                if (group.Plan == null || group.Plan.LevelIndex != 0 || group.Artifact == null || group.Renderer == null) continue;
                foreach (var channel in group.Artifact.LiveChannels)
                {
                    if (channel.Domain != LiveChannelDomain.Interaction) continue;
                    var renderer = _export.RendererForPart(channel.SourcePartIndex);
                    if (renderer == null) continue;
                    if (renderer.sharedMesh == null || renderer.sharedMesh.GetBlendShapeIndex(channel.Name) < 0)
                        throw new InvalidOperationException("The exported character has no '" + channel.Name + "' shape for its face interaction on part " + channel.SourcePartIndex + ".");
                    string driver = channel.InteractionDriverDomain == LiveDriverDomain.CaptureOutput
                        ? FaceCaptureShapes.NameOf(channel.InteractionDriverOutput)
                        : DriverChannel(group, channel.InteractionDriverChannelIndex);
                    var interaction = new FaceCaptureClipTarget.InteractionTarget(channel.Name, driver, Array.Empty<string>());
                    interaction.SetDriver(channel.InteractionSide, channel.InteractionDriverDomain, channel.InteractionDriverOutput,
                        channel.InteractionDriverFrame, channel.InteractionDriverKnots);
                    target.IncludeInteraction(interaction, AnimationUtility.CalculateTransformPath(renderer.transform, animator.transform));
                }
            }
        }

        private static string DriverChannel(RenderGroupInstance group, int meshChannel)
        {
            foreach (var candidate in group.Artifact.LiveChannels)
                if (candidate.Domain == LiveChannelDomain.Source && candidate.MeshChannelIndex == meshChannel) return candidate.Name;
            throw new InvalidOperationException("A face interaction on " + group.Renderer.name + " drives a shape channel it doesn't have.");
        }

        private void RemapCompanionPaths(AnimationClip clip, Animator animator)
        {
            var paths = new Dictionary<string, string>(StringComparer.Ordinal);
            var sourceAnimator = _export.Source.Rig != null ? _export.Source.Rig.Animator : null;
            if (sourceAnimator != null)
                foreach (var group in _export.Source.RenderSet.Groups)
                {
                    if (group.Renderer == null || group.Plan == null || group.Artifact == null) continue;
                    int part = group.Plan.StandalonePartIndex >= 0 ? group.Plan.StandalonePartIndex
                        : group.Plan.Sources.Count > 0 ? group.Plan.Sources[0].PartIndex : -1;
                    var exported = part >= 0 ? _export.RendererForPart(part) : null;
                    if (exported == null) continue;
                    paths[AnimationUtility.CalculateTransformPath(group.Renderer.transform, sourceAnimator.transform)] =
                        AnimationUtility.CalculateTransformPath(exported.transform, animator.transform);
                }
            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
            {
                string path = RemapPath(binding, paths, animator);
                if (path == binding.path) continue;
                var curve = AnimationUtility.GetEditorCurve(clip, binding);
                AnimationUtility.SetEditorCurve(clip, binding, null);
                var target = binding;
                target.path = path;
                AnimationUtility.SetEditorCurve(clip, target, curve);
            }
            foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(clip))
            {
                string path = RemapPath(binding, paths, animator);
                if (path == binding.path) continue;
                var frames = AnimationUtility.GetObjectReferenceCurve(clip, binding);
                AnimationUtility.SetObjectReferenceCurve(clip, binding, null);
                var target = binding;
                target.path = path;
                AnimationUtility.SetObjectReferenceCurve(clip, target, frames);
            }
        }

        private static string RemapPath(EditorCurveBinding binding, Dictionary<string, string> paths, Animator animator)
        {
            if (paths.TryGetValue(binding.path, out string mapped)) return mapped;
            if (binding.type != typeof(SkinnedMeshRenderer) || !binding.propertyName.StartsWith(FaceCaptureClips.BlendShapePrefix, StringComparison.Ordinal))
                return binding.path;
            return PathOfShape(animator, binding.propertyName.Substring(FaceCaptureClips.BlendShapePrefix.Length)) ?? binding.path;
        }

        private static string PathOfShape(Animator animator, string shape)
        {
            string found = null;
            foreach (var renderer in animator.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (renderer.sharedMesh == null || renderer.sharedMesh.GetBlendShapeIndex(shape) < 0) continue;
                string path = AnimationUtility.CalculateTransformPath(renderer.transform, animator.transform);
                if (found != null && !string.Equals(found, path, StringComparison.Ordinal)) return null;
                found = path;
            }
            return found;
        }

        private void RemapCompanionMaterials(AnimationClip clip)
        {
            foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(clip))
            {
                var frames = AnimationUtility.GetObjectReferenceCurve(clip, binding);
                bool changed = false;
                for (int frame = 0; frame < frames.Length; frame++)
                    if (frames[frame].value is Material material)
                    {
                        frames[frame].value = _export.ExportMaterial(material);
                        changed = true;
                    }
                if (changed) AnimationUtility.SetObjectReferenceCurve(clip, binding, frames);
            }
            var events = AnimationUtility.GetAnimationEvents(clip);
            bool materials = false;
            foreach (var animationEvent in events)
                if (animationEvent.objectReferenceParameter is Material material)
                {
                    animationEvent.objectReferenceParameter = _export.ExportMaterial(material);
                    materials = true;
                }
            if (materials) AnimationUtility.SetAnimationEvents(clip, events);
        }

        private void AttachController(Animator animator, AnimationClip clip)
        {
            var mask = PerformanceMask(clip, animator);
            AssetDatabase.CreateAsset(mask, _export.NewAssetPath("Animation/" + _export.Name + " Face Performance Mask.mask"));
            var controller = animator.runtimeAnimatorController as AnimatorController;
            if (animator.runtimeAnimatorController != null && controller == null)
                throw new InvalidOperationException("The face performance can't be added to '" + animator.runtimeAnimatorController.name
                    + "': only an Animator Controller can carry its exported layer.");
            if (controller == null)
            {
                controller = AnimatorController.CreateAnimatorControllerAtPath(
                    _export.NewAssetPath("Animation/" + _export.Name + " Face Performance Controller.controller"));
                var layers = controller.layers;
                var state = layers[0].stateMachine != null ? layers[0].stateMachine.defaultState : null;
                if (state == null)
                {
                    state = layers[0].stateMachine.AddState("Face Performance");
                    layers[0].stateMachine.defaultState = state;
                }
                state.name = "Face Performance";
                state.motion = clip;
                layers[0].name = "Face Performance";
                layers[0].avatarMask = mask;
                controller.layers = layers;
                animator.runtimeAnimatorController = controller;
                EditorUtility.SetDirty(controller);
                return;
            }
            // The generator's controller belongs to every character: the layer goes on a copy only this prefab uses.
            if (controller == _export.Source.Body.BodyController)
            {
                string copy = _export.NewAssetPath("Animation/" + _export.Name + " Animator Controller.controller");
                if (!AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(controller), copy)) throw new InvalidOperationException("Could not save " + copy);
                controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(copy);
                animator.runtimeAnimatorController = controller;
                _export.Notes.RemoveAll(note => note.StartsWith("The Animator uses the generator's Animator Controller", StringComparison.Ordinal));
                _export.Notes.Add("The Animator uses its own copy of the generator's Animator Controller (" + copy + "), so Character Idle plays its idle.");
            }
            var machine = new AnimatorStateMachine { name = "Face Performance" };
            AssetDatabase.AddObjectToAsset(machine, controller);
            controller.AddLayer(new AnimatorControllerLayer { name = "Face Performance", defaultWeight = 1f, stateMachine = machine, avatarMask = mask });
            var added = machine.AddState("Face Performance");
            added.motion = clip;
            machine.defaultState = added;
            EditorUtility.SetDirty(controller);
        }

        internal static AvatarMask PerformanceMask(AnimationClip clip, Animator animator)
        {
            var mask = new AvatarMask { name = "Face Performance" };
            for (var part = AvatarMaskBodyPart.Root; part < AvatarMaskBodyPart.LastBodyPart; part++) mask.SetHumanoidBodyPartActive(part, false);
            var paths = new HashSet<string>(StringComparer.Ordinal);
            var bones = new Dictionary<string, HumanBodyBones>(StringComparer.Ordinal);
            if (animator != null && animator.isHuman)
                for (int index = 0; index < (int)HumanBodyBones.LastBone; index++)
                {
                    var bone = animator.GetBoneTransform((HumanBodyBones)index);
                    if (bone != null) bones[AnimationUtility.CalculateTransformPath(bone, animator.transform)] = (HumanBodyBones)index;
                }
            var muscles = HumanTrait.MuscleName;
            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
            {
                paths.Add(binding.path);
                if (binding.type == typeof(Animator))
                {
                    int muscle = Array.IndexOf(muscles, binding.propertyName);
                    if (muscle >= 0) mask.SetHumanoidBodyPartActive(BodyPart((HumanBodyBones)HumanTrait.BoneFromMuscle(muscle)), true);
                    else if (binding.propertyName.StartsWith("Root", StringComparison.Ordinal) || binding.propertyName.StartsWith("Motion", StringComparison.Ordinal))
                        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Root, true);
                }
                else if (binding.type == typeof(Transform) && bones.TryGetValue(binding.path, out var bone)) mask.SetHumanoidBodyPartActive(BodyPart(bone), true);
            }
            foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(clip)) paths.Add(binding.path);
            mask.transformCount = paths.Count;
            int pathIndex = 0;
            foreach (string path in paths.OrderBy(path => path, StringComparer.Ordinal))
            {
                mask.SetTransformPath(pathIndex, path);
                mask.SetTransformActive(pathIndex++, true);
            }
            return mask;
        }

        private static AvatarMaskBodyPart BodyPart(HumanBodyBones original)
        {
            for (int index = (int)original; index >= 0; index = HumanTrait.GetParentBone(index))
                switch ((HumanBodyBones)index)
                {
                    case HumanBodyBones.Head: case HumanBodyBones.Neck: return AvatarMaskBodyPart.Head;
                    case HumanBodyBones.LeftHand: return original == HumanBodyBones.LeftHand ? AvatarMaskBodyPart.LeftArm : AvatarMaskBodyPart.LeftFingers;
                    case HumanBodyBones.RightHand: return original == HumanBodyBones.RightHand ? AvatarMaskBodyPart.RightArm : AvatarMaskBodyPart.RightFingers;
                    case HumanBodyBones.LeftShoulder: case HumanBodyBones.LeftUpperArm: case HumanBodyBones.LeftLowerArm: return AvatarMaskBodyPart.LeftArm;
                    case HumanBodyBones.RightShoulder: case HumanBodyBones.RightUpperArm: case HumanBodyBones.RightLowerArm: return AvatarMaskBodyPart.RightArm;
                    case HumanBodyBones.LeftUpperLeg: case HumanBodyBones.LeftLowerLeg: case HumanBodyBones.LeftFoot: return AvatarMaskBodyPart.LeftLeg;
                    case HumanBodyBones.RightUpperLeg: case HumanBodyBones.RightLowerLeg: case HumanBodyBones.RightFoot: return AvatarMaskBodyPart.RightLeg;
                    case HumanBodyBones.Hips: case HumanBodyBones.Spine: case HumanBodyBones.Chest: case HumanBodyBones.UpperChest: return AvatarMaskBodyPart.Body;
                }
            return AvatarMaskBodyPart.Root;
        }

        private static AnimationCurve Normalized(AnimationCurve curve)
        {
            var keys = curve.keys;
            for (int index = 0; index < keys.Length; index++)
            {
                keys[index].value *= .01f;
                keys[index].inTangent *= .01f;
                keys[index].outTangent *= .01f;
            }
            return new AnimationCurve(keys) { preWrapMode = curve.preWrapMode, postWrapMode = curve.postWrapMode };
        }

        private static IEnumerable<EditorCurveBinding> Retarget(EditorCurveBinding binding, List<Counterpart> targets, Animator animator)
        {
            foreach (var counterpart in targets)
            {
                string property = counterpart.Property(binding.propertyName);
                if (property == null) continue;
                var target = binding;
                target.path = AnimationUtility.CalculateTransformPath(counterpart.Renderer, animator.transform);
                target.propertyName = property;
                yield return target;
            }
        }
    }
}
