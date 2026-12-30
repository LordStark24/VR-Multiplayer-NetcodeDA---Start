using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS
{
    
    internal class ThumbnailSettingsSO : ScriptableObject
    {
        [System.Serializable]
        public class FramingForBody
        {
            public BodyDefinitionSO Body;
            
            [Header("Category Defaults")]
            public FramingDefaults Hair = new(1.5f, 0.3f);
            public FramingDefaults FacialHair = new(1.5f, 0.3f);
            public FramingDefaults HairBangs = new(1.5f, 0.3f);
            public FramingDefaults Top = new(1.15f, 0.4f);
            public FramingDefaults Bottom = new(0.55f, 0.5f);
            public FramingDefaults TopBottom = new(0.85f, 0.75f);
            public FramingDefaults Hands = new(0.8f, 0.35f);
            public FramingDefaults Feet = new(0.12f, 0.2f);

            [Header("Accessory Defaults")]
            public FramingDefaults Hat = new(1.55f, 0.3f);
            public FramingDefaults Glasses = new(1.5f, 0.18f);
            public FramingDefaults Backpack = new(1.15f, 0.45f, 20f);
            public FramingDefaults Earring = new(1.15f, 0.45f, 20f);
            public FramingDefaults Neck = new(1.15f, 0.45f, 20f);
            public FramingDefaults Wrist = new(1.15f, 0.45f, 20f);

            [Header("Fallback")]
            public FramingDefaults Fallback = new(0.85f, 0.75f);
        }        
        
        [Serializable]
        public struct FramingDefaults
        {
            public float CenterX;
            public float CenterY;
            public float OrthoSize;
            public float YRotation;
            public float XRotation;
            public float ZRotation;

            public FramingDefaults(float centerY, float orthoSize, float yRotation = 0f, float xRotation = 0f, float zRotation = 0f, float centerX = 0f)
            {
                CenterX = centerX;
                CenterY = centerY;
                OrthoSize = orthoSize;
                YRotation = yRotation;
                XRotation = xRotation;
                ZRotation = zRotation;
            }
        }

        public List<FramingForBody> FramingsPerBody;

        public FramingDefaults GetDefaults(DefinitionBaseSO so)
        {
            FramingForBody framing = null;
            foreach(var framingForBody in FramingsPerBody)
                if (so.ExcludeFromBody.Contains(framingForBody.Body) == false)
                {
                    framing = framingForBody;
                    break;
                }
            
            if (so is AccessoryDefinitionSO accessory)
            {
                return accessory.AccessoryType switch
                {
                    AccessoryTypeEnum.Hat => framing.Hat,
                    AccessoryTypeEnum.Glasses => framing.Glasses,
                    AccessoryTypeEnum.Backpack => framing.Backpack,
                    AccessoryTypeEnum.Earring => framing.Earring,
                    AccessoryTypeEnum.Neck => framing.Neck,
                    AccessoryTypeEnum.Wrist => framing.Wrist,
                    _ => framing.Fallback
                };
            }

            if (so.ModelType == DefinitionModelType.Hair)
            {
                var hairSo = so as HairDefinitionSO;
                return hairSo.IsHairBang ? framing.HairBangs : framing.Hair;
            }
            
            return so.ModelType switch
            {
                DefinitionModelType.FacialHair => framing.FacialHair,
                DefinitionModelType.Top => framing.Top,
                DefinitionModelType.Bottom => framing.Bottom,
                DefinitionModelType.Top_Bottom => framing.TopBottom,
                DefinitionModelType.Hands => framing.Hands,
                DefinitionModelType.Feet => framing.Feet,
                _ => framing.Fallback
            };
        }
    }
}
