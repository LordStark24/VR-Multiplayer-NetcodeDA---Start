using UnityEngine;

namespace QFS
{
    // A held expression that leaves the lips free to speak: brows, eyes and the corners of the mouth, 0 to 1.
    internal struct SpeechMood
    {
        internal float Inner, Outer, Down, Squint, Wide, Smile, Frown, Grin, Surprise, Beam;
        internal float HappyFace, Parted;

        internal static SpeechMood Lerp(in SpeechMood a, in SpeechMood b, float t) => new SpeechMood
        {
            Inner = Mathf.Lerp(a.Inner, b.Inner, t),
            Outer = Mathf.Lerp(a.Outer, b.Outer, t),
            Down = Mathf.Lerp(a.Down, b.Down, t),
            Wide = Mathf.Lerp(a.Wide, b.Wide, t),
            Squint = Mathf.Lerp(a.Squint, b.Squint, t),
            Smile = Mathf.Lerp(a.Smile, b.Smile, t),
            Grin = Mathf.Lerp(a.Grin, b.Grin, t),
            Beam = Mathf.Lerp(a.Beam, b.Beam, t),
            HappyFace = Mathf.Lerp(a.HappyFace, b.HappyFace, t),
            Parted = Mathf.Lerp(a.Parted, b.Parted, t),
            Surprise = Mathf.Lerp(a.Surprise, b.Surprise, t),
            Frown = Mathf.Lerp(a.Frown, b.Frown, t)
        };

        internal SpeechMood Scaled(float weight) => Lerp(default, this, weight);
    }
}
