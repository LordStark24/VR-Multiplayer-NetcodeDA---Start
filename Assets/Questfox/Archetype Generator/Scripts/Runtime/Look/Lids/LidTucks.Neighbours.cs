
namespace QFS
{
    internal static partial class LidTucks
    {
        internal sealed class Neighbours
        {
            internal readonly int[] Start, Other;

            internal Neighbours(int[] weld, int count, int[] triangles)
            {
                Start = new int[count + 1];
                foreach (int v in triangles) Start[weld[v] + 1] += 2;
                for (int i = 1; i < Start.Length; i++) Start[i] += Start[i - 1];
                Other = new int[Start[count]];
                var cursor = (int[])Start.Clone();
                for (int k = 0; k < triangles.Length; k += 3)
                    for (int j = 0; j < 3; j++)
                    {
                        int a = weld[triangles[k + j]], b = weld[triangles[k + (j + 1) % 3]];
                        Other[cursor[a]++] = b; Other[cursor[b]++] = a;
                    }
            }
        }
    }
}
