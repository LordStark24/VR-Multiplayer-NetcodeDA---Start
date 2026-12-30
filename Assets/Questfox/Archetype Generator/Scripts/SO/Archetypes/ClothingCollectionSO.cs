using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

namespace QFS
{
    /// <summary>
    /// Weighted reference to any DefinitionBaseSO for clothing slot selection.
    /// Validated at apply-time by type.
    /// </summary>
    [Serializable]
    internal class WeightedClothingItem
    {
        public DefinitionBaseSO Item;
        [Min(0f)] public float Weight = 1f;
    }

    /// <summary>
    /// Weighted reference to an AccessoryDefinitionSO with a per-type apply chance.
    /// </summary>
    [Serializable]
    internal class WeightedAccessoryItem
    {
        public AccessoryDefinitionSO Item;
        [Min(0f)] public float Weight = 1f;
        [Range(0f, 1f)] public float ApplyChance = 0.7f;
    }

    /// <summary>
    /// Defines weighted curated item lists per clothing slot.
    /// At apply-time, one item is picked per slot using weighted-pick logic.
    /// If a slot's list is empty, the system falls back to picking randomly
    /// from all compatible DefinitionSOs.
    /// </summary>
    [CreateAssetMenu(menuName = "QFS/Characters Pack/Archetypes/Clothing Collection")]
    internal class ClothingCollectionSO : ScriptableObject
    {
        [FormerlySerializedAs("PaletteName")]
        public string CollectionName;
        public List<WeightedClothingItem> HairItems;
        public List<WeightedClothingItem> TopItems;
        public List<WeightedClothingItem> BottomItems;
        public List<WeightedClothingItem> HandItems;
        public List<WeightedClothingItem> FeetItems;
        public List<WeightedAccessoryItem> Accessories;
        [Range(0f, 1f)] public float FullOutfitChance = 0.25f;
    }
}
