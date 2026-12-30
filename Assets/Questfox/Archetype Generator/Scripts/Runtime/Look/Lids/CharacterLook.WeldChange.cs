using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        readonly struct WeldChange
        {
            public readonly Vector3 Old, New;
            public readonly int Id;

            public WeldChange(Vector3 old, Vector3 now, int id)
            {
                Old = old; New = now; Id = id;
            }
        }
    }
}
