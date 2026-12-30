using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static QFS.BlendShapeTranslationSO;

namespace QFS
{
    internal class RandomizerPanel : MonoBehaviour
    {
        [System.Flags]
        public enum RandomizerMask
        {
            None = 0,
            Body = 1,
            SkinTone = 2,
            Face = 4,
            Hair = 8,
            HairColor = 16,
            Clothing = 32,
            ClothingColors = 64,
            Accessories = 128,
            Freckles = 256,
        }

        [SerializeField] private Button randomizeButton;
        [SerializeField] private Toggle togglePrefab;
        [SerializeField] private Transform toggleContainer;

        [SerializeField, Range(0, 1)] private float fullOutfitChance = 0.25f;
        [SerializeField, Range(0, 1)] private float accessoryChance = 0.7f; // per type chance

        public Action<CharacterRecipeSO, CharacterRecipeSO, RandomizerMask> OnRandomized;

        private RandomizerMask randomizeMask = RandomizerMask.None;
        private List<Toggle> toggles;

        private void Awake()
        {
            toggles = new List<Toggle>();

            if (toggleContainer == null) return;

            foreach (Transform child in toggleContainer)
            {
                if (child != toggleContainer)
                    Destroy(child.gameObject);
            }

            foreach (RandomizerMask maskType in System.Enum.GetValues(typeof(RandomizerMask)))
            {
                if (maskType == RandomizerMask.None) continue;

                var toggle = Instantiate(togglePrefab, toggleContainer);
                toggle.name = maskType.ToString();

                var label = toggle.GetComponentInChildren<TMP_Text>();
                if (label != null) label.text = maskType.ToString();

                toggles.Add(toggle);
                toggle.onValueChanged.AddListener(OnCheckboxValueChanged);
                if (maskType == RandomizerMask.Freckles) AddFreckleChance(toggle, label);

                void OnCheckboxValueChanged(bool value)
                {
                    if (value)
                        randomizeMask |= maskType;
                    else
                        randomizeMask &= ~maskType;

                    if (randomizeMask != RandomizerMask.None)
                        randomizeButton.interactable = true;
                    else
                        randomizeButton.interactable = false;
                }
            }

            SelectAll();
        }

        private void OnDestroy()
        {
            foreach (var toggle in toggles)
            {
                toggle.onValueChanged.RemoveAllListeners();
            }
        }

        public void SelectAll()
        {
            foreach (RandomizerMask maskType in System.Enum.GetValues(typeof(RandomizerMask)))
            {
                randomizeMask |= maskType;
            }
            foreach (var toggle in toggles)
            {
                toggle.isOn = true;
            }
            randomizeButton.interactable = true;
        }

        public void SelectNone()
        {
            randomizeMask = RandomizerMask.None;
            foreach (var toggle in toggles)
            {
                toggle.isOn = false;
            }
            randomizeButton.interactable = false;
        }

        // The Freckles entry: its chance at the right of the row ("25 %"); a click steps it up, a right-click down.
        // Hidden while skin details are switched off (the entry then does nothing).
        private void AddFreckleChance(Toggle toggle, TMP_Text label)
        {
            if (!SkinDetailFeature.Enabled) { toggle.gameObject.SetActive(false); return; }
            if (label == null) return;
            var chance = Instantiate(label, toggle.transform);
            chance.name = "Freckle chance";
            chance.alignment = TextAlignmentOptions.MidlineRight;
            chance.raycastTarget = true;
            var rect = (RectTransform)chance.transform;
            rect.anchorMin = new Vector2(1f, 0f); rect.anchorMax = new Vector2(1f, 1f); rect.pivot = new Vector2(1f, .5f);
            rect.anchoredPosition = Vector2.zero; rect.sizeDelta = new Vector2(70f, 0f);
            chance.text = CreatorFreckles.Label(CreatorFreckles.Chance);
            var clicks = chance.gameObject.AddComponent<FreckleChanceClicks>();
            clicks.Changed = direction =>
            {
                CreatorFreckles.Chance = CreatorFreckles.Step(CreatorFreckles.Chance, direction);
                chance.text = CreatorFreckles.Label(CreatorFreckles.Chance);
            };
            var tip = chance.gameObject.AddComponent<UITooltipTrigger>();
            tip.SetDynamicText(() => "Freckle chance " + CreatorFreckles.Label(CreatorFreckles.Chance)
                + ". \nClick to raise it, right-click to lower it.");
            tip.MaxWidth = 300f;
            tip.Solid = true;
            var labelTip = label.gameObject.AddComponent<UITooltipTrigger>();
            labelTip.SetDynamicText(() => "When ticked, it randomizes current freckles.");
            labelTip.MaxWidth = 300f;
            labelTip.Solid = true;
            label.raycastTarget = true;
        }

        private sealed class FreckleChanceClicks : MonoBehaviour, UnityEngine.EventSystems.IPointerClickHandler
        {
            internal Action<int> Changed;
            public void OnPointerClick(UnityEngine.EventSystems.PointerEventData eventData) =>
                Changed?.Invoke(eventData.button == UnityEngine.EventSystems.PointerEventData.InputButton.Right ? -1 : 1);
        }

        #region Randomize
        public void Randomize()
        {
            CharacterCreator.Instance.PauseAnimationUntilRendered();
            CharacterCreator.Instance.LockCameras();
            var recipeBeforeRandomization = RecipeManager.Instance.CurrentRecipe.CloneRuntime();
            Randomizer.Instance.Randomize
            (
                RecipeManager.Instance.CurrentRecipe,
                RecipeManager.Instance.GetArchetypeToRandomize(RecipeManager.Instance.CurrentRecipe),
                RecipeManager.Instance.BlendShapeTranslationSO,
                randomizeMask.HasFlag(RandomizerMask.Body),
                randomizeMask.HasFlag(RandomizerMask.Face),
                randomizeMask.HasFlag(RandomizerMask.Clothing),
                randomizeMask.HasFlag(RandomizerMask.ClothingColors),
                randomizeMask.HasFlag(RandomizerMask.Hair),
                randomizeMask.HasFlag(RandomizerMask.HairColor),
                randomizeMask.HasFlag(RandomizerMask.SkinTone),
                randomizeMask.HasFlag(RandomizerMask.Accessories),
                fullOutfitChance,
                accessoryChance,
                randomizeMask.HasFlag(RandomizerMask.Freckles) && SkinDetailFeature.Enabled,
                CreatorFreckles.Chance
            );

            // Expression isn't one of the toggleable mask categories — it always re-rolls from
            // whatever session-wide range the player has set in the Expressions category, regardless
            // of which other toggles are checked (RandomizeBody rolls from the archetype's own range,
            // which only matters for brand-new NPC creation, not this re-roll-in-place button).
            if (!RecipeManager.Instance.CurrentRecipe.IsArchetype)
            {
                RecipeManager.Instance.SetExpression(RecipeManager.Instance.SessionExpressionPosition, RecipeManager.Instance.SessionExpressionRadius);
                RecipeManager.Instance.SetMouthOpen(RecipeManager.Instance.SessionMouthOpenValue, RecipeManager.Instance.SessionExpressionRadius);
            }

            RecipeManager.Instance.NotifyRandomized(recipeBeforeRandomization, randomizeMask);

            CharacterCreator.Instance.UnlockCameras();

            OnRandomized?.Invoke(RecipeManager.Instance.CurrentRecipe, recipeBeforeRandomization, randomizeMask);
            RuntimeObjects.Destroy(recipeBeforeRandomization);
            Telemetry.Track("randomize", "mask", randomizeMask.ToString());
        }
        #endregion
    }
}
