using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal enum FaceCaptureClipScale
    {
        Auto,
        Normalized,
        Percent
    }

    internal static class FaceCaptureClips
    {
        internal const string BlendShapePrefix = "blendShape.";
        private const float SamplingTolerance = 1e-4f;
        private const int MaxSamplingDepth = 10;

        private static readonly Dictionary<string, AnimationClip> s_lowered = new Dictionary<string, AnimationClip>(StringComparer.Ordinal);

        internal static AnimationClip Build(FaceCaptureRecording recording, FaceCaptureClipTarget target)
        {
            if (recording == null) throw new ArgumentNullException(nameof(recording));
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (recording.FrameCount == 0) throw new ArgumentException("The recording has no frames.", nameof(recording));
            var clip = new AnimationClip { frameRate = 60f };
            var bindings = new List<EditorCurveBinding>();
            var curves = new List<AnimationCurve>();
            var keys = new List<Keyframe>();
            for (int output = 0; output < FaceCaptureShapes.OutputCount; output++)
            {
                if (!recording.Records(output)) continue;
                keys.Clear();
                for (int frame = 0; frame < recording.FrameCount; frame++)
                {
                    float weight = recording.Weight(frame, output);
                    if (!float.IsNaN(weight)) keys.Add(new Keyframe(recording.Time(frame), weight));
                }
                if (keys.Count == 0) continue;
                var curve = Linear(keys);
                foreach (var shapeBinding in target.BindingsForOutput(output))
                    AddCurve(bindings, curves, shapeBinding.Path, shapeBinding.Shape, curve);
            }
            AddMuscles(recording.HasHead, recording.FrameCount, recording.Time, recording.Muscle, bindings, curves);
            AnimationUtility.SetEditorCurves(clip, bindings.ToArray(), curves.ToArray());
            return clip;
        }

        internal static AnimationClip BuildPortable(FaceCapturePerformance performance, FaceCaptureClipTarget target)
        {
            if (performance == null) throw new ArgumentNullException(nameof(performance));
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (!performance.Validate(out string error)) throw new ArgumentException("The performance data is not usable: " + error, nameof(performance));
            if (performance.FrameCount == 0) throw new ArgumentException("The performance has no frames.", nameof(performance));
            if (!performance.HasLogicalData)
                throw new ArgumentException("The performance is an evaluated reference only; it has no logical tracks to lower.", nameof(performance));
            bool cacheable = Cacheable(performance);
            string key = cacheable ? Key(performance, target) : null;
            if (cacheable && s_lowered.TryGetValue(key, out var cached)) return Copy(cached);
            var clip = Lower(performance, target);
            if (cacheable) s_lowered[key] = Copy(clip);
            return clip;
        }

        internal static AnimationClip Convert(AnimationClip source, FaceCaptureClipScale scale, FaceCaptureClipTarget target)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (target == null) throw new ArgumentNullException(nameof(target));
            var performance = ImportPortable(source, scale, FaceCaptureSourceBindings.FromClip(source));
            performance.SetPolicy(target.Policy);
            try
            {
                return BuildPortable(performance, target);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(performance);
            }
        }

        internal static FaceCapturePerformance ImportPortable(AnimationClip source, FaceCaptureClipScale scale, FaceCaptureSourceBindings bindings)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (source.legacy) throw new ArgumentException("Legacy clips are not supported: " + source.name, nameof(source));
            if (scale == FaceCaptureClipScale.Auto)
                throw new ArgumentException("Select normalized or percent units; curve magnitude cannot distinguish low percent from normalized overdrive.", nameof(scale));
            if (bindings == null) bindings = FaceCaptureSourceBindings.FromClip(source);
            var curves = new AnimationCurve[FaceCaptureShapes.OutputCount];
            var present = new bool[FaceCaptureShapes.OutputCount];
            var times = new SortedSet<float>();
            foreach (int output in bindings.Outputs)
                present[output] = ReadOutput(source, bindings, output, curves, times);
            if (!present.Any(value => value)) throw new ArgumentException("The clip carries no face capture shape curves: " + source.name, nameof(source));
            if (times.Count == 0) throw new ArgumentException("The face capture curves have no keyed time: " + source.name, nameof(source));
            var sorted = times.ToArray();
            float factor = scale == FaceCaptureClipScale.Percent ? 100f : 1f;
            var logicalPresent = new bool[sorted.Length * FaceCaptureShapes.OutputCount];
            var logical = ToLogical(curves, sorted, factor, logicalPresent, source);
            var performance = ScriptableObject.CreateInstance<FaceCapturePerformance>();
            performance.SetEvaluation(FaceCaptureEvaluator.Version, source.name, false, sorted);
            performance.SetLogical(logical, logicalPresent);
            performance.SetEvaluated(new float[logical.Length], new bool[logical.Length]);
            var muscles = new float[sorted.Length * FaceCaptureRecording.MuscleCount];
            for (int index = 0; index < muscles.Length; index++) muscles[index] = float.NaN;
            performance.SetMuscles(muscles, new bool[muscles.Length]);
            performance.SetEyes(new Vector2[sorted.Length], new Vector2[sorted.Length], new bool[sorted.Length]);
            performance.SetHead(new Quaternion[sorted.Length], new bool[sorted.Length], new Vector3[sorted.Length], new bool[sorted.Length]);
            performance.SetPolicy(new FaceCapturePerformancePolicy());
            performance.SetCompanion(FaceCaptureCompanionBuilder.Extract(source));
            return performance;
        }

        private static bool ReadOutput(AnimationClip source, FaceCaptureSourceBindings bindings, int output,
            AnimationCurve[] curves, SortedSet<float> times)
        {
            if (!bindings.TryResolve(output, out var binding, out string conflict)) throw new ArgumentException(conflict, nameof(bindings));
            var curve = AnimationUtility.GetEditorCurve(source, binding);
            if (curve == null) return false;
            curves[output] = curve;
            CollectTimes(curve, source.length, times);
            return true;
        }

        private static float[] ToLogical(AnimationCurve[] curves, float[] times, float factor, bool[] presence, AnimationClip source)
        {
            var logical = new float[times.Length * FaceCaptureShapes.OutputCount];
            for (int output = 0; output < FaceCaptureShapes.OutputCount; output++)
            {
                var curve = curves[output];
                for (int frame = 0; frame < times.Length; frame++)
                {
                    int index = frame * FaceCaptureShapes.OutputCount + output;
                    logical[index] = curve == null ? float.NaN : curve.Evaluate(times[frame]) / factor;
                    presence[index] = curve != null;
                    if (curve != null && (!float.IsFinite(logical[index]) || logical[index] < 0f))
                        throw new ArgumentException("The source curve for " + FaceCaptureShapes.NameOf(output) + " is not a finite, nonnegative coefficient.", nameof(source));
                }
            }
            return logical;
        }

        internal static string SavePortable(FaceCapturePerformance performance, string path)
        {
            string unique = AssetDatabase.GenerateUniqueAssetPath(path);
            AssetDatabase.CreateAsset(performance, unique);
            return unique;
        }

        internal static FaceCapturePerformance Snapshot(FaceCaptureRecording recording, string source) =>
            Snapshot(recording, source, new FaceCapturePerformancePolicy());

        internal static FaceCapturePerformance Snapshot(FaceCaptureRecording recording, string source, FaceCapturePerformancePolicy policy) =>
            FaceCapturePerformance.FromRecording(recording, source, policy);

        internal static string Save(AnimationClip clip, string path)
        {
            string unique = AssetDatabase.GenerateUniqueAssetPath(path);
            AssetDatabase.CreateAsset(clip, unique);
            return unique;
        }

        internal static void ClearLoweredCache()
        {
            foreach (var clip in s_lowered.Values)
                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
            s_lowered.Clear();
        }

        [MenuItem("Assets/Archetype Generator/Convert Face Capture Clip", true)]
        private static bool CanConvertSelection() => SelectedClips().Count > 0;

        // The selected clips, also those inside a model file, and the face clips of a selected model file.
        private static List<AnimationClip> SelectedClips()
        {
            var clips = new List<AnimationClip>();
            foreach (var item in Selection.objects)
            {
                if (item is AnimationClip clip && AssetDatabase.Contains(clip)) clips.Add(clip);
                else if (item is GameObject && AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(item)) is ModelImporter model)
                    clips.AddRange(AssetDatabase.LoadAllAssetsAtPath(model.assetPath).OfType<AnimationClip>()
                        .Where(inside => (inside.hideFlags & HideFlags.HideInHierarchy) == 0 && FaceCaptureSourceBindings.FromClip(inside).Outputs.Any()));
            }
            return clips.Distinct().ToList();
        }

        [MenuItem("Assets/Archetype Generator/Convert Face Capture Clip")]
        private static void ConvertSelection()
        {
            int choice = EditorUtility.DisplayDialogComplex("Face capture curve units",
                "Choose the units used by the selected clips. Convert clips with different units separately.",
                "Normalized (0–1)", "Cancel", "Percent (0–100)");
            if (choice == 1) return;
            var scale = choice == 0 ? FaceCaptureClipScale.Normalized : FaceCaptureClipScale.Percent;
            foreach (var clip in SelectedClips())
            {
                string folder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(clip)).Replace('\\', '/');
                FaceCapturePerformance portable;
                try
                {
                    portable = ImportPortable(clip, scale, FaceCaptureSourceBindings.FromClip(clip));
                }
                catch (ArgumentException problem)
                {
                    Debug.LogError(clip.name + " was not converted. " + problem.Message, clip);
                    continue;
                }
                string saved;
                try
                {
                    saved = SavePortable(portable, folder + "/" + clip.name + " (Face Capture).asset");
                }
                catch
                {
                    UnityEngine.Object.DestroyImmediate(portable);
                    throw;
                }
                Debug.Log("Converted " + clip.name + " to " + saved);
            }
        }

        private static AnimationClip Lower(FaceCapturePerformance performance, FaceCaptureClipTarget target)
        {
            using var lowering = new Lowering(performance, target);
            lowering.Run();
            var clip = new AnimationClip { frameRate = 60f };
            if (performance.Companion != null) FaceCaptureCompanionBuilder.Apply(performance.Companion, clip);
            var bindings = new List<EditorCurveBinding>();
            var curves = new List<AnimationCurve>();
            for (int output = 0; output < FaceCaptureShapes.OutputCount; output++)
                WriteOutput(lowering.OutputProvided[output] ? lowering.OutputKeys[output] : null, output, target, bindings, curves);
            foreach (var interaction in lowering.InteractionKeys)
                WriteInteraction(interaction, target, bindings, curves);
            WritePoseMuscles(lowering, bindings, curves);
            AddMuscles(performance.HasMuscles, performance.FrameCount, performance.Time, performance.Muscle, bindings, curves);
            WritePosePosition(lowering, target, bindings, curves);
            AnimationUtility.SetEditorCurves(clip, bindings.ToArray(), curves.ToArray());
            return clip;
        }

        private sealed class Lowering : IDisposable
        {
            private const float TolerancePercent = .01f;
            private const int MaxSubdivisionPasses = 6;

            private readonly FaceCapturePerformance _performance;
            private readonly FaceCaptureClipTarget _target;
            private readonly FaceCaptureEvaluationInputs _inputs;
            private readonly FaceCaptureEvaluator _evaluator;
            private readonly FaceCapturePlaybackTimeline _timeline;
            private readonly FaceCaptureFrame _frame = new FaceCaptureFrame();
            private readonly Dictionary<string, List<AnimationCurve>> _driverCurves;
            private readonly List<float> _times = new List<float>();
            private readonly FaceCapturePoseSampler _pose;

            internal readonly List<Keyframe>[] OutputKeys = new List<Keyframe>[FaceCaptureShapes.OutputCount];
            internal readonly bool[] OutputProvided = new bool[FaceCaptureShapes.OutputCount];
            internal readonly Dictionary<string, List<Keyframe>> InteractionKeys = new Dictionary<string, List<Keyframe>>(StringComparer.Ordinal);
            internal readonly List<Keyframe>[] MuscleKeys = new List<Keyframe>[FaceCaptureRecording.MuscleCount];
            internal readonly List<Keyframe>[] PositionKeys = new List<Keyframe>[3];

            internal Lowering(FaceCapturePerformance performance, FaceCaptureClipTarget target)
            {
                _performance = performance;
                _target = target;
                _inputs = target.CaptureInputs(performance.Policy);
                _evaluator = new FaceCaptureEvaluator(_inputs);
                _timeline = new FaceCapturePlaybackTimeline(performance);
                _timeline.PrepareRandomAccess();
                _driverCurves = DriverCurves(performance);
                bool head = performance.HasLogicalHead && _inputs.HeadMode != (int)FaceCaptureHeadMode.Off;
                bool eyes = target.DriveEyeBones && (performance.HasLogicalEyes || performance.HasLogicalGaze);
                if (head || eyes || performance.HasLogicalPosition && _inputs.ApplyHeadPosition)
                    _pose = new FaceCapturePoseSampler(target.PoseAnimator, performance.Companion);
                foreach (var interaction in target.Interactions) InteractionKeys[interaction.Channel] = new List<Keyframe>();
            }

            internal void Run()
            {
                var times = Times();
                for (int index = 0; index < times.Length; index++)
                {
                    float time = times[index];
                    _timeline.Sample(time, _frame);
                    _evaluator.EvaluateUnsmoothed(_frame);
                    _evaluator.EvaluatePose(_inputs);
                    _evaluator.SettleShutEyes();
                    Collect(time);
                    if (_pose != null)
                    {
                        bool eyes = _target.DriveEyeBones && (_performance.HasLogicalEyes || _performance.HasLogicalGaze);
                        _pose.Sample(time, _frame, _evaluator, _inputs, eyes);
                        if (_performance.HasLogicalHead && _inputs.HeadMode != (int)FaceCaptureHeadMode.Off)
                            for (int muscle = 0; muscle < 6; muscle++) AddMuscle(muscle, _pose.Muscle(muscle), time);
                        if (eyes)
                            for (int muscle = 6; muscle < FaceCaptureRecording.MuscleCount; muscle++) AddMuscle(muscle, _pose.Muscle(muscle), time);
                        if (_performance.HasLogicalPosition && _inputs.ApplyHeadPosition)
                            for (int axis = 0; axis < 3; axis++) AddPosition(axis, _pose.Position[axis], time);
                    }
                }
            }

            private float[] Times()
            {
                var times = new SortedSet<float>();
                for (int frame = 0; frame < _performance.FrameCount; frame++) times.Add(_performance.Time(frame));
                if (_performance.Policy.Smoothing > 0f)
                {
                    var initial = new List<float>(times);
                    for (int index = 0; index + 1 < initial.Count; index++)
                        for (int step = 1; step < 4; step++) times.Add(Mathf.Lerp(initial[index], initial[index + 1], step / 4f));
                }
                for (int pass = 0; pass < MaxSubdivisionPasses; pass++)
                {
                    var ordered = new List<float>(times);
                    var additions = new List<float>();
                    for (int index = 0; index + 1 < ordered.Count; index++)
                    {
                        float start = ordered[index];
                        float end = ordered[index + 1];
                        if (!NeedsSubdivision(start, end)) continue;
                        additions.Add(Mathf.Lerp(start, end, .25f));
                        additions.Add(Mathf.Lerp(start, end, .5f));
                        additions.Add(Mathf.Lerp(start, end, .75f));
                    }
                    if (additions.Count == 0) break;
                    foreach (float time in additions) times.Add(time);
                }
                _times.Clear();
                _times.AddRange(times);
                return _times.ToArray();
            }

            private bool NeedsSubdivision(float start, float end)
            {
                if (end - start <= 1e-5f) return false;
                var first = Evaluate(start);
                var last = Evaluate(end);
                return Deviates(first, last, Evaluate(Mathf.Lerp(start, end, .5f)), .5f)
                    || Deviates(first, last, Evaluate(Mathf.Lerp(start, end, .25f)), .25f)
                    || Deviates(first, last, Evaluate(Mathf.Lerp(start, end, .75f)), .75f);
            }

            private sealed class Sample
            {
                internal readonly float[] Weights;
                internal readonly float[] Interactions;

                internal Sample(float[] weights, float[] interactions)
                {
                    Weights = weights;
                    Interactions = interactions;
                }
            }

            private bool Deviates(Sample first, Sample last, Sample sample, float blend)
            {
                for (int output = 0; output < FaceCaptureShapes.OutputCount; output++)
                {
                    if (_target.BindingsForOutput(output).Count == 0) continue;
                    if (Mathf.Abs(Mathf.Lerp(first.Weights[output], last.Weights[output], blend) - sample.Weights[output]) * 100f > TolerancePercent)
                        return true;
                }
                for (int index = 0; index < sample.Interactions.Length; index++)
                    if (Mathf.Abs(Mathf.Lerp(first.Interactions[index], last.Interactions[index], blend) - sample.Interactions[index]) > TolerancePercent)
                        return true;
                return false;
            }

            private Sample Evaluate(float time)
            {
                _timeline.Sample(time, _frame);
                _evaluator.EvaluateUnsmoothed(_frame);
                _evaluator.EvaluatePose(_inputs);
                _evaluator.SettleShutEyes();
                var weights = new float[FaceCaptureShapes.OutputCount];
                Array.Copy(_evaluator.Weights, weights, weights.Length);
                return new Sample(weights, InteractionWeights(time));
            }

            private float[] InteractionWeights(float time)
            {
                var weights = new float[_target.Interactions.Count];
                for (int index = 0; index < weights.Length; index++) weights[index] = InteractionAt(time, _target.Interactions[index]);
                return weights;
            }

            private void Collect(float time)
            {
                for (int output = 0; output < FaceCaptureShapes.OutputCount; output++)
                {
                    if (_target.BindingsForOutput(output).Count == 0) continue;
                    bool provided = _evaluator.Provided[output];
                    OutputProvided[output] |= provided;
                    OutputKeys[output] ??= new List<Keyframe>();
                    OutputKeys[output].Add(new Keyframe(time, provided ? _evaluator.Weights[output] * 100f : 0f));
                }
                foreach (var interaction in _target.Interactions)
                    InteractionKeys[interaction.Channel].Add(new Keyframe(time, InteractionAt(time, interaction)));
            }

            private float InteractionAt(float time, FaceCaptureClipTarget.InteractionTarget interaction)
            {
                if (interaction.DriverKnots.Length == 0) return 0f;
                float driver = interaction.DriverDomain == LiveDriverDomain.CaptureOutput
                    ? _evaluator.Weights[interaction.DriverIndex] * 100f
                    : Curves(_driverCurves, interaction.DriverChannel, time);
                float blink = _evaluator.Weights[interaction.Side == FaceCaptureInteractionSide.Left
                    ? (int)FaceCaptureShape.EyeBlinkLeft : (int)FaceCaptureShape.EyeBlinkRight];
                return FaceCaptureEvaluator.InteractionWeight(blink, driver, interaction.DriverKnots, interaction.DriverFrame);
            }

            private void AddMuscle(int index, float value, float time)
            {
                MuscleKeys[index] ??= new List<Keyframe>();
                MuscleKeys[index].Add(new Keyframe(time, value));
            }

            private void AddPosition(int axis, float value, float time)
            {
                PositionKeys[axis] ??= new List<Keyframe>();
                PositionKeys[axis].Add(new Keyframe(time, value));
            }

            public void Dispose() => _pose?.Dispose();
        }

        private static void WritePoseMuscles(Lowering lowering, List<EditorCurveBinding> bindings, List<AnimationCurve> curves)
        {
            for (int muscle = 0; muscle < FaceCaptureRecording.MuscleCount; muscle++)
            {
                var keys = lowering.MuscleKeys[muscle];
                if (keys == null || keys.Count == 0) continue;
                AddTypedCurve(bindings, curves, string.Empty, typeof(Animator), FaceCaptureRecording.MuscleNames[muscle], Linear(keys));
            }
        }

        private static void WritePosePosition(Lowering lowering, FaceCaptureClipTarget target,
            List<EditorCurveBinding> bindings, List<AnimationCurve> curves)
        {
            string path = !string.IsNullOrEmpty(target.NeckBonePath) ? target.NeckBonePath : target.HeadBonePath;
            if (string.IsNullOrEmpty(path)) return;
            for (int axis = 0; axis < lowering.PositionKeys.Length; axis++)
            {
                var keys = lowering.PositionKeys[axis];
                if (keys == null || keys.Count == 0) continue;
                AddTypedCurve(bindings, curves, path, typeof(Transform), "m_LocalPosition." + (axis == 0 ? "x" : axis == 1 ? "y" : "z"), Linear(keys));
            }
        }

        private static void AddTypedCurve(List<EditorCurveBinding> bindings, List<AnimationCurve> curves, string path, Type type, string property, AnimationCurve curve)
        {
            bindings.Add(EditorCurveBinding.FloatCurve(path, type, property));
            curves.Add(curve);
        }

        private static void WriteOutput(List<Keyframe> keys, int output, FaceCaptureClipTarget target,
            List<EditorCurveBinding> bindings, List<AnimationCurve> curves)
        {
            if (keys == null || keys.Count == 0) return;
            var curve = Linear(keys);
            foreach (var shapeBinding in target.BindingsForOutput(output))
                AddCurve(bindings, curves, shapeBinding.Path, shapeBinding.Shape, curve);
        }

        private static void WriteInteraction(KeyValuePair<string, List<Keyframe>> interaction, FaceCaptureClipTarget target,
            List<EditorCurveBinding> bindings, List<AnimationCurve> curves)
        {
            if (interaction.Value.Count == 0) return;
            var curve = Linear(interaction.Value);
            foreach (string path in target.PathsForInteraction(interaction.Key))
                AddCurve(bindings, curves, path, interaction.Key, curve);
        }

        private static Dictionary<string, List<AnimationCurve>> DriverCurves(FaceCapturePerformance performance)
        {
            var curves = new Dictionary<string, List<AnimationCurve>>(StringComparer.Ordinal);
            var companion = performance.Companion;
            if (companion == null) return curves;
            foreach (var curve in companion.FloatCurves)
            {
                if (curve.Curve == null || curve.Property == null || !curve.Property.StartsWith(BlendShapePrefix, StringComparison.Ordinal)) continue;
                string channel = curve.Property.Substring(BlendShapePrefix.Length);
                if (!curves.TryGetValue(channel, out var list)) curves[channel] = list = new List<AnimationCurve>();
                list.Add(curve.Curve);
            }
            return curves;
        }

        private static float Curves(Dictionary<string, List<AnimationCurve>> curves, string channel, float time) =>
            curves.TryGetValue(channel, out var list) && list.Count > 0 ? list[0].Evaluate(time) : 0f;

        private static void CollectTimes(AnimationCurve curve, float length, SortedSet<float> times)
        {
            var keys = curve.keys;
            if (keys.Length == 0)
            {
                times.Add(0f);
                return;
            }
            times.Add(0f);
            float start = Mathf.Max(0f, keys[0].time);
            float end = Mathf.Max(start, Mathf.Max(length, keys[keys.Length - 1].time));
            times.Add(start);
            times.Add(end);
            float previous = 0f;
            for (int index = 0; index < keys.Length; index++)
            {
                if (keys[index].time < 0f) continue;
                float current = keys[index].time;
                times.Add(current);
                if (current > previous) Subdivide(curve, previous, current, 0, times);
                previous = current;
            }
            if (end > previous) Subdivide(curve, previous, end, 0, times);
        }

        private static void Subdivide(AnimationCurve curve, float start, float end, int depth, SortedSet<float> times)
        {
            if (depth >= MaxSamplingDepth || end - start <= 1e-5f || times.Count > 8192) return;
            float middle = (start + end) * .5f;
            float quarter = (start + middle) * .5f;
            float threeQuarters = (middle + end) * .5f;
            times.Add(middle);
            times.Add(quarter);
            times.Add(threeQuarters);
            if (Deviation(curve, start, end, middle) <= SamplingTolerance
                && Deviation(curve, start, end, quarter) <= SamplingTolerance
                && Deviation(curve, start, end, threeQuarters) <= SamplingTolerance) return;
            Subdivide(curve, start, middle, depth + 1, times);
            Subdivide(curve, middle, end, depth + 1, times);
        }

        private static float Deviation(AnimationCurve curve, float start, float end, float time)
        {
            float linear = Mathf.LerpUnclamped(curve.Evaluate(start), curve.Evaluate(end), (time - start) / (end - start));
            return Mathf.Abs(curve.Evaluate(time) - linear);
        }

        private static void AddMuscles(bool hasHead, int frames, Func<int, float> time, Func<int, int, float> muscle,
            List<EditorCurveBinding> bindings, List<AnimationCurve> curves)
        {
            if (!hasHead) return;
            var keys = new List<Keyframe>();
            for (int index = 0; index < FaceCaptureRecording.MuscleCount; index++)
            {
                var binding = EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), FaceCaptureRecording.MuscleNames[index]);
                if (bindings.Contains(binding)) continue;
                keys.Clear();
                for (int frame = 0; frame < frames; frame++)
                {
                    float value = muscle(frame, index);
                    if (!float.IsNaN(value)) keys.Add(new Keyframe(time(frame), value));
                }
                if (keys.Count == 0) continue;
                bindings.Add(EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), FaceCaptureRecording.MuscleNames[index]));
                curves.Add(Linear(keys));
            }
        }

        private static void AddCurve(List<EditorCurveBinding> bindings, List<AnimationCurve> curves, string path, string shape, AnimationCurve curve)
        {
            bindings.Add(EditorCurveBinding.FloatCurve(path, typeof(SkinnedMeshRenderer), BlendShapePrefix + shape));
            curves.Add(curve);
        }

        private static AnimationClip Copy(AnimationClip source)
        {
            var clip = new AnimationClip { frameRate = source.frameRate };
            var bindings = AnimationUtility.GetCurveBindings(source);
            var curves = new AnimationCurve[bindings.Length];
            for (int index = 0; index < bindings.Length; index++) curves[index] = AnimationUtility.GetEditorCurve(source, bindings[index]);
            AnimationUtility.SetEditorCurves(clip, bindings, curves);
            foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(source))
                AnimationUtility.SetObjectReferenceCurve(clip, binding, AnimationUtility.GetObjectReferenceCurve(source, binding));
            AnimationUtility.SetAnimationClipSettings(clip, AnimationUtility.GetAnimationClipSettings(source));
            AnimationUtility.SetAnimationEvents(clip, AnimationUtility.GetAnimationEvents(source));
            return clip;
        }

        private static bool Cacheable(FaceCapturePerformance performance)
        {
            if (performance.HasMuscles) return false;
            var companion = performance.Companion;
            if (companion == null) return true;
            var settings = companion.Settings;
            if (settings.FrameRate != 60f || settings.Length > 0f || settings.StartTime != 0f || settings.StopTime != 0f
                || settings.CycleOffset != 0f || settings.LoopTime || settings.LoopBlend || settings.Mirror || settings.HasAdditiveReferencePose) return false;
            return companion.FloatCurves.Length == 0 && companion.ObjectCurves.Length == 0 && companion.Events.Length == 0;
        }

        private static string Key(FaceCapturePerformance performance, FaceCaptureClipTarget target)
        {
            var key = new System.Text.StringBuilder();
            key.Append(performance.FormatVersion).Append('|').Append(performance.EvaluatorVersion).Append('|').Append(performance.FrameCount).Append('|')
                .Append(performance.HasLogicalTracks ? 1 : 0).Append('|');
            for (int frame = 0; frame < performance.FrameCount; frame++) key.Append(performance.Time(frame).ToString("R")).Append(',');
            AppendPolicy(key, performance.Policy);
            key.Append('|');
            for (int output = 0; output < FaceCaptureShapes.OutputCount; output++)
            {
                if (!performance.Records(output)) continue;
                key.Append(output).Append(':');
                for (int frame = 0; frame < performance.FrameCount; frame++)
                {
                    bool owns = performance.OwnsLogical(frame, output);
                    key.Append(owns ? '1' : '0');
                    if (owns) key.Append(performance.LogicalWeight(frame, output).ToString("R")).Append(',');
                }
            }
            for (int frame = 0; frame < performance.FrameCount; frame++)
            {
                bool hasEyes = performance.TryGetEyes(frame, out var eyeLeft, out var eyeRight);
                key.Append(hasEyes ? '1' : '0');
                if (hasEyes)
                    key.Append(eyeLeft.x.ToString("R")).Append(',').Append(eyeLeft.y.ToString("R")).Append(',')
                        .Append(eyeRight.x.ToString("R")).Append(',').Append(eyeRight.y.ToString("R")).Append(';');
                key.Append(performance.TryGetHeadRotation(frame, out var rotation) ? rotation.ToString("R") : "-").Append(';');
                key.Append(performance.TryGetHeadPosition(frame, out var position) ? position.ToString("R") : "-").Append(';');
            }
            key.Append('|').Append(target.Signature);
            return key.ToString();
        }

        private static void AppendPolicy(System.Text.StringBuilder key, FaceCapturePerformancePolicy policy)
        {
            key.Append('|').Append(policy.EmotionMode).Append(',').Append(policy.HeadMode).Append(',').Append(policy.Weight.ToString("R"))
                .Append(',').Append(policy.HeadWeight.ToString("R")).Append(',').Append(policy.ApplyHeadPosition ? 1 : 0)
                .Append(',').Append(policy.OverrideNeckShare ? 1 : 0).Append(',').Append(policy.NeckShare.ToString("R"))
                .Append(',').Append(policy.OverrideGazeLimits ? 1 : 0).Append(',').Append(policy.EyeYaw.ToString("R"))
                .Append(',').Append(policy.EyeUp.ToString("R")).Append(',').Append(policy.EyeDown.ToString("R"))
                .Append(',').Append(policy.GazeGain.ToString("R")).Append(',').Append(policy.Smoothing.ToString("R")).Append(';');
            foreach (float weight in policy.Visemes) key.Append(weight.ToString("R")).Append(',');
        }

        private static AnimationCurve Linear(List<Keyframe> keys)
        {
            var result = keys.ToArray();
            for (int index = 0; index < result.Length; index++)
            {
                float incoming = index > 0 ? Slope(result[index - 1], result[index]) : 0f;
                float outgoing = index + 1 < result.Length ? Slope(result[index], result[index + 1]) : 0f;
                if (index == 0) incoming = outgoing;
                if (index + 1 == result.Length) outgoing = incoming;
                result[index].inTangent = incoming;
                result[index].outTangent = outgoing;
            }
            return new AnimationCurve(result);
        }

        private static float Slope(Keyframe from, Keyframe to) => (to.value - from.value) / (to.time - from.time);
    }
}
