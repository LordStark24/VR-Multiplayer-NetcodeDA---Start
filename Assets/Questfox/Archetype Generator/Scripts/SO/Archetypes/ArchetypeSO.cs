using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

namespace QFS
{
    /// <summary>
    /// Weighted wrapper for a BodyCollectionSO reference.
    /// </summary>
    [Serializable]
    internal struct WeightedBodyCollection
    {
        public BodyCollectionSO Palette;
        [Min(0f)] public float Weight;
    }

    /// <summary>
    /// Weighted wrapper for a FaceCollectionSO reference.
    /// </summary>
    [Serializable]
    internal struct WeightedFaceCollection
    {
        public FaceCollectionSO Palette;
        [Min(0f)] public float Weight;
    }

    /// <summary>
    /// Weighted wrapper for a ClothingCollectionSO reference.
    /// </summary>
    [Serializable]
    internal struct WeightedClothingCollection
    {
        public ClothingCollectionSO Palette;
        [Min(0f)] public float Weight;
    }

    /// <summary>
    /// Weighted wrapper for an existing ColorPaletteSO reference.
    /// </summary>
    [Serializable]
    internal struct WeightedColorPalette
    {
        public ColorPaletteSO Palette;
        [Min(0f)] public float Weight;
    }

    /// <summary>
    /// The top-level archetype SO that designers author. Holds weighted references
    /// to one collection SO of each type so controlled variation can be expressed.
    /// </summary>
    [CreateAssetMenu(menuName = "QFS/Characters Pack/Archetypes/Archetype")]
    internal class ArchetypeSO : ScriptableObject
    {
        public string ArchetypeName;

        [FormerlySerializedAs("BodyPalettes")]
        public List<WeightedBodyCollection> BodyCollections;

        [FormerlySerializedAs("FacePalettes")]
        public List<WeightedFaceCollection> FaceCollections;

        [FormerlySerializedAs("ClothingPalettes")]
        public List<WeightedClothingCollection> ClothingCollections;

        /// <summary>Weighted clothing color palettes specific to this archetype. Falls back to global pool when empty.</summary>
        public List<WeightedColorPalette> ClothingColorPalettes;

        /// <summary>Weighted hair color palettes specific to this archetype. Falls back to global pool when empty.</summary>
        public List<WeightedColorPalette> HairColorPalettes;

        /// <summary>Weighted skin color palettes specific to this archetype. Falls back to global pool when empty.</summary>
        public List<WeightedColorPalette> SkinColorPalettes;
    }
}
