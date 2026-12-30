using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [CreateAssetMenu(menuName = "QFS/Characters Pack/Builder Definitions/Accessory Definition")]
    public class AccessoryDefinitionSO : DefinitionBaseSO
    {
        public AccessoryTypeEnum AccessoryType;
        public bool IgnoreHatAdaptions;

    }

    public enum AccessoryTypeEnum
    {
        None,
        Glasses,
        Backpack,
        Hat,
        Neck,
        Earring,
        Wrist
    }
}
