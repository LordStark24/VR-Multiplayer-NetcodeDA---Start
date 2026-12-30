using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [Serializable]
    internal class FacePresetData
    {
        public string PresetName;
        public List<BlendshapePresetEntry> Entries = new();
    }

    internal class FacePreset
    {
        public string PresetName;
        public Texture2D Thumbnail;
        public List<BlendshapePresetEntry> Entries = new();
        public string FilePath;
    }

    [Serializable]
    internal class BlendshapePresetEntry
    {
        public string BlendShapeName;
        public SliderMode Mode;
        public float FixedValue;
        public float RangeMin;
        public float RangeMax;
        public float LastGeneratedValue;
    }
}
