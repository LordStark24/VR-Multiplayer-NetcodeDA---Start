using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace QFS
{
    internal static class RuntimeColorPaletteStore
    {
        private static List<ColorPaletteSO> _registry;
        private static bool _dirty;
        private static PalettePersistenceDriver _driver;
        private static int _registryVersion;
        private static int _snapshotVersion = -1;
        private static List<RuntimeColorPaletteDto> _snapshot;
        // Undo can reuse an id for different colors; saved recipes need immutable palette values.
        private static readonly Dictionary<string, RuntimeColorPaletteDto> _savedPalettes = new(StringComparer.Ordinal);
        // Library files that exist but could not be read: the registry lacks their palettes, so they are never written over.
        private static readonly HashSet<string> _unreadable = new(StringComparer.Ordinal);

        // What went wrong with the colour files, for the creator to show (UISaveButtonHandler); null when all is well.
        internal static string Problem;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnPlaySessionStart()
        {
            _registry = null;
            _dirty = false;
            _snapshot = null;
            _snapshotVersion = -1;
            _savedPalettes.Clear();
            _unreadable.Clear();
            Problem = null;
            OnPaletteLibraryChanged = null;
            OnPaletteLibraryRestored = null;
        }

        public static void Flush()
        {
            if (!_dirty || _registry == null) return;
            _dirty = false;
            try
            {
                WriteRegistryToDisk();
            }
            catch (Exception e) when (e is UnauthorizedAccessException || e is IOException)
            {
                // The colours stay in the session; the next save writes them all again.
                Debug.LogError($"[RuntimeColorPaletteStore] Your own colors could not be saved: {e.Message}");
                Problem = $"Your own colors could not be saved. Unlock this file, then save again: {ShownPath(GetLibraryPath())}";
            }
        }

        private static void MarkDirty()
        {
            if (Application.isPlaying)
            {
                _dirty = true;
                EnsureDriver();
            }
            else
            {
                WriteRegistryToDisk();
            }
        }

        private static void EnsureDriver()
        {
            if (_driver != null) return;
            var go = new GameObject(nameof(PalettePersistenceDriver));
            _driver = go.AddComponent<PalettePersistenceDriver>();
            UnityEngine.Object.DontDestroyOnLoad(go);
        }

        // The library is two files (in the editor in the package's Resources/ColorPalettes, in a build bundled from there):
        // StockLibrary.json, the package's own palettes, which every update replaces; and library.json, the palettes the
        // user added (custom palettes, made by saving characters with colours not in the library), which the package
        // never contains, so no update touches it. Up to 1.3.0 the package shipped both kinds in library.json and every
        // update replaced the user's colours with the stock list; such a file now stays where it is and is read as the
        // user's own: its custom palettes are kept, its copies of the stock list are left out (Merge).
        // Read-only fields, not constants: the store's tests save and restore every writable static field by reflection.
        internal static readonly string StockLibraryName = "StockLibrary";
        internal static readonly string OwnLibraryName = "library";

        private static void WriteRegistryToDisk()
        {
            var all = new ColorPaletteLibraryDto();
            var stock = new ColorPaletteLibraryDto();
            var own = new ColorPaletteLibraryDto();
            foreach (var palette in _registry)
                if (!palette.IsSessionOnly)
                {
                    var dto = ToDto(palette);
                    all.Palettes.Add(dto);
                    (palette.IsCustomPalette ? own : stock).Palettes.Add(dto);
                }
            bool written;
#if UNITY_EDITOR
            // Without the stock file (see ReadLibrary) the whole library stays in library.json, as before it existed.
            if (!File.Exists(GetStockLibraryPath())) written = WriteLibrary(GetLibraryPath(), all, true);
            else
            {
                written = WriteLibrary(GetStockLibraryPath(), stock, true);
                written |= WriteLibrary(GetLibraryPath(), own, false);
            }
#else
            // A build reads its palettes fresh from the bundled files every time (ReadLibrary): only the user's own are kept.
            written = WriteLibrary(GetLibraryPath(), own, false);
#endif
            if (written) AfterWrite();
        }

        /// <summary>
        /// Must be called after the full palette list is built in DefinitionsManager so that
        /// every subsequent save writes the complete library snapshot.
        /// </summary>
        public static void SetRegistry(List<ColorPaletteSO> registry)
        {
            _registry = registry;
            _registryVersion++;
            _savedPalettes.Clear();
        }

        public static ColorPaletteSO SavePalette(ColorCategory category, DefinitionBaseSO definition, Palette palette, bool sessionOnly = false)
        {
            var so = ToSO(ToDto(category, definition, palette));
            so.IsSessionOnly = sessionOnly;
            _registry?.Add(so);
            _registryVersion++;
            return so;
        }

        public static bool UpdatePalette(ColorPaletteSO palette)
        {
            if (palette == null) return false;
            palette.IsSessionOnly = false;
            SaveAll();
            return true;
        }

        // Undo captures the registry on every recipe edit; rebuilding the DTO list each time costs
        // milliseconds per click. Snapshots are immutable once taken, so unchanged registry
        // versions share one list.
        public static List<RuntimeColorPaletteDto> SnapshotRegistry()
        {
            if (_snapshot != null && _snapshotVersion == _registryVersion) return _snapshot;
            var snap = new List<RuntimeColorPaletteDto>();
            if (_registry != null)
                foreach (var p in _registry)
                    snap.Add(ToDto(p));
            _snapshot = snap;
            _snapshotVersion = _registryVersion;
            return snap;
        }

        public static void RestoreRegistry(List<RuntimeColorPaletteDto> snap)
        {
            if (_registry == null) return;
            // Undo/redo rewinds the palette list, but a recipe save isn't part of the history: the saved
            // file still uses its colors, so they stay listed and permanent whatever the snapshot holds.
            _registry.Clear();
            if (snap != null)
                foreach (var dto in snap)
                    _registry.Add(ToSO(dto));
            if (_savedPalettes.Count > 0)
            {
                var restored = new Dictionary<string, ColorPaletteSO>(StringComparer.Ordinal);
                foreach (var palette in _registry)
                    restored[Json.Serialize(ToDto(palette, includeId: false))] = palette;
                foreach (var saved in _savedPalettes)
                {
                    if (restored.TryGetValue(saved.Key, out var palette))
                        palette.IsSessionOnly = false;
                    else
                        _registry.Add(ToSO(saved.Value));
                }
            }
            AssignMissingIds();
            _registryVersion++;
            MarkDirty();
            OnPaletteLibraryRestored?.Invoke();
        }

        public static event Action OnPaletteLibraryChanged;
        public static event Action OnPaletteLibraryRestored;

        public static bool DeletePalette(ColorPaletteSO palette)
        {
            if (palette == null) return false;
            _registry?.Remove(palette);
            _savedPalettes.Remove(Json.Serialize(ToDto(palette, includeId: false)));
            _registryVersion++;
            return true;
        }

        /// <summary>
        /// Deserializes the JSON library and returns it as a runtime ColorPaletteLibrarySO.
        /// Call this once on startup; pass the resulting Palettes list to SetRegistry.
        /// </summary>
        public static ColorPaletteLibrarySO LoadLibrary()
        {
            var library = new ColorPaletteLibrarySO();
            foreach (var dto in ReadLibrary().Palettes)
                library.Palettes.Add(ToSO(dto));
            return library;
        }

        /// <summary>
        /// Replaces the registry with the given library's palettes and writes the full JSON snapshot.
        /// </summary>
        public static void SaveLibrary(ColorPaletteLibrarySO library)
        {
            SetRegistry(library.Palettes);
            SaveAll();
        }

        public static List<ColorPaletteSO> GetPalettes()
        {
            var result = new List<ColorPaletteSO>();
            foreach (var dto in ReadLibrary().Palettes)
                result.Add(ToSO(dto));
            return result;
        }

        public static ColorPaletteSO GetPaletteById(int id)
        {
            if (id < 0 || _registry == null) return null;
            return _registry.Find(p => p.Id == id);
        }

        public static void SaveAll() => Commit(write: true);

        // For palettes added for this session only (a recipe was loaded): they get ids and listeners
        // (undo history, paint panel) hear about them as with SaveAll, but there is nothing to write.
        public static void CommitSessionPalettes() => Commit(write: false);

        public static void SaveRecipePalettes(List<ColorPaletteSO> palettes)
        {
            if (_registry == null) return;
            foreach (var palette in palettes)
            {
                palette.IsSessionOnly = false;
                var saved = ToDto(palette, includeId: false);
                _savedPalettes[Json.Serialize(saved)] = saved;
            }
            SaveAll();
        }

        private static void Commit(bool write)
        {
            if (_registry == null) return;

            AssignMissingIds();
            _registryVersion++;
            if (write)
                MarkDirty();
            OnPaletteLibraryChanged?.Invoke();
        }

        private static void AssignMissingIds()
        {
            int nextId = 0;
            foreach (var p in _registry)
                if (p.Id >= 0 && p.Id >= nextId)
                    nextId = p.Id + 1;
            foreach (var p in _registry)
                if (p.Id < 0)
                    p.Id = nextId++;
        }

        // Palette → DTO from a Palette struct (used when creating a brand-new custom entry)
        private static RuntimeColorPaletteDto ToDto(ColorCategory category, DefinitionBaseSO definition, Palette palette)
        {
            var dto = new RuntimeColorPaletteDto
            {
                Name = GetName(category, definition, palette),
                IsCustomPalette = true
            };
            if (category != ColorCategory.None)
                dto.ApplicableCategories.Add(category);
            else if (definition != null)
                dto.ApplicableDefinitionIds.Add(definition.Id);
            foreach (var color in palette.Colors)
                dto.Colors.Add(ToColorDto(color));
            return dto;
        }

        // ColorPaletteSO → DTO (used when snapshotting the full registry)
        private static RuntimeColorPaletteDto ToDto(ColorPaletteSO palette, bool includeId = true)
        {
            var dto = new RuntimeColorPaletteDto
            {
                Id = includeId ? palette.Id : -1,
                Name = palette.PaletteName,
                Archetype = palette.Archetype,
                IsActive = palette.IsActive,
                UseWeights = palette.UseWeights,
                UseUsageLimits = palette.UseUsageLimits,
                IsCustomPalette = palette.IsCustomPalette,
                IsSessionOnly = palette.IsSessionOnly
            };

            if (palette.ApplicableCategories != null)
                dto.ApplicableCategories.AddRange(palette.ApplicableCategories);

            if (palette.ApplicableDefinitions != null)
                foreach (var def in palette.ApplicableDefinitions)
                    if (!string.IsNullOrEmpty(def?.Id))
                        dto.ApplicableDefinitionIds.Add(def.Id);

            if (palette.ExcludeFromBody != null)
                foreach (var body in palette.ExcludeFromBody)
                    if (!string.IsNullOrEmpty(body?.Id))
                        dto.ExcludeFromBodyIds.Add(body.Id);

            foreach (var color in palette.InlineColors)
                dto.Colors.Add(ToColorDto(color));
            return dto;
        }

        private static ColorPaletteSO ToSO(RuntimeColorPaletteDto dto)
        {
            var palette = new ColorPaletteSO();
            palette.Id = dto.Id;
            palette.PaletteName = dto.Name;
            palette.Archetype = dto.Archetype;
            palette.IsActive = dto.IsActive;
            palette.UseWeights = dto.UseWeights;
            palette.UseUsageLimits = dto.UseUsageLimits;
            palette.IsCustomPalette = dto.IsCustomPalette;
            palette.IsSessionOnly = dto.IsSessionOnly;
            palette.ApplicableCategories.Clear();
            palette.ApplicableDefinitions.Clear();

            if (dto.ApplicableCategories?.Count > 0)
                palette.ApplicableCategories.AddRange(dto.ApplicableCategories);

            if (dto.ApplicableDefinitionIds?.Count > 0)
                foreach (var defId in dto.ApplicableDefinitionIds)
                    if (DefinitionResolver.TryResolveDefinition(defId, out var def))
                        palette.ApplicableDefinitions.Add(def);

            if (dto.ExcludeFromBodyIds?.Count > 0)
            {
                palette.ExcludeFromBody = new();
                foreach (var bodyId in dto.ExcludeFromBodyIds)
                    if (DefinitionResolver.TryResolveDefinition(bodyId, out var def) && def is BodyDefinitionSO bodyDef)
                        palette.ExcludeFromBody.Add(bodyDef);
            }

            // Fallback: read old single-value JSON fields written before this change
            if (palette.ApplicableCategories.Count == 0 && palette.ApplicableDefinitions.Count == 0)
            {
                if (dto.Category != ColorCategory.None)
                    palette.ApplicableCategories.Add(dto.Category);
                else if (!string.IsNullOrEmpty(dto.DefinitionId))
                {
                    var def = DefinitionResolver.ResolveDefinition(dto.DefinitionId, dto.Name);
                    if (def != null) palette.ApplicableDefinitions.Add(def);
                }
            }

            foreach (var color in dto.Colors)
                palette.InlineColors.Add(FromColorDto(color));

            return palette;
        }

        private static ColorDto ToColorDto(InlineColorData color) => ColorDtoMapping.ToDto(color);

        private static InlineColorData FromColorDto(ColorDto dto) => ColorDtoMapping.FromDto(dto);

        private static ColorPaletteLibraryDto ReadLibrary()
        {
#if !UNITY_EDITOR
            // Always take the palettes fresh from the copies bundled in THIS build, rather than only
            // seeding persistentDataPath once: otherwise a stale copy from a previous build/run sticks
            // around forever and palette edits shipped in a later build would never reach the player.
            // The user's own palettes (bundled from the editor's library.json, and those saved in this
            // player) are merged in on top.
            var stock = ReadBundledLibrary(StockLibraryName);
            var own = ReadBundledLibrary(OwnLibraryName);
            if (stock.Palettes.Count == 0)
            {
                // A build of a package from before the stock file: its library.json is the stock list.
                if (own.Palettes.Count == 0) Debug.LogWarning("[RuntimeColorPaletteStore] No bundled library found in Resources/ColorPalettes.");
                stock = own;
                own = new ColorPaletteLibraryDto();
            }
            return Merge(stock, own, ReadLibraryFile(GetLibraryPath()));
#else
            // A project without the stock file (the package from before it, or an import that left it out): library.json
            // is the whole library, read and written as then.
            var stock = ReadLibraryFile(GetStockLibraryPath());
            return stock.Palettes.Count == 0 ? ReadLibraryFile(GetLibraryPath()) : Merge(stock, ReadLibraryFile(GetLibraryPath()));
#endif
        }

        /// <summary>
        /// The stock palettes as they are, then every custom palette of the user's libraries that is not listed yet. A
        /// custom palette with the same colours and use as one already listed is left out, whatever its name and id (a
        /// colour saved twice, a build's saved copy of a bundled one, a colour a later update made stock). Non-custom
        /// palettes in the user's libraries are left out too: they are copies of an older stock list (a library.json
        /// from 1.3.0 holds the whole 1.3.0 list). Custom palettes keep their id unless the stock list has it (an
        /// update added palettes), then they get the next free one.
        /// </summary>
        internal static ColorPaletteLibraryDto Merge(ColorPaletteLibraryDto stock, params ColorPaletteLibraryDto[] own)
        {
            var result = new ColorPaletteLibraryDto();
            var listed = new HashSet<string>(StringComparer.Ordinal);
            var ids = new HashSet<int>();
            foreach (var palette in stock?.Palettes ?? new List<RuntimeColorPaletteDto>())
            {
                if (palette == null) continue;
                result.Palettes.Add(palette);
                listed.Add(ContentKey(palette));
                if (palette.Id >= 0) ids.Add(palette.Id);
            }
            var added = new List<RuntimeColorPaletteDto>();
            foreach (var library in own)
                foreach (var palette in library?.Palettes ?? new List<RuntimeColorPaletteDto>())
                    if (palette != null && palette.IsCustomPalette && listed.Add(ContentKey(palette)))
                        added.Add(palette);
            var renumber = new List<RuntimeColorPaletteDto>();
            foreach (var palette in added)
                if (palette.Id < 0 || !ids.Add(palette.Id)) renumber.Add(palette);
            int nextId = 0;
            foreach (int id in ids) if (id >= nextId) nextId = id + 1;
            foreach (var palette in renumber) palette.Id = nextId++;
            result.Palettes.AddRange(added);
            return result;
        }

        // What a palette is, without its name, id and custom flag.
        private static string ContentKey(RuntimeColorPaletteDto palette) => Json.Serialize(new RuntimeColorPaletteDto
        {
            Archetype = palette.Archetype, ApplicableCategories = palette.ApplicableCategories, ApplicableDefinitionIds = palette.ApplicableDefinitionIds,
            ExcludeFromBodyIds = palette.ExcludeFromBodyIds, IsActive = palette.IsActive, UseWeights = palette.UseWeights,
            UseUsageLimits = palette.UseUsageLimits, Colors = palette.Colors, Category = palette.Category, DefinitionId = palette.DefinitionId
        });

        private static ColorPaletteLibraryDto ReadLibraryFile(string path)
        {
            if (!File.Exists(path)) return new ColorPaletteLibraryDto();

            try
            {
                var library = Json.Deserialize<ColorPaletteLibraryDto>(File.ReadAllText(path))
                              ?? new ColorPaletteLibraryDto();
                _unreadable.Remove(path);
                return library;
            }
            catch (Exception e) when (e is JsonException || e is IOException)
            {
                Debug.LogError($"[RuntimeColorPaletteStore] Failed to read library '{path}': {e.Message}");
                if (_unreadable.Add(path))
                    Problem = path == GetLibraryPath()
                        ? $"Your own colors could not be loaded. This file is damaged: {ShownPath(path)}. Restore it from a backup and start again. If you save new colors first, the damaged file is kept next to it as a .bak file."
                        : $"The color list could not be loaded. This file is damaged: {ShownPath(path)}. Import it from the package again.";
                return new ColorPaletteLibraryDto();
            }
        }

        private static string ShownPath(string path)
        {
#if UNITY_EDITOR
            return "Resources/ColorPalettes/" + Path.GetFileName(path);
#else
            return path;
#endif
        }

#if !UNITY_EDITOR
        // Loads one library bundled inside this build (Resources/ColorPalettes/<name>.json); empty when there is none.
        private static ColorPaletteLibraryDto ReadBundledLibrary(string name)
        {
            var asset = Resources.Load<TextAsset>("ColorPalettes/" + name);
            if (asset == null) return new ColorPaletteLibraryDto();

            try
            {
                return Json.Deserialize<ColorPaletteLibraryDto>(asset.text) ?? new ColorPaletteLibraryDto();
            }
            catch (JsonException e)
            {
                Debug.LogError($"[RuntimeColorPaletteStore] Failed to parse bundled library '{name}': {e.Message}");
                return new ColorPaletteLibraryDto();
            }
        }
#endif

        // Writes one library file; false when it was left alone. Leave an unchanged file alone: in the
        // editor it is part of the package, and rewriting it dirties the working copy and queues a
        // character catalog recompile. Json writes "\n" line breaks; a Windows checkout may hold "\r\n".
        // createEmpty false: a library with no palettes makes no new file.
        private static bool WriteLibrary(string path, ColorPaletteLibraryDto library, bool createEmpty)
        {
            if (_unreadable.Contains(path) && File.Exists(path))
            {
                // Read again: a file that was only locked for a moment brings its palettes back. A damaged one is kept
                // aside before the user's palettes of this session go to a new file; the stock list is left as it is.
                bool isOwn = path == GetLibraryPath();
                var found = ReadLibraryFile(path);
                if (!isOwn) return false;
                if (!_unreadable.Contains(path))
                    library = Merge(library, found);
                else if (library.Palettes.Count == 0)
                    return false;
                else
                {
                    var aside = Path.Combine(GetDirectory(), OwnLibraryName + "-damaged-"
                        + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + ".json.bak");
                    File.Copy(path, aside, true);
                    _unreadable.Remove(path);
                    Debug.LogWarning($"[RuntimeColorPaletteStore] The damaged color file is kept as '{aside}'.");
                }
            }

            bool exists = File.Exists(path);
            if (!exists && !createEmpty && library.Palettes.Count == 0) return false;
            var json = Json.Serialize(library);
            if (exists && File.ReadAllText(path).Replace("\r", "") == json)
                return false;

            PersistenceIO.WriteAtomic(path, json);
            return true;
        }

        private static void AfterWrite()
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
                UnityEditor.AssetDatabase.Refresh();
            else
            {
                UnityEditor.EditorApplication.playModeStateChanged -= ImportAfterPlay;
                UnityEditor.EditorApplication.playModeStateChanged += ImportAfterPlay;
            }
#endif
            WebGLFilesystem.Sync();
        }

#if UNITY_EDITOR
        // The character catalog compiles from these files. A save during play (the designer's custom
        // palettes) left unimported surfaced only at the next build, whose catalog gate then recompiled
        // after automatic Magica preparation had already finished, failing the build.
        private static void ImportAfterPlay(UnityEditor.PlayModeStateChange state)
        {
            if (state != UnityEditor.PlayModeStateChange.EnteredEditMode) return;
            UnityEditor.EditorApplication.playModeStateChanged -= ImportAfterPlay;
            UnityEditor.AssetDatabase.Refresh();
        }
#endif

        private static string GetLibraryPath() => Path.Combine(GetDirectory(), OwnLibraryName + ".json");
#if UNITY_EDITOR
        private static string GetStockLibraryPath() => Path.Combine(GetDirectory(), StockLibraryName + ".json");
#endif

        private static string GetDirectory()
        {
#if UNITY_EDITOR
            // The package's own library, wherever the buyer put the package folder: at a fixed path a
            // renamed package read no palettes at all, and its saves wrote a second library outside it.
            return PackagePaths.FullPath("Resources", "ColorPalettes");
#else
            return Path.Combine(Application.persistentDataPath, "ColorPalettes");
#endif
        }

        private static string GetName(ColorCategory category, DefinitionBaseSO definition, Palette palette)
        {
            var prefix = category == ColorCategory.None
                ? definition != null ? definition.Id : "definition"
                : category.ToString();
            return $"Custom_{prefix}_{GetHash(palette)}";
        }

        private static string GetHash(Palette palette)
        {
            unchecked
            {
                int hash = 17;
                foreach (var color in palette.Colors)
                {
                    var value = color.Color;
                    hash = hash * 31 + Mathf.RoundToInt(value.r * 255f);
                    hash = hash * 31 + Mathf.RoundToInt(value.g * 255f);
                    hash = hash * 31 + Mathf.RoundToInt(value.b * 255f);
                    hash = hash * 31 + Mathf.RoundToInt(value.a * 255f);
                }
                return ((uint)hash).ToString("X8");
            }
        }
    }

    internal class ColorPaletteLibraryDto
    {
        public List<RuntimeColorPaletteDto> Palettes = new();
    }

    internal class RuntimeColorPaletteDto
    {
        public int Id = -1;
        public string Name;
        public PaletteArchetype Archetype;
        public List<ColorCategory> ApplicableCategories = new();
        public List<string> ApplicableDefinitionIds = new();
        public List<string> ExcludeFromBodyIds = new();
        public bool IsActive = true;
        public bool UseWeights = true;
        public bool UseUsageLimits;
        public bool IsCustomPalette;
        // Not public, so Json never writes it to a library file; undo snapshots still carry it.
        internal bool IsSessionOnly;
        public List<ColorDto> Colors = new();
        // Legacy fields — kept so old library.json files can still be read
        public ColorCategory Category;
        public string DefinitionId;
    }
}
