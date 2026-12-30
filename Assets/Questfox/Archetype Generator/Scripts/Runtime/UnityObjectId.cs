namespace QFS
{
    /// <summary>
    /// A per-session int id for a Unity object, for seeds, stagger offsets, hash keys and warn-once sets.
    /// Unity 6.5 turned Object.GetInstanceID() into a compile error ("Use GetEntityId instead"), and
    /// Unity 2022.3 and 6.0 have no GetEntityId, so the switch lives here once instead of at every caller.
    /// Never save the value: it changes between sessions on every Unity version.
    /// </summary>
    internal static class UnityObjectId
    {
        internal static int Of(UnityEngine.Object obj)
        {
#if UNITY_6000_3_OR_NEWER
            return obj.GetEntityId().GetHashCode();
#else
            return obj.GetInstanceID();
#endif
        }
    }
}
