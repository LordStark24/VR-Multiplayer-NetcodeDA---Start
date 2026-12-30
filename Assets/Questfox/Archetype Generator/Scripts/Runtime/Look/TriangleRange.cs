namespace QFS
{
    internal readonly struct TriangleRange
    {
        public readonly int Submesh;
        public readonly int Start;
        public readonly int Count;

        public TriangleRange(int submesh, int start, int count)
        {
            Submesh = submesh;
            Start = start;
            Count = count;
        }
    }
}
