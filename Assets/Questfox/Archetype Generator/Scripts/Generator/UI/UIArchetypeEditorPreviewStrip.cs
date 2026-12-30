#if UNITY_EDITOR
using TMPro;
using UnityEngine;

namespace QFS
{
    /// <summary>
    /// MonoBehaviour on the preview strip prefab.
    /// Receives typed populate calls and instantiates swatch or slot group prefabs into its container.
    /// </summary>
    internal class UIArchetypeEditorPreviewStrip : MonoBehaviour
    {
        [SerializeField] private RectTransform _container;

        /// <summary>Instantiates one color swatch per color entry in the palette.</summary>
        public void PopulateSwatches(ColorPaletteSO palette, GameObject swatchPrefab)
        {
            if (swatchPrefab == null)
            {
                Debug.LogWarning("[UIArchetypeEditorPreviewStrip] swatchPrefab is not assigned.");
                return;
            }
            if (palette == null || palette.InlineColors == null) return;

            foreach (var entry in palette.InlineColors)
            {
                var swatchGo = Instantiate(swatchPrefab, _container);
                var swatch = swatchGo.GetComponent<UIArchetypeEditorColorSwatch>();
                if (swatch != null)
                    swatch.Setup(entry.Color);
            }
        }

        /// <summary>Instantiates one slot group per non-empty clothing slot.</summary>
        public void PopulateThumbnails(ClothingCollectionSO clothing, GameObject slotGroupPrefab,
            GameObject thumbnailItemPrefab, TMP_FontAsset font)
        {
            if (slotGroupPrefab == null)
            {
                Debug.LogWarning("[UIArchetypeEditorPreviewStrip] slotGroupPrefab is not assigned.");
                return;
            }
            if (thumbnailItemPrefab == null)
            {
                Debug.LogWarning("[UIArchetypeEditorPreviewStrip] thumbnailItemPrefab is not assigned.");
                return;
            }
            if (clothing == null) return;

            var slots = new (string Label, System.Collections.Generic.List<WeightedClothingItem> Items)[]
            {
                ("Hair",   clothing.HairItems),
                ("Top",    clothing.TopItems),
                ("Bottom", clothing.BottomItems),
                ("Hands",  clothing.HandItems),
                ("Feet",   clothing.FeetItems),
            };

            foreach (var (label, items) in slots)
            {
                if (items == null || items.Count == 0) continue;
                var groupGo = Instantiate(slotGroupPrefab, _container);
                var group = groupGo.GetComponent<UIArchetypeEditorSlotGroup>();
                if (group != null)
                    group.Setup(label, items, item => item.Item, thumbnailItemPrefab, font);
            }

            if (clothing.Accessories != null && clothing.Accessories.Count > 0)
            {
                var groupGo = Instantiate(slotGroupPrefab, _container);
                var group = groupGo.GetComponent<UIArchetypeEditorSlotGroup>();
                if (group != null)
                    group.Setup("Acc", clothing.Accessories, item => (DefinitionBaseSO)item.Item, thumbnailItemPrefab, font);
            }
        }
    }
}
#endif
