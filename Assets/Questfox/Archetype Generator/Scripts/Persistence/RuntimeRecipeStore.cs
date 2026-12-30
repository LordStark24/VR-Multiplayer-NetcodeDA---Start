using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace QFS
{
    internal static class RuntimeRecipeStore
    {
        private const string FileExtension = ".json";
        private const string CharacterFolder = "Characters";
        private const string ArchetypeFolder = "Archetypes";
        private const string ResourcesFolder = "Recipes";
        internal const int ThumbnailWidth = 270;
        internal const int ThumbnailHeight = 335;
        // An archetype's list picture shows three people and is wider; its face picture keeps ThumbnailWidth.
        internal const int ArchetypeThumbnailWidth = 320;

        public static string Save(CharacterRecipeSO recipe, string recipeName, bool clearBaseArchetype = false)
        {
            // Non-runtime IDs come from bundled/default recipes. Multiple characters can be
            // saved from the same source, so always issue a fresh ID to avoid dedup collisions.
            if (string.IsNullOrEmpty(recipe.Id) || !recipe.Id.StartsWith("rt_"))
                recipe.Id = "rt_" + System.Guid.NewGuid().ToString("N");

            if (recipe.CreatedDate == 0)
                recipe.CreatedDate = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            var sanitizedName = SanitizeRecipeName(recipeName);
            var directory = GetSaveDirectory(recipe.IsArchetype);

            var path = Path.Combine(directory, sanitizedName + FileExtension);
            var recipeCopy = recipe.CloneRuntime();

            if (clearBaseArchetype)
                recipeCopy.BaseArchetype = null;

            // Age parked: an archetype is saved with no age range (see SkinDetailSettings.WithoutParkedAgeRange).
            // Characters keep whatever age values they hold.
            if (recipeCopy.IsArchetype && recipeCopy.SkinColor != null && SkinDetailFeature.Enabled)
                recipeCopy.SkinColor.Details = recipeCopy.SkinColor.Details.WithoutParkedAgeRange();

            try
            {
                PersistenceIO.WriteAtomic(path, RecipeSerializer.ToJson(recipeCopy));
            }
            finally
            {
                RuntimeObjects.Destroy(recipeCopy);
            }

            // Saving is what adds a recipe's colors to the shared color list; loading one only makes
            // them available for the session (see DefinitionsManager.RegisterMissingRecipeColors).
            if (Application.isPlaying)
                DefinitionsManager.Instance.SaveRecipeColors(recipe);

            SaveTextureBeside(recipe, path);

#if UNITY_EDITOR
            UnityEditor.AssetDatabase.Refresh();
#endif

            DefinitionResolver.Invalidate();
            return path;
        }

        // Saves a copy of recipe as a brand-new archetype; recipe itself is left untouched.
        // Clears Id/CreatedDate on the copy first so it never ends up sharing recipe's own Id.
        public static string SaveAsArchetype(CharacterRecipeSO recipe, string archetypeName, bool clearBaseArchetype = false)
        {
            var archetypeCopy = recipe.CloneRuntime();
            archetypeCopy.IsArchetype = true;
            archetypeCopy.Id = null;
            archetypeCopy.CreatedDate = 0;

            try
            {
                return Save(archetypeCopy, archetypeName, clearBaseArchetype);
            }
            finally
            {
                RuntimeObjects.Destroy(archetypeCopy);
            }
        }

        public static CharacterRecipeSO Load(RuntimeRecipeEntry entry)
        {
            if (entry.FromResources)
            {
                var textAsset = Resources.Load<TextAsset>(entry.ResourcesPath);
                var bundledRecipe = textAsset != null ? RecipeSerializer.FromJson(textAsset.text) : null;
                if (bundledRecipe == null) return null;

                bundledRecipe.name = entry.Name;
                bundledRecipe.Texture = Resources.Load<Texture2D>(entry.TextureResourcesPath);
                bundledRecipe.FaceTexture = Resources.Load<Texture2D>(entry.FaceTextureResourcesPath);
                return bundledRecipe;
            }

            var recipe = Load(entry.Path);
            if (recipe == null) return null;

            // Always named after the file it lives in, not whatever a legacy "Name" field says.
            recipe.name = entry.Name;

            recipe.Texture = LoadTexture(entry.TexturePath);
            recipe.FaceTexture = LoadTexture(entry.FaceTexturePath);

            if (recipe.Texture == null)
                recipe.Texture = RenderAndSaveTexture(recipe, entry.TexturePath, faceCloseup: false, useRecipeFaceFraming: false);
            if (recipe.FaceTexture == null)
                recipe.FaceTexture = RenderAndSaveTexture(recipe, entry.FaceTexturePath, faceCloseup: true, useRecipeFaceFraming: true);

            return recipe;
        }

        public static Texture2D LoadThumbnail(RuntimeRecipeEntry entry) =>
            entry.FromResources ? Resources.Load<Texture2D>(entry.TextureResourcesPath) : LoadTexture(entry.TexturePath);

        public static Texture2D LoadFaceThumbnail(RuntimeRecipeEntry entry) =>
            entry.FromResources ? Resources.Load<Texture2D>(entry.FaceTextureResourcesPath) : LoadTexture(entry.FaceTexturePath);

        // Used when populating the recipe list — same as LoadThumbnail/LoadFaceThumbnail, but if
        // either file is missing on disk (e.g. a recipe saved before thumbnails existed) it renders
        // and saves the missing one(s) on the spot, sharing a single recipe deserialize between the
        // two so the list only ever pays that cost once per recipe. Never regenerates a thumbnail
        // that's already there, and never writes into Resources (bundled entries ship pre-baked and
        // are read-only at runtime).
        public static Texture2D LoadOrGenerateThumbnail(RuntimeRecipeEntry entry, out Texture2D faceThumbnail)
        {
            var thumbnail = LoadThumbnail(entry);
            faceThumbnail = LoadFaceThumbnail(entry);

            // An archetype picture from before the three-people picture is made again, once.
            if (!entry.FromResources && entry.IsArchetype && thumbnail != null && thumbnail.width != ArchetypeThumbnailWidth)
            {
                RuntimeObjects.Destroy(thumbnail);
                thumbnail = null;
            }

            if (entry.FromResources || (thumbnail != null && faceThumbnail != null))
                return thumbnail;

            var recipe = Load(entry.Path);
            if (recipe == null) return thumbnail;

            try
            {
                if (thumbnail == null)
                    thumbnail = RenderAndSaveTexture(recipe, entry.TexturePath, faceCloseup: false, useRecipeFaceFraming: false);

                if (faceThumbnail == null)
                    faceThumbnail = RenderAndSaveTexture(recipe, entry.FaceTexturePath, faceCloseup: true, useRecipeFaceFraming: true);

                return thumbnail;
            }
            finally
            {
                RuntimeObjects.Destroy(recipe);
            }
        }

        // Public so callers that only need a list-thumbnail (e.g. RecipeSelectionItem) can grab
        // just the image without paying for a full Load(RuntimeRecipeEntry) — deserializing the
        // whole recipe (every slot/blend shape/color preset) just to show a thumbnail + name is
        // wasteful, and can be genuinely slow for archetypes, whose JSON stores the full
        // randomization option-pool rather than a single equipped item (multi-MB, vs tens of KB
        // for a regular saved character).
        public static Texture2D LoadTexture(string texturePath)
        {
            if (string.IsNullOrEmpty(texturePath) || !File.Exists(texturePath)) return null;

            var bytes = File.ReadAllBytes(texturePath);
            var tex = new Texture2D(2, 2);
            if (ImageConversion.LoadImage(tex, bytes))
                return tex;

            UnityEngine.Object.DestroyImmediate(tex);
            return null;
        }

        public static CharacterRecipeSO Load(string path)
        {
            if (!File.Exists(path)) return null;
            try
            {
                return RecipeSerializer.FromJson(File.ReadAllText(path));
            }
            catch (JsonException e)
            {
                Debug.LogError($"[RuntimeRecipeStore] Failed to read recipe file '{path}': {e.Message}");
                return null;
            }
            catch (IOException e)
            {
                Debug.LogError($"[RuntimeRecipeStore] Failed to read recipe file '{path}': {e.Message}");
                return null;
            }
        }

        public static bool Exists(string recipeName, bool isArchetype)
        {
            if (File.Exists(GetPath(recipeName, isArchetype))) return true;
#if UNITY_EDITOR
            var persistentPath = Path.Combine(GetPersistentDirectory(isArchetype),
                SanitizeRecipeName(recipeName) + FileExtension);
            if (File.Exists(persistentPath)) return true;
#endif
            return false;
        }

        public static bool Delete(RuntimeRecipeEntry entry) => !entry.FromResources && Delete(entry.Path);

        public static bool Delete(string path)
        {
            if (!File.Exists(path)) return false;
            File.Delete(path);
            var texturePath = GetTexturePath(path);
            if (File.Exists(texturePath))
                File.Delete(texturePath);
            var faceTexturePath = GetFaceTexturePath(path);
            if (File.Exists(faceTexturePath))
                File.Delete(faceTexturePath);
#if UNITY_EDITOR
            UnityEditor.AssetDatabase.Refresh();
#else
            WebGLFilesystem.Sync();
#endif
            DefinitionResolver.Invalidate();
            return true;
        }

        public static List<RuntimeRecipeEntry> GetEntries(bool isArchetype)
        {
            var entries = new List<RuntimeRecipeEntry>();
            // Deduplicate by filename so the same file in both directories appears only once.
            // Resources is scanned first and wins over persistentData for the same filename.
            var seenFilenames = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);

#if UNITY_EDITOR
            ScanDirectory(GetSaveDirectory(isArchetype), isArchetype, entries, seenFilenames);
            ScanDirectory(GetPersistentDirectory(isArchetype), isArchetype, entries, seenFilenames);
#else
            ScanBundledResources(isArchetype, entries, seenFilenames);
            ScanDirectory(GetPersistentDirectory(isArchetype), isArchetype, entries, seenFilenames);
#endif
            return entries;
        }

        public static string GetPath(string recipeName, bool isArchetype)
        {
            return Path.Combine(GetSaveDirectory(isArchetype), SanitizeRecipeName(recipeName) + FileExtension);
        }

        public static string SanitizeRecipeName(string recipeName)
        {
            var sanitizedName = RemoveInvalidNameCharacters(recipeName).Trim();
            return sanitizedName.Length == 0 ? "Untitled" : sanitizedName;
        }

        public static string RemoveInvalidNameCharacters(string recipeName)
        {
            var name = (recipeName ?? string.Empty).Replace("\u200b", string.Empty);
            foreach (var invalidChar in Path.GetInvalidFileNameChars())
                name = name.Replace(invalidChar.ToString(), string.Empty);
            return name;
        }

        // ── Directory resolution ──────────────────────────────────────────────

        // Where new files are written.
        private static string GetSaveDirectory(bool isArchetype)
        {
#if UNITY_EDITOR
            return PackagePaths.FullPath("Resources", "Recipes", isArchetype ? ArchetypeFolder : CharacterFolder);
#else
            return GetPersistentDirectory(isArchetype);
#endif
        }

        private static string GetPersistentDirectory(bool isArchetype)
        {
#if !UNITY_EDITOR && (UNITY_STANDALONE_WIN || UNITY_STANDALONE_OSX || UNITY_STANDALONE_LINUX)
            return Path.Combine(GetPersistentRootDirectory(), isArchetype ? "Archetype" : "NPC");
#else
            return Path.Combine(GetPersistentRootDirectory(), isArchetype ? ArchetypeFolder : CharacterFolder);
#endif
        }

        // Root folder recipes are stored under on this platform/build — also surfaced for UI (e.g.
        // the runtime file browser's default/quick-access location). Standalone builds keep recipes
        // portable next to their own executable; the editor and other platforms (WebGL, mobile) keep
        // using Application.persistentDataPath.
        public static string GetPersistentRootDirectory()
        {
#if !UNITY_EDITOR && (UNITY_STANDALONE_WIN || UNITY_STANDALONE_OSX || UNITY_STANDALONE_LINUX)
            return Path.Combine(GetExecutableDirectory(), "Recipe");
#else
            return Path.Combine(Application.persistentDataPath, "Recipes");
#endif
        }

#if !UNITY_EDITOR && (UNITY_STANDALONE_WIN || UNITY_STANDALONE_OSX || UNITY_STANDALONE_LINUX)
        // The folder holding the build's own executable/app, so recipes ship inside the install
        // folder instead of a per-OS app-data path.
        private static string GetExecutableDirectory()
        {
#if UNITY_STANDALONE_OSX
            // dataPath is Game.app/Contents/Resources/Data; walk up to the folder holding the .app.
            var appBundle = new DirectoryInfo(Application.dataPath).Parent?.Parent?.Parent;
            return appBundle?.Parent?.FullName ?? Application.persistentDataPath;
#else
            // dataPath is Game_Data, a sibling of the .exe/binary.
            return Directory.GetParent(Application.dataPath)?.FullName ?? Application.persistentDataPath;
#endif
        }
#endif

        // ── Helpers ───────────────────────────────────────────────────────────

        private static void ScanDirectory(string directory, bool isArchetype,
            List<RuntimeRecipeEntry> entries, HashSet<string> seenFilenames)
        {
            if (!Directory.Exists(directory)) return;

            foreach (var path in Directory.GetFiles(directory, "*" + FileExtension))
            {
                var header = ReadHeader(path);
                if (!header.IsRecipe || header.IsArchetype != isArchetype) continue;

                var fileName = Path.GetFileNameWithoutExtension(path);

                // Deduplicate by filename: if the same filename exists in both directories,
                // the first directory scanned (Resources) wins.
                if (!seenFilenames.Add(fileName)) continue;

                entries.Add(new RuntimeRecipeEntry
                {
                    Id = header.Id,
                    // Always the JSON file's own name — never the (deprecated) "Name" field inside it.
                    Name = fileName,
                    CreatedDate = header.CreatedDate,
                    Path = path,
                    IsArchetype = header.IsArchetype,
                    BodyDefinitionId = header.BodyDefinitionId,
                    TexturePath = GetTexturePath(path),
                    FaceTexturePath = GetFaceTexturePath(path)
                });
            }
        }

        private static void ScanBundledResources(bool isArchetype, List<RuntimeRecipeEntry> entries, HashSet<string> seenFilenames)
        {
            string resourcesFolder = $"{ResourcesFolder}/{(isArchetype ? ArchetypeFolder : CharacterFolder)}";

            foreach (var textAsset in Resources.LoadAll<TextAsset>(resourcesFolder))
            {
                var header = RecipeJsonHeader.Read(textAsset.text);
                if (!header.IsRecipe || header.IsArchetype != isArchetype) continue;
                if (!seenFilenames.Add(textAsset.name)) continue;

                entries.Add(new RuntimeRecipeEntry
                {
                    Id = header.Id,
                    // Always the TextAsset's own name — never the (deprecated) "Name" field inside it.
                    Name = textAsset.name,
                    CreatedDate = header.CreatedDate,
                    FromResources = true,
                    ResourcesPath = $"{resourcesFolder}/{textAsset.name}",
                    IsArchetype = header.IsArchetype,
                    BodyDefinitionId = header.BodyDefinitionId,
                    TextureResourcesPath = $"{resourcesFolder}/{textAsset.name}_Texture",
                    FaceTextureResourcesPath = $"{resourcesFolder}/{textAsset.name}_FaceTexture"
                });
            }
        }

        private static string GetTexturePath(string jsonPath) =>
            Path.Combine(
                Path.GetDirectoryName(jsonPath) ?? string.Empty,
                Path.GetFileNameWithoutExtension(jsonPath) + "_Texture.png"
            );

        private static string GetFaceTexturePath(string jsonPath) =>
            Path.Combine(
                Path.GetDirectoryName(jsonPath) ?? string.Empty,
                Path.GetFileNameWithoutExtension(jsonPath) + "_FaceTexture.png"
            );

        private static void SaveTextureBeside(CharacterRecipeSO recipe, string jsonPath)
        {
            // Both renders clone the same source recipe internally, so they capture the same generation of the character.
            SaveTexture(GetTexturePath(jsonPath), RenderBodyThumbnail(recipe));
            SaveTexture(GetFaceTexturePath(jsonPath), ThumbnailStudio.Instance.Render(recipe, ThumbnailWidth, ThumbnailHeight, faceCloseup: true, useRecipeFaceFraming: true));
        }

        // The list picture: three of an archetype's people, or the character itself.
        internal static Texture2D RenderBodyThumbnail(CharacterRecipeSO recipe) =>
            recipe.IsArchetype
                ? ThumbnailStudio.Instance.RenderGroup(recipe, ArchetypeThumbnailWidth, ThumbnailHeight)
                : ThumbnailStudio.Instance.Render(recipe, ThumbnailWidth, ThumbnailHeight, faceCloseup: false);

        // An imported picture may be scaled to a power of two, so the width is read from the PNG file's own header.
        internal static bool IsOldArchetypeThumbnail(string pngPath)
        {
            if (!File.Exists(pngPath)) return false;
            var header = new byte[24];
            using (var stream = File.OpenRead(pngPath))
                if (stream.Read(header, 0, header.Length) < header.Length) return false;
            int width = (header[16] << 24) | (header[17] << 16) | (header[18] << 8) | header[19];
            return width != ArchetypeThumbnailWidth;
        }

        private static void SaveTexture(string texturePath, Texture2D tex)
        {
            if (tex == null) return;
            try
            {
                File.WriteAllBytes(texturePath, tex.EncodeToPNG());
#if !UNITY_EDITOR
                WebGLFilesystem.Sync();
#endif
            }
            finally
            {
                RuntimeObjects.Destroy(tex);
            }
        }

        // Used when a loaded recipe is missing a thumbnail on disk (e.g. saved before face thumbnails existed,
        // or the PNG failed to load). Renders it on the spot and writes it back so it isn't regenerated every load.
        private static Texture2D RenderAndSaveTexture(CharacterRecipeSO recipe, string texturePath, bool faceCloseup, bool useRecipeFaceFraming)
        {
            var tex = faceCloseup
                ? ThumbnailStudio.Instance.Render(recipe, ThumbnailWidth, ThumbnailHeight, faceCloseup: true, useRecipeFaceFraming: useRecipeFaceFraming)
                : RenderBodyThumbnail(recipe);
            if (tex == null) return null;

            File.WriteAllBytes(texturePath, tex.EncodeToPNG());
#if UNITY_EDITOR
            UnityEditor.AssetDatabase.Refresh();
#else
            WebGLFilesystem.Sync();
#endif
            return tex;
        }

        // Used when scanning a directory to build the picker list — reads just the fields needed
        // to show/filter an entry (see RecipeJsonHeader) instead of fully parsing every file, which
        // for a large archetype (its JSON holds the entire randomization option-pool, easily
        // multiple megabytes) was a real, visible stutter just to populate the list.
        private static RecipeJsonHeader ReadHeader(string path)
        {
            try
            {
                return RecipeJsonHeader.Read(File.ReadAllText(path));
            }
            catch (IOException e)
            {
                Debug.LogError($"[RuntimeRecipeStore] Failed to read recipe file '{path}': {e.Message}");
                return default;
            }
        }
    }

    internal class RuntimeRecipeEntry
    {
        public string Id;
        public string Name;
        public long CreatedDate; // Unix seconds (UTC)
        public string Path;
        public bool IsArchetype;
        public string BodyDefinitionId;
        public string TexturePath;
        public string FaceTexturePath;

        public bool FromResources;
        public string ResourcesPath;
        public string TextureResourcesPath;
        public string FaceTextureResourcesPath;
    }
}
