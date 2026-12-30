using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace QFS
{
    internal static class RuntimeBlendShapePresetStore
    {
        private const string FileExtension = ".json";
        private const string ResourcesFolder = "BlendShapePresets";
        private static readonly object CacheLock = new();
        private static readonly Dictionary<(Slots Slot, bool IsArchetype), List<RuntimeBlendShapePresetDto>> Cache = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache()
        {
            lock (CacheLock) Cache.Clear();
        }

        public static BlendShapeListSO FromJson(string json)
        {
            try
            {
                var dto = Json.Deserialize<RuntimeBlendShapePresetDto>(json);
                if (dto == null) return null;
                var preset = ScriptableObject.CreateInstance<BlendShapeListSO>();
                preset.name = dto.Name;
                preset.Slot = dto.Slot;
                preset.IsArchetype = dto.IsArchetype;
                preset.IsCustom = dto.IsCustom;
                preset.EyeColor = EyeColorDtoMapping.FromDto(dto.EyeColor);
                foreach (var blendShape in dto.BlendShapes)
                    preset.BlendShapeData.Add(new BlendShapesData
                    {
                        BlendShapeName = blendShape.Name,
                        BlendShapeWeight = new RangedFloat(blendShape.Min, blendShape.Max)
                    });
                return preset;
            }
            catch (JsonException e)
            {
                Debug.LogError($"[RuntimeBlendShapePresetStore] Failed to deserialize preset: {e.Message}");
                return null;
            }
        }

        // Symmetric with FromJson — serializes an existing preset object back to the same JSON
        // shape, without going through Save's file-path side effects (used by tooling that
        // rewrites preset files in place, e.g. RecipeBlendShapeCapTool).
        public static string ToJson(BlendShapeListSO preset)
        {
            var dto = new RuntimeBlendShapePresetDto
            {
                Name = preset.name,
                Slot = preset.Slot,
                IsArchetype = preset.IsArchetype,
                IsCustom = preset.IsCustom,
                EyeColor = EyeColorDtoMapping.ToDto(preset.EyeColor)
            };

            foreach (var blendShape in preset.BlendShapeData)
                dto.BlendShapes.Add(new BlendShapeDto
                {
                    Name = blendShape.BlendShapeName,
                    Min = blendShape.BlendShapeWeight.Min,
                    Max = blendShape.BlendShapeWeight.Max
                });

            return Json.Serialize(dto);
        }

        public static BlendShapeListSO Save(Slots slotType, CharacterRecipeSO recipe, string presetName)
        {
            var slot = recipe.GetSlot(slotType);
            if (slot == null) return null;

            var dto = ToDto(slot, recipe.IsArchetype, presetName, recipe.EyeColor);
            PersistenceIO.WriteAtomic(GetPath(dto.Slot, dto.IsArchetype, dto.Name), Json.Serialize(dto));
            lock (CacheLock) Cache.Remove((dto.Slot, dto.IsArchetype));
#if UNITY_EDITOR
            UnityEditor.AssetDatabase.Refresh();
#endif
            return ToPreset(dto);
        }

        public static bool Delete(BlendShapeListSO preset)
        {
            if (preset == null) return false;
            var path = GetPath(preset.Slot, preset.IsArchetype, preset.name);
#if UNITY_EDITOR
            if (!File.Exists(path))
                path = GetPersistentPath(preset.Slot, preset.IsArchetype, preset.name);
#endif
            if (!File.Exists(path)) return false;
            File.Delete(path);
            lock (CacheLock) Cache.Remove((preset.Slot, preset.IsArchetype));
#if UNITY_EDITOR
            UnityEditor.AssetDatabase.Refresh();
#else
            WebGLFilesystem.Sync();
#endif
            return true;
        }

        public static List<BlendShapeListSO> GetPresets(Slots slotType, bool isArchetype = true)
        {
            lock (CacheLock)
            {
                var key = (slotType, isArchetype);
                if (!Cache.TryGetValue(key, out var data))
                {
                    data = LoadPresets(slotType, isArchetype);
                    Cache.Add(key, data);
                }
                return data.ConvertAll(ToPreset);
            }
        }

        private static List<RuntimeBlendShapePresetDto> LoadPresets(Slots slotType, bool isArchetype)
        {
            var presets = new List<RuntimeBlendShapePresetDto>();
            var seenNames = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
#if UNITY_EDITOR
            ScanDirectory(GetSaveDirectory(slotType, isArchetype), slotType, presets, seenNames);
            ScanDirectory(GetPersistentDirectory(slotType, isArchetype), slotType, presets, seenNames);
#else
            ScanBundledResources(slotType, isArchetype, presets, seenNames);
            ScanDirectory(GetPersistentDirectory(slotType, isArchetype), slotType, presets, seenNames);
#endif
            return presets;
        }

        private static void ScanDirectory(string directory, Slots slotType, List<RuntimeBlendShapePresetDto> presets, HashSet<string> seenNames)
        {
            if (!Directory.Exists(directory)) return;
            foreach (var path in Directory.GetFiles(directory, "*" + FileExtension))
            {
                var dto = ReadDto(path);
                if (dto == null || dto.Slot != slotType) continue;
                if (!seenNames.Add(Path.GetFileNameWithoutExtension(path))) continue;
                presets.Add(dto);
            }
        }

        private static void ScanBundledResources(Slots slotType, bool isArchetype, List<RuntimeBlendShapePresetDto> presets, HashSet<string> seenNames)
        {
            string resourcesFolder = $"{ResourcesFolder}/{(isArchetype ? "Archetypes" : "Characters")}/{slotType}";

            foreach (var textAsset in Resources.LoadAll<TextAsset>(resourcesFolder))
            {
                var dto = ParseDto(textAsset.text, textAsset.name);
                if (dto == null || dto.Slot != slotType) continue;
                if (!seenNames.Add(textAsset.name)) continue;
                presets.Add(dto);
            }
        }

        private static RuntimeBlendShapePresetDto ToDto(CharacterRecipeBodySlotData slot, bool isArchetype, string presetName, EyeColorPreset eyeColor)
        {
            var dto = new RuntimeBlendShapePresetDto
            {
                Name = RuntimeRecipeStore.SanitizeRecipeName(presetName),
                Slot = slot.Slot,
                IsArchetype = isArchetype,
                IsCustom = true,
                EyeColor = EyeColorDtoMapping.ToDto(eyeColor)
            };

            foreach (var blendShape in slot.BlendShapeData)
                dto.BlendShapes.Add(new BlendShapeDto
                {
                    Name = blendShape.BlendShapeName,
                    Min = blendShape.BlendShapeWeight.Min,
                    Max = blendShape.BlendShapeWeight.Max
                });

            return dto;
        }

        private static BlendShapeListSO ToPreset(RuntimeBlendShapePresetDto dto)
        {
            var preset = ScriptableObject.CreateInstance<BlendShapeListSO>();
            preset.name = dto.Name;
            preset.Slot = dto.Slot;
            preset.IsArchetype = dto.IsArchetype;
            preset.IsCustom = dto.IsCustom;
            preset.EyeColor = EyeColorDtoMapping.FromDto(dto.EyeColor);
            foreach (var blendShape in dto.BlendShapes)
                preset.BlendShapeData.Add(new BlendShapesData
                {
                    BlendShapeName = blendShape.Name,
                    BlendShapeWeight = new RangedFloat(blendShape.Min, blendShape.Max)
                });
            return preset;
        }

        private static RuntimeBlendShapePresetDto ReadDto(string path)
        {
            try
            {
                return ParseDto(File.ReadAllText(path), path);
            }
            catch (IOException e)
            {
                Debug.LogError($"[RuntimeBlendShapePresetStore] Failed to read preset file '{path}': {e.Message}");
                return null;
            }
        }

        private static RuntimeBlendShapePresetDto ParseDto(string json, string contextName)
        {
            try
            {
                return Json.Deserialize<RuntimeBlendShapePresetDto>(json);
            }
            catch (JsonException e)
            {
                Debug.LogError($"[RuntimeBlendShapePresetStore] Failed to parse preset '{contextName}': {e.Message}");
                return null;
            }
        }

        private static string GetPath(Slots slotType, bool isArchetype, string name) =>
            Path.Combine(GetSaveDirectory(slotType, isArchetype), RuntimeRecipeStore.SanitizeRecipeName(name) + FileExtension);

        private static string GetPersistentPath(Slots slotType, bool isArchetype, string name) =>
            Path.Combine(GetPersistentDirectory(slotType, isArchetype), RuntimeRecipeStore.SanitizeRecipeName(name) + FileExtension);

        private static string GetSaveDirectory(Slots slotType, bool isArchetype)
        {
#if UNITY_EDITOR
            return PackagePaths.FullPath("Resources", "BlendShapePresets", isArchetype ? "Archetypes" : "Characters", slotType.ToString());
#else
            return GetPersistentDirectory(slotType, isArchetype);
#endif
        }

        private static string GetPersistentDirectory(Slots slotType, bool isArchetype) =>
            Path.Combine(Application.persistentDataPath, "BlendShapePresets", isArchetype ? "Archetypes" : "Characters", slotType.ToString());
    }

    internal class RuntimeBlendShapePresetDto
    {
        public string Name;
        public Slots Slot;
        public bool IsArchetype;
        public bool IsCustom = true;
        public EyeColorDto EyeColor;
        public List<BlendShapeDto> BlendShapes = new();
    }
}
