using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    public sealed class SpeechOptions
    {
        public SpeechStyle Style;
        public SpeechClock Clock = SpeechClock.GameTime;
        public AudioSource Audio;
        public AudioClip Recording;
        public SpeechVoiceTiming VoiceTiming;
        public SpeechArrival Arrival = SpeechArrival.Queue;
        public bool HardCut;
        public float Rate = 1f;
        public string SpokenText;
        public bool ParseTags = true;
        public char TagOpen = '[';
        public char TagClose = ']';
        public int Seed;
        public float Duration;
        public bool FollowReveal;
        public SpeechPronunciations Pronunciations;
        public IReadOnlyList<SpeechWordFix> WordFixes;
        public IReadOnlyList<SpeechTag> Tags;
        public IReadOnlyList<SpeechRespelling> Respellings;

        public SpeechOptions Clone()
        {
            var copy = (SpeechOptions)MemberwiseClone();
            if (WordFixes != null) copy.WordFixes = new List<SpeechWordFix>(WordFixes);
            if (Tags != null) copy.Tags = new List<SpeechTag>(Tags);
            if (Respellings != null) copy.Respellings = new List<SpeechRespelling>(Respellings);
            return copy;
        }
    }
}
