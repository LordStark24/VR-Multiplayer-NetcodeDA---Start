using System;
using UnityEngine;

namespace QFS
{
    internal sealed partial class HatRoofAtlas
    {
        internal readonly struct Surface
        {
            internal readonly Vector3[] Points;
            internal readonly int[][] Triangles;
            internal readonly bool Hat;

            internal Surface(Vector3[] points, int[][] triangles, bool hat)
            {
                Points = points;
                Triangles = triangles;
                Hat = hat;
            }
        }
    }
}
