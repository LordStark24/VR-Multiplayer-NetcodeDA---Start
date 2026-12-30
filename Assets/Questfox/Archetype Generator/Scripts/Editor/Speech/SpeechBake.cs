using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    public static class SpeechBake
    {
        public const float FrameRate = 60f;
        private const float StepEdge = 1e-3f;

        public static AnimationClip ToClip(CharacterSpeech speech, SpeechTicket ticket, SpeechStyle style = null)
        {
            if (speech == null) throw new ArgumentNullException(nameof(speech));
            var capture = speech.GetComponentInParent<CharacterFaceCapture>(true);
            var assembly = capture != null ? capture.Assembly : null;
            if (assembly == null) throw new InvalidOperationException("Baking a spoken line needs a spawned character with Character Face Capture. Add Character Face Capture to its Character Spawner, spawn it and bake again.");
            var performance = ToPerformance(ticket, Resolve(speech, style), speech.Lowering());
            try
            {
                var clip = FaceCaptureClips.BuildPortable(performance, FaceCaptureClipTarget.FromCharacter(assembly, performance.Policy));
                clip.name = ticket.Text;
                return clip;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(performance);
            }
        }

        public static FaceCapturePerformance ToPerformance(CharacterSpeech speech, SpeechTicket ticket, SpeechStyle style = null)
        {
            if (speech == null) throw new ArgumentNullException(nameof(speech));
            return ToPerformance(ticket, Resolve(speech, style), speech.Lowering());
        }

        internal static FaceCapturePerformance ToPerformance(SpeechTicket ticket, SpeechStyle style, SpeechLowering lowering)
        {
            if (ticket == null) throw new ArgumentNullException(nameof(ticket));
            var times = Times(ticket.Duration, style);
            int frames = times.Length;
            const int outputs = FaceCaptureShapes.OutputCount;
            var logical = new float[frames * outputs];
            var presence = new bool[frames * outputs];
            var channels = new float[SpeechPerformance.Channels];
            var arkit = new float[FaceCaptureShapes.ArKitCount];
            var presentation = new SpeechPresentation();
            for (int frame = 0; frame < frames; frame++)
            {
                float time = times[frame];
                var contact = SpeechMouth.Compose(ticket.Performance, time, style, lowering, channels, arkit, ref presentation, ticket.Clip != null);
                float engagement = SpeechLine.Onset(time, contact);
                for (int output = 0; output < outputs; output++)
                {
                    int index = frame * outputs + output;
                    bool mouth = output < FaceCaptureShapes.ArKitCount && FaceCaptureShapes.RegionOf(output) == FaceRegion.JawMouth;
                    presence[index] = mouth;
                    logical[index] = mouth ? arkit[output] * engagement : float.NaN;
                }
            }
            var performance = ScriptableObject.CreateInstance<FaceCapturePerformance>();
            performance.name = ticket.Text;
            performance.SetEvaluation(FaceCaptureEvaluator.Version, "speech: " + ticket.Text, false, times);
            performance.SetLogical(logical, presence);
            performance.SetEvaluated(new float[logical.Length], new bool[logical.Length]);
            var muscles = new float[frames * FaceCaptureRecording.MuscleCount];
            for (int index = 0; index < muscles.Length; index++) muscles[index] = float.NaN;
            performance.SetMuscles(muscles, new bool[muscles.Length]);
            performance.SetEyes(new Vector2[frames], new Vector2[frames], new bool[frames]);
            performance.SetHead(new Quaternion[frames], new bool[frames], new Vector3[frames], new bool[frames]);
            performance.SetPolicy(new FaceCapturePerformancePolicy { EmotionMode = (int)FaceCaptureEmotionMode.Combine, Visemes = lowering.Table });
            performance.SetCompanion(null);
            return performance;
        }

        private static float[] Times(float duration, SpeechStyle style)
        {
            var times = new SortedSet<float>();
            int frames = Mathf.CeilToInt(duration * FrameRate);
            for (int frame = 0; frame <= frames; frame++) times.Add(Mathf.Min(frame / FrameRate, duration));
            if (style.StepRate > 0f)
                for (float step = 1f / style.StepRate; step < duration; step += 1f / style.StepRate)
                {
                    times.Add(step - StepEdge);
                    times.Add(step);
                }
            var result = new float[times.Count];
            times.CopyTo(result);
            return result;
        }

        private static SpeechStyle Resolve(CharacterSpeech speech, SpeechStyle style) => style != null ? style : speech.StyleOrNatural;
    }
}
