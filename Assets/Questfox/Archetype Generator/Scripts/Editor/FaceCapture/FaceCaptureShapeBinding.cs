using System;

namespace QFS
{
    internal readonly struct FaceCaptureShapeBinding : IEquatable<FaceCaptureShapeBinding>
    {
        internal readonly string Path;
        internal readonly string Shape;

        internal FaceCaptureShapeBinding(string path, string shape)
        {
            Path = path;
            Shape = shape;
        }

        public bool Equals(FaceCaptureShapeBinding other) =>
            string.Equals(Path, other.Path, StringComparison.Ordinal) && string.Equals(Shape, other.Shape, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is FaceCaptureShapeBinding other && Equals(other);

        public override int GetHashCode() => unchecked(StringComparer.Ordinal.GetHashCode(Path) * 31 + StringComparer.Ordinal.GetHashCode(Shape));
    }
}
