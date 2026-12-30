using System.Collections.Generic;
using System.Linq;
#if UNITY_EDITOR
using System.IO;
using UnityEditor;
#endif
using UnityEngine;
namespace QFS
{
    // This scriptable object is the main repository for linked SOs in the archetype generator
    [CreateAssetMenu(fileName = "ArchetypeGeneratorRoot", menuName = "QFS/Archetype Generator Root")]
    internal class ArchetypeGeneratorRootSO : ScriptableObject
    {
        public ColorPresetSO[] cachedColorPresets;
#if UNITY_EDITOR
        public CharacterLodSourceSO LodSources;
#endif

        public List<TextAsset> characterRecipes;

        public List<BodyDefinitionSO> bodyDefinitions;

        public List<DefinitionBaseSO> baseDefinitions;
        public List<TopDefinitionSO> topDefinitions;
        public List<BottomDefinitionSO> bottomDefinitions;
        public List<TopBottomDefinitionSO> topBottomDefinitions;
        public List<HairDefinitionSO> hairDefinitions;
        public List<FacialHairDefinitionSO> facialHairDefinitions;
        public List<AccessoryDefinitionSO> accessoryDefinitions;
        public List<FeetDefinitionSO> feetDefinitions;
        public List<HandsDefinitionSO> handsDefinitions;
        public List<BodyCollectionSO> bodyCollections;
        public List<FaceCollectionSO> faceCollections;
        public List<ClothingCollectionSO> clothingCollections;
        public List<ArchetypeSO> archetypes;
        public List<BlendShapeListSO> blendShapeLists;

        public List<DefinitionBaseSO> templatelessDefinitions;
        public string[] expressionBlendShapeNames;

#if !UNITY_EDITOR
        private static readonly System.Lazy<HashSet<DefinitionBaseSO>> TemplatelessDefinitions = new(() =>
            new HashSet<DefinitionBaseSO>(Resources.Load<ArchetypeGeneratorRootSO>("ArchetypeGeneratorRoot").templatelessDefinitions));

        internal static bool IsTemplateless(DefinitionBaseSO definition) => TemplatelessDefinitions.Value.Contains(definition);
#endif
        
        public List<TextAsset> _baseFaceArchetypes;
        public List<TextAsset> _baseCharacterForScreenshots;
        public List<TextAsset> _defaultCharacters;
        public List<TextAsset> _defaultArchetypes;
        public List<TextAsset> _startingArchetypes;

        [System.Serializable]
        public class TextureRegistryEntry
        {
            public string Id;
            public Texture Texture;
        }

        // Resolved by Id (e.g. "Female6_Freckles") from recipe/palette JSON — see TextureRegistry.Resolve.
        public List<TextureRegistryEntry> SkinColorTextures = new();

        public Texture GetSkinColorTexture(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var entry in SkinColorTextures)
                if (entry != null && entry.Id == id)
                    return entry.Texture;
            return null;
        }

        #if UNITY_EDITOR
        [ContextMenu("Update References")]
        public void UpdateReferences()
        {
            string previous = EditorJsonUtility.ToJson(this);
            LoadColorPresets();
            LoadBodyDefinitions();
            LoadBaseDefinitions();
            LoadTopDefinitions();
            LoadBottomDefinitions();
            LoadTopBottomDefinitions();
            LoadHairDefinitions();
            LoadFacialHairDefinitions();
            LoadAccessoryDefinitions();
            LoadFeetDefinitions();
            LoadHandsDefinitions();
            LoadBodyCollections();
            LoadFaceCollections();
            LoadClothingCollections();
            LoadArchetypes();
            LoadBlendShapeLists();
            templatelessDefinitions = baseDefinitions.Where(d => d != null && d.PrefabTemplate == null).ToList();
            expressionBlendShapeNames = ExpressionBlendShapeDiscovery.ScanBodyPrefabs(bodyDefinitions);
            if (previous == EditorJsonUtility.ToJson(this)) return;
            EditorUtility.SetDirty(this);
            AssetDatabase.SaveAssets();
        }

