using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        sealed class PressRecord
        {
            public Vector3[] Before, Pressed;
            public float[] Share;
            public bool[] Moving;
            Vector3[] limited;

            internal Vector3[] Limited => limited != null && limited.Length == Pressed.Length ? limited : limited = new Vector3[Pressed.Length];
        }
    }
}
