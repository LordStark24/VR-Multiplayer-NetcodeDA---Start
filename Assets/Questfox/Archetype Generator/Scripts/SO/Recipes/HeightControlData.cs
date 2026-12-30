using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [Serializable]
    public class HeightControlData
    {
        public enum HeightControlSectionEnum
        {
            Height,
            HeadSize,
            ShoulderSize
        }
        
        public RangedFloat HeightValue = new();
        public RangedFloat HeadSizeValue = new();
        public RangedFloat ShouldersValue = new();
            
        public RangedFloat GetHeight(HeightControlSectionEnum section)
        {
            switch (section)
            {
                case HeightControlSectionEnum.Height:       return HeightValue;
                case HeightControlSectionEnum.HeadSize:     return HeadSizeValue;
                case HeightControlSectionEnum.ShoulderSize: return ShouldersValue;
            }

            return 0;
        }

        public void SetHeight(HeightControlSectionEnum section, RangedFloat value, BlendShapeTranslationSO blendShapeTranslationSO)
        {
            switch (section)
            {
                case HeightControlSectionEnum.Height:       HeightValue    = value; break;
                case HeightControlSectionEnum.HeadSize:     HeadSizeValue  = value; break;
                case HeightControlSectionEnum.ShoulderSize: ShouldersValue = value; break;
            }
            
            // Match head size to height. Normalized against the original height range (-0.2 to 0.2)
            // rather than the Height translation's current LimitMin/LimitMax, so retuning the height
            // slider's range doesn't also reshuffle which head size a given height maps to.
            const float OriginalHeightMin = -0.2f;
            const float OriginalHeightMax = 0.2f;
            var headSizeTranslation = blendShapeTranslationSO.GetTranslation(HeightControlData.HeightControlSectionEnum.HeadSize.ToString(), out _);

            var normalizedValue = (HeightValue.Min - OriginalHeightMin) / (OriginalHeightMax - OriginalHeightMin);
            var newHeadSizeValue = Mathf.Lerp(headSizeTranslation.LimitMin, headSizeTranslation.LimitMax, normalizedValue);

            HeadSizeValue = newHeadSizeValue;
        }
    }
}
