using System;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    public static class CharacterCompilationSources
    {
        public static event Action<GameObject> PreparingPrefab;
        public static event Action CatalogPublished;
        internal static void Prepare(GameObject contents) => PreparingPrefab?.Invoke(contents);
        internal static void Published() => CatalogPublished?.Invoke();
    }
}
