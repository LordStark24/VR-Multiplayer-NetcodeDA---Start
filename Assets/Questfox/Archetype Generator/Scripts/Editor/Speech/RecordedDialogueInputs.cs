using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal sealed class RecordedDialogueInputs
    {
        private readonly string _text;
        private readonly TextAsset _transcript;
        private readonly Hash128 _transcriptHash;
        private readonly AudioClip _clip;
        private readonly AudioDataLoadState _loadState;
        private readonly Hash128 _clipHash;
        private readonly SpeechVoiceTiming _timing;
        private readonly string _timingKey;
        private readonly SpeechPronunciations _pronunciations;
        private readonly int _revision;
        private readonly SpeechPronunciations _inherited;
        private readonly int _inheritedRevision;
        private readonly SpeechStyle _style;
        private readonly float _rate;
        private readonly float _speedLimit;
        private readonly float _closureHold;
        private readonly float _labiodentalAmount;
        private readonly float _variety;

        internal RecordedDialogueInputs(RecordedDialogue dialogue, CharacterSpeech speech)
        {
            _text = dialogue.Text;
            _transcript = dialogue.Transcript;
            _transcriptHash = HashOf(_transcript);
            _clip = dialogue.Clip;
            if (_clip != null) _loadState = _clip.loadState;
            _clipHash = HashOf(_clip);
            _timing = dialogue.VoiceTiming;
            _timingKey = KeyOf(_timing);
            _pronunciations = dialogue.Pronunciations;
            _revision = RevisionOf(_pronunciations);
            _inherited = speech.Pronunciations;
            _inheritedRevision = RevisionOf(_inherited);
            _style = speech.StyleOrNatural;
            _rate = _style.Rate;
            _speedLimit = _style.SpeedLimit;
            _closureHold = _style.ClosureHold;
            _labiodentalAmount = _style.LabiodentalAmount;
            _variety = _style.Variety;
        }

        internal bool Matches(RecordedDialogue dialogue, CharacterSpeech speech) => MatchesLine(dialogue) && MatchesSpeech(speech);

        private bool MatchesLine(RecordedDialogue dialogue)
            => _text == dialogue.Text && _transcript == dialogue.Transcript && _transcriptHash == HashOf(_transcript)
               && _clip == dialogue.Clip && (_clip == null || _loadState == _clip.loadState) && _clipHash == HashOf(_clip)
               && _timing == dialogue.VoiceTiming && _timingKey == KeyOf(_timing)
               && _pronunciations == dialogue.Pronunciations && _revision == RevisionOf(_pronunciations);

        private bool MatchesSpeech(CharacterSpeech speech)
        {
            var style = speech.StyleOrNatural;
            return _inherited == speech.Pronunciations && _inheritedRevision == RevisionOf(_inherited) && _style == style
                   && style.Rate == _rate && style.SpeedLimit == _speedLimit && style.ClosureHold == _closureHold
                   && style.LabiodentalAmount == _labiodentalAmount && style.Variety == _variety;
        }

        private static Hash128 HashOf(Object asset)
            => asset != null ? AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(asset)) : default;

        private static string KeyOf(SpeechVoiceTiming timing) => timing != null ? timing.ContentKey : null;

        private static int RevisionOf(SpeechPronunciations pronunciations) => pronunciations != null ? pronunciations.Revision : 0;
    }
}
