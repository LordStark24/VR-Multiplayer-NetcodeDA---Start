using UnityEngine;

namespace QFS
{
    // A foot's change from the animation: metres (for a leg of SpeechStance.Leg) and degrees in the character's own frame.
    internal struct SpeechFoot
    {
        internal Vector3 Offset;
        internal float Yaw;
        internal float Heel;
        internal float Toe;

        internal void Add(in SpeechFoot other, float weight)
        {
            Offset += other.Offset * weight;
            Yaw += other.Yaw * weight;
            Heel += other.Heel * weight;
            Toe += other.Toe * weight;
        }
    }
}
