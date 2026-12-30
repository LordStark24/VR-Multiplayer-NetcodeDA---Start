namespace QFS
{
    internal sealed partial class CharacterAssembly
    {
        private readonly struct HatGroupChange
        {
            internal readonly KeyedHatGroup Target;
            internal readonly GeometryArtifact Next;
            internal readonly float[] Weights;

            internal HatGroupChange(KeyedHatGroup target, GeometryArtifact next, float[] weights)
            {
                Target = target;
                Next = next;
                Weights = weights;
            }
        }
    }
}