        private void LoadBodyDefinitions()
        {
            bodyDefinitions = AssetDatabase.FindAssets("t:BodyDefinitionSO")
                .Select(g => AssetDatabase.LoadAssetAtPath<BodyDefinitionSO>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(x => x != null).ToList();
        }

        private void LoadColorPresets()
        {
            cachedColorPresets = AssetDatabase.FindAssets("t:ColorPresetSO")
                .Select(guid => AssetDatabase.LoadAssetAtPath<ColorPresetSO>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(p => p != null)
                .ToArray();
        }

        private void LoadBaseDefinitions()
        {
            baseDefinitions = AssetDatabase.FindAssets("t:DefinitionBaseSO")
                .Select(g => AssetDatabase.LoadAssetAtPath<DefinitionBaseSO>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(x => x != null).ToList();
        }

        private void LoadTopDefinitions()
        {
            topDefinitions = AssetDatabase.FindAssets("t:TopDefinitionSO")
                .Select(g => AssetDatabase.LoadAssetAtPath<TopDefinitionSO>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(x => x != null).ToList();
        }

        private void LoadBottomDefinitions()
        {
            bottomDefinitions = AssetDatabase.FindAssets("t:BottomDefinitionSO")
                .Select(g => AssetDatabase.LoadAssetAtPath<BottomDefinitionSO>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(x => x != null).ToList();
        }

        private void LoadTopBottomDefinitions()
        {
            topBottomDefinitions = AssetDatabase.FindAssets("t:TopBottomDefinitionSO")
                .Select(g => AssetDatabase.LoadAssetAtPath<TopBottomDefinitionSO>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(x => x != null).ToList();
        }

        private void LoadHairDefinitions()
        {
            hairDefinitions = AssetDatabase.FindAssets("t:HairDefinitionSO")
                .Select(g => AssetDatabase.LoadAssetAtPath<HairDefinitionSO>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(x => x != null).ToList();
        }

        private void LoadFacialHairDefinitions()
        {
            facialHairDefinitions = AssetDatabase.FindAssets("t:FacialHairDefinitionSO")
                .Select(g => AssetDatabase.LoadAssetAtPath<FacialHairDefinitionSO>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(x => x != null).ToList();
        }

        private void LoadAccessoryDefinitions()
        {
            accessoryDefinitions = AssetDatabase.FindAssets("t:AccessoryDefinitionSO")
                .Select(g => AssetDatabase.LoadAssetAtPath<AccessoryDefinitionSO>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(x => x != null).ToList();
        }

        private void LoadFeetDefinitions()
        {
            feetDefinitions = AssetDatabase.FindAssets("t:FeetDefinitionSO")
                .Select(g => AssetDatabase.LoadAssetAtPath<FeetDefinitionSO>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(x => x != null).ToList();
        }

        private void LoadHandsDefinitions()
        {
            handsDefinitions = AssetDatabase.FindAssets("t:HandsDefinitionSO")
                .Select(g => AssetDatabase.LoadAssetAtPath<HandsDefinitionSO>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(x => x != null).ToList();
        }


        private void LoadBodyCollections()
        {
            bodyCollections = AssetDatabase.FindAssets("t:BodyCollectionSO")
                .Select(g => AssetDatabase.LoadAssetAtPath<BodyCollectionSO>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(x => x != null).ToList();
        }

        private void LoadFaceCollections()
        {
            faceCollections = AssetDatabase.FindAssets("t:FaceCollectionSO")
                .Select(g => AssetDatabase.LoadAssetAtPath<FaceCollectionSO>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(x => x != null).ToList();
        }

        private void LoadClothingCollections()
        {
            clothingCollections = AssetDatabase.FindAssets("t:ClothingCollectionSO")
                .Select(g => AssetDatabase.LoadAssetAtPath<ClothingCollectionSO>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(x => x != null).ToList();
        }

        private void LoadArchetypes()
        {
            archetypes = AssetDatabase.FindAssets("t:ArchetypeSO")
                .Select(g => AssetDatabase.LoadAssetAtPath<ArchetypeSO>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(x => x != null).ToList();
        }

        private void LoadBlendShapeLists()
        {
            blendShapeLists = AssetDatabase.FindAssets("t:BlendShapeListSO")
                .Select(g => AssetDatabase.LoadAssetAtPath<BlendShapeListSO>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(x => x != null).ToList();
        }

        #endif

#if UNITY_EDITOR
        private static readonly Dictionary<System.Type, System.Collections.IList> _discoveryCache = new();

        private static List<T> DiscoverAll<T>() where T : UnityEngine.Object
        {
            var type = typeof(T);
            if (_discoveryCache.TryGetValue(type, out var list))
                return (List<T>)list;

            var fresh = AssetDatabase.FindAssets($"t:{type.Name}")
                .Select(g => AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(x => x != null).ToList();
            _discoveryCache[type] = fresh;
            return fresh;
        }

        public static void InvalidateDiscoveryCache() => _discoveryCache.Clear();
#endif

        public ColorPresetSO[] GetCachedColorPresets()
        {
#if UNITY_EDITOR
            return DiscoverAll<ColorPresetSO>().ToArray();
#else
            return cachedColorPresets;
#endif
        }

        private const string CharacterRecipesResourcesFolder = "Recipes/Default Characters";
        private const string ArchetypeRecipesResourcesFolder = "Recipes/Default Archetypes";
#if UNITY_EDITOR
        private static string ResourcesAssetRoot => PackagePaths.Root + "/Resources";
#endif

        // Full parse of every default character/archetype recipe — used by DefinitionResolver, which
        // genuinely needs each one resolved (for id/definition lookup), not just listed. The selection
        // panel's list uses the far cheaper GetCharacterRecipeEntries() below instead.
        public List<CharacterRecipeSO> GetCharacterRecipes()
        {
            var result = new List<CharacterRecipeSO>();
            var seen = new HashSet<TextAsset>();

            void AddFrom(IEnumerable<TextAsset> assets, string texturesFolder)
            {
                if (assets == null) return;
                foreach (var ta in assets)
                {
                    if (ta == null || !seen.Add(ta)) continue;

                    var recipe = RecipeSerializer.FromJson(ta.text);
                    if (recipe == null)
                    {
                        Debug.LogWarning($"[ArchetypeGeneratorRootSO] Failed to deserialize character recipe from TextAsset '{ta.name}'.");
                        continue;
                    }

                    // Always the TextAsset's own name — never the (deprecated) "Name" field inside the
                    // JSON, which FromJson defaults to and which a freshly-authored recipe may leave
                    // blank (that blank name is what was showing up as a nameless archetype).
                    recipe.name = ta.name;

#if UNITY_EDITOR
                    recipe.Texture = LoadEditorTexture(texturesFolder, ta.name, "_Texture");
                    recipe.FaceTexture = LoadEditorTexture(texturesFolder, ta.name, "_FaceTexture");
#else
                    recipe.Texture = Resources.Load<Texture2D>($"{texturesFolder}/{ta.name}_Texture");
                    recipe.FaceTexture = Resources.Load<Texture2D>($"{texturesFolder}/{ta.name}_FaceTexture");
#endif

                    result.Add(recipe);
                }
            }

            AddFrom(characterRecipes, CharacterRecipesResourcesFolder);
            AddFrom(Resources.LoadAll<TextAsset>(CharacterRecipesResourcesFolder), CharacterRecipesResourcesFolder);
            AddFrom(Resources.LoadAll<TextAsset>(ArchetypeRecipesResourcesFolder), ArchetypeRecipesResourcesFolder);

            return result;
        }

        // Lightweight sibling of GetCharacterRecipes() for the selection panel's list: reads only
        // RecipeJsonHeader (a cheap substring scan) instead of RecipeSerializer.FromJson (a full parse
        // tree plus resolving every slot option against DefinitionResolver), which for an archetype's
        // multi-MB randomization option-pool was the actual source of the panel-open stutter — paid
        // for every recipe, every time, just to show a thumbnail and a name. The full recipe is only
        // ever parsed via the returned entry's Load(), the moment it's actually opened — or once, right
        // here, for an entry whose thumbnail still needs baking (generateMissingThumbnails).
        public List<DefaultRecipeEntry> GetCharacterRecipeEntries(bool generateMissingThumbnails = false)
        {
            var result = new List<DefaultRecipeEntry>();
            var seen = new HashSet<TextAsset>();

            void AddFrom(IEnumerable<TextAsset> assets, string texturesFolder)
            {
                if (assets == null) return;
                foreach (var ta in assets)
                {
                    if (ta == null || !seen.Add(ta)) continue;

                    var header = RecipeJsonHeader.Read(ta.text);
                    if (!header.IsRecipe) continue;

                    var entry = new DefaultRecipeEntry(ta, header.IsArchetype, header.CreatedDate);

#if UNITY_EDITOR
                    entry.Texture = LoadEditorTexture(texturesFolder, ta.name, "_Texture");
                    entry.FaceTexture = LoadEditorTexture(texturesFolder, ta.name, "_FaceTexture");

                    // An archetype picture from before the three-people picture is made again, once.
                    if (generateMissingThumbnails && entry.IsArchetype && entry.Texture != null
                        && RuntimeRecipeStore.IsOldArchetypeThumbnail($"{ResourcesAssetRoot}/{texturesFolder}/{ta.name}_Texture.png"))
                        entry.Texture = null;

                    if (generateMissingThumbnails && (entry.Texture == null || entry.FaceTexture == null))
                    {
                        var recipe = entry.Load();
                        if (recipe != null)
                        {
                            // Carry over whichever half was already found above — only the genuinely
                            // missing one (Texture or FaceTexture, not necessarily both) gets rendered.
                            recipe.Texture = entry.Texture;
                            recipe.FaceTexture = entry.FaceTexture;
                            GenerateMissingThumbnails(recipe, texturesFolder, ta.name);
                            entry.Texture = recipe.Texture;
                            entry.FaceTexture = recipe.FaceTexture;
                            RuntimeObjects.Destroy(recipe);
                        }
                    }
#else
                    entry.Texture = Resources.Load<Texture2D>($"{texturesFolder}/{ta.name}_Texture");
                    entry.FaceTexture = Resources.Load<Texture2D>($"{texturesFolder}/{ta.name}_FaceTexture");
#endif

                    result.Add(entry);
                }
            }

            AddFrom(characterRecipes, CharacterRecipesResourcesFolder);
            AddFrom(Resources.LoadAll<TextAsset>(CharacterRecipesResourcesFolder), CharacterRecipesResourcesFolder);
            AddFrom(Resources.LoadAll<TextAsset>(ArchetypeRecipesResourcesFolder), ArchetypeRecipesResourcesFolder);

            return result;
        }

#if UNITY_EDITOR
        private static Texture2D LoadEditorTexture(string resourcesFolder, string assetName, string suffix) =>
            AssetDatabase.LoadAssetAtPath<Texture2D>($"{ResourcesAssetRoot}/{resourcesFolder}/{assetName}{suffix}.png");

        // Bakes {assetName}_Texture.png/_FaceTexture.png beside the source JSON, same layout as every
        // other bundled recipe thumbnail, so once written they're picked up by LoadEditorTexture above
        // on every later call (no repeat render/write cost).
        private static void GenerateMissingThumbnails(CharacterRecipeSO recipe, string resourcesFolder, string assetName)
        {
            var assetFolder = $"{ResourcesAssetRoot}/{resourcesFolder}";

            if (recipe.Texture == null)
                recipe.Texture = RenderAndWriteThumbnail(recipe, assetFolder, assetName + "_Texture.png", faceCloseup: false);
            if (recipe.FaceTexture == null)
                recipe.FaceTexture = RenderAndWriteThumbnail(recipe, assetFolder, assetName + "_FaceTexture.png", faceCloseup: true);
        }

        private static Texture2D RenderAndWriteThumbnail(CharacterRecipeSO recipe, string assetFolder, string fileName, bool faceCloseup)
        {
            var tex = faceCloseup
                ? ThumbnailStudio.Instance.Render(recipe, RuntimeRecipeStore.ThumbnailWidth, RuntimeRecipeStore.ThumbnailHeight,
                    faceCloseup: true, useRecipeFaceFraming: true)
                : RuntimeRecipeStore.RenderBodyThumbnail(recipe);
            if (tex == null) return null;

            var assetPath = $"{assetFolder}/{fileName}";
            File.WriteAllBytes(assetPath, tex.EncodeToPNG());

            // Import synchronously and force the Texture2D (Default) type — without this, the PNG can
            // land with whatever import type this project defaults to (e.g. Sprite), and
            // Resources.Load<Texture2D> silently returns null for a Sprite-typed asset forever after.
            // That was making this "missing thumbnail" check true again on every single panel open,
            // re-rendering (and re-stuttering) every time instead of baking once.
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            if (AssetImporter.GetAtPath(assetPath) is TextureImporter importer)
            {
                importer.textureType = TextureImporterType.Default;
                importer.alphaIsTransparency = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.SaveAndReimport();
            }

            return tex;
        }
#endif

        public List<BodyDefinitionSO> GetBodyDefinitions()
        {
#if UNITY_EDITOR
            return DiscoverAll<BodyDefinitionSO>();
#else
            return bodyDefinitions;
#endif
        }

        public List<DefinitionBaseSO> GetBaseDefinitions()
        {
#if UNITY_EDITOR
            return DiscoverAll<DefinitionBaseSO>();
#else
            return baseDefinitions;
#endif
        }

        public List<TopDefinitionSO> GetTopDefinitions()
        {
#if UNITY_EDITOR
            return DiscoverAll<TopDefinitionSO>();
#else
            return topDefinitions;
#endif
        }

        public List<BottomDefinitionSO> GetBottomDefinitions()
        {
#if UNITY_EDITOR
            return DiscoverAll<BottomDefinitionSO>();
#else
            return bottomDefinitions;
#endif
        }

        public List<TopBottomDefinitionSO> GetTopBottomDefinitions()
        {
#if UNITY_EDITOR
            return DiscoverAll<TopBottomDefinitionSO>();
#else
            return topBottomDefinitions;
#endif
        }

        public List<HairDefinitionSO> GetHairDefinitions()
        {
#if UNITY_EDITOR
            return DiscoverAll<HairDefinitionSO>();
#else
            return hairDefinitions;
#endif
        }

        public List<FacialHairDefinitionSO> GetFacialHairDefinitions()
        {
#if UNITY_EDITOR
            return DiscoverAll<FacialHairDefinitionSO>();
#else
            return facialHairDefinitions;
#endif
        }

        public List<AccessoryDefinitionSO> GetAccessoryDefinitions()
        {
#if UNITY_EDITOR
            return DiscoverAll<AccessoryDefinitionSO>();
#else
            return accessoryDefinitions;
#endif
        }

        public List<FeetDefinitionSO> GetFeetDefinitions()
        {
#if UNITY_EDITOR
            return DiscoverAll<FeetDefinitionSO>();
#else
            return feetDefinitions;
#endif
        }

        public List<HandsDefinitionSO> GetHandsDefinitions()
        {
#if UNITY_EDITOR
            return DiscoverAll<HandsDefinitionSO>();
#else
            return handsDefinitions;
#endif
        }


        public List<BodyCollectionSO> GetBodyCollections()
        {
#if UNITY_EDITOR
            return DiscoverAll<BodyCollectionSO>();
#else
            return bodyCollections;
#endif
        }

        public List<FaceCollectionSO> GetFaceCollections()
        {
#if UNITY_EDITOR
            return DiscoverAll<FaceCollectionSO>();
#else
            return faceCollections;
#endif
        }

        public List<ClothingCollectionSO> GetClothingCollections()
        {
#if UNITY_EDITOR
            return DiscoverAll<ClothingCollectionSO>();
#else
            return clothingCollections;
#endif
        }

        public List<ArchetypeSO> GetArchetypes()
        {
#if UNITY_EDITOR
            return DiscoverAll<ArchetypeSO>();
#else
            return archetypes;
#endif
        }

        public List<BlendShapeListSO> GetBlendShapeLists()
        {
#if UNITY_EDITOR
            return DiscoverAll<BlendShapeListSO>();
#else
            return blendShapeLists;
#endif
        }
    }

    // Listing-weight stand-in for a bundled default character/archetype — see
    // ArchetypeGeneratorRootSO.GetCharacterRecipeEntries. Name is already stripped of its "
    // Archetype"/" Recipe" suffix for display; the full CharacterRecipeSO (whose own .name keeps the
    // raw, un-stripped file name, matching every other recipe-loading path) is only ever built by
    // calling Load().
    internal sealed class DefaultRecipeEntry
    {
        public readonly string Name;
        public readonly long CreatedDate;
        public readonly bool IsArchetype;
        public Texture2D Texture;
        public Texture2D FaceTexture;

        private readonly TextAsset _source;

        public DefaultRecipeEntry(TextAsset source, bool isArchetype, long createdDate)
        {
            _source = source;
            IsArchetype = isArchetype;
            CreatedDate = createdDate;
            Name = StripSuffix(source.name, isArchetype);
        }

        public CharacterRecipeSO Load()
        {
            var recipe = RecipeSerializer.FromJson(_source.text);
            if (recipe != null)
            {
                recipe.name = _source.name;
                // FromJson never touches Texture/FaceTexture — carry over what was already resolved
                // for this entry (see GetCharacterRecipeEntries) instead of leaving them null, which
                // was showing up as a blank/white thumbnail anywhere a loaded default archetype's own
                // texture gets displayed (e.g. ActiveArchetypePanel).
                recipe.Texture = Texture;
                recipe.FaceTexture = FaceTexture;
            }
            return recipe;
        }

        private static string StripSuffix(string rawName, bool isArchetype)
        {
            var result = rawName.Replace("​", "");
            var suffix = isArchetype ? CharacterRecipeSO.ARCHETYPE_SUFFIX : CharacterRecipeSO.RECIPE_SUFFIX;
            return result.EndsWith(suffix) ? result.Substring(0, result.Length - suffix.Length) : result;
        }
    }

#if UNITY_EDITOR
    internal class CatalogDiscoveryPostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(
            string[] importedAssets, string[] deletedAssets,
            string[] movedAssets, string[] movedFromAssetPaths)
        {
            string generated = PackagePaths.Root + "/Generated/";
            if (!importedAssets.Concat(deletedAssets).Concat(movedAssets).Concat(movedFromAssetPaths).Any(path =>
                !path.StartsWith(generated, System.StringComparison.Ordinal)
                && !path.StartsWith("Assets/QFS Local Generated/", System.StringComparison.Ordinal))) return;
            ArchetypeGeneratorRootSO.InvalidateDiscoveryCache();
        }
    }

    /// <summary>Where the package sits in this project. Buyers rename or move its folder (an underscore so
    /// it sorts first, a ThirdParty folder), and a fixed "Assets/Questfox/..." path then finds nothing
    /// without any error; a buyer's catalog was published without its apparel shader that way. So editor
    /// code finds the package from shipped assets' GUIDs, which survive any rename or move.</summary>
    internal static class PackagePaths
    {
        public const string DefaultRoot = "Assets/Questfox/Archetype Generator";
        public const string ApparelAuthoringShaderGuid = "a74237cd8c8d4b946a62d1b42b179133";
        public const string ApparelShaderGuid = "014bf7b4b2ebdfd45aaca6a6dc4aea50";   // Shaders/CharacterApparel.shadergraph
        public const string SkinShaderGuid = "3e6eb31a22944e1fb45ca6b34c6d1ed2";
        public const string ThumbnailShaderGuid = "72dad938bd69a084eac12d51a0c9619f"; // Shaders/ThumbnailSilhouette.shader
        public const string StockPaletteLibraryGuid = "37a18c352b544f5589b1616810a103b2";  // Resources/ColorPalettes/StockLibrary.json
        // The user's own palettes beside it (RuntimeColorPaletteStore): never shipped, so it has no fixed GUID (a library.json
        // kept from 1.3.0 has the GUID the package then gave it, one made since a new one).
        public static string OwnPaletteLibraryPath => Root + "/Resources/ColorPalettes/library.json";
        public const string SpawnerPrefabGuid = "0b84d68e7e088704d819910170ff3ded";   // Prefabs/CharacterSpawner.prefab
        private const string ApparelShaderInRoot = "/Shaders/CharacterApparel.shadergraph";

        public static string Root
        {
            get
            {
                string shader = AssetDatabase.GUIDToAssetPath(ApparelShaderGuid);
                return shader.EndsWith(ApparelShaderInRoot, System.StringComparison.Ordinal)
                    ? shader.Substring(0, shader.Length - ApparelShaderInRoot.Length)
                    : DefaultRoot;
            }
        }

        public static string PathOf(string guid) => AssetDatabase.GUIDToAssetPath(guid);

        /// <summary>A path inside the package folder on disk, for code that reads and writes files directly.</summary>
        public static string FullPath(params string[] parts) =>
            Path.Combine(new[] { Path.GetDirectoryName(Application.dataPath), Root }.Concat(parts).ToArray());
    }
#endif
}
