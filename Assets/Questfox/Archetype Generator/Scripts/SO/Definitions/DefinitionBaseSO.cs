using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS
{
    public class DefinitionBaseSO : ScriptableObject
    {
        [Serializable]
        internal sealed class FaceRoleOverride
        {
            public string RendererPath;
            public FaceRole Role;
        }

        public string Id;
        public string UIName;
        public DefinitionModelType ModelType;
        public bool ExposeInGenerator = true;
#if UNITY_EDITOR
        // Authoring references would retain every source prefab and its textures in player builds.
        public GameObject PrefabTemplate;
#endif

        public bool HasPrefabTemplate
        {
            get
            {
#if UNITY_EDITOR
                return PrefabTemplate != null;
#else
                return !ArchetypeGeneratorRootSO.IsTemplateless(this);
#endif
            }
        }

        public ThumbnailData Thumbnail = new();

        public BodySlotItem[] Slots = Array.Empty<BodySlotItem>();
        public SlotBlendShape[] GlobalBlendShapes = Array.Empty<SlotBlendShape>();
        public SlotBlendShape[] ExpressionBlendShapes = Array.Empty<SlotBlendShape>();
        public SlotBlendShape[] MocapBlendShapes = Array.Empty<SlotBlendShape>();
        public BodyDefinitionSO[] ExcludeFromBody = Array.Empty<BodyDefinitionSO>();
        [SerializeField, Tooltip("Whether this item deforms with the captured face. Auto deforms facial hair only.")]
        internal FaceCaptureFollow FaceCaptureFollow = FaceCaptureFollow.Auto;
        [SerializeField, Tooltip("Also transfer the head's emotion shapes onto this item.")]
        internal bool TransferEmotionShapes;
        [SerializeField, Tooltip("Face roles for renderers whose role cannot be detected from their names, by renderer path in the prefab.")]
        internal FaceRoleOverride[] FaceRoleOverrides = Array.Empty<FaceRoleOverride>();
        public Slots[] SlotsToCut;

        // Items that can't be equipped at the same time as this one (e.g. a dress incompatible with
        // a jacket). Only needs to be declared on one side of the pair — checked in both directions.
        public DefinitionBaseSO[] IncompatibleWith = Array.Empty<DefinitionBaseSO>();

        // Adapt shape keys ("Adpt_...") this item switches on in the other items worn with it, at the given value
        // (e.g. boots set "Adpt_Boots_Tuck" to 100, and every trouser that has that shape key tucks into the boots).
        // Items without such a shape key are not affected. Only BlendShapeName and Value are used.
        public SlotBlendShape[] AdaptWornItems = Array.Empty<SlotBlendShape>();

        public bool IsIncompatibleWith(DefinitionBaseSO other)
        {
            if (other == null || other == this) return false;
            if (Array.IndexOf(IncompatibleWith, other) >= 0) return true;
            if (Array.IndexOf(other.IncompatibleWith, this) >= 0) return true;
            return false;
        }

        public bool IsCompatibleWithBody(BodyDefinitionSO body)
        {
            if (body == null) return true;
            return Array.IndexOf(ExcludeFromBody, body) < 0;
        }

        public int ColorCount
        {
            get
            {
                int colorCount = 0;

                foreach (var slot in Slots)
                {
                    foreach (var slotTint in slot.SlotTints)
                    {
                        if (slotTint.BaseUIName != string.Empty) colorCount++;
                        if (slotTint.RUsed) colorCount++;
                        if (slotTint.BUsed) colorCount++;
                        if (slotTint.GUsed) colorCount++;
                    }
                }

                return colorCount;
            }
        }

        // Slots list always have only one BodySlotItem, same thing with the SlotTints, these are used to have easier access to that instance
        // while still keeping it protected from index out of range exceptions
        public BodySlotItem ReferenceSlot => (Slots.Length == 0) ? null : Slots[0];
        public SlotTint ReferenceTintSlot => (Slots.Length == 0) ? null : (Slots[0].SlotTints.Count == 0 ? null : Slots[0].SlotTints[0]);

        public SlotBlendShape GetGlobalBlendShape(string name) => GlobalBlendShapes.Where(bs => bs.BlendShapeName == name).FirstOrDefault();
        public SlotBlendShape GetExpressionBlendShape(string name) => ExpressionBlendShapes.Where(bs => bs.BlendShapeName == name).FirstOrDefault();

        public List<Color> GetColorList()
        {
            var list = new List<Color>();
            foreach (var slot in Slots)
            {
                foreach (var slotTint in slot.SlotTints)
                {
                    if (slotTint.BaseUIName != string.Empty) list.Add(slotTint.BaseColorPreset.Color);
                    if (slotTint.RUsed) list.Add(slotTint.RColorPreset.Color);
                    if (slotTint.BUsed) list.Add(slotTint.BColorPreset.Color);
                    if (slotTint.GUsed) list.Add(slotTint.GColorPreset.Color);
                }
            }

            return list;
        }

        // Titles parallel to GetColorList() - same order and same inclusion rules.
        public List<string> GetColorNameList()
        {
            var list = new List<string>();
            foreach (var slot in Slots)
            {
                foreach (var slotTint in slot.SlotTints)
                {
                    if (slotTint.BaseUIName != string.Empty) list.Add(slotTint.BaseUIName);
                    if (slotTint.RUsed) list.Add(slotTint.RUIName);
                    if (slotTint.BUsed) list.Add(slotTint.BUIName);
                    if (slotTint.GUsed) list.Add(slotTint.GUIName);
                }
            }

            return list;
        }
    }


    [Serializable]
    public class BodySlotItem
    {
        public Slots BodySlot;
        public SlotBlendShape[] SlotBlendShapes = Array.Empty<SlotBlendShape>();
        public List<string> SlotAnchorNames; //this is a list because the topbottom slot has a reference to both top and bottom
        public List<SlotTint> SlotTints;
        public int DefaultCategoryWideColorId = -1;
    }


    [Serializable]
    public class SlotBlendShape
    {
        public string BlendShapeName;
        [Range(0, 100)] public float Value;
        public bool Expose;
        public string UIName;
    }

    [Serializable]
    public class SlotTint
    {
        [SerializeField] private ColorCategory _sharedPaletteCategory = ColorCategory.Clothing;

        public void SetItemSpecificPalettes(bool itemSpecific)
        {
            if (itemSpecific)
            {
                if (BaseCategory != ColorCategory.None) _sharedPaletteCategory = BaseCategory;
                BaseCategory = ColorCategory.None;
            }
            else if (BaseCategory == ColorCategory.None)
                BaseCategory = _sharedPaletteCategory;
        }

        public SlotTint ShallowCopy()
        {
            return (SlotTint)this.MemberwiseClone();
        }

        public string SlotAnchorName;
        public bool RUsed;
        public bool GUsed;
        public bool BUsed;
        public string RUIName;
        public string GUIName;
        public string BUIName;
        public string BaseUIName = "Base Color";
        public string MaterialName;

        public int DefaultColorPaletteId = -1;

        [HideInInspector] public ColorPresetSO BaseColorPreset;
        [HideInInspector] public ColorPresetSO RColorPreset;
        [HideInInspector] public ColorPresetSO GColorPreset;
        [HideInInspector] public ColorPresetSO BColorPreset;

        public ColorCategory BaseCategory = ColorCategory.Clothing;
        public ColorCategory RCategory = ColorCategory.Clothing;
        public ColorCategory GCategory = ColorCategory.Clothing;
        public ColorCategory BCategory = ColorCategory.Clothing;
    }

    [Serializable]
    public class ThumbnailData
    {
        public Texture2D Base;
        public Texture2D[] Masks = Array.Empty<Texture2D>();
        public float CenterX;
        public float CenterY;
        public float OrthoSize;
        public float YRotation;
        public float XRotation;
        public float ZRotation;
    }

    internal enum FaceCaptureFollow { Auto, Deform, None }
    public enum Slots { None, Head, Top, Hands, Bottom, Feet, Top_Bottom, FacialHair }
    public enum DefinitionModelType { None, Body, Hair, Top, Bottom, Top_Bottom, Hands, Feet, Accessory, FacialHair }
    public enum ColorCategory { None, Clothing, Hair, Skin, Lips, Eyebrow, Pupils, Eyes, Glasses, SingleColoredClothing, MultiColoredClothing1, MultiColoredClothing2, MultiColoredClothing3, Gloves}
    internal enum CameraPosition { Body, Face, Hands, Feet, Eyes, Pants }
}
