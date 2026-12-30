namespace QFS
{
    internal sealed class FaceMouthImage
    {
        internal readonly float[] Depth;
        internal readonly int[] Owner;
        internal readonly int Columns;
        internal readonly int Rows;
        internal readonly int FirstColumn;
        internal readonly int FirstRow;

        internal FaceMouthImage(int firstColumn, int firstRow, int columns, int rows)
        {
            FirstColumn = firstColumn;
            FirstRow = firstRow;
            Columns = columns;
            Rows = rows;
            Depth = new float[columns * rows];
            Owner = new int[columns * rows];
            for (int i = 0; i < Depth.Length; i++)
            {
                Depth[i] = float.NegativeInfinity;
                Owner[i] = -1;
            }
        }

        internal int Index(int column, int row) => (row - FirstRow) * Columns + column - FirstColumn;
    }
}
