namespace QFS
{
    internal readonly struct ComposedPart
    {
        internal readonly int PartIndex, Role, Slot;

        internal ComposedPart(ResolvedPart part)
        {
            PartIndex = part.PartIndex;
            Role = part.Role;
            Slot = part.Slot;
        }

        internal bool Same(ComposedPart other) => PartIndex == other.PartIndex && Role == other.Role && Slot == other.Slot;
    }
}
