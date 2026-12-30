using UnityEditor;
using UnityEditor.Timeline;
using UnityEngine.Timeline;

namespace QFS
{
    [InitializeOnLoad]
    internal static class SpeechClipPreview
    {
        static SpeechClipPreview() => SpeechClip.Prepared += Present;

        internal static TimelineClip TimelineClipOf(SpeechClip speech)
        {
            var timeline = TimelineEditor.inspectedAsset;
            if (timeline == null) return null;
            foreach (var track in timeline.GetOutputTracks())
                foreach (var clip in track.GetClips())
                    if (clip.asset == speech) return clip;
            return null;
        }

        internal static SpeechTicket For(SpeechClip speech, TimelineClip clip)
        {
            var director = TimelineEditor.inspectedDirector;
            var actor = director != null ? director.GetGenericBinding(clip.GetParentTrack()) as CharacterSpeech : null;
            return speech.TicketFor(actor, true, out _);
        }

        private static void Present(SpeechClip speech)
        {
            var clip = TimelineClipOf(speech);
            if (clip == null) return;
            var reason = RefreshReason.SceneNeedsUpdate | RefreshReason.WindowNeedsRedraw;
            if (speech.Preparation.Failure == null && clip.duration != speech.duration)
            {
                Undo.RecordObject(clip.GetParentTrack(), "Update Speech Duration");
                clip.duration = speech.duration;
                EditorUtility.SetDirty(TimelineEditor.inspectedAsset);
                reason |= RefreshReason.ContentsModified;
            }
            TimelineEditor.Refresh(reason);
        }
    }
}
