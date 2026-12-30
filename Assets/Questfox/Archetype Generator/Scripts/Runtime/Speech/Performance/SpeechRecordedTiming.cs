using System;

namespace QFS
{
    internal static class SpeechRecordedTiming
    {
        private const float Margin = .03f;

        internal static void Stretch(SpeechEvidence evidence, float duration)
        {
            float start = SpeechEvidence.LeadIn, end = evidence.KnownEnd;
            float target = Math.Max(start + .05f, duration - SpeechEvidence.Tail);
            evidence.TimingEstimated = true;
            if (end <= start) return;
            float scale = (target - start) / (end - start);
            evidence.Remap(time => time <= start ? time : start + (time - start) * scale);
        }

        internal static bool Fit(SpeechEvidence evidence, float length, float[] energy)
        {
            float first = float.PositiveInfinity, last = 0f;
            foreach (var segment in evidence.Segments)
            {
                if (segment.Kind == SpeechSegmentKind.Pause) continue;
                first = Math.Min(first, segment.Start);
                last = Math.Max(last, segment.End);
            }
            evidence.TimingEstimated = true;
            float tail = evidence.KnownEnd;
            if (first > last)
            {
                if (tail > length) evidence.Remap(time => time / tail * length);
                return false;
            }
            if (energy != null && energy.Length > 0 && new SpeechRecordedAlignment(evidence, new SpeechLoudness(energy)).TryApply()) return true;
            float start = Math.Min(Margin, length * .1f), end = length - start;
            evidence.Remap(Map);
            return false;

            float Map(float time)
            {
                if (time < first) return time / first * start;
                if (time > last) return end + (time - last) / (tail - last) * start;
                return start + (time - first) / (last - first) * (end - start);
            }
        }
    }
}
