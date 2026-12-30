using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace QFS
{
    [TrackColor(.86f, .55f, .3f)]
    [TrackBindingType(typeof(CharacterSpeech))]
    [TrackClipType(typeof(SpeechClip))]
    public sealed class SpeechTrack : TrackAsset
    {
        public override Playable CreateTrackMixer(PlayableGraph graph, GameObject owner, int inputCount)
        {
            var mixer = ScriptPlayable<SpeechMixer>.Create(graph, inputCount);
            mixer.GetBehaviour().Track = this;
            return mixer;
        }
    }
}
