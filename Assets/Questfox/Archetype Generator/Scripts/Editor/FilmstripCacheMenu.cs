using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal static class FilmstripCacheMenu
    {
        // The strip is kept in the project's Library (FilmstripStore), outside Assets, so it can't be
        // reached from the Project window; this is the way to empty it outside Play Mode.
        [MenuItem("Tools/Archetype Generator/Clear Filmstrip Cache")]
        private static void ClearFilmstripCache()
        {
            if (!EditorUtility.DisplayDialog("Clear the filmstrip?",
                    "Removes every character from the generator's filmstrip, also for your next session. Saved characters are not affected.",
                    "Clear", "Cancel"))
                return;

            var panel = Application.isPlaying ? Object.FindAnyObjectByType<VersionHistoryPanel>() : null;
            if (panel != null)
                panel.ClearKept();
            else
                FilmstripStore.Clear();
        }
    }
}
