namespace QFS
{
    internal readonly struct FaceWeight
    {
        public readonly float Base;
        public readonly float Written;

        public FaceWeight(float original, float written)
        {
            Base = original;
            Written = written;
        }
    }
}
