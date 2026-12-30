namespace QFS
{
    /// <summary>
    /// Experimental: may change or be removed in a future update.
    /// How freckles are drawn: the legacy freckle texture or procedural skin details.
    /// </summary>
    public enum FreckleMode
    {
        Legacy = 0,
        Procedural = 1
    }
}

namespace QFS
{
    /// <summary>
    /// Experimental: may change or be removed in a future update.
    /// Which freckles a character shows: the generated ones and the painted ones together (Both, also every save made
    /// before this choice), only the generated ones (the painting is kept but not drawn), or only the painted ones (the
    /// amount and the body freckles are kept but not drawn).
    /// </summary>
    public enum FreckleSource
    {
        Both = 0,
        Generated = 1,
        Painted = 2
    }
}
