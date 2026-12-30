using UnityEngine;

namespace QFS
{
    internal struct SpeechPose
    {
        internal bool Active, Directed, DirectedGaze, TakesOver;
        internal float Time, Smile, Blink, Nod, Curious, Like, Unsure, Brow;
        internal float Articulation, Lids;
        internal Vector2 EyeOffset;
        internal Vector3 Lean, Gaze, HeadGaze, HeadOffset;
        internal Vector3 LeftArm, RightArm, LeftHand, RightHand;
        internal float Sway, Rock, Dip;
        internal SpeechMood Mood;
        internal SpeechBodyCues Body;
        internal float LeanWeight, GazeWeight;

        internal void AddGestures(in SpeechPose other, float amount)
        {
            LeftArm += other.LeftArm * amount;
            RightArm += other.RightArm * amount;
            LeftHand += other.LeftHand * amount;
            RightHand += other.RightHand * amount;
            Sway += other.Sway * amount;
            Rock += other.Rock * amount;
        }
    }
}
