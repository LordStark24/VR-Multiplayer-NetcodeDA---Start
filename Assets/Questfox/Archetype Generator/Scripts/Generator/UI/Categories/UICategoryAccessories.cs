using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal class UICategoryAccessories : UICategoryBase
    {
        private Dictionary<AccessoryTypeEnum, Transform> _parentPerType = new();
        // The skin panel's slider, for the archetype's Glasses rows under the hat style box.
        [SerializeField] private UISkinDetailSlider _glassesRuleSliderPrefab;
        
        protected override void PopulateAppearanceOptions()
        {
            if (RecipeManager.Instance.CurrentRecipe == null) return;
            
            ClearPanel(_appearanceOptionsButtonParent);
            _appearanceOptionsButtonInstances.Clear();
            
            foreach (AccessoryTypeEnum value in Enum.GetValues(typeof(AccessoryTypeEnum)))
            {
                if (_parentPerType.ContainsKey(value) == false)
                {
                    var parent = Instantiate(_appearanceOptionsButtonParent.gameObject, _appearanceOptionsButtonParent.parent);
                    _parentPerType.Add(value, parent.transform);
                }
                ClearPanel(_parentPerType[value]);
                Populate(DefinitionsManager.Instance.GetAllAccessorieDefinitionsOfType(RecipeManager.Instance.CurrentRecipe.BodyDefinitionData, value), _parentPerType[value]);
            }
            
            List<DefinitionBaseSO> definitionSOs =
                DefinitionsManager.Instance.GetAllDefinitionsByType(RecipeManager.Instance.CurrentRecipe.BodyDefinitionData, typeof(HandsDefinitionSO));
            Populate(definitionSOs, _appearanceOptionsButtonParent);

            _extraOptions.SetActive(_appearanceOptionsButtonInstances.Count > 0 && RecipeManager.Instance.CurrentRecipe.IsArchetype);

            // Hat style, right under the hats.
            HatStyleWidget hatStyle = null;
            if (_parentPerType.TryGetValue(AccessoryTypeEnum.Hat, out var hats))
                hatStyle = HatStyleWidget.Attach(hats, GetComponentInChildren<TMPro.TMP_Text>(true));
            // Glasses style, right under the glasses (shown only while glasses are worn).
            if (_parentPerType.TryGetValue(AccessoryTypeEnum.Glasses, out var glasses))
                GlassesStyleWidget.Attach(glasses, GetComponentInChildren<TMPro.TMP_Text>(true));
            // An archetype's glasses rule, right under the hat style box (shown only for archetypes).
            if (hatStyle != null)
                ArchetypeGlassesStyleWidget.Attach(hatStyle.transform, _glassesRuleSliderPrefab);
            
            //SortAppearanceOptions();

            void Populate(List<DefinitionBaseSO> definitions, Transform parent)
            {
                if (definitions != null)
                {
                    foreach (var so in definitions)
                    {
                        var appearanceOptionButtonInstance = Instantiate(_appearanceOptionsButtonPrefab, parent);
                        appearanceOptionButtonInstance.Populate(so, _paintPanel);
                        _appearanceOptionsButtonInstances.Add(appearanceOptionButtonInstance);
                    }
                }
            }
        }
    }
}
