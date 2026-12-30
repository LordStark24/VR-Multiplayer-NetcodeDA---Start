using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        readonly struct PressCorrection
        {
            public readonly int Vertex;
            public readonly Vector3 Pressed;
            public readonly float Share;

            public PressCorrection(int vertex, Vector3 pressed, float share)
            {
                Vertex = vertex; Pressed = pressed; Share = share;
            }
        }
    }
}
