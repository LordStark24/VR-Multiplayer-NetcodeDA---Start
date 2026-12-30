using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Color = System.Drawing.Color;

namespace QFS
{
    [Serializable]
    public class CharacterRecipeSlotData
    {
        public Options AvailableOptions = new();
        public List<BlendShapesData> BlendShapeData = new();
        public bool IsEmpty =>  AvailableOptions?.SlotOptions.Count == 0 || 
                                (AvailableOptions?.SlotOptions.Count == 1 && !AvailableOptions.SlotOptions[0].Definition.HasPrefabTemplate);

        [Serializable]
        public class Options
        {
            private SlotOption _selectedOption;
            public SlotOption SelectedOption
            {
                get
                {
                    if (_selectedOption == null || SlotOptions.Contains(_selectedOption) == false)
                        _selectedOption = SlotOptions.Count > 0 ? SlotOptions[0] : null;
                    return _selectedOption;
                }
                set
                {
                    SlotOptions.Add(value);
                    _selectedOption = value; // TODO Currently selecting item that has just been added (this is probably UI logic being done in backend, needs to change)
                }
            }
            public List<SlotOption> SlotOptions = new();

            [Serializable]
            public class SlotOption
            {
                public DefinitionBaseSO Definition;
                public ColorPresetInfo ColorPresetData = new();
                [NonSerialized] public CharacterRecipeSlotData Slot;
                public float Weight = 1;
                public string UnresolvedDefinitionId;

                public SlotOption(CharacterRecipeSlotData slot, DefinitionBaseSO definition, ColorPresetInfo colorPresetInfo = null)
                {
                    Slot = slot;
                    Definition = definition;
                    ColorPresetData = colorPresetInfo ?? new ColorPresetInfo();
                }
            }

            public bool IsAppearanceOptionEquipped(DefinitionBaseSO newDefinitionBase)
            {
                if (newDefinitionBase == null) return false;
                
                foreach (var slotOpion in SlotOptions)
                {
                    if (slotOpion.Definition == newDefinitionBase)
                        return true;
                }

                return false;
            }
        }
        
        public void Remove(DefinitionBaseSO definitionBase)
        {
            Options.SlotOption slotOptionToRemove = null;
            foreach (var slotOption in AvailableOptions.SlotOptions)
            {
                if (slotOption.Definition == definitionBase)
                    slotOptionToRemove = slotOption;
            }

            if (slotOptionToRemove != null)
            {
                AvailableOptions.SlotOptions.Remove(slotOptionToRemove);
                if (AvailableOptions.SlotOptions.Count == 0)
                    AvailableOptions.SlotOptions.Add(new Options.SlotOption(this, DefinitionsManager.Instance.GetEmptyDefinitionOfCategory(definitionBase.ReferenceSlot.BodySlot)));
            }
        }
    }

    [Serializable]
    public class CharacterRecipeAccessorySlotData : CharacterRecipeSlotData
    {
        public AccessoryTypeEnum AccessoryType;

        public CharacterRecipeAccessorySlotData(AccessoryTypeEnum accessoryType, DefinitionBaseSO definition)
        {
            AccessoryType = accessoryType;
            AvailableOptions.SelectedOption = new(this, definition);
        }
        
        public void Remove(AccessoryDefinitionSO definitionBase)
        {
            Options.SlotOption slotOptionToRemove = null;
            foreach (var slotOption in AvailableOptions.SlotOptions)
            {
                if (slotOption.Definition == definitionBase)
                    slotOptionToRemove = slotOption;
            }

            if (slotOptionToRemove == null) return;
            
            AvailableOptions.SlotOptions.Remove(slotOptionToRemove);
            
            var type = definitionBase.AccessoryType;
            int count = 0;
            foreach (var slotOption in AvailableOptions.SlotOptions)
                if (slotOption.Definition is AccessoryDefinitionSO slotOptionAsAccessory && slotOptionAsAccessory.AccessoryType == type)
                    count++;
            
            if (count == 0)
                AvailableOptions.SlotOptions.Add
                    (new Options.SlotOption(this, DefinitionsManager.Instance.GetEmptyDefinitionOfCategory(definitionBase.ReferenceSlot.BodySlot, type)));
        }
    }

    [Serializable]
    public class CharacterRecipeBodySlotData : CharacterRecipeSlotData
    {
        public Slots Slot;
        public Options SupportingOptions = new();
        public ColorPresetInfo CategoryWideColorData = null;

        public BlendShapeTranslationSO.Categories GetCategory()
        {
            return Slot switch
            {
                Slots.Top => BlendShapeTranslationSO.Categories.Tops,
                Slots.Bottom => BlendShapeTranslationSO.Categories.Bottoms,
                Slots.Feet => BlendShapeTranslationSO.Categories.Shoes,
                Slots.Top_Bottom => BlendShapeTranslationSO.Categories.FullOutfit,
                Slots.Head => BlendShapeTranslationSO.Categories.Hair,
                Slots.Hands => BlendShapeTranslationSO.Categories.Accesories,
                _ => BlendShapeTranslationSO.Categories.Body
            };
        }
        
        public HashSet<DefinitionBaseSO> GetCompatibleBangs()
        {
            HashSet<DefinitionBaseSO> compatibleBangs = new();

            foreach (var option in AvailableOptions.SlotOptions)
            {
                if (option.Definition is not HairDefinitionSO hair) return null;
                if (hair.CompatibleBangs == null) continue;

                foreach (var bang in hair.CompatibleBangs)
                    compatibleBangs.Add(bang);
            }

            if (compatibleBangs.Count > 0)
            {
                var emptyBangs = DefinitionsManager.Instance.GetEmptyDefinitionOfCategory(DefinitionModelType.Hair, AccessoryTypeEnum.None, true);
                compatibleBangs.Add(emptyBangs);
            }
            
            return compatibleBangs;
        }
        
        public void Remove(DefinitionBaseSO definitionBase, bool isSupportingOption, bool usesBangs)
        {
            if (isSupportingOption == false)
            {
                Remove(definitionBase);
                return;
            }
            
            Options.SlotOption slotOptionToRemove = null;
            foreach (var slotOption in SupportingOptions.SlotOptions)
            {
                if (slotOption.Definition == definitionBase)
                    slotOptionToRemove = slotOption;
            }

            if (slotOptionToRemove != null)
            {
                SupportingOptions.SlotOptions.Remove(slotOptionToRemove);
                if (SupportingOptions.SlotOptions.Count == 0)
                {
                    var emptyDefinition = DefinitionsManager.Instance.GetEmptyDefinitionOfCategory(definitionBase.ReferenceSlot.BodySlot, AccessoryTypeEnum.None, usesBangs, !usesBangs);
                    SupportingOptions.SlotOptions.Add(new Options.SlotOption(this, emptyDefinition));
                }
            }
        }
    }
}
