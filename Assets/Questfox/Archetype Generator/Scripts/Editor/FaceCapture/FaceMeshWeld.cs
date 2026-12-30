using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class FaceMeshWeld
    {
        internal readonly int[] Id;
        internal readonly int[] Island;
        internal readonly int IslandCount;
        internal readonly int MainIsland = -1;

        internal FaceMeshWeld(Vector3[] vertices, int[] triangles)
        {
            var weld = new Dictionary<Vector3Int, int>();
            Id = new int[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                var key = Vector3Int.RoundToInt(vertices[i] * 1e5f);
                if (!weld.TryGetValue(key, out int id)) weld[key] = id = weld.Count;
                Id[i] = id;
            }

            var parent = new int[weld.Count];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            for (int t = 0; t < triangles.Length; t += 3)
                for (int k = 0; k < 2; k++)
                {
                    int a = Find(Id[triangles[t + k]]), b = Find(Id[triangles[t + k + 1]]);
                    if (a != b) parent[a] = b;
                }

            var used = new bool[vertices.Length];
            foreach (int index in triangles) used[index] = true;
            var order = new Dictionary<int, int>();
            var sizes = new List<int>();
            Island = new int[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                if (!used[i]) { Island[i] = -1; continue; }
                int root = Find(Id[i]);
                if (!order.TryGetValue(root, out int label))
                {
                    order[root] = label = order.Count;
                    sizes.Add(0);
                }
                Island[i] = label;
                sizes[label]++;
            }
            IslandCount = sizes.Count;
            for (int island = 0; island < sizes.Count; island++)
                if (MainIsland < 0 || sizes[island] > sizes[MainIsland]) MainIsland = island;
            return;

            int Find(int a)
            {
                while (parent[a] != a) a = parent[a] = parent[parent[a]];
                return a;
            }
        }
    }
}
