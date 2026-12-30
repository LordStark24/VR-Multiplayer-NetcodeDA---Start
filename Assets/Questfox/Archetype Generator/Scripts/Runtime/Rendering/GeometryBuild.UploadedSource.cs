namespace QFS
{
    internal sealed partial class GeometryBuild
    {
        private readonly struct UploadedSource
        {
            internal readonly object Source;
            internal readonly int Version;

            internal UploadedSource(object source, int version)
            {
                Source = source;
                Version = version;
            }
        }
    }
}
