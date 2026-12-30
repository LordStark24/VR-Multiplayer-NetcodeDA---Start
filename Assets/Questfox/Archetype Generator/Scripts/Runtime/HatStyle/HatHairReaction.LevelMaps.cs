namespace QFS
{
    internal static partial class HatHairReaction
    {
        internal sealed class LevelMaps
        {
            internal readonly float[] Raw = new float[DirectionGrid.Count];
            internal readonly float[] Open = new float[DirectionGrid.Count];
            internal readonly float[] Hard = new float[DirectionGrid.Count];
            internal readonly float[] Under;

            internal LevelMaps(bool under)
            {
                Under = under ? new float[HatOverhead.Cells * HatOverhead.Cells] : null;
            }
        }
    }
}
