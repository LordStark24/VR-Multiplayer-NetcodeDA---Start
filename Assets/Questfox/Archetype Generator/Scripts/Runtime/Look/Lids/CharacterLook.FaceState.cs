using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        sealed class FaceState
        {
            public int SourceFrames;
            public string Correctives;
            public Matrix4x4 HeadToMesh;
            public Vector3 EyeL, EyeR, Forward;
            public float Margin, WinkSmile, WinkOpen;
            public Vector3[] Vertices, Lenses, Closed, Pressed, Zero;
            public float[] Near, RightSide;
            public bool[] Still, Reads, LidPoints;
            public Vector3[] GapCentres;
            public Vector3[] Spare;
            public int[] GapReads;
            public float MostPressed, HappyWeight;
            public Vector3[] HappyD, HappyN, HappyT;
            public Dictionary<Vector3, int> WeldIds;
            public int[] ClassStart, ClassMembers;
            public FaceTriangleIndex LensIndex;
            public PreparedLensContacts LensContacts;
            public LensContactPose ContactPose;
            public readonly List<DerivedShape> Shapes = new List<DerivedShape>();
            public readonly List<MidShape> Mids = new List<MidShape>();
            public readonly List<SmirkShape> Smirks = new List<SmirkShape>();
            public TuckSet Tucks;
        }
    }
}
