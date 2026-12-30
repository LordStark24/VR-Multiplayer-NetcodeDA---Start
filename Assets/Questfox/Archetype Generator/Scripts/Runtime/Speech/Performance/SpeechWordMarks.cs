using System;

namespace QFS
{
    internal static class SpeechWordMarks
    {
        internal static void Voice(SpeechEvidence marked, in SpeechCompileSettings settings, SpeechPronunciationTable project)
        {
            if (marked.Words.Count == 0 || marked.Text.Length == 0 || HasSounds(marked)) return;
            var estimate = new SpeechEvidence(marked.Text);
            SpeechTextFrontEnd.Append(estimate, Array.Empty<SpeechTag>(), marked.Text.Length, true, settings, project);
            if (estimate.Words.Count == 0) return;
            marked.TimingEstimated = true;
            var placement = new SpeechWordPlacement(estimate.Words, marked.Words);
            foreach (var segment in estimate.Segments) marked.Segments.Add(placement.Segment(segment));
            foreach (var accent in estimate.Accents) marked.Accents.Add(new SpeechAccent(accent.Kind, placement.Global(accent.Time)));
            marked.Cursor = Math.Max(marked.Cursor, placement.Global(estimate.Cursor));
        }

        private static bool HasSounds(SpeechEvidence evidence)
        {
            foreach (var segment in evidence.Segments)
                if (segment.Kind != SpeechSegmentKind.Pause) return true;
            return false;
        }
    }
}
