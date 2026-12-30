using System;
using System.Collections.Generic;

namespace QFS
{
    internal sealed partial class ResolvedCharacter
    {
        private sealed class MorphLookup
        {
            public readonly List<ResolvedMorph> List;
            public readonly int Count;
            public readonly int[] At;

            public MorphLookup(List<ResolvedMorph> morphs)
            {
                List = morphs; Count = morphs.Count;
                int most = -1;
                foreach (var morph in morphs) most = Math.Max(most, morph.MorphIndex);
                At = new int[most + 1];
                for (int i = 0; i < At.Length; i++) At[i] = -1;
                for (int i = morphs.Count - 1; i >= 0; i--) if (morphs[i].MorphIndex >= 0) At[morphs[i].MorphIndex] = i;
            }
        }
    }
}
