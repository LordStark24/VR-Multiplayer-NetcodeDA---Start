using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

namespace QFS
{
    /// <summary>
    /// Serializable entry defining how a single blend shape value is resolved.
    /// Reuses the existing SliderMode enum (Random, Fixed, Range) from RangeSlider.cs.
    /// </summary>
    [Serializable]
    internal struct CollectionBlendShapeEntry
    {
        public string BlendShapeName;
        public SliderMode Mode;
        public float FixedValue;
        public float RangeMin;
        public float RangeMax;
    }

    /// <summary>
    /// Serializable entry defining how a height control value is resolved.
    /// Values are clamped to [-1, 1].
    /// </summary>
    [Serializable]
    internal struct CollectionHeightEntry
    {
        public SliderMode Mode;
        public float FixedValue;
        [Range(-1f, 1f)] public float RangeMin;
        [Range(-1f, 1f)] public float RangeMax;
    }

    /// <summary>
    /// Defines distributions for body-sculpt blend shapes (BC_ prefix) and the three height controls.
    /// </summary>
    [CreateAssetMenu(menuName = "QFS/Characters Pack/Archetypes/Body Collection")]
    internal class BodyCollectionSO : ScriptableObject
    {
        [FormerlySerializedAs("PaletteName")]
        public string CollectionName;
        public List<CollectionBlendShapeEntry> BlendShapeRanges;
        public CollectionHeightEntry Height;
        public CollectionHeightEntry HeadSize;
        public CollectionHeightEntry Shoulders;
    }
}
