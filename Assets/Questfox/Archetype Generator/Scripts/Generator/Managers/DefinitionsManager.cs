using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;
using static QFS.BlendShapeTranslationSO;

namespace QFS
{
    internal class DefinitionsManager
    {
        public static DefinitionsManager Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = new();
                    _instance.CacheDefinitions();
                }
                return _instance;
            }
        }
        private static DefinitionsManager _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnPlaySessionStart() => _instance = null;

#if UNITY_EDITOR
        // Without a domain reload the play session's instance would survive into edit mode, still
        // caching recipes that Unity destroyed when play mode ended.
        [InitializeOnLoadMethod]
        private static void ResetStaticsOnEditModeEntry() =>
            EditorApplication.playModeStateChanged += state => { if (state == PlayModeStateChange.EnteredEditMode) _instance = null; };
#endif

        private List<DefinitionBaseSO> _baseDefinitionsSO;
        private List<BodyDefinitionSO> _bodyDefinitionsSO;
        private List<TopDefinitionSO> _topDefinitionsSO;
        private List<BottomDefinitionSO> _bottomDefinitionsSO;
        private List<TopBottomDefinitionSO> _topBottomDefinitionsSO;
        private List<HairDefinitionSO> _hairDefinitionsSO;
        private List<FacialHairDefinitionSO> _facialHairDefinitionsSO;
        private List<AccessoryDefinitionSO> _accessoryDefinitionsSO;
        private List<FeetDefinitionSO> _feetDefinitionsSO;
        private List<HandsDefinitionSO> _handsDefinitionsSO;
        private List<ColorPresetSO> _colorPresetsSO;
        private List<ColorPaletteSO> _colorPalettesSO;
        private List<BodyCollectionSO> _bodyCollectionsSO;
        private List<FaceCollectionSO> _faceCollectionsSO;
        private List<ClothingCollectionSO> _clothingCollectionsSO;
        private List<ArchetypeSO> _archetypesSO;
        private List<BlendShapeListSO> _blendShapeListSO;
        private List<CharacterRecipeSO> _baseCharacterForScreenshots;
        private List<CharacterRecipeSO> _defaultCharacters;
        private List<CharacterRecipeSO> _defaultArchetypes;
        private List<CharacterRecipeSO> _startingArchetypes;
        private List<BlendShapeListSO> _baseFaceArchetypes;
        private ArchetypeGeneratorRootSO _rootSO;

        #region Public Members
        public List<DefinitionBaseSO> GetAllDefinitions()
        {
            return _baseDefinitionsSO;
        }

        public List<BlendShapeListSO> GetAllBlendShapeListsOfSlot(Slots? slot = null, bool isArchetype = true)
        {
            var list = new List<BlendShapeListSO>();
            foreach (var blendShape in _blendShapeListSO)
            {
                if (slot == null || blendShape.Slot == slot)
                    list.Add(blendShape);
            }

            if (slot != null)
                list.AddRange(RuntimeBlendShapePresetStore.GetPresets(slot.Value, isArchetype));

            return list.OrderBy(blendShape => blendShape.IsCustom).ToList();
        }

        public DefinitionBaseSO GetEmptyDefinitionOfCategory(Slots slots, AccessoryTypeEnum accessory = AccessoryTypeEnum.None, bool isHairbang = false, bool isBeard = false)
        {
            if(accessory !=  AccessoryTypeEnum.None)
                return GetEmptyDefinitionOfCategory (DefinitionModelType.Accessory, accessory);

            switch (slots)
            {
                case Slots.Bottom: return GetEmptyDefinitionOfCategory(DefinitionModelType.Bottom, accessory);
                case Slots.FacialHair: return GetEmptyDefinitionOfCategory(DefinitionModelType.FacialHair, accessory);
                case Slots.Feet: return GetEmptyDefinitionOfCategory(DefinitionModelType.Feet, accessory);
                case Slots.Hands: return GetEmptyDefinitionOfCategory(DefinitionModelType.Hands, accessory);
                case Slots.Head:
                    if (isBeard)
                        return GetEmptyDefinitionOfCategory(DefinitionModelType.FacialHair, accessory);
                    else
                        return GetEmptyDefinitionOfCategory(DefinitionModelType.Hair, accessory, isHairbang);
                case Slots.Top: return GetEmptyDefinitionOfCategory(DefinitionModelType.Top, accessory);
                case Slots.Top_Bottom: return GetEmptyDefinitionOfCategory(DefinitionModelType.Top_Bottom, accessory);
                default: return null;
            }
        }
        public DefinitionBaseSO GetEmptyDefinitionOfCategory(DefinitionModelType modelType, AccessoryTypeEnum accessory = AccessoryTypeEnum.None, bool isHairbang = false)
        {
            var definitions = _baseDefinitionsSO;

            foreach (var definition in definitions)
            {
                if (definition.ModelType != modelType) continue;
                if (definition.HasPrefabTemplate) continue;

                if (modelType == DefinitionModelType.Hair)
                {
                    if ((definition as HairDefinitionSO).IsHairBang == isHairbang)
                        return definition;
                }
                else if (accessory == AccessoryTypeEnum.None || (definition as AccessoryDefinitionSO).AccessoryType == accessory)
                    return definition;
            }

            return null;
        }

        public List<DefinitionBaseSO> GetAllAccessorieDefinitionsOfType(BodyDefinitionSO forBody, AccessoryTypeEnum type)
        {
            return GetAllAccessoriesSOForBody(forBody).Where(b => b.AccessoryType == type).ToList().Cast<DefinitionBaseSO>().ToList();
        }
        
        public List<DefinitionBaseSO> GetAllDefinitionsBySlot(BodyDefinitionSO forBody, Slots slot, bool isSupportingOption)
        {
            switch (slot)
            {
                case Slots.Bottom: return GetAllDefinitionsByCategory(forBody, Categories.Bottoms);
                case Slots.Top: return GetAllDefinitionsByCategory(forBody, Categories.Tops);
                case Slots.Top_Bottom: return GetAllDefinitionsByCategory(forBody, Categories.FullOutfit);
                case Slots.Feet: return GetAllDefinitionsByCategory(forBody, Categories.Shoes);
                case Slots.Hands: return GetAllDefinitionsByType(forBody, typeof(HandsDefinitionSO));
                case Slots.Head:
                    if (isSupportingOption == false)
                        return GetAllDefinitionsByCategory(forBody, Categories.Hair).Where((a) => ((HairDefinitionSO)a).IsHairBang == false).ToList();
                    return forBody.UsesBangs
                        ? GetAllDefinitionsByCategory(forBody, Categories.Hair).Where((a) => ((HairDefinitionSO)a).IsHairBang).ToList()
                        : GetAllDefinitionsByCategory(forBody, Categories.FacialHair);
            }

            return new();
        }
        public List<DefinitionBaseSO> GetAllDefinitionsByCategory(BodyDefinitionSO forBody, Categories? category)
        {
            // MT TODO probably need a refactor of DefinitionsManager to improve this

            switch (category)
            {
                case Categories.Hair:       return GetAllDefinitionsByType(forBody, typeof(HairDefinitionSO));
                case Categories.FacialHair:
                    var facialHair = GetAllFacialHairSOForBody(forBody);

                    var l = new List<DefinitionBaseSO>();
                    foreach(var fh in facialHair)
                        l.Add((DefinitionBaseSO)fh);

                    return l;
                case Categories.Tops:       return GetAllDefinitionsByType(forBody, typeof(TopDefinitionSO));
                case Categories.Bottoms:    return GetAllDefinitionsByType(forBody, typeof(BottomDefinitionSO));
                case Categories.FullOutfit: return GetAllDefinitionsByType(forBody, typeof(TopBottomDefinitionSO));
                case Categories.Accesories:
                    // MT TODO probably need a better way to recreate categories so I dont need to manually combine and sort them in code
                    var list = GetAllDefinitionsByType(forBody, typeof(AccessoryDefinitionSO));
                    //
                    list.Sort((a, b) =>
                        {
                            var accessoryA = (AccessoryDefinitionSO)a;
                            var accessoryB = (AccessoryDefinitionSO)b;

                            // First sort by category/type
                            int typeCompare = accessoryA.AccessoryType.CompareTo(accessoryB.AccessoryType);

                            if (typeCompare != 0)
                                return typeCompare;

                            // Same category:
                            // null PrefabTemplate should come first

                            bool aIsNull = !accessoryA.HasPrefabTemplate;
                            bool bIsNull = !accessoryB.HasPrefabTemplate;

                            if (aIsNull == bIsNull)
                                return 0;

                            return aIsNull ? -1 : 1;
                        });

                    list.AddRange(GetAllDefinitionsByType(forBody, typeof(HandsDefinitionSO)));

                    return list;
                case Categories.Shoes:      return GetAllDefinitionsByType(forBody, typeof(FeetDefinitionSO));
            }

            return null;
        }

        public List<DefinitionBaseSO> GetAllDefinitionsByType(BodyDefinitionSO forBody, Type type)
        {
            return _baseDefinitionsSO
                .Where(b => !b.ExcludeFromBody.Contains(forBody) && b.ExposeInGenerator)
                .Where(x => type.IsAssignableFrom(x.GetType()))
                .ToList();
        }

        public List<BodyDefinitionSO> GetAllBodySO()
        {
            return _bodyDefinitionsSO;
        }

        public List<TopDefinitionSO> GetAllTopSOForBody(BodyDefinitionSO forBody)
        {
            return _topDefinitionsSO.Where(t => !t.ExcludeFromBody.Contains(forBody) && t.ExposeInGenerator).ToList();
        }

        public List<BottomDefinitionSO> GetAllBottomSOForBody(BodyDefinitionSO forBody)
        {
            return _bottomDefinitionsSO.Where(b => !b.ExcludeFromBody.Contains(forBody) && b.ExposeInGenerator).ToList();
        }

        public List<TopBottomDefinitionSO> GetAllTopBottomSOForBody(BodyDefinitionSO forBody)
        {
            return _topBottomDefinitionsSO.Where(b => !b.ExcludeFromBody.Contains(forBody) && b.ExposeInGenerator).ToList();
        }
        public List<FacialHairDefinitionSO> GetAllFacialHairSOForBody(BodyDefinitionSO forBody)
        {
            return _facialHairDefinitionsSO.Where(b => !b.ExcludeFromBody.Contains(forBody) && b.ExposeInGenerator).ToList();
        }

        public List<HairDefinitionSO> GetAllHairSOForBody(BodyDefinitionSO forBody)
        {
            return _hairDefinitionsSO.Where(b => !b.ExcludeFromBody.Contains(forBody) && b.ExposeInGenerator).ToList();
        }

        public List<HairDefinitionSO> GetAllHairstylesSOForBody(BodyDefinitionSO forBody)
        {
            return _hairDefinitionsSO.Where(b => !b.ExcludeFromBody.Contains(forBody) && b.ExposeInGenerator && !b.IsHairBang).ToList();
        }

        public List<HairDefinitionSO> GetAllHairBangsSOForBody(BodyDefinitionSO forBody)
        {
            return _hairDefinitionsSO.Where(b => !b.ExcludeFromBody.Contains(forBody) && b.ExposeInGenerator && b.IsHairBang).ToList();
        }
        
        public List<AccessoryDefinitionSO> GetAllAccessoriesSOForBody(BodyDefinitionSO forBody)
        {
            return _accessoryDefinitionsSO.Where(b => !b.ExcludeFromBody.Contains(forBody) && b.ExposeInGenerator).ToList();
        }

        public List<FeetDefinitionSO> GetAllFeetSOForBody(BodyDefinitionSO forBody)
        {
            return _feetDefinitionsSO.Where(b => !b.ExcludeFromBody.Contains(forBody) && b.ExposeInGenerator).ToList();
        }
        public List<HandsDefinitionSO> GetAllHandsSOForBody(BodyDefinitionSO forBody)
        {
            return _handsDefinitionsSO.Where(b => !b.ExcludeFromBody.Contains(forBody) && b.ExposeInGenerator).ToList();
        }

        public List<ColorPresetSO> GetAllColorPresets()
        {
            return _colorPresetsSO;
        }

        public List<ColorPaletteSO> GetAllColorPalettes()
        {
            return _colorPalettesSO;
        }

        public ColorPaletteSO GetPaletteById(int id) => RuntimeColorPaletteStore.GetPaletteById(id);

        public List<Palette> GetActivePalettesAsPalette(ColorCategory category, DefinitionBaseSO definition, BodyDefinitionSO forBody)
        {
            var colorPalettes = category == ColorCategory.None ?
                GetActivePalettesForDefinition(definition, forBody) :
                GetActivePalettesForCategory(category, forBody);

            var paletteList = new List<Palette>();
            foreach (var colorPalette in colorPalettes)
            {
                var colorList = new Palette();
                foreach (var color in colorPalette.InlineColors)
                    colorList.Colors.Add(color);
                colorList.IsCustomPalette = colorPalette.IsCustomPalette;

                paletteList.Add(colorList);
            }

            return paletteList;
        }

        public List<ColorPaletteSO> GetActivePalettesForDefinition(DefinitionBaseSO definition, BodyDefinitionSO forBody = null)
        {
            return _colorPalettesSO.Where(p => p.IsActive && p.ApplicableDefinitions.Contains(definition) && (p.ExcludeFromBody == null || p.ExcludeFromBody.Contains(forBody) == false)).ToList();
        }

        public List<ColorPaletteSO> GetActivePalettesForCategory(ColorCategory category, BodyDefinitionSO forBody = null)
        {
            // Can be called (via RecipeSerializer's skin-color snapping) while CacheDefinitions()
            // is still on the stack loading the palette library itself — the library that call is
            // building isn't assigned to _colorPalettesSO until LoadLibrary() returns, so treat
            // "not loaded yet" as "no active palettes" rather than throwing on a null source.
            if (_colorPalettesSO == null) return new List<ColorPaletteSO>();
            return _colorPalettesSO.Where(p => p.IsActive && p.ApplicableCategories.Contains(category) && (p.ExcludeFromBody == null || p.ExcludeFromBody.Contains(forBody) == false)).ToList();
        }

        // Guarantees the returned color (and, critically, the Textures/TextureIds it carries —
        // e.g. the base/freckles skin overlay) only ever comes from a palette swatch that is
        // actually active for `forBody`. A color whose RGB happens to coincide with a swatch from
        // an excluded palette (e.g. a Female skin tone matching a Male one by value) must NOT be
        // treated as compatible, since its Textures still belong to the wrong body. When nothing in
        // the body-compatible set is an exact match, forcibly snaps to the closest one by distance.
        public InlineColorData SnapColorToBodyCompatiblePalette(ColorCategory category, InlineColorData color, BodyDefinitionSO forBody)
        {
            if (color == null) return color;

            var palettes = GetActivePalettesForCategory(category, forBody);

            InlineColorData closest = null;
            float closestSqrDistance = float.MaxValue;

            foreach (var palette in palettes)
                foreach (var candidate in palette.InlineColors)
                {
                    if (candidate.Color == color.Color && TextureIdsEqual(candidate.TextureIds, color.TextureIds))
                        return color; // already an exact match sourced from a body-compatible palette.

                    float sqrDistance = ColorSqrDistance(candidate.Color, color.Color);
                    if (sqrDistance < closestSqrDistance)
                    {
                        closestSqrDistance = sqrDistance;
                        closest = candidate;
                    }
                }

            // No body-compatible candidates at all (e.g. category unused for this body) — keep as-is.
            return closest != null ? closest.Copy() : color;
        }

        private static bool TextureIdsEqual(List<string> a, List<string> b)
        {
            if (a == null || b == null) return a == b;
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        private static float ColorSqrDistance(Color a, Color b)
        {
            float dr = a.r - b.r, dg = a.g - b.g, db = a.b - b.b, da = a.a - b.a;
            return dr * dr + dg * dg + db * db + da * da;
        }

        public ColorPaletteSO GetMatchingCustomColorPaletteForCategory(ColorCategory category, DefinitionBaseSO definition, Palette pallete)
        {
            if (pallete.IsCustomPalette == false && RecipeManager.Instance.DevMode == false) return null;

            // Finding equal custom palette
            var colorPalettesOfCategory = GetActivePalettesForCategory(category);
            if (category == ColorCategory.None)
                colorPalettesOfCategory = GetActivePalettesForDefinition(definition);
            
            foreach (var colorPalette in colorPalettesOfCategory)
            {
                if (colorPalette.IsCustomPalette == false && RecipeManager.Instance.DevMode == false) continue;

                bool isEqual = true;
                for (int i = 0; i < colorPalette.InlineColors.Count && i < pallete.Colors.Count; i++)
                    if (colorPalette.InlineColors[i].Color != pallete.Colors[i].Color)
                        isEqual = false;
                if (isEqual == false) continue;

                return colorPalette;
            }

            return null;
        }

        public ColorPaletteSO SavePalette(ColorCategory category, DefinitionBaseSO definition, Palette palette, bool save = true, bool sessionOnly = false)
        {
            if (Application.isPlaying)
            {
                var runtimePalette = RuntimeColorPaletteStore.SavePalette(category, definition, palette, sessionOnly);

                if (save)
                    RuntimeColorPaletteStore.SaveAll();

                return runtimePalette;
            }

            return null;
        }

        // The paint panel lists swatches from the library, so a loaded recipe's colors need entries
        // there to show and be highlighted. Loading only adds them for this session, though: writing
        // them made every file anyone opened grow the shared list for good (and, in the editor, the
        // package's own library.json). Saving the recipe is what keeps them (SaveRecipeColors).
        public void RegisterMissingRecipeColors(CharacterRecipeSO recipe)
        {
            if (RegisterRecipeColors(recipe, persist: false).Count > 0)
                RuntimeColorPaletteStore.CommitSessionPalettes();
        }

        public void SaveRecipeColors(CharacterRecipeSO recipe)
        {
            var saved = RegisterRecipeColors(recipe, persist: true);
            if (saved.Count > 0)
                RuntimeColorPaletteStore.SaveRecipePalettes(saved);
        }

        private List<ColorPaletteSO> RegisterRecipeColors(CharacterRecipeSO recipe, bool persist)
        {
            var changed = new List<ColorPaletteSO>();
            if (recipe == null || !Application.isPlaying) return changed;

            var body = recipe.BodyDefinitionData;

            foreach (var slotData in recipe.SlotData)
            {
                RegisterSlotOptionColors(slotData.AvailableOptions.SlotOptions, body, persist, changed);
                RegisterSlotOptionColors(slotData.SupportingOptions.SlotOptions, body, persist, changed);
                RegisterCategoryWideColors(slotData, body, persist, changed);
            }

            foreach (var accessoryData in recipe.AccessoryData)
                RegisterSlotOptionColors(accessoryData.AvailableOptions.SlotOptions, body, persist, changed);

            RegisterSkinColors(recipe, persist, changed);
            return changed;
        }

        private void RegisterSlotOptionColors(List<CharacterRecipeSlotData.Options.SlotOption> options, BodyDefinitionSO body, bool persist, List<ColorPaletteSO> changed)
        {
            foreach (var option in options)
            {
                if (option?.Definition == null || option.ColorPresetData == null) continue;

                // Empty/placeholder options (e.g. the "Bald" hair placeholder) have no tint slot at
                // all — nothing to actually tint — but still carry a default white ColorPresetData
                // (see CharacterRecipeSO.Init/AddEmptyOptionToSlot), which would otherwise get
                // registered as a new "Custom_<id>_..." palette every single time one of these loads.
                if (option.Definition.ReferenceTintSlot == null) continue;

                var category = option.Definition.ReferenceTintSlot.BaseCategory;
                foreach (var palette in option.ColorPresetData.GetColorPresetsList())
                    RegisterIfMissing(category, option.Definition, palette, body, persist, changed);
            }
        }

        private void RegisterCategoryWideColors(CharacterRecipeBodySlotData slotData, BodyDefinitionSO body, bool persist, List<ColorPaletteSO> changed)
        {
            if (slotData?.CategoryWideColorData == null) return;

            // An archetype's pool can list Empty alongside real options — pick the first real one
            // to resolve the category from, rather than assuming whichever option sorts first (which
            // could be Empty) represents the whole pool.
            var referenceDefinition = slotData.AvailableOptions?.SlotOptions
                .Select(o => o.Definition)
                .FirstOrDefault(d => d != null && d.HasPrefabTemplate);
            if (referenceDefinition == null) return;

            var category = referenceDefinition.ReferenceTintSlot?.BaseCategory ?? ColorCategory.None;

            foreach (var palette in slotData.CategoryWideColorData.GetColorPresetsList())
                RegisterIfMissing(category, referenceDefinition, palette, body, persist, changed);
        }

        private void RegisterSkinColors(CharacterRecipeSO recipe, bool persist, List<ColorPaletteSO> changed)
        {
            if (recipe.SkinColor?.SkinColors == null) return;

            var seenTypes = new HashSet<ColorCategory>();
            foreach (var skinColor in recipe.SkinColor.SkinColors)
            {
                // Eyebrow is never independently picked — CharacterRecipeSO.SetCategoryWideColorData
                // always derives it as Hair color * BodyDefinitionData.EyebrowColorOffset, so it's a
                // continuously-varying value that will essentially never match a curated palette swatch.
                // Registering it as "missing" every time would just flood the library with noise.
                if (skinColor.Type == ColorCategory.Eyebrow) continue;
                if (!seenTypes.Add(skinColor.Type)) continue;
                foreach (var palette in recipe.SkinColor.GetSkinColorsOfTypeAsPalettes(skinColor.Type))
                    RegisterIfMissing(skinColor.Type, null, palette, recipe.BodyDefinitionData, persist, changed);
            }
        }

        private void RegisterIfMissing(ColorCategory category, DefinitionBaseSO definition, Palette palette, BodyDefinitionSO body, bool persist, List<ColorPaletteSO> changed)
        {
            if (palette == null || palette.Colors == null || palette.Colors.Count == 0) return;
            if (category == ColorCategory.None && definition == null) return;

            // Palette.IsEqual already compares only the overlapping prefix — don't also require
            // exact color-count parity here.
            var matches = (category == ColorCategory.None
                    ? GetActivePalettesForDefinition(definition, body)
                    : GetActivePalettesForCategory(category, body))
                .Where(p => new Palette(p.InlineColors, 1).IsEqual(palette))
                .ToList();

            if (matches.Count == 0)
            {
                changed.Add(SavePalette(category, definition, palette, save: false, sessionOnly: !persist));
                return;
            }

            if (persist)
            {
                var saved = matches.FirstOrDefault(p => !p.IsSessionOnly) ?? matches[0];
                saved.IsSessionOnly = false;
                changed.Add(saved);
            }
        }

        private static string GeneratePaletteHash(Palette palette)
        {
            var sb = new StringBuilder();

            foreach (var c in palette.Colors)
            {
                // quantize slightly to avoid float noise issues
                sb.Append(Mathf.RoundToInt(c.Color.r * 255)).Append("-");
                sb.Append(Mathf.RoundToInt(c.Color.g * 255)).Append("-");
                sb.Append(Mathf.RoundToInt(c.Color.b * 255)).Append("|");
            }

            using var sha1 = SHA1.Create();
            byte[] hashBytes = sha1.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));

            // shorten hash for filenames
            var result = new StringBuilder(8);
            for (int i = 0; i < 4; i++)
                result.Append(hashBytes[i].ToString("X2"));

            return result.ToString();
        }

        public void DeletePalette(ColorPaletteSO palette, bool save = true)
        {
            if (palette == null) return;

            _colorPalettesSO.Remove(palette);
            RuntimeColorPaletteStore.DeletePalette(palette);
            if (save)
                RuntimeColorPaletteStore.SaveAll();
        }

        public List<List<InlineColorData>> GetColorListFromPaletteSo(List<ColorPaletteSO> paletteSo, bool separatePaletteColors = false)
        {
            var result = new List<List<InlineColorData>>();
            foreach (var colorPalette in paletteSo)
            {
                var colorList = new List<InlineColorData>();
                foreach (var color in colorPalette.InlineColors)
                    colorList.Add(new InlineColorData() { Color = color.Color });

                if (separatePaletteColors)
                {
                    foreach (var item in colorList)
                    {
                        var temp = new List<InlineColorData>();
                        temp.Add(item);
                        result.Add(temp);
                    }
                }
                else
                    result.Add(colorList);
            }

            return result;
        }


        /// <summary>Returns all cached BodyCollectionSO assets.</summary>
        public List<BodyCollectionSO> GetAllBodyPalettes()
        {
            return _bodyCollectionsSO;
        }

        /// <summary>Returns all cached FaceCollectionSO assets.</summary>
        public List<FaceCollectionSO> GetAllFacePalettes()
        {
            return _faceCollectionsSO;
        }

        /// <summary>Returns all cached ClothingCollectionSO assets.</summary>
        public List<ClothingCollectionSO> GetAllClothingPalettes()
        {
            return _clothingCollectionsSO;
        }

        /// <summary>Returns all cached ArchetypeSO assets.</summary>
        public List<ArchetypeSO> GetAllArchetypes()
        {
            return _archetypesSO;
        }

        public void RefreshColorPalettes()
        {
            var library = RuntimeColorPaletteStore.LoadLibrary();
            _colorPalettesSO = library.Palettes;
            RuntimeColorPaletteStore.SetRegistry(_colorPalettesSO);
        }

        /// <summary>Refreshes the cached archetype-related SOs from the root SO.</summary>
        public void RefreshArchetypes()
        {
            var rootSO = Resources.Load<ArchetypeGeneratorRootSO>("ArchetypeGeneratorRoot");
            _bodyCollectionsSO = rootSO.GetBodyCollections();
            _faceCollectionsSO = rootSO.GetFaceCollections();
            _clothingCollectionsSO = rootSO.GetClothingCollections();
            _archetypesSO = rootSO.GetArchetypes();
        }

        public ColorPresetSO GetColorPresetWithColor(Color color)
        {
            return _colorPresetsSO.Where(c => c.Color == color).FirstOrDefault();
        }

        public HairDefinitionSO GetTopLevelHair(HairDefinitionSO hairSO)
        {
            //will take the passed in hair and check if there is an adaption and return it. If not, return the passed in hair
            if (hairSO.HatAdaptionDefinition != null) return hairSO;

            if (hairSO.ExposeInGenerator) return hairSO;

            var parentHair = _hairDefinitionsSO.FirstOrDefault(h => h.HatAdaptionDefinition == hairSO);
            return parentHair == null ? hairSO : parentHair;
        }

        public List<CharacterRecipeSO> GetBaseCharacterForScreenshots() => _baseCharacterForScreenshots = Live(_baseCharacterForScreenshots, () => DeserializeRecipeList(_rootSO._baseCharacterForScreenshots));
        public List<CharacterRecipeSO> GetDefaultCharacters() => _defaultCharacters = Live(_defaultCharacters, () => DeserializeRecipeList(_rootSO._defaultCharacters));
        public List<CharacterRecipeSO> GetDefaultArchetypes() => _defaultArchetypes = Live(_defaultArchetypes, () => DeserializeRecipeList(_rootSO._defaultArchetypes));
        public List<CharacterRecipeSO> GetStartingArchetypes() => _startingArchetypes = Live(_startingArchetypes, () => DeserializeRecipeList(_rootSO._startingArchetypes));
        public List<BlendShapeListSO> GetBaseFaceArchetypes() => _baseFaceArchetypes = Live(_baseFaceArchetypes, () => DeserializeBlendShapeList(_rootSO._baseFaceArchetypes));

        // These lists hold objects made from JSON that nothing else references, so the editor unloads
        // them when it opens a scene. Handing out the destroyed objects made the next catalog compile
        // fail (RecipeSamplingCompiler reads the default archetypes); read the list again instead.
        private static List<T> Live<T>(List<T> cached, Func<List<T>> load) where T : UnityEngine.Object =>
            cached != null && !cached.Exists(item => item == null) ? cached : load();
        public CharacterRecipeSO GetFirstDefaultArchetypesForBodyType(BodyDefinitionSO body) => GetDefaultArchetypes().Find((a) => a.BodyDefinitionData == body);
        public CharacterRecipeSO GetFirstStartingArchetypeForBodyType(BodyDefinitionSO body) => GetStartingArchetypes().Find((a) => a.BodyDefinitionData == body);
        #endregion

        #region Private Members

        public void CacheDefinitions()
        {
            var rootSO = Resources.Load<ArchetypeGeneratorRootSO>("ArchetypeGeneratorRoot");
            if (rootSO == null)
            {
                Debug.LogError("ArchetypeGeneratorRootSO not found in Resources. Make sure 'ArchetypeGeneratorRoot.asset' is placed inside a Resources folder.");
                return;
            }

            _rootSO = rootSO;

            _baseDefinitionsSO      = rootSO.GetBaseDefinitions();
            _bodyDefinitionsSO      = rootSO.GetBodyDefinitions();
            _topDefinitionsSO       = rootSO.GetTopDefinitions();
            _bottomDefinitionsSO    = rootSO.GetBottomDefinitions();
            _topBottomDefinitionsSO = rootSO.GetTopBottomDefinitions();
            _hairDefinitionsSO      = rootSO.GetHairDefinitions();
            _facialHairDefinitionsSO = rootSO.GetFacialHairDefinitions();
            _accessoryDefinitionsSO = rootSO.GetAccessoryDefinitions();
            _feetDefinitionsSO      = rootSO.GetFeetDefinitions();
            _handsDefinitionsSO     = rootSO.GetHandsDefinitions();
            _colorPresetsSO         = new List<ColorPresetSO>(rootSO.GetCachedColorPresets());
            var paletteLibrary = RuntimeColorPaletteStore.LoadLibrary();
            _colorPalettesSO = paletteLibrary.Palettes;
            RuntimeColorPaletteStore.SetRegistry(_colorPalettesSO);
            _bodyCollectionsSO      = rootSO.GetBodyCollections();
            _faceCollectionsSO      = rootSO.GetFaceCollections();
            _clothingCollectionsSO  = rootSO.GetClothingCollections();
            _archetypesSO           = rootSO.GetArchetypes();
            _blendShapeListSO       = rootSO.GetBlendShapeLists();

            // _baseCharacterForScreenshots / _defaultCharacters / _defaultArchetypes / _startingArchetypes /
            // _baseFaceArchetypes are deliberately NOT deserialized here: doing so calls RecipeSerializer.FromJson,
            // which resolves body/slot definitions via DefinitionResolver. Since DefinitionResolver.Rebuild()
            // triggers this very method (via DefinitionsManager.Instance) before its own definition
            // dictionary is populated, deserializing here would recurse into a resolver that's still
            // empty. Resetting to null instead defers deserialization to their Get* accessors below
            // (lazy, on first use), by which point DefinitionResolver has finished building, while still
            // forcing a refresh next time those accessors are called after a CacheDefinitions() re-run.
            _baseCharacterForScreenshots = null;
            _defaultCharacters = null;
            _defaultArchetypes = null;
            _startingArchetypes = null;
            _baseFaceArchetypes = null;
        }

        private static List<CharacterRecipeSO> DeserializeRecipeList(List<TextAsset> assets)
        {
            var result = new List<CharacterRecipeSO>();
            if (assets == null) return result;
            foreach (var ta in assets)
            {
                if (ta == null) continue;
                var recipe = RecipeSerializer.FromJson(ta.text);
                if (recipe != null)
                {
                    recipe.name = ta.name;
                    result.Add(recipe);
                }
                else
                    Debug.LogWarning($"[DefinitionsManager] Failed to deserialize default recipe from TextAsset '{ta.name}'.");
            }
            return result;
        }

        private static List<BlendShapeListSO> DeserializeBlendShapeList(List<TextAsset> assets)
        {
            var result = new List<BlendShapeListSO>();
            if (assets == null) return result;
            foreach (var ta in assets)
            {
                if (ta == null) continue;
                var preset = RuntimeBlendShapePresetStore.FromJson(ta.text);
                if (preset != null)
                    result.Add(preset);
                else
                    Debug.LogWarning($"[DefinitionsManager] Failed to deserialize face archetype from TextAsset '{ta.name}'.");
            }
            return result;
        }

        #endregion
    }
}
