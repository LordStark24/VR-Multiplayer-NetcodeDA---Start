using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal sealed partial class UISkinDetailControls : MonoBehaviour
    {
        private readonly List<Action<SkinDetailSettings>> _refresh = new();
        private UISkinDetailSlider _sliderPrefab;
        private TMP_InputField _inputPrefab;
        private UISkinDetailTab _tabPrefab;

        public static UISkinDetailControls Create(Transform parent, UISkinDetailSlider sliderPrefab,
            TMP_InputField inputPrefab, UISkinDetailTab tabPrefab)
        {
            // Age parked (SkinDetailFeature.AgeEnabled off): the section holds only the freckles and is called Freckles.
            var host = CreateSection(parent, SkinDetailFeature.AgeEnabled ? "Skin & Age" : "Freckles");
            host.GetComponent<VerticalLayoutGroup>().padding.top = 20;
            var controls = host.gameObject.AddComponent<UISkinDetailControls>();
            controls._sliderPrefab = sliderPrefab;
            controls._inputPrefab = inputPrefab;
            controls._tabPrefab = tabPrefab;
            controls.Build();
            return controls;
        }

        private void Build()
        {
            if (!SkinDetailFeature.AgeEnabled)
            {
                // Age parked: no Age & wrinkles tab and no age controls. With one section left there is no tab row; a
                // heading names it, and the Freckles controls are the same as in the tab.
                CreateHeading(transform, "Freckles", Heading.Block).name = "Freckles heading";
                BuildFreckles(CreateSection(transform, "Freckle controls", false));
                Refresh();
                return;
            }
            var tabs =new GameObject("Sections", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            tabs.transform.SetParent(transform, false);
            var layout = tabs.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = 30;
            layout.childControlHeight = layout.childControlWidth = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            var frecklesTab = AddTab(tabs.transform, "Freckles");
            var ageTab = AddTab(tabs.transform, "Age & wrinkles");
            var freckles = CreateSection(transform, "Freckle controls", false);
            var age = CreateSection(transform, "Age controls", false);
            frecklesTab.Button.onClick.AddListener(() => SelectSection(true));
            ageTab.Button.onClick.AddListener(() => SelectSection(false));

            BuildFreckles(freckles);

            AddSlider(age, "Age", d => d.Age, (d, v) => { d.Age = v; return d; });
            AddSlider(age, "Wrinkles", d => d.Wrinkles, (d, v) => { d.Wrinkles = v; return d; });
            AddSlider(age, "Pigment", d => d.Pigment, (d, v) => { d.Pigment = v; return d; });
            AddSlider(age, "Form", d => d.Form, (d, v) => { d.Form = v; return d; });
            AddSlider(age, "Expression wrinkles", d => d.ExpressionLines, (d, v) => { d.ExpressionLines = v; return d; });
            AddSlider(age, "Hair grey", d => d.HairGrey, (d, v) => { d.HairGrey = v; return d; });
            AddSeed(age, "Age pattern", d => d.AgeSeed, (d, v) => { d.AgeSeed = v; return d; });

            CreateLabel(age, "Age & wrinkle regions");
            AddSlider(age, "Face", d => d.Regions.x, (d, v) => { d.Regions.x = v; return d; });
            AddSlider(age, "Torso", d => d.Regions.y, (d, v) => { d.Regions.y = v; return d; });
            AddSlider(age, "Limbs", d => d.Regions.z, (d, v) => { d.Regions.z = v; return d; });
            AddSlider(age, "Hands", d => d.Regions.w, (d, v) => { d.Regions.w = v; return d; });
            SelectSection(true);
            Refresh();
            return;

            void SelectSection(bool showFreckles)
            {
                freckles.gameObject.SetActive(showFreckles);
                age.gameObject.SetActive(!showFreckles);
                frecklesTab.SetSelected(showFreckles);
                ageTab.SetSelected(!showFreckles);
            }
        }

        private static Transform CreateSection(Transform parent, string title, bool controlHeight = true)
        {
            var section = new GameObject(title, typeof(RectTransform), typeof(VerticalLayoutGroup));
            section.transform.SetParent(parent, false);
            var layout = section.GetComponent<VerticalLayoutGroup>();
            layout.childControlHeight = controlHeight;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = true;
            layout.spacing = 10;
            return section.transform;
        }

        private TMP_Text CreateLabel(Transform parent, string title) => CreateLabel(parent, _sliderPrefab, title);

        private static TMP_Text CreateLabel(Transform parent, UISkinDetailSlider sliderPrefab, string title)
        {
            var label = Instantiate(sliderPrefab.Title, parent);
            label.name = title;
            label.text = title;
            label.raycastTarget = false;
            return label;
        }

        // The panel's type levels, with the generator's own font (she restyles later):
        //   Block    the panel's title (Freckles): bold, a little larger than the slider names, space above it, like the
        //            Version History title.
        //   Section  the panel's parts (Look, Touch up): small capitals, bold, spaced, full white, with a rule from the
        //            title to the panel's right edge.
        //   Sub      the groups inside Fine-tune (Shape, Face, Body): the same small capitals one step quieter (a little
        //            smaller, a softer white, a thinner and fainter rule), each group on a faint band (FineTuneGroup).
        // Round 9 (requester, 2026-11-22: the Fine-tune titles did not read as dividers): the titles larger and brighter
        // (Sub was 0.72 of the slider names at half white), and the rules make each a real divider. Nothing smaller than
        // 0.8 of the slider names: most people use the creator in the editor's small Game view.
        // The slider and button names stay as they are (regular, sentence case, full white).
        // Also the archetype view's Glasses heading in the accessories panel (ArchetypeGlassesStyleWidget).
        internal enum Heading { Block, Section, Sub }

        private TMP_Text CreateHeading(Transform parent, string title, Heading level, float above = -1f) =>
            CreateHeading(parent, _sliderPrefab, title, level, above);

        internal static TMP_Text CreateHeading(Transform parent, UISkinDetailSlider sliderPrefab, string title, Heading level, float above = -1f)
        {
            var label = CreateLabel(parent, sliderPrefab, title);
            float size = label.fontSize, height = label.rectTransform.rect.height, rule = 0f, ruleAlpha = 0f;
            var colour = label.color;
            switch (level)
            {
                case Heading.Block:
                    label.fontStyle = FontStyles.Bold;
                    label.fontSize = size * 1.15f;
                    if (above < 0f) above = 4f;
                    break;
                case Heading.Section:
                    label.fontStyle = FontStyles.Bold | FontStyles.UpperCase;
                    label.fontSize = size * SectionSize;
                    label.characterSpacing = 8f;
                    colour.a = 1f;
                    if (above < 0f) above = 14f;
                    rule = 2f; ruleAlpha = .42f;
                    break;
                default:
                    label.fontStyle = FontStyles.Bold | FontStyles.UpperCase;
                    label.fontSize = size * SubSize;
                    label.characterSpacing = 6f;
                    colour.a = .82f;
                    if (above < 0f) above = 6f;
                    rule = 1.5f; ruleAlpha = .24f;
                    break;
            }
            label.color = colour;
            // The space above is part of the label's own box, the text at its foot: its height for the rows that keep their
            // own size, and a layout element for a parent that sizes its rows.
            label.alignment = TextAlignmentOptions.BottomLeft;
            var rect = label.rectTransform;
            float total = Mathf.Max(height, label.fontSize * 1.2f) + above;
            rect.sizeDelta = new Vector2(rect.sizeDelta.x, total);
            var element = label.gameObject.AddComponent<LayoutElement>();
            element.minHeight = element.preferredHeight = total;
            if (rule > 0f) AddRule(label, rule, new Color(colour.r, colour.g, colour.b, ruleAlpha));
            return label;
        }

        private const float SectionSize = .9f, SubSize = .84f;

        // A thin line from just after the title to the right edge of the panel, at the middle of the capitals.
        private static void AddRule(TMP_Text label, float thickness, Color colour)
        {
            var line = new GameObject("Rule", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            line.transform.SetParent(label.transform, false);
            line.GetComponent<LayoutElement>().ignoreLayout = true;
            var image = line.GetComponent<Image>();
            image.color = colour;
            image.raycastTarget = false;
            var rect = (RectTransform)line.transform;
            float width = label.GetPreferredValues(label.text).x;
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(0f, .5f);
            // The capitals' middle: the text sits on the box's foot, its baseline a descender above it.
            float baseline = -label.font.faceInfo.descentLine / label.font.faceInfo.pointSize * label.fontSize;
            float capsMiddle = baseline + label.font.faceInfo.capLine / label.font.faceInfo.pointSize * label.fontSize * .5f;
            rect.offsetMin = new Vector2(width + 12f, capsMiddle - thickness * .5f);
            rect.offsetMax = new Vector2(0f, capsMiddle + thickness * .5f);
        }

        // Shortcuts are red in every freckle tooltip and hint line: the key with its verb ("Hold Shift", "Ctrl+Z",
        // "[ and ]", "Right-drag", the wheel). A soft warm red that reads on the tooltip's grey and on the black panel
        // (pure red is too dark on the grey), in bold to lift it off the grey, and never broken across two lines.
        internal const string ShortcutColour = "#FF8F7E";
        internal static string Key(string phrase) => $"<color={ShortcutColour}><b>{phrase.Replace(' ', ' ')}</b></color>";

        // A tooltip on a control's name (the generator's own, after half a second of hovering).
        private static void AddTooltip(Graphic target, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            target.raycastTarget = true;
            AddTooltip(target.gameObject, text);
        }

        // On a whole button: its own graphics already take the pointer, and a hover anywhere on it reaches its root.
        private static void AddTooltip(GameObject target, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            AddTooltip(target, () => text);
        }

        // A text that depends on what is being edited (a character or an archetype).
        private static void AddTooltip(GameObject target, Func<string> text)
        {
            var trigger = target.AddComponent<UITooltipTrigger>();
            trigger.SetDynamicText(text);
            trigger.MaxWidth = TooltipWidth;
            trigger.Solid = true;
        }

        private const float TooltipWidth = 300f;

        private UISkinDetailTab AddTab(Transform parent, string title)
        {
            var tab = Instantiate(_tabPrefab, parent);
            tab.name = title;
            tab.Populate(title);
            var size = tab.gameObject.AddComponent<LayoutElement>();
            size.preferredHeight = ((RectTransform)_tabPrefab.transform).rect.height;
            size.preferredWidth = 0;
            size.flexibleWidth = 1;
            return tab;
        }

        private GameObject AddSeed(Transform parent, string title, Func<SkinDetailSettings, int> read,
            Func<SkinDetailSettings, int, SkinDetailSettings> write, bool upgradeFreckles = false, string tooltip = null, Func<bool> visible = null)
        {
            var row = new GameObject(title, typeof(RectTransform));
            row.SetActive(false);
            row.transform.SetParent(parent, false);
            CopyPlacement((RectTransform)row.transform, (RectTransform)_sliderPrefab.transform);
            AddTooltip(CreateLabel(row.transform, "Pattern ID"), tooltip);
            var input = Instantiate(_inputPrefab, row.transform);
            input.name = "Pattern ID";
            input.contentType = TMP_InputField.ContentType.IntegerNumber;
            input.characterLimit = 11;
            input.textComponent.alignment = TextAlignmentOptions.Left;
            if (input.placeholder != null) input.placeholder.gameObject.SetActive(false);
            var inputRect = (RectTransform)input.transform;
            CopyPlacement(inputRect, _sliderPrefab.ValueRect);
            var randomize = Instantiate(_sliderPrefab.RandomizeButton, row.transform);
            randomize.name = "New pattern";
            randomize.onClick.AddListener(() => SetSeed(RecipeRandom.NewSeed()));
            input.onEndEdit.AddListener(ApplyInput);
            _refresh.Add(details =>
            {
                row.SetActive(!RecipeManager.Instance.CurrentRecipe.IsArchetype && (visible == null || visible()));
                if (!input.isFocused) input.SetTextWithoutNotify(read(details).ToString(CultureInfo.InvariantCulture));
            });
            row.SetActive(true);
            if (visible != null) OnFreckleRows(() => row.SetActive(!RecipeManager.Instance.CurrentRecipe.IsArchetype && visible()));
            return row;

            void ApplyInput(string text)
            {
                var manager = RecipeManager.Instance;
                if (manager == null || manager.CurrentRecipe.IsArchetype) return;
                var details = manager.CurrentRecipe.SkinColor.Details.Normalized();
                if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seed) && seed != read(details))
                    SetSeed(seed);
                input.SetTextWithoutNotify(read(manager.CurrentRecipe.SkinColor.Details.Normalized()).ToString(CultureInfo.InvariantCulture));
            }

            void SetSeed(int seed)
            {
                var manager = RecipeManager.Instance;
                if (upgradeFreckles) manager.UpgradeLegacyFreckles();
                var details = manager.CurrentRecipe.SkinColor.Details.Normalized();
                if (upgradeFreckles) details = FrecklePainter.OnBoth(details);
                manager.SetSkinDetails(write(details, seed));
            }
        }

        // A header that shows or hides the rows under it (closed at first, so the main freckle controls stay short).
        // The header and its rows also follow visible (the block they belong to). Returns whether it is open, for rows
        // that keep their own visibility (they follow it on the next freckle row update, which a click on the header runs).
        private Func<bool> AddFoldout(Transform parent, string title, Func<bool> visible, Func<string> tooltip, params GameObject[] rows)
        {
            var header = Instantiate(_tabPrefab, parent);
            header.name = title;
            var size = header.gameObject.AddComponent<LayoutElement>();
            size.preferredHeight = ((RectTransform)_tabPrefab.transform).rect.height;
            if (tooltip != null) AddTooltip(header.gameObject, tooltip);
            bool open = false;
            header.Button.onClick.AddListener(() => { open = !open; UpdateFreckleRows(); });
            // The rows were made just before the header: put the header in front of them.
            header.transform.SetSiblingIndex(rows[0].transform.GetSiblingIndex());
            OnFreckleRows(Show);
            Show();
            return () => open;

            void Show()
            {
                bool shown = visible();
                header.Populate((open ? "- " : "+ ") + title);
                header.SetSelected(open);
                header.gameObject.SetActive(shown);
                foreach (var row in rows) row.SetActive(shown && open);
            }
        }

        private GameObject AddSlider(Transform parent, string title,
            Func<SkinDetailSettings, float> read, Func<SkinDetailSettings, float, SkinDetailSettings> write,
            bool upgradeFreckles = false, string tooltip = null, string archetypeTooltip = null, string lockKey = null)
        {
            var min = read(SkinDetailSettings.MinimumValues);
            var max = read(SkinDetailSettings.MaximumValues);
            var slider = Instantiate(_sliderPrefab, parent);
            slider.name = title;
            slider.Populate(title, min, max, ApplyValue, PreviewValue, RandomizeValue);
            if (archetypeTooltip == null) AddTooltip(slider.Title, tooltip);
            else
            {
                slider.Title.raycastTarget = true;
                AddTooltip(slider.Title.gameObject, () => RecipeManager.Instance != null && RecipeManager.Instance.CurrentRecipe != null
                    && RecipeManager.Instance.CurrentRecipe.IsArchetype ? archetypeTooltip : tooltip);
            }
            var padlock = lockKey != null ? AddLock(slider, lockKey) : null;
            _refresh.Add(RefreshSlider);
            return slider.gameObject;

            void RefreshSlider(SkinDetailSettings details)
            {
                var value = new RangedFloat(read(details), read(details.GetUpperBounds()));
                slider.Refresh(value);
                if (padlock != null) ShowLock(slider, padlock);
            }

            void ApplyValue(RangedFloat value)
            {
                var manager = RecipeManager.Instance;
                if (upgradeFreckles) manager.UpgradeLegacyFreckles();
                var details = manager.CurrentRecipe.SkinColor.Details.Normalized();
                // The freckle rows edit freckles as Both (older saves made as Generated or Painted turn into it, looking the same).
                if (upgradeFreckles) details = FrecklePainter.OnBoth(details).Normalized();
                var maximum = write(details.GetUpperBounds(), value.Max);
                details = write(details, value.Min);
                if (manager.CurrentRecipe.IsArchetype) details = details.WithUpperBounds(maximum);
                else details.HasUpperBounds = false;
                manager.SetSkinDetails(details);
            }

            void PreviewValue(float value)
            {
                var manager = RecipeManager.Instance;
                manager.PreviewSkinDetails(details => PreviewAmount(details, value));
            }

            void RandomizeValue()
            {
                var manager = RecipeManager.Instance;
                if (!manager.CurrentRecipe.IsArchetype && CreatorLocks.IsLocked(lockKey)) return;
                var archetype = manager.CurrentRecipe.IsArchetype ? manager.CurrentRecipe : manager.CurrentRecipe.BaseArchetype;
                var lower = min;
                var upper = max;
                if (archetype != null)
                {
                    var settings = archetype.SkinColor.Details.WithDefaultRanges();
                    lower = read(settings);
                    upper = read(settings.GetUpperBounds());
                }
                if (manager.CurrentRecipe.IsArchetype)
                    manager.PreviewSkinDetails(details => PreviewAmount(details, UnityEngine.Random.Range(lower, upper)));
                else ApplyValue((RangedFloat)UnityEngine.Random.Range(lower, upper));
            }

            SkinDetailSettings PreviewAmount(SkinDetailSettings details, float value)
            {
                if (upgradeFreckles && details.FreckleMode == FreckleMode.Legacy)
                {
                    details.FreckleMode = FreckleMode.Procedural;
                    var skin = RecipeManager.Instance.CurrentRecipe.SkinColor;
                    details.Freckles = skin.UsedTextures != null && skin.UsedTextures.Contains(1) ? 1 : 0;
                }
                return write(details, value);
            }
        }

        // A padlock right beside the row's dice, on its left, at the dice's height above the track's right end, where the
        // track keeps its full length like the Body sliders' (UILockToggle; characters only, CreatorLocks).
        private static UILockToggle AddLock(UISkinDetailSlider slider, string key)
        {
            var dice = (RectTransform)slider.RandomizeButton.transform;
            var padlock = UILockToggle.Create(dice.parent, key);
            var rect = padlock.Rect;
            rect.anchorMin = dice.anchorMin;
            rect.anchorMax = dice.anchorMax;
            rect.pivot = new Vector2(1f, dice.pivot.y);
            float width = dice.rect.width * LockWidth;
            rect.sizeDelta = new Vector2(width, dice.rect.height);
            rect.anchoredPosition = new Vector2(dice.anchoredPosition.x - dice.rect.width * dice.pivot.x - LockGap, dice.anchoredPosition.y);
            AddTooltip(padlock.gameObject, "Lock: looks, dice and Randomize keep this value.");
            padlock.Changed = _ => ShowLock(slider, padlock);
            return padlock;
        }

        // The padlock shows on characters; a locked row's dice goes dim and does nothing.
        private static void ShowLock(UISkinDetailSlider slider, UILockToggle padlock)
        {
            bool character = RecipeManager.Instance != null && RecipeManager.Instance.CurrentRecipe != null && !RecipeManager.Instance.CurrentRecipe.IsArchetype;
            padlock.gameObject.SetActive(character);
            padlock.Refresh();
            bool off = character && padlock.Locked;
            var dice = slider.RandomizeButton;
            dice.interactable = !off;
            var group = dice.GetComponent<CanvasGroup>();
            if (group == null) group = dice.gameObject.AddComponent<CanvasGroup>();
            group.alpha = off ? DimDice : 1f;
        }

        // The padlock's width (of the dice's), the space between them, and a locked row's dice.
        private const float LockWidth = .8f, LockGap = 2f, DimDice = .3f;

        private static void CopyPlacement(RectTransform target, RectTransform source)
        {
            target.anchorMin = source.anchorMin;
            target.anchorMax = source.anchorMax;
            target.pivot = source.pivot;
            target.anchoredPosition = source.anchoredPosition;
            target.sizeDelta = source.sizeDelta;
        }

        public void Refresh()
        {
            var skin = RecipeManager.Instance.CurrentRecipe.SkinColor;
            var details = skin.Details.Normalized();
            if (details.FreckleMode == FreckleMode.Legacy)
            {
                details.Freckles = skin.UsedTextures != null && skin.UsedTextures.Contains(1) ? 1 : 0;
                // An archetype from before the freckle controls: its Freckle chance shows the share of its characters
                // that get the old freckles (the value a first freckle change keeps, CharacterRecipeSO.UpgradeLegacyFreckles).
                float legacyShare = RecipeManager.Instance.CurrentRecipe.IsArchetype ? SkinDetailSettings.LegacyFreckleShare(skin.Details, skin.UsedTextures) : 0f;
                if (legacyShare > 0f && !details.HasFreckleChance) { details.HasFreckleChance = true; details.FreckleChance = legacyShare; }
            }
            foreach (var refresh in _refresh) refresh(details);
            UpdateFreckleRows();
        }
    }
}
