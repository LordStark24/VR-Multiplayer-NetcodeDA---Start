namespace QFS
{
    internal sealed partial class CharacterAssembly
    {
        private readonly struct KeyedHatGroup
        {
            internal readonly RenderGroupInstance Group;
            internal readonly RenderGroupPlan Plan;
            internal readonly GeometryKey Key;
            internal readonly int Index;

            internal KeyedHatGroup(RenderGroupInstance group, RenderGroupPlan plan, GeometryKey key, int index)
            {
                Group = group;
                Plan = plan;
                Key = key;
                Index = index;
            }
        }
    }
}
