using UnityEngine;

namespace QFS
{
    // The body's change from the animation, in the character's own frame (x to its right, z forward). Turns are pitch,
    // yaw and roll in degrees; the torso's is the whole turn of the chest, hips included.
    internal struct SpeechStance
    {
        internal const float Leg = .80f; // metres are for a leg this long (hip to ankle) and scale with the character

        internal Vector3 Hips, HipsTurn, Torso, Head;
        internal SpeechFoot LeftFoot, RightFoot;
        internal float Shoulders, Swing, Elbows, Glide, Plant;

        internal void Add(in SpeechStance other, float weight)
        {
            Hips += other.Hips * weight;
            HipsTurn += other.HipsTurn * weight;
            Torso += other.Torso * weight;
            Head += other.Head * weight;
            LeftFoot.Add(other.LeftFoot, weight);
            RightFoot.Add(other.RightFoot, weight);
            Shoulders += other.Shoulders * weight;
            Swing += other.Swing * weight;
            Elbows += other.Elbows * weight;
            Glide += other.Glide * weight;
            Plant += other.Plant * weight;
        }
    }
}
