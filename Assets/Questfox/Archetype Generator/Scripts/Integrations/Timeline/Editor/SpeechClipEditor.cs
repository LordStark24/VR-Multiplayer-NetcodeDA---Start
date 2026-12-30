using UnityEditor;
using UnityEditor.Timeline;
using UnityEngine;
using UnityEngine.Timeline;

namespace QFS
{
    [CustomTimelineEditor(typeof(SpeechClip))]
    internal sealed class SpeechClipEditor : ClipEditor
    {
        private static readonly Color Marker = new Color(1f, 1f, 1f, .35f);
        private static readonly Color TagMarker = new Color(1f, .8f, .2f, .8f);
        private static readonly Color FixMarker = new Color(.3f, .8f, 1f, .9f);

        public override ClipDrawOptions GetClipOptions(TimelineClip clip)
        {
            var options = base.GetClipOptions(clip);
            if (!(clip.asset is SpeechClip speech)) return options;
            int orphans = speech.Orphans.Count;
            if (orphans > 0) options.errorText = orphans == 1 ? "1 word fix lost its word" : orphans + " word fixes lost their words";
            if (speech.Preparation.Failure != null) options.errorText = speech.Preparation.Failure.Message;
            return options;
        }

        public override void DrawBackground(TimelineClip clip, ClipBackgroundRegion region)
        {
            if (!(clip.asset is SpeechClip speech) || string.IsNullOrEmpty(speech.Text)) return;
            var evidence = SpeechClipPreview.For(speech, clip).Evidence;
            double span = region.endTime - region.startTime;
            if (span <= 0) return;
            var rect = region.position;
            for (int index = 0; index < evidence.Words.Count; index++)
            {
                var word = evidence.Words[index];
                float x = rect.x + (float)((word.Start - region.startTime) / span) * rect.width;
                if (x < rect.x || x > rect.xMax) continue;
                EditorGUI.DrawRect(new Rect(x, rect.y, 1f, rect.height), Marker);
                string text = evidence.Text.Substring(word.CharStart, word.CharEnd - word.CharStart);
                GUI.Label(new Rect(x + 2f, rect.y, 120f, rect.height), index + " " + text, EditorStyles.miniLabel);
            }
            DrawFixes(speech, evidence, region);
            foreach (var tag in evidence.Tags)
            {
                float x = rect.x + (float)((tag.Time - region.startTime) / span) * rect.width;
                if (x < rect.x || x > rect.xMax) continue;
                EditorGUI.DrawRect(new Rect(x, rect.y, 2f, rect.height), TagMarker);
                GUI.Label(new Rect(x + 3f, rect.yMax - 14f, 120f, 14f), "[" + tag.Name + "]", EditorStyles.miniLabel);
            }
        }

        private static void DrawFixes(SpeechClip speech, SpeechEvidence evidence, ClipBackgroundRegion region)
        {
            double span = region.endTime - region.startTime;
            var rect = region.position;
            foreach (var fix in speech.WordFixes)
            {
                if (fix.Word >= evidence.Words.Count) continue;
                float x = rect.x + (float)((evidence.Words[fix.Word].Start - region.startTime) / span) * rect.width;
                if (x >= rect.x && x <= rect.xMax) EditorGUI.DrawRect(new Rect(x, rect.y, 2f, 4f), FixMarker);
            }
        }

        public override void OnClipChanged(TimelineClip clip)
        {
            if (!(clip.asset is SpeechClip speech)) return;
            clip.duration = SpeechClipPreview.For(speech, clip).Duration;
        }
    }
}
