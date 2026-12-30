using UnityEngine;

namespace QFS
{
    internal static class RuntimeObjects
    {
        public static void Destroy(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying)
                Object.Destroy(obj);
            else
                Object.DestroyImmediate(obj);
        }
    }
}
