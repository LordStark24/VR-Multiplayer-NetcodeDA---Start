using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        static bool Set(Vector3[] target, int index, Vector3 value)
        {
            if (Same(target[index], value)) return false;
            target[index] = value;
            return true;
        }

        static bool Replace(Vector3[] target, Vector3[] values, List<int> changed)
        {
            bool any = false;
            for (int v = 0; v < target.Length; v++)
            {
                if (!Set(target, v, values[v])) continue;
                any = true;
                changed?.Add(v);
            }
            return any;
        }

        static bool Zero(Vector3 value) => value.x == 0f && value.y == 0f && value.z == 0f;

        static bool Same(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

        static bool Same(Vector3 a, Vector3 b) => Same(a.x, b.x) && Same(a.y, b.y) && Same(a.z, b.z);

        static bool Same(Matrix4x4 a, Matrix4x4 b)
        {
            for (int i = 0; i < 16; i++) if (!Same(a[i], b[i])) return false;
            return true;
        }
    }
}
