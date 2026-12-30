using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS
{
    internal class ColorPresetBuilder : MonoBehaviour
    {
        public DefinitionBaseSO PreviewModel;

        [HideInInspector] public GameObject PreviewInstance;

        [HideInInspector] public Color PreviewColorBase = Color.white;
        [HideInInspector] public float PreviewMetallicBase = 0f;
        [HideInInspector] public float PreviewSmoothnessBase = 0f;

        [HideInInspector] public Color PreviewColorR = Color.white;
        [HideInInspector] public float PreviewMetallicR = 0f;
        [HideInInspector] public float PreviewSmoothnessR = 0f;

        [HideInInspector] public Color PreviewColorG = Color.white;
        [HideInInspector] public float PreviewMetallicG = 0f;
        [HideInInspector] public float PreviewSmoothnessG = 0f;

        [HideInInspector] public Color PreviewColorB = Color.white;
        [HideInInspector] public float PreviewMetallicB = 0f;
        [HideInInspector] public float PreviewSmoothnessB = 0f;

        public bool ExistingModelUsed;

        public Color PreviewColor = Color.white;

        [Range(0, 1)]
        public float PreviewSmoothness = 0.5f;

        [Range(0, 1)]
        public float PreviewMetallic = 0f;

        public ColorPresetSO CurrentPreset;

        [HideInInspector] public Slots SelectedSlot;
        [HideInInspector] public ColorPresetInfo.PaintChannelEnum SelectedChannel = ColorPresetInfo.PaintChannelEnum.Base;

        public void ClearPreview()
        {
            if (PreviewInstance != null)
            {
                DestroyImmediate(PreviewInstance);
                PreviewInstance = null;
            }

            PreviewColor = Color.white;
            PreviewMetallic = 0f;
            PreviewSmoothness = 0f;
        }
        public void CreatePreview()
        {
            ClearPreview();

#if UNITY_EDITOR
            if (PreviewModel == null || PreviewModel.PrefabTemplate == null)
                return;

            PreviewInstance = Instantiate(PreviewModel.PrefabTemplate, transform);
            PreviewInstance.name = "PreviewModel";
#endif
        }
        public void UpdateBuilderFieldsFromPreset(BodySlotItem slotItem, SlotTint tint, ColorPresetInfo.PaintChannelEnum channel)
        {
            ColorPresetSO preset = null;

            switch (channel)
            {
                case ColorPresetInfo.PaintChannelEnum.Base: preset = tint.BaseColorPreset; break;
                case ColorPresetInfo.PaintChannelEnum.R: preset = tint.RColorPreset; break;
                case ColorPresetInfo.PaintChannelEnum.G: preset = tint.GColorPreset; break;
                case ColorPresetInfo.PaintChannelEnum.B: preset = tint.BColorPreset; break;
            }

            if (preset != null)
            {
                switch (channel)
                {
                    case ColorPresetInfo.PaintChannelEnum.Base:
                        PreviewColorBase = preset.Color;
                        PreviewMetallicBase = preset.Metalic;
                        PreviewSmoothnessBase = preset.Smoothness;
                        break;
                    case ColorPresetInfo.PaintChannelEnum.R:
                        PreviewColorR = preset.Color;
                        PreviewMetallicR = preset.Metalic;
                        PreviewSmoothnessR = preset.Smoothness;
                        break;
                    case ColorPresetInfo.PaintChannelEnum.G:
                        PreviewColorG = preset.Color;
                        PreviewMetallicG = preset.Metalic;
                        PreviewSmoothnessG = preset.Smoothness;
                        break;
                    case ColorPresetInfo.PaintChannelEnum.B:
                        PreviewColorB = preset.Color;
                        PreviewMetallicB = preset.Metalic;
                        PreviewSmoothnessB = preset.Smoothness;
                        break;
                }
            }
            else
            {
                // reset defaults per channel
                switch (channel)
                {
                    case ColorPresetInfo.PaintChannelEnum.Base: PreviewColorBase = Color.white; PreviewMetallicBase = 0f; PreviewSmoothnessBase = 0f; break;
                    case ColorPresetInfo.PaintChannelEnum.R: PreviewColorR = Color.white; PreviewMetallicR = 0f; PreviewSmoothnessR = 0f; break;
                    case ColorPresetInfo.PaintChannelEnum.G: PreviewColorG = Color.white; PreviewMetallicG = 0f; PreviewSmoothnessG = 0f; break;
                    case ColorPresetInfo.PaintChannelEnum.B: PreviewColorB = Color.white; PreviewMetallicB = 0f; PreviewSmoothnessB = 0f; break;
                }
            }

            ApplyPreviewToModel();
        }
        public void ApplyPreviewToModel()
        {
            if (PreviewInstance == null || PreviewModel == null)
                return;

            // loop through all slots
            foreach (var slot in PreviewModel.Slots)
            {
                if (slot.SlotTints == null || slot.SlotTints.Count == 0)
                    continue;

                var tint = slot.SlotTints[0]; // for now, only the first tint

                var renderers = new List<SkinnedMeshRenderer>();

                // find renderers either by MaterialName in tint or by SlotAnchorNames
                foreach (var anchorName in slot.SlotAnchorNames)
                {
                    var anchorTransform = CharacterAPI.FindChildByNameRecursive(PreviewInstance.transform, anchorName);
                    if (anchorTransform == null) continue;

                    renderers.AddRange(anchorTransform.GetComponentsInChildren<SkinnedMeshRenderer>(true));
                }

                // if MaterialName is set on tint, filter by material
                if (!string.IsNullOrEmpty(tint.MaterialName))
                {
                    renderers = renderers
                        .Where(r => r.sharedMaterials.Any(m => m != null && m.name.Contains(tint.MaterialName)))
                        .ToList();
                }

                foreach (var r in renderers)
                {
                    // Base
                    if (tint.BaseColorPreset != null)
                        CharacterAPI.SetMaterialChannelColor(r, PreviewColorBase, PreviewMetallicBase, PreviewSmoothnessBase, ColorPresetInfo.PaintChannelEnum.Base);

                    // R
                    if (tint.RUsed && tint.RColorPreset != null)
                        CharacterAPI.SetMaterialChannelColor(r, PreviewColorR, PreviewMetallicR, PreviewSmoothnessR, ColorPresetInfo.PaintChannelEnum.R);

                    // G
                    if (tint.GUsed && tint.GColorPreset != null)
                        CharacterAPI.SetMaterialChannelColor(r, PreviewColorG, PreviewMetallicG, PreviewSmoothnessG, ColorPresetInfo.PaintChannelEnum.G);

                    // B
                    if (tint.BUsed && tint.BColorPreset != null)
                        CharacterAPI.SetMaterialChannelColor(r, PreviewColorB, PreviewMetallicB, PreviewSmoothnessB, ColorPresetInfo.PaintChannelEnum.B);
                }
            }
        }
    }
}
