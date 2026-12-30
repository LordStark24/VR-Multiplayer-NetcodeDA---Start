using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace QFS
{
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct LidTuckFrameJob : IJob
    {
        [ReadOnly] public NativeArray<float3> Vertices, Closed, Smile, SmirkRight, SmirkLeft;
        [ReadOnly] public NativeArray<float> RightSide;
        [ReadOnly] public NativeArray<int> Weld, Triangles, Start, Other;
        [ReadOnly] public NativeArray<byte> Skin, Lids;
        public float3 Forward;
        public float Spacing, Reach, Margin;
        public int Count, Frame;
        public NativeArray<float3> P, D;
        public NativeArray<float> Push;
        public NativeArray<byte> Moves, Candidate, InShut;
        public NativeArray<int> Shut;

        public void Execute()
        {
            int n = Vertices.Length, m = Triangles.Length;
            var push = Push;
            using var spread = new NativeArray<float>(Count, Allocator.Temp);
            using var active = new NativeArray<int>(Count, Allocator.Temp);
            using var next = new NativeArray<int>(Count, Allocator.Temp);
            bool right = (Frame & 1) == 0, wink = Frame >= 2;
            var smirk = right ? SmirkRight : SmirkLeft;
            var p = P;
            for (int v = 0; v < n; v++)
                p[v] = Vertices[v] + Closed[v] + (wink ? Smile[v] + (smirk.Length > 0 ? 0.4f * smirk[v] : float3.zero) : float3.zero);
            int shutCount = 0;
            var shut = Shut;
            for (int k = 0; k < m; k += 3)
            {
                int a = Triangles[k], b = Triangles[k + 1], c = Triangles[k + 2];
                if (!Side(a, right) || !Lid(a) || !Lid(b) || !Lid(c) || Skin[a] == 0) continue;
                shut[shutCount++] = a;
                shut[shutCount++] = b;
                shut[shutCount++] = c;
            }
            shut[m] = shutCount;
            for (int i = 0; i < shutCount; i++) InShut[shut[i]] = 1;
            var over = ShutGrid.Build(shut, shutCount, p, Forward, Spacing);
            var moves = Moves;
            for (int v = 0; v < n; v++)
            {
                if (!Side(v, right) || Lid(v) || Skin[v] == 0) continue;
                Candidate[v] = 1;
                moves[Weld[v]] = 1;
                push[Weld[v]] = math.max(push[Weld[v]], Behind(over, p[v], shut, p));
            }
            for (int k = 0; k < m; k += 3)
            {
                int a = Triangles[k], b = Triangles[k + 1], c = Triangles[k + 2];
                if (moves[Weld[a]] == 0 || moves[Weld[b]] == 0 || moves[Weld[c]] == 0) continue;
                float back = Behind(over, (p[a] + p[b] + p[c]) / 3f, shut, p);
                if (back <= 0f) continue;
                push[Weld[a]] = math.max(push[Weld[a]], back);
                push[Weld[b]] = math.max(push[Weld[b]], back);
                push[Weld[c]] = math.max(push[Weld[c]], back);
            }
            Spread(Start, Other, moves, push, spread, active, next);
            for (int v = 0; v < n; v++) D[v] = -Forward * push[Weld[v]];
        }

        internal static void Spread(NativeArray<int> start, NativeArray<int> other, NativeArray<byte> moves, NativeArray<float> push,
            NativeArray<float> spread, NativeArray<int> active, NativeArray<int> next)
        {
            int count = 0;
            spread.CopyFrom(push);
            for (int i = 0; i < push.Length; i++) if (push[i] > 0f) active[count++] = i;
            for (int round = 0; count != 0 && round < 3; round++)
            {
                int changed = 0;
                for (int j = 0; j < count; j++)
                {
                    int i = active[j]; float value = 0.6f * push[i];
                    for (int k = start[i]; k < start[i + 1]; k++)
                    {
                        int v = other[k];
                        if (moves[v] == 0 || value <= spread[v]) continue;
                        if (push[v] == spread[v]) next[changed++] = v;
                        spread[v] = value;
                    }
                }
                for (int j = 0; j < changed; j++) { int v = next[j]; push[v] = spread[v]; }
                var swap = active; active = next; next = swap; count = changed;
            }
        }

        bool Side(int v, bool right) => (RightSide[v] > 0.5f) == right;
        bool Lid(int v) => Lids[v] != 0;

        float Behind(ShutGrid over, float3 from, NativeArray<int> shut, NativeArray<float3> p)
        {
            float first = over.First(from, -Forward, shut, p);
            return first <= Reach ? first + Margin : 0f;
        }
    }
}
