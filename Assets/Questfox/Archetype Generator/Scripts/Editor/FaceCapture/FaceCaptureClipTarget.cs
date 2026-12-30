using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace QFS
{
    internal sealed class FaceCaptureClipTarget
    {
        internal sealed class InteractionTarget
        {
            internal string Channel;
            internal string DriverChannel;
            internal FaceCaptureInteractionSide Side;
            internal LiveDriverDomain DriverDomain;
            internal int DriverIndex;
            internal int DriverFrame;
            internal float[] DriverKnots = Array.Empty<float>();
            internal IReadOnlyList<string> Paths;

            internal InteractionTarget(string channel, string driverChannel, IReadOnlyList<string> paths)
            {
                Channel = channel;
                DriverChannel = driverChannel;
                Paths = paths;
            }

            internal void SetDriver(FaceCaptureInteractionSide side, LiveDriverDomain driverDomain, int driverIndex, int driverFrame, float[] driverKnots)
            {
                Side = side;
                DriverDomain = driverDomain;
                DriverIndex = driverIndex;
                DriverFrame = driverFrame;
                DriverKnots = driverKnots == null ? Array.Empty<float>() : (float[])driverKnots.Clone();
            }
        }

        private readonly Dictionary<int, List<FaceCaptureShapeBinding>> _bindings = new Dictionary<int, List<FaceCaptureShapeBinding>>();
        private readonly List<InteractionTarget> _interactions = new List<InteractionTarget>();
        private readonly List<int> _outputs = new List<int>();

        public IReadOnlyList<int> Outputs => _outputs;

        public string Signature => BuildSignature();

        public string RootName { get; private set; } = string.Empty;

        internal string HeadBonePath { get; private set; } = string.Empty;

        internal string NeckBonePath { get; private set; } = string.Empty;
        internal Animator PoseAnimator { get; private set; }
        internal bool DriveEyeBones { get; private set; }

        internal void SetEyeBoneDriver(bool drive)
        {
            DriveEyeBones = drive;
        }

        internal void SetBonePaths(string head, string neck)
        {
            HeadBonePath = head ?? string.Empty;
            NeckBonePath = neck ?? string.Empty;
        }

        internal FaceCapturePerformancePolicy Policy { get; private set; } = new FaceCapturePerformancePolicy();

        internal IReadOnlyList<InteractionTarget> Interactions => _interactions;

        internal IReadOnlyList<FaceCaptureShapeBinding> BindingsForOutput(int output) =>
            _bindings.TryGetValue(output, out var bindings) ? bindings : Array.Empty<FaceCaptureShapeBinding>();

        internal IReadOnlyList<string> PathsForInteraction(string channel)
        {
            foreach (var interaction in _interactions)
                if (string.Equals(interaction.Channel, channel, StringComparison.Ordinal)) return interaction.Paths;
            return Array.Empty<string>();
        }

        internal static FaceCaptureClipTarget FromBindings(IEnumerable<int> outputs, IReadOnlyList<string> paths)
        {
            var target = new FaceCaptureClipTarget();
            foreach (int output in outputs)
                foreach (string path in paths)
                    target.AddBinding(output, path, FaceCaptureShapes.NameOf(output));
            target.Finish();
            return target;
        }

        internal static FaceCaptureClipTarget FromCharacter(CharacterAssembly assembly, FaceCapturePerformancePolicy policy)
        {
            if (assembly == null || assembly.FaceChannels == null) throw new ArgumentException("The character has no capture face", nameof(assembly));
            var target = new FaceCaptureClipTarget { Policy = policy == null ? new FaceCapturePerformancePolicy() : policy.Copy() };
            foreach (var group in assembly.RenderSet.Groups)
            {
                if (group.Plan == null || group.Plan.LevelIndex != 0 || group.Artifact == null || group.Renderer == null) continue;
                string path = PathOf(assembly.Rig.Root, group.Renderer.transform);
                foreach (var channel in group.Artifact.LiveChannels)
                {
                    if ((channel.Domain == LiveChannelDomain.Capture || channel.Domain == LiveChannelDomain.CaptureCorrection)
                        && channel.DomainIndex >= 0)
                    {
                        target.AddBinding(channel.DomainIndex, path, channel.Name);
                        continue;
                    }
                    if (channel.Domain != LiveChannelDomain.Interaction) continue;
                    string driver = channel.InteractionDriverDomain == LiveDriverDomain.CaptureOutput
                        ? FaceCaptureShapes.NameOf(channel.InteractionDriverOutput)
                        : DriverName(group, channel.InteractionDriverChannelIndex);
                    var interaction = new InteractionTarget(channel.Name, driver, Array.Empty<string>());
                    interaction.SetDriver(channel.InteractionSide, channel.InteractionDriverDomain, channel.InteractionDriverOutput,
                        channel.InteractionDriverFrame, channel.InteractionDriverKnots);
                    target.AddInteraction(interaction, path);
                }
            }
            target.RootName = assembly.Rig.Root == null ? string.Empty : assembly.Rig.Root.name;
            target.ReadBonePaths(assembly.Rig.Root, assembly.Rig.Animator);
            target.Finish();
            return target;
        }

        private void ReadBonePaths(Transform root, Animator animator)
        {
            PoseAnimator = animator;
            DriveEyeBones = animator != null;
            if (root == null || animator == null) return;
            HeadBonePath = PathOf(root, animator.GetBoneTransform(HumanBodyBones.Head));
            NeckBonePath = PathOf(root, animator.GetBoneTransform(HumanBodyBones.Neck));
        }

        internal FaceCaptureEvaluationInputs CaptureInputs() => CaptureInputs(Policy);

        internal FaceCaptureEvaluationInputs CaptureInputs(FaceCapturePerformancePolicy policy)
        {
            policy ??= Policy;
            return new FaceCaptureEvaluationInputs
            {
                Weight = policy.Weight,
                GazeGain = policy.GazeGain,
                EyeYaw = policy.EyeYaw,
                EyeUp = policy.EyeUp,
                EyeDown = policy.EyeDown,
                HasLeftEyeLook = HasEyeLook(true),
                HasRightEyeLook = HasEyeLook(false),
                HeadMode = policy.HeadMode,
                HeadWeight = policy.HeadWeight,
                NeckShare = policy.NeckShare,
                ApplyHeadPosition = policy.ApplyHeadPosition,
                EmotionMode = policy.EmotionMode
            };
        }

        private bool HasEyeLook(bool left)
        {
            for (int output = (int)FaceCaptureShape.EyeLookDownLeft; output <= (int)FaceCaptureShape.EyeLookUpRight; output++)
            {
                if (FaceCaptureShapes.IsLeft(output) != left) continue;
                if (BindingsForOutput(output).Count > 0) return true;
            }
            return false;
        }

        internal static FaceCaptureClipTarget FromCharacter(CharacterAssembly assembly) =>
            FromCharacter(assembly, PolicyOf(assembly));

        internal static FaceCaptureClipTarget FromExport(GameObject root, FaceCapturePerformancePolicy policy)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            var target = new FaceCaptureClipTarget { Policy = policy == null ? new FaceCapturePerformancePolicy() : policy.Copy() };
            var renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (var renderer in renderers)
            {
                var mesh = renderer.sharedMesh;
                if (mesh == null) continue;
                string path = PathOf(root.transform, renderer.transform);
                for (int channel = 0; channel < mesh.blendShapeCount; channel++)
                {
                    string shape = mesh.GetBlendShapeName(channel);
                    string driver = shape.StartsWith(FemaleCapturePose.CorrectionPrefix, StringComparison.Ordinal)
                        ? shape.Substring(FemaleCapturePose.CorrectionPrefix.Length) : shape;
                    if (FaceCaptureShapes.TryParseExact(driver, out int output)) target.AddBinding(output, path, shape);
                }
            }
            target.RootName = root.name;
            target.ReadBonePaths(root.transform, root.GetComponentInChildren<Animator>(true));
            target.Finish();
            return target;
        }

        internal static FaceCapturePerformancePolicy PolicyOf(CharacterAssembly assembly)
        {
            var capture = assembly != null ? assembly.AttachedCapture : null;
            if (capture != null) return capture.PerformancePolicy();
            var defaults = assembly != null && assembly.Current != null ? FaceCaptureBodyDefaults.For(assembly.Current.BodyDefinitionId) : FaceCaptureBodyDefaults.For(null);
            var policy = new FaceCapturePerformancePolicy();
            policy.Visemes = defaults.VisemeWeights();
            policy.EyeYaw = defaults.EyeYaw;
            policy.EyeUp = defaults.EyeUp;
            policy.EyeDown = defaults.EyeDown;
            policy.NeckShare = defaults.NeckShare;
            return policy;
        }

        private static string DriverName(RenderGroupInstance group, int meshChannel)
        {
            foreach (var candidate in group.Artifact.LiveChannels)
                if (candidate.Domain == LiveChannelDomain.Source && candidate.MeshChannelIndex == meshChannel)
                    return candidate.Name;
            return string.Empty;
        }

        internal void IncludeInteraction(InteractionTarget interaction, string path)
        {
            AddInteraction(interaction, path);
        }


        private void AddBinding(int output, string path, string shape)
        {
            if (!_bindings.TryGetValue(output, out var bindings)) _bindings[output] = bindings = new List<FaceCaptureShapeBinding>();
            var binding = new FaceCaptureShapeBinding(path, shape);
            if (bindings.Contains(binding)) return;
            bindings.Add(binding);
            if (!_outputs.Contains(output)) _outputs.Add(output);
        }

        private void AddInteraction(InteractionTarget interaction, string path)
        {
            var paths = new List<string> { path };
            var existing = _interactions.FindIndex(candidate => string.Equals(candidate.Channel, interaction.Channel, StringComparison.Ordinal)
                && candidate.DriverChannel == interaction.DriverChannel && candidate.DriverFrame == interaction.DriverFrame && candidate.Side == interaction.Side
                && candidate.DriverDomain == interaction.DriverDomain && candidate.DriverIndex == interaction.DriverIndex);
            if (existing < 0)
            {
                _interactions.Add(Build(interaction, paths));
                return;
            }
            var merged = new List<string>(_interactions[existing].Paths);
            if (!merged.Contains(path)) merged.Add(path);
            _interactions[existing] = Build(interaction, merged);
        }

        private static InteractionTarget Build(InteractionTarget source, IReadOnlyList<string> paths)
        {
            var target = new InteractionTarget(source.Channel, source.DriverChannel, paths);
            target.SetDriver(source.Side, source.DriverDomain, source.DriverIndex, source.DriverFrame, source.DriverKnots);
            return target;
        }

        private void Finish()
        {
            _outputs.Sort();
            foreach (var output in _outputs)
                _bindings[output].Sort((a, b) =>
                {
                    int byPath = string.CompareOrdinal(a.Path, b.Path);
                    return byPath != 0 ? byPath : string.CompareOrdinal(a.Shape, b.Shape);
                });
            foreach (var interaction in _interactions)
                if (interaction.Paths is List<string> list) list.Sort(StringComparer.Ordinal);
        }

        private string BuildSignature()
        {
            var builder = new StringBuilder();
            builder.Append(DriveEyeBones).Append('|').Append(PoseAnimator != null && PoseAnimator.avatar != null ? UnityObjectId.Of(PoseAnimator.avatar) : 0).Append('|');
            builder.Append(HeadBonePath).Append('|').Append(NeckBonePath).Append('|')
                .Append(Policy.EmotionMode).Append('|').Append(Policy.HeadMode).Append('|').Append(Policy.Weight).Append('|').Append(Policy.HeadWeight)
                .Append('|').Append(Policy.ApplyHeadPosition).Append('|').Append(Policy.OverrideNeckShare).Append('|').Append(Policy.NeckShare)
                .Append('|').Append(Policy.OverrideGazeLimits).Append('|').Append(Policy.EyeYaw).Append('|').Append(Policy.EyeUp)
                .Append('|').Append(Policy.EyeDown).Append('|').Append(Policy.GazeGain).Append('|').Append(Policy.Smoothing).Append('|');
            foreach (float weight in Policy.Visemes) builder.Append(weight).Append(',');
            foreach (var output in _outputs)
                foreach (var binding in _bindings[output]) builder.Append(';').Append(output).Append('=').Append(binding.Path).Append('.').Append(binding.Shape);
            foreach (var interaction in _interactions)
            {
                builder.Append(";").Append(interaction.Channel).Append('@').Append(interaction.DriverChannel).Append('#').Append(interaction.DriverFrame)
                    .Append('/').Append((int)interaction.Side).Append('/').Append((int)interaction.DriverDomain).Append('/').Append(interaction.DriverIndex).Append(':');
                foreach (float knot in interaction.DriverKnots) builder.Append(knot).Append(',');
                foreach (string path in interaction.Paths) builder.Append(path).Append(',');
            }
            AppendPoseSignature(builder);
            return builder.ToString();
        }

        private void AppendPoseSignature(StringBuilder builder)
        {
            if (PoseAnimator == null) return;
            var pose = new StringBuilder();
            foreach (var bone in PoseAnimator.GetComponentsInChildren<Transform>(true))
            {
                Vector3 position = bone.localPosition;
                Quaternion rotation = bone.localRotation;
                Vector3 scale = bone.localScale;
                pose.Append(bone.name.Length).Append(':').Append(bone.name).Append(':').Append(bone.childCount)
                    .Append('/').Append(BitConverter.SingleToInt32Bits(position.x)).Append('/').Append(BitConverter.SingleToInt32Bits(position.y))
                    .Append('/').Append(BitConverter.SingleToInt32Bits(position.z)).Append('/').Append(BitConverter.SingleToInt32Bits(rotation.x))
                    .Append('/').Append(BitConverter.SingleToInt32Bits(rotation.y)).Append('/').Append(BitConverter.SingleToInt32Bits(rotation.z))
                    .Append('/').Append(BitConverter.SingleToInt32Bits(rotation.w)).Append('/').Append(BitConverter.SingleToInt32Bits(scale.x))
                    .Append('/').Append(BitConverter.SingleToInt32Bits(scale.y)).Append('/').Append(BitConverter.SingleToInt32Bits(scale.z)).Append(';');
            }
            builder.Append("|pose:").Append(Hash128.Compute(pose.ToString()));
        }

        private static string PathOf(Transform root, Transform transform)
        {
            var chain = new List<string>();
            while (transform != null && transform != root)
            {
                chain.Insert(0, transform.name);
                transform = transform.parent;
            }
            return string.Join("/", chain);
        }
    }
}
