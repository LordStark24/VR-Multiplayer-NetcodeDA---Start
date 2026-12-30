using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace QFS
{
    // Keeps the filmstrip (VersionHistoryPanel) across play sessions and restarts: one recipe JSON per entry,
    // its thumbnail as a PNG once rendered, and a small index with their order.
    // The folder is outside Assets on purpose: in the editor it's the project's Library, which the package
    // exporter never sees, so our own filmstrip can't ship and every buyer's project keeps its own.
    internal static class FilmstripStore
    {
        [Serializable]
        internal class Entry
        {
            public string File;
            public bool FaceCloseup;
        }

        [Serializable]
        private class Index
        {
            public int Version = 1;
            public List<Entry> Entries = new();
        }

        private const string IndexFile = "filmstrip.json";

        // WebGL keeps files in IndexedDB, which needs an explicit sync after every write; the web demo
        // starts fresh each visit anyway, so the filmstrip isn't kept there.
#if UNITY_WEBGL && !UNITY_EDITOR
        public static bool Enabled => false;
#else
        public static bool Enabled => true;
#endif

        public static string Directory
        {
            get
            {
#if UNITY_EDITOR
                // Application.dataPath is <project>/Assets.
                return Path.Combine(System.IO.Directory.GetParent(Application.dataPath).FullName, "Library", "ArchetypeGenerator", "Filmstrip");
#else
                return Path.Combine(Application.persistentDataPath, "Filmstrip");
#endif
            }
        }

        public static List<Entry> LoadIndex()
        {
            if (!Enabled) return new List<Entry>();
            var path = Path.Combine(Directory, IndexFile);
            if (!File.Exists(path)) return new List<Entry>();
            try
            {
                var index = JsonUtility.FromJson<Index>(File.ReadAllText(path));
                return index?.Entries ?? new List<Entry>();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[FilmstripStore] Couldn't read the filmstrip index, starting empty: {e.Message}");
                return new List<Entry>();
            }
        }

        public static void SaveIndex(IEnumerable<Entry> entries)
        {
            if (!Enabled) return;
            var index = new Index();
            foreach (var entry in entries)
                if (entry != null) index.Entries.Add(entry);
            TryWrite(() => PersistenceIO.WriteAtomic(Path.Combine(Directory, IndexFile), JsonUtility.ToJson(index)));
        }

        // Returns null if the filmstrip isn't kept on this platform or the write failed; the entry then
        // simply lives for this session only.
        public static Entry SaveRecipe(CharacterRecipeSO recipe, bool faceCloseup)
        {
            if (!Enabled || recipe == null) return null;
            var entry = new Entry { File = Guid.NewGuid().ToString("N") + ".json", FaceCloseup = faceCloseup };
            return TryWrite(() => PersistenceIO.WriteAtomic(RecipePath(entry), RecipeSerializer.ToJson(recipe))) ? entry : null;
        }

        public static void UpdateRecipe(Entry entry, CharacterRecipeSO recipe)
        {
            if (!Enabled || entry == null || recipe == null) return;
            TryWrite(() => PersistenceIO.WriteAtomic(RecipePath(entry), RecipeSerializer.ToJson(recipe)));
        }

        public static CharacterRecipeSO LoadRecipe(Entry entry)
        {
            if (entry == null || string.IsNullOrEmpty(entry.File)) return null;
            var path = RecipePath(entry);
            if (!File.Exists(path)) return null;
            try
            {
                return RecipeSerializer.FromJson(File.ReadAllText(path));
            }
            catch (Exception e)
            {
                // A character from an older version can name items that no longer exist; it's dropped
                // from the strip rather than stopping the rest from loading.
                Debug.LogWarning($"[FilmstripStore] Skipped a filmstrip entry that no longer loads ({entry.File}): {e.Message}");
                return null;
            }
        }

        // The newest kept character that still loads, or null: the generator starts on it instead of a
        // new random one.
        public static CharacterRecipeSO LoadNewest()
        {
            var entries = LoadIndex();
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                var recipe = LoadRecipe(entries[i]);
                if (recipe == null) continue;
                if (!recipe.IsArchetype && recipe.BodyDefinitionData != null) return recipe;
                RuntimeObjects.Destroy(recipe);
            }
            return null;
        }

        public static Texture2D LoadThumbnail(Entry entry) =>
            entry == null ? null : RuntimeRecipeStore.LoadTexture(ThumbnailPath(entry));

        public static void SaveThumbnail(Entry entry, Texture2D texture)
        {
            if (!Enabled || entry == null || texture == null) return;
            TryWrite(() => File.WriteAllBytes(ThumbnailPath(entry), texture.EncodeToPNG()));
        }

        public static void Delete(Entry entry)
        {
            if (entry == null || string.IsNullOrEmpty(entry.File)) return;
            TryWrite(() =>
            {
                if (File.Exists(RecipePath(entry))) File.Delete(RecipePath(entry));
                if (File.Exists(ThumbnailPath(entry))) File.Delete(ThumbnailPath(entry));
            });
        }

        public static void Clear()
        {
            TryWrite(() =>
            {
                if (System.IO.Directory.Exists(Directory))
                    System.IO.Directory.Delete(Directory, true);
            });
        }

        private static string RecipePath(Entry entry) => Path.Combine(Directory, entry.File);

        private static string ThumbnailPath(Entry entry) => Path.ChangeExtension(RecipePath(entry), ".png");

        // The filmstrip is a convenience: a full disk or a locked file must never break the generator.
        private static bool TryWrite(Action write)
        {
            try
            {
                write();
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[FilmstripStore] Couldn't update the filmstrip cache: {e.Message}");
                return false;
            }
        }
    }
}
