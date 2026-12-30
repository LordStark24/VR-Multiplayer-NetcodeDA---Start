using UnityEngine;

namespace QFS
{
    // One hand's last directions, oldest first. The newest ones ease over the ones before them.
    internal struct SpeechHand
    {
        internal const int Slots = 4;
        // The upper arm leads; the forearm, the hand and the fingers follow a little later each.
        internal const float ForearmDelay = .05f, HandDelay = .11f, FingerDelay = .16f;

        internal SpeechHandCue First, Second, Third, Fourth;
        internal float Bob, Drift, Wave, Swing, Press;

        internal SpeechHandCue this[int slot]
        {
            get => slot switch { 0 => First, 1 => Second, 2 => Third, _ => Fourth };
            set
            {
                switch (slot)
                {
                    case 0: First = value; break;
                    case 1: Second = value; break;
                    case 2: Third = value; break;
                    default: Fourth = value; break;
                }
            }
        }

        // How far a pose has come, for a part of the arm that follows after a delay.
        internal static float Reach(in SpeechHandCue cue, float delay)
        {
            if (cue.Duration <= 0f) return 0f;
            float x = Mathf.Clamp01((cue.Since - delay) / cue.Duration);
            // On a moving offer, collect the elbows immediately. The palms trail.
            if (cue.Pose == SpeechHandPose.Ask && cue.Duration < .5f)
                return 1f - Mathf.Pow(1f - x, 2.25f);
            x = 1f - Mathf.Pow(1f - x, 1.35f); // sets off readily and settles slowly
            return x * x * (3f - 2f * x);
        }

        // The share of the arm the poses hold, against the animation's own.
        internal float Held(float delay)
        {
            float held = 0f;
            for (int slot = 0; slot < Slots; slot++)
            {
                var cue = this[slot];
                held = Mathf.Lerp(held, cue.Pose == SpeechHandPose.Rest ? 0f : 1f, Reach(cue, delay));
            }
            return held;
        }
    }
}
