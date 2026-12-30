using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    // "Glasses" under the hat style box in the creator's accessories panel, for archetypes only: two sliders in the look
    // of the archetype view's freckle rows (the skin panel's slider prefab and its section heading).
    //   How many wear them low: one thumb, the share of the archetype's glasses wearers that wear them low (Chance).
    //   How low: two thumbs, the stretch down the nose each of those rolls a spot in (Min and Max). A roll past
    //   GlassesStyleSettings.SnapAbove goes all the way down, so the stretch from there to the end is one step, marked on
    //   the track, and a thumb let go inside it jumps to the end.
    // They edit the archetype's glasses rule (GlassesStyleSettings' Chance, Min and Max) and nothing else: the roll code is
    // the same, and a rule saved with the earlier pills shows its own numbers. The rule an archetype without one rolls
    // (3 in 10, 0.3 to 1) shows as those positions; left there (or put back), the file holds no rule, as before.
    internal class ArchetypeGlassesStyleWidget : MonoBehaviour
    {
        // ---------- what the sliders show and write ----------

        // A rule saved as Off (no glasses worn low, whatever the tool says) shows as 0 %.
        internal static float ChanceShown(GlassesStyleSettings rule)
        {
            if (rule == null) return GlassesStyleSettings.DefaultChance;
            return rule.Mode == GlassesStyleMode.Off ? 0f : rule.Chance;
        }

        internal static RangedFloat RangeShown(GlassesStyleSettings rule)
        {
            if (rule == null) return new RangedFloat(GlassesStyleSettings.DefaultMin, GlassesStyleSettings.DefaultMax);
            return new RangedFloat(Mathf.Min(rule.Min, rule.Max), Mathf.Max(rule.Min, rule.Max));
        }

        // The rule with a new share, in whole percent. A rule saved as Off stays Off at 0 %; raised above it, the choice
        // goes back to the tool's setting (Default), so a spawner set to Off still keeps every pair as made.
        internal static GlassesStyleSettings WithChance(GlassesStyleSettings current, float chance)
        {
            var rule = (current ?? new GlassesStyleSettings()).Copy();
            chance = Mathf.Round(Mathf.Clamp01(chance) * 100f) / 100f;
            if (rule.Mode == GlassesStyleMode.Off)
            {
                if (chance <= 0f) return rule;
                rule.Mode = GlassesStyleMode.Default;
            }
            rule.Chance = chance;
            return rule;
        }

        // The rule with a new stretch. A thumb that moved goes to a hundredth, and past the snap point to the end; a thumb
        // that stayed keeps its value (so a rule written by hand changes only where it is dragged).
        internal static GlassesStyleSettings WithRange(GlassesStyleSettings current, float min, float max)
        {
            var rule = (current ?? new GlassesStyleSettings()).Copy();
            var shown = RangeShown(rule);
            if (min > max) (min, max) = (max, min);
            rule.Min = Thumb(min, shown.Min);
            rule.Max = Thumb(max, shown.Max);
            return rule;
        }

        internal static float Thumb(float value, float was) =>
            value == was ? was : GlassesStyleSettings.Snapped(GlassesStyleSettings.Clean(value));

        // ---------- state ----------

        RecipeManager _manager;
        UISkinDetailSlider _prefab;
        VerticalLayoutGroup _layout;
        bool _built, _shown;
        GameObject _heading;
        UISkinDetailSlider _chance, _range;
        CanvasGroup _rangeRow, _rangeTrack;

        // Adds the rows right after the hat style box (or moves them there when the panel is rebuilt). sliderPrefab: the
        // skin panel's slider (UICategoryAccessories' Glasses Rule Slider Prefab); without it nothing is shown.
        public static ArchetypeGlassesStyleWidget Attach(Transform after, UISkinDetailSlider sliderPrefab)
        {
            if (after == null || after.parent == null || sliderPrefab == null) return null;
            var parent = after.parent;
            var existing = parent.GetComponentInChildren<ArchetypeGlassesStyleWidget>(true);
            if (existing == null)
            {
                var go = new GameObject("Archetype Glasses Style", typeof(RectTransform));
                go.layer = after.gameObject.layer;
                go.transform.SetParent(parent, false);
                existing = go.AddComponent<ArchetypeGlassesStyleWidget>();
                existing._prefab = sliderPrefab;
            }
            existing.transform.SetSiblingIndex(after.GetSiblingIndex() + 1);
            existing.Refresh();
            return existing;
        }

        void Awake()
        {
            var rect = (RectTransform)transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            // The rows keep the prefab's height; the panel's layout reads this group's height (none while hidden).
            _layout = gameObject.AddComponent<VerticalLayoutGroup>();
            _layout.childControlHeight = false;
            _layout.childControlWidth = true;
            _layout.childForceExpandHeight = false;
            _layout.childForceExpandWidth = true;
            _layout.spacing = 10;
        }

        void Start()
        {
            _manager = RecipeManager.Instance;
            if (_manager != null)
            {
                _manager.OnRecipeChanged += OnRecipeChanged;
                _manager.OnGlassesStyleChanged += OnGlassesStyleChanged;
                _manager.OnEditorModeChanged += OnEditorModeChanged;
            }
            Refresh();
        }

        void OnDestroy()
        {
            if (ReferenceEquals(_manager, null)) return;
            _manager.OnRecipeChanged -= OnRecipeChanged;
            _manager.OnGlassesStyleChanged -= OnGlassesStyleChanged;
            _manager.OnEditorModeChanged -= OnEditorModeChanged;
        }

        void OnEnable() => Refresh();
        void OnRecipeChanged(RecipeChange change) => Refresh();
        void OnGlassesStyleChanged(CharacterRecipeSO recipe) => Refresh();
        void OnEditorModeChanged(bool designer) => Refresh();

        static CharacterRecipeSO Recipe => RecipeManager.Instance != null ? RecipeManager.Instance.CurrentRecipe : null;

        public void Refresh()
        {
            var recipe = Recipe;
            if (recipe == null || _layout == null || _prefab == null) return;
            if (!_built) Build();
            _shown = recipe.IsArchetype;
            _heading.SetActive(_shown);
            _chance.gameObject.SetActive(_shown);
            _range.gameObject.SetActive(_shown);
            _layout.padding = new RectOffset(0, 0, _shown ? 6 : 0, _shown ? 10 : 0);
            if (!_shown) return;
            var rule = recipe.GlassesStyle;
            float chance = ChanceShown(rule);
            _chance.Refresh(chance);
            _range.Refresh(RangeShown(rule));
            // At 0 % how low has no effect: dimmed, and its thumbs don't move (its name keeps its tooltip).
            bool used = chance > 0f;
            _rangeRow.alpha = used ? 1f : 0.45f;
            _rangeTrack.blocksRaycasts = used;
        }

        // ---------- the rows ----------

        void Build()
        {
            _built = true;
            _heading = UISkinDetailControls.CreateHeading(transform, _prefab, "Glasses", UISkinDetailControls.Heading.Section).gameObject;
            _heading.name = "Glasses heading";

            _chance = Row("How many wear them low", single: true, value => Write(WithChance(Recipe.GlassesStyle, value.Min)), _ => { }, () =>
                string.Format(CultureInfo.InvariantCulture, "How many wear them lower down the nose: {0:0} %.", ChanceShown(Recipe?.GlassesStyle) * 100f));

            // While a thumb is dragged inside the snap stretch it shows at the end, where it will land.
            _range = Row("How low", single: false, value => Write(WithRange(Recipe.GlassesStyle, value.Min, value.Max)), _ => ShowSnap(), () =>
                ChanceShown(Recipe?.GlassesStyle) > 0f
                    ? "How far down the nose, from normal to fully down. \nPast the mark: fully down."
                    : "How far down the nose. \nNo effect at 0 %.");
            _rangeRow = _range.gameObject.AddComponent<CanvasGroup>();
            _rangeTrack = _range.Range.gameObject.AddComponent<CanvasGroup>();
            MarkSnap(_range.Range);
        }

        void ShowSnap()
        {
            var held = _range.Range.Value;
            var shown = RangeShown(Recipe?.GlassesStyle);
            float min = held.Min > GlassesStyleSettings.SnapAbove && held.Min != shown.Min ? 1f : held.Min;
            float max = held.Max > GlassesStyleSettings.SnapAbove && held.Max != shown.Max ? 1f : held.Max;
            if (min != held.Min || max != held.Max) _range.Range.SetValue(new RangedFloat(min, max));
        }

        UISkinDetailSlider Row(string title, bool single, Action<RangedFloat> write, Action<float> preview, Func<string> tooltip)
        {
            var slider = Instantiate(_prefab, transform);
            slider.name = title;
            slider.SingleValue = single;
            slider.Populate(title, 0f, 1f, write, preview, () => { });
            // Nothing to roll here: the archetype's previews roll their own glasses under the rule.
            slider.RandomizeButton.gameObject.SetActive(false);
            slider.Title.raycastTarget = true;
            var trigger = slider.Title.gameObject.AddComponent<UITooltipTrigger>();
            trigger.SetDynamicText(tooltip);
            trigger.MaxWidth = 300f;
            trigger.Solid = true;
            return slider;
        }

        void Write(GlassesStyleSettings rule)
        {
            var recipe = Recipe;
            if (recipe == null || !recipe.IsArchetype) return;
            RecipeManager.Instance?.SetArchetypeGlassesRule(rule);
            // A drag that ends where the rule already was changes nothing, but the thumbs go back to its numbers.
            Refresh();
        }

        // The snap stretch on the How low track, from SnapAbove to the end: a faint band in the fill's own shape and space
        // (so it ends where the track ends), drawn under the fill, and a line where it starts, drawn over it, so it reads
        // as one step (fully down) and not as more spots.
        static void MarkSnap(RangedSlider slider)
        {
            var fill = slider.Fill;
            var space = fill != null ? fill.parent as RectTransform : slider.Track;
            if (space == null) return;
            var fillImage = fill != null ? fill.GetComponent<Image>() : null;
            int fillIndex = fill != null ? fill.GetSiblingIndex() : 0;

            var band = Piece(space, "Fully down", new Color(1f, 1f, 1f, 0.16f));
            if (fillImage != null && fillImage.sprite != null)
            {
                band.sprite = fillImage.sprite;
                band.type = fillImage.type;
                band.pixelsPerUnitMultiplier = fillImage.pixelsPerUnitMultiplier;
            }
            band.transform.SetSiblingIndex(fillIndex);
            var rect = band.rectTransform;
            rect.anchorMin = new Vector2(GlassesStyleSettings.SnapAbove, 0f);
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;

            // Mid grey: it shows on the dark track and on the light fill alike.
            var mark = Piece(space, "Snap mark", new Color(0.5f, 0.5f, 0.5f, 1f));
            if (fill != null) mark.transform.SetSiblingIndex(fill.GetSiblingIndex() + 1);
            var markRect = mark.rectTransform;
            markRect.anchorMin = new Vector2(GlassesStyleSettings.SnapAbove, 0f);
            markRect.anchorMax = new Vector2(GlassesStyleSettings.SnapAbove, 1f);
            markRect.pivot = new Vector2(0.5f, 0.5f);
            markRect.sizeDelta = new Vector2(2f, 8f);
            markRect.anchoredPosition = Vector2.zero;
        }

        static Image Piece(RectTransform parent, string name, Color colour)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.color = colour;
            image.raycastTarget = false;
            return image;
        }

        // ---------- for checks (dev tools) ----------
        internal bool Shown => _shown;
        internal UISkinDetailSlider ChanceSlider => _chance;
        internal UISkinDetailSlider RangeSlider => _range;
        internal void SetForChecks(float chance, float min, float max)
        {
            Write(WithChance(Recipe.GlassesStyle, chance));
            Write(WithRange(Recipe.GlassesStyle, min, max));
        }
    }
}
