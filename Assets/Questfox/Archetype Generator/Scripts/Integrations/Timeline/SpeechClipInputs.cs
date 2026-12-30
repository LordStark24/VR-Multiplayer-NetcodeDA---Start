namespace QFS
{
    internal sealed class SpeechClipInputs
    {
        private readonly float _rate;
        private readonly float _speedLimit;
        private readonly float _closureHold;
        private readonly float _labiodentalAmount;
        private readonly float _variety;
        private readonly int _revision;
        private readonly string _voiceKey;

        internal SpeechClipInputs(SpeechClip clip, CharacterSpeech speech)
        {
            Speech = speech;
            Resolution = clip.Resolution;
            Style = StyleOf(clip, speech);
            Pronunciations = PronunciationsOf(clip, speech);
            _rate = Style.Rate;
            _speedLimit = Style.SpeedLimit;
            _closureHold = Style.ClosureHold;
            _labiodentalAmount = Style.LabiodentalAmount;
            _variety = Style.Variety;
            _revision = Pronunciations != null ? Pronunciations.Revision : 0;
            _voiceKey = clip.VoiceTiming != null ? clip.VoiceTiming.ContentKey : null;
            Options = new SpeechOptions
            {
                Clock = SpeechClock.Manual,
                Arrival = SpeechArrival.Interrupt,
                HardCut = true,
                Style = Style,
                Pronunciations = Pronunciations,
                VoiceTiming = clip.VoiceTiming,
                WordFixes = Resolution.WordFixes
            };
        }

        internal CharacterSpeech Speech { get; }

        internal SpeechFixResolution Resolution { get; }

        internal SpeechStyle Style { get; }

        internal SpeechPronunciations Pronunciations { get; }

        internal SpeechOptions Options { get; }

        internal string Text => Resolution.Text;

        internal bool Matches(SpeechClip clip, CharacterSpeech speech)
        {
            var style = StyleOf(clip, speech);
            var project = PronunciationsOf(clip, speech);
            return ReferenceEquals(Resolution, clip.Resolution) && style == Style && project == Pronunciations
                   && clip.VoiceTiming == Options.VoiceTiming && (clip.VoiceTiming != null ? clip.VoiceTiming.ContentKey : null) == _voiceKey
                   && style.Rate == _rate && style.SpeedLimit == _speedLimit && style.ClosureHold == _closureHold
                   && style.LabiodentalAmount == _labiodentalAmount && style.Variety == _variety
                   && (project != null ? project.Revision : 0) == _revision;
        }

        private static SpeechStyle StyleOf(SpeechClip clip, CharacterSpeech speech)
        {
            if (clip.Style != null) return clip.Style;
            return speech != null && speech.Style != null ? speech.Style : SpeechTicket.Natural;
        }

        private static SpeechPronunciations PronunciationsOf(SpeechClip clip, CharacterSpeech speech)
        {
            if (clip.Pronunciations != null) return clip.Pronunciations;
            return speech != null ? speech.Pronunciations : null;
        }
    }
}
