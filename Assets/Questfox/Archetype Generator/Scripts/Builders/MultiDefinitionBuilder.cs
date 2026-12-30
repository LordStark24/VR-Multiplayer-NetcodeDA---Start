using System.Collections;
using System.Collections.Generic;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;

namespace QFS
{
    internal class MultiDefinitionBuilder : MonoBehaviour
    {
        [SerializeField] private bool _buildPalettes;
        [SerializeField] private List<int> defaultPaletteIds;
        [SerializeField] private List<DefinitionBaseSO> _definitions;
        [SerializeField] private ThumbnailSettingsSO _thumbnailSettings;

        public void Build()
        {
            var rootSO = Resources.Load<ArchetypeGeneratorRootSO>("ArchetypeGeneratorRoot");

            if (_definitions != null && _definitions.Count > 0)
            {
                foreach (var def in _definitions)
                {
                    RebuildSO(def);
                }
            }
            else
            {
                foreach (var so in rootSO.GetBaseDefinitions())
                {
                    RebuildSO(so);
                }
            }

            void RebuildSO(DefinitionBaseSO so)
            {
                if (so.ReferenceTintSlot != null && _buildPalettes)
                {
                    bool foundValidPalette = false;
                    if (defaultPaletteIds != null)
                    {
                        foreach (var paletteId in defaultPaletteIds)
                        {
                            var colorPalette = DefinitionsManager.Instance.GetPaletteById(paletteId);
                            if (colorPalette != null && colorPalette.ApplicableCategories.Contains(so.ReferenceTintSlot.BaseCategory))
                            {
                                so.ReferenceTintSlot.DefaultColorPaletteId = colorPalette.Id;
                                foundValidPalette = true;
                                Debug.Log(string.Format("{0} - Found valid palette:{1}", so.UIName, colorPalette.PaletteName), so);
                                break;
                            }
                        }
                    }
                    if (!foundValidPalette && DefinitionsManager.Instance != null)
                    {
                        var palettes = DefinitionsManager.Instance.GetActivePalettesForCategory(so.ReferenceTintSlot.BaseCategory);
                        if (palettes.Count > 0)
                            so.ReferenceTintSlot.DefaultColorPaletteId = palettes[0].Id;
                    }
                }

                var defaults = _thumbnailSettings.GetDefaults(so);
                so.Thumbnail.CenterX = defaults.CenterX;
                so.Thumbnail.CenterY = defaults.CenterY;
                so.Thumbnail.OrthoSize = defaults.OrthoSize;
                so.Thumbnail.YRotation = defaults.YRotation;
                so.Thumbnail.XRotation = defaults.XRotation;
                so.Thumbnail.ZRotation = defaults.ZRotation;

                ThumbnailGenerator.GenerateThumbnail(so);

#if UNITY_EDITOR
                EditorUtility.SetDirty(so);
#endif
            }
        }
    }
}
