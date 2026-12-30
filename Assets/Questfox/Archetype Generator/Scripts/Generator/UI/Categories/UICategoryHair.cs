using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS
{
    internal class UICategoryHair : UICategoryBase
    {
        [Space(10)]
        [Header("Hair")]
        [SerializeField] private GameObject _bangsPanel;

        [SerializeField] private Transform _bangsOptionsParent;
        private List<UIAppearanceOptionButton> _bangsOptionsButtonInstances = new();

        protected override void PopulateAppearanceOptions()
        {
            ClearPanel(_appearanceOptionsButtonParent);
            _appearanceOptionsButtonInstances.Clear();

            var definitionSOs = DefinitionsManager.Instance.GetAllDefinitionsByCategory(RecipeManager.Instance.CurrentRecipe.BodyDefinitionData, Category);

            if (definitionSOs != null)
            {
                foreach (var so in definitionSOs)
                {
                    if (so is HairDefinitionSO hairSo && hairSo.IsHairBang) continue;

                    var appearanceOptionButtonInstance = Instantiate(_appearanceOptionsButtonPrefab, _appearanceOptionsButtonParent);
                    appearanceOptionButtonInstance.Populate(so, _paintPanel);
                    _appearanceOptionsButtonInstances.Add(appearanceOptionButtonInstance);
                }
            }
            
            _extraOptions.SetActive(_appearanceOptionsButtonInstances.Count > 0 && RecipeManager.Instance.CurrentRecipe.IsArchetype);

            RebuildBangs();
            
            SortAppearanceOptions();
        }

        protected override void SelectAllAppearanceOptions()
        {
            base.SelectAllAppearanceOptions();
            
            RebuildBangs();
            
            RecipeManager.Instance.AddAppearanceOptions(_bangsOptionsButtonInstances.ConvertAll(b => b.DefinitionBaseSO));
        }

        public override void Randomize()
        {
            base.Randomize();

            // base.Randomize() only rerolls the hairstyle itself (bangs are excluded from
            // _appearanceOptionsButtonInstances, see PopulateAppearanceOptions above) — for a bangs
            // person, also reroll the bangs to match whatever hairstyle just got picked. Beard people
            // don't have bangs at all, so there's nothing to do for them here.
            var recipe = RecipeManager.Instance.CurrentRecipe;
            if (recipe != null && recipe.IsArchetype == false && recipe.BodyDefinitionData.UsesBangs)
            {
                Randomizer.Instance.RandomizeOutfitOnSlot(recipe.BodyDefinitionData, Slots.Head, recipe, recipe.BaseArchetype, Randomizer.RandomizeSlotMode.RandomizeSupport);
                RecipeManager.Instance.RefreshBody();
            }

            RebuildBangs();
        }

        public override void RefreshValues()
        {
            base.RefreshValues();
            RebuildBangs();
        }
        
        public override void OnAppearanceOptionsChanged(CharacterRecipeSO recipe, DefinitionBaseSO newData)
        {
            base.OnAppearanceOptionsChanged(recipe, newData);

            if (newData is not HairDefinitionSO hairData) return;

            foreach (var bangsOption in _bangsOptionsButtonInstances)
                bangsOption.UpdateAppearanceOptionSelected(newData);

            if (hairData.IsHairBang == false)
                RebuildBangs();
        }

        private void RebuildBangs()
        {
            var headSlot = RecipeManager.Instance.CurrentRecipe.GetSlot(Slots.Head);
            var compatibleBangs = headSlot == null || headSlot.AvailableOptions.SlotOptions.Count == 0
                ? null
                : headSlot.GetCompatibleBangs();

            if (compatibleBangs != null
                && compatibleBangs.Count == _bangsOptionsButtonInstances.Count
                && _bangsOptionsButtonInstances.TrueForAll(b => compatibleBangs.Contains(b.DefinitionBaseSO)))
            {
                foreach (var bangsOption in _bangsOptionsButtonInstances)
                    bangsOption.RefreshValues();
                _bangsPanel.SetActive(_bangsOptionsButtonInstances.Count > 0);
                return;
            }

            ClearPanel(_bangsOptionsParent);
            _bangsOptionsButtonInstances.Clear();

            if (compatibleBangs == null) { _bangsPanel.SetActive(false); return; }

            foreach (var bangsData in compatibleBangs)
            {
                var appearanceOptionButtonInstance = Instantiate(_appearanceOptionsButtonPrefab, _bangsOptionsParent);
                appearanceOptionButtonInstance.Populate(bangsData, _paintPanel);
                _bangsOptionsButtonInstances.Add(appearanceOptionButtonInstance);
            }

            _bangsPanel.SetActive(_bangsOptionsButtonInstances.Count > 0);
        }
    }
}
