using UnityEngine;

namespace QFS
{
    /// <summary>
    /// Finds every loaded object of a type, in no particular order. Unity 6.5 made the FindObjectsByType overloads
    /// that take a FindObjectsSortMode obsolete (a warning on every import), and Unity 2022.3 to 6.3 have only those,
    /// so the switch lives here once instead of at every caller.
    /// </summary>
    internal static class UnityFind
    {
        internal static T[] All<T>(bool includeInactive = false) where T : Object
        {
            var inactive = includeInactive ? FindObjectsInactive.Include : FindObjectsInactive.Exclude;
#if UNITY_6000_5_OR_NEWER
            return Object.FindObjectsByType<T>(inactive);
#else
            return Object.FindObjectsByType<T>(inactive, FindObjectsSortMode.None);
#endif
        }
    }
}
