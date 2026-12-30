using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace QFS
{
    internal static partial class HatHairReaction
    {
        sealed class Site
        {
            public CompiledBody Body;
            public Matrix4x4 HeadRest;
            public HatProfile Profile;
            public Vector3 Pivot;
            public List<int> HatParts, HairParts;
            public string Place, ScalpKey, HairKey, HatTail, HatBasis;
            public float[] Scalp, Skull;
            public HatFit.Field Fit;
            public string HatKey(int at) => Place + "|hat" + at + HatTail;
            public float[] Head => Fit == null ? Scalp : Skull;
        }
    }
}
