using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal static class RecordedDialogueCheck
    {
        internal static List<SpeechDiagnostic> Of(RecordedDialogue dialogue, IReadOnlyList<SpeechLookTarget> targets, SpeechTicket ticket)
        {
            var found = new List<SpeechDiagnostic>();
            string script = dialogue.Script;
            bool hasScript = !string.IsNullOrWhiteSpace(script);
            if (dialogue.Clip == null) found.Add(SpeechDiagnostic.Warning("Assign the recorded Clip."));
            if (!hasScript) found.Add(SpeechDiagnostic.Warning("Write the spoken words in Text, or assign a Transcript."));
            else if (dialogue.Transcript != null && !string.IsNullOrWhiteSpace(dialogue.Text)) found.Add(SpeechDiagnostic.Info("The Transcript is spoken; Text is ignored."));
            if (dialogue.Clip != null) CheckVoiceTiming(dialogue, found);
            if (dialogue.Clip != null && ticket != null) CheckTimingSource(dialogue, ticket.TimingSource, found);
            found.AddRange(SpeechScriptCheck.Of(hasScript ? script : string.Empty, targets));
            return found;
        }

        private static void CheckVoiceTiming(RecordedDialogue dialogue, List<SpeechDiagnostic> found)
        {
            var timing = dialogue.VoiceTiming;
            if (timing == null) return;
            if (timing.Clip != dialogue.Clip)
                found.Add(SpeechDiagnostic.Warning($"The Voice Timing was made for {(timing.Clip != null ? "'" + timing.Clip.name + "'" : "no clip")}, not '{dialogue.Clip.name}', so it is not used."));
            else if (!SpeechVoiceTimingBake.IsCurrent(timing))
                found.Add(SpeechDiagnostic.Warning("The clip changed since its Voice Timing was analysed. Press Analyze Clip below Voice Timing."));
        }

        private static void CheckTimingSource(RecordedDialogue dialogue, SpeechTimingSource source, List<SpeechDiagnostic> found)
        {
            var timing = dialogue.VoiceTiming;
            bool marked = timing != null && timing.Clip == dialogue.Clip && timing.HasMarks;
            switch (source)
            {
                case SpeechTimingSource.AlignedWords:
                case SpeechTimingSource.AlignedPhones:
                    return;
                case SpeechTimingSource.Estimated:
                    found.Add(marked
                        ? SpeechDiagnostic.Warning("The Voice Timing's word marks were made for other words, so word times are estimated from the recording's audio and the text instead. Align or import the marks again for this script.")
                        : SpeechDiagnostic.Info("Word times are estimated from the recording's audio and the text, and can be off by a syllable. Drag words in the waveform, or add word marks to the Voice Timing, for exact timing."));
                    return;
                case SpeechTimingSource.Stretched:
                    found.Add(SpeechDiagnostic.Warning("No usable speech pattern was found. The text is stretched to the clip's length and ignores its pauses." + Remedy(dialogue)));
                    return;
                default:
                    found.Add(SpeechDiagnostic.Warning("Word times come from the text alone, so the mouth does not follow the recording." + Remedy(dialogue)));
                    return;
            }
        }

        private static string Remedy(RecordedDialogue dialogue)
        {
            if (dialogue.VoiceTiming != null) return string.Empty;
            return dialogue.Clip.loadType == AudioClipLoadType.DecompressOnLoad
                ? " Create a Voice Timing for the clip."
                : " Create a Voice Timing for the clip, or set the clip's Load Type to Decompress On Load.";
        }
    }
}
