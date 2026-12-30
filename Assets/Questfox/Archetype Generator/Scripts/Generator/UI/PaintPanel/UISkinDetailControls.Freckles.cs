using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    // The Freckles tab, top to bottom, by effort: pick a look (one click), adjust (three sliders), touch up (the brush),
    // fine-tune (a fold, closed at first).
    //   - Characters: Freckles on / off (hides every freckle and keeps the settings and the painting). Archetypes:
    //     Freckle chance (how often a character made from it gets freckles).
    //   - Look (characters only): one button per FreckleLooks look and a dice for a random one. Each click rolls the
    //     generated freckles anew; the painting and erasing stay.
    //   - Amount, Size, Tone.
    //   - Touch up: Paint, Erase, and Reset while something is painted or erased; the brush rows while a tool is on.
    //   - Fine-tune: Shape (Start point, Spread, Clusters), Face (the four face areas), Body (the four body areas),
    //     Pattern ID.
    // The panel always works on Freckle source Both (FrecklePainter.OnBoth turns older saves into it on their first edit).
    // While the freckles are off only the first row and a short note show.
    internal sealed partial class UISkinDetailControls
    {
        private readonly List<Action> _freckleRows = new();
        private FrecklePainter _painter;

        private void OnFreckleRows(Action update) => _freckleRows.Add(update);

        private void UpdateFreckleRows()
        {
            foreach (var update in _freckleRows) update();
        }

        private static SkinDetailSettings CurrentDetails
        {
            get
            {
                var manager = RecipeManager.Instance;
                return manager != null && manager.CurrentRecipe != null ? manager.CurrentRecipe.SkinColor.Details.Normalized() : SkinDetailSettings.Default;
            }
        }

        private static bool EditingArchetype => RecipeManager.Instance != null && RecipeManager.Instance.CurrentRecipe != null && RecipeManager.Instance.CurrentRecipe.IsArchetype;
        private static bool FrecklesShown => EditingArchetype || !CurrentDetails.FrecklesOff;

        // The looks in the order of the Look rows, with their button names.
        private static readonly (FreckleLooks.Look look, string name, string tip)[] LookButtons =
        {
            (FreckleLooks.Look.Dusting, "Nose dusting", "A light dusting of freckles on the nose and the inner cheeks."),
            (FreckleLooks.Look.Saddle, "Sun-kissed", "A sun-kissed band of freckles across the nose and onto the cheeks."),
            (FreckleLooks.Look.Cheeks, "Full cheeks", "Cheeks full of freckles, a little lighter on the nose."),
            (FreckleLooks.Look.Sprinkle, "Light sprinkle", "A few freckles sprinkled lightly and evenly over the face."),
            (FreckleLooks.Look.Heavy, "All over", "Lots of freckles over the whole face, the arms and the body."),
        };

        private const string LookTail = " \nAnother click generates new patterns.";

        private void BuildFreckles(Transform freckles)
        {
            Func<bool> shown = () => FrecklesShown;

            AddFreckleHeader(freckles);
            AddFreckleLooks(freckles);

            var amount = AddSlider(freckles, "Amount", d => d.Freckles, (d, v) => { d.Freckles = v; return d; }, true,
                "Freckle quantity. Low values put them on the nose and inner cheeks first; raising it spreads them outward. At 0 only the freckles you paint show.",
                "Freckle quantity.", CreatorLocks.Amount);
            var size = AddSlider(freckles, "Size", d => d.Size, (d, v) => { d.Size = v; return d; }, true,
                "How big each freckle is, painted ones too. Painted freckles grow or shrink where they are.",
                "The range of freckle sizes for characters made from this archetype.", CreatorLocks.Size);
            var tone = AddSlider(freckles, "Tone", d => d.Tone, (d, v) => { d.Tone = v; return d; }, true,
                "The colour of the freckles, from light ginger to dark brown, painted ones too. It moves along when you pick another skin colour.",
                "The range of freckle colours, from light ginger to dark brown, for characters made from this archetype. Used once the Amount range goes above 0; until then the tone follows the skin and hair.", CreatorLocks.Tone);
            foreach (var row in new[] { amount, size, tone }) { var r = row; OnFreckleRows(() => r.SetActive(shown())); }

            AddFrecklePaint(freckles, shown);

            // Fine-tune: one fold, closed at first, with titled groups instead of folds inside it (FineTuneGroup).
            var rows = new List<GameObject>();
            var shape = FineTuneGroup(freckles, "Shape", true);
            rows.Add(shape.gameObject);
            // Where nose and cheek freckles start: 0 at the nose tip and beside the nose, higher moves it up the bridge and out.
            var startPoint = AddSlider(shape, "Start point", d => d.FreckleStart, (d, v) => { d.FreckleStart = v; return d; }, true,
                "Freckle painting start points.\nLow: nose tip and inner cheeks. High: top of the nose and outer cheeks.", lockKey: "freckles/start");
            AddSlider(shape, "Spread", d => d.FreckleSpread, (d, v) => { d.FreckleSpread = v; return d; }, true,
                "How far freckles reach. \nLow: tight around the nose and cheeks. High: wider across the face.", lockKey: "freckles/spread");
            AddSlider(shape, "Clusters", d => d.FreckleClusters, (d, v) => { d.FreckleClusters = v; return d; }, true,
                "How much freckles bunch together. \nLow: even sprinkle. High: denser patches with gaps.", lockKey: "freckles/clusters");
            var face = FineTuneGroup(freckles, "Face");
            rows.Add(face.gameObject);
            AddSlider(face, "Nose", d => d.FreckleZones.x, (d, v) => { d.FreckleZones.x = v; return d; }, true,
                "Nose freckles: tip, sides and bridge.", lockKey: "freckles/nose");
            AddSlider(face, "Cheeks", d => d.FreckleZones.y, (d, v) => { d.FreckleZones.y = v; return d; }, true,
                "Cheek freckles, from beside the nose out to the ear and jaw.", lockKey: "freckles/cheeks");
            AddSlider(face, "Forehead", d => d.FreckleZones.z, (d, v) => { d.FreckleZones.z = v; return d; }, true,
                "Forehead and temple freckles.", lockKey: "freckles/forehead");
            AddSlider(face, "Chin & mouth", d => d.FreckleZones.w, (d, v) => { d.FreckleZones.w = v; return d; }, true,
                "Chin and mouth freckles.", lockKey: "freckles/chin");
            var body = FineTuneGroup(freckles, "Body");
            rows.Add(body.gameObject);
            AddSlider(body, "Torso", d => d.FreckleRegions.y, (d, v) => { d.FreckleRegions.y = v; return d; }, true,
                "Chest, back and belly freckles.", lockKey: "freckles/torso");
            AddSlider(body, "Arms", d => d.FreckleRegions.z, (d, v) => { d.FreckleRegions.z = v; return d; }, true,
                "Arm and shoulder freckles.", lockKey: "freckles/arms");
            AddSlider(body, "Legs", d => d.FreckleLegs, (d, v) => { d.FreckleLegs = v; return d; }, true,
                "Leg freckles.", lockKey: "freckles/legs");
            AddSlider(body, "Hands", d => d.FreckleRegions.w, (d, v) => { d.FreckleRegions.w = v; return d; }, true,
                "Hand freckles.", lockKey: "freckles/hands");
            var fineTuneOpen = AddFoldout(freckles, "Fine-tune", shown,
                () => EditingArchetype
                    ? "More control: shape, face areas and body."
                    : "More control: shape, face areas, body and pattern.",
                rows.ToArray());
            // While Start point is dragged, markers on the face show where the freckles start.
            FreckleStartPreview.Attach(startPoint.GetComponent<UISkinDetailSlider>());
            // The pattern, last in the fold (characters only; AddSeed hides it on archetypes).
            AddSeed(freckles, "Freckle pattern", d => d.Seed, (d, v) => { d.Seed = v; return d; }, true,
                "Dice: new freckle pattern. \nOr type a number: the same number always gives the same pattern.",
                () => FrecklesShown && fineTuneOpen());

            var note = CreateLabel(freckles, "Freckles are off. Settings and painting are kept.");
            note.name = "Freckles off note";
            note.fontSize *= NoteSize;
            { var c = note.color; c.a = NoteAlpha; note.color = c; }
#if UNITY_6000_0_OR_NEWER
            note.textWrappingMode = TextWrappingModes.Normal;
#else
            note.enableWordWrapping = true;
#endif
            note.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            OnFreckleRows(() => note.gameObject.SetActive(!FrecklesShown));
            UpdateFreckleRows();
        }

        // A group inside the Fine-tune fold: its title (one step quieter than Look and Touch up, with a rule to the
        // panel's edge) and its sliders, together on a faint rounded band (the panel buttons' own sprite). The rows sit
        // a little in from the band's left edge (the panel's scroll view clips anything left of the rows) and the band
        // reaches as far past their right end, so the sliders lose under 2 % of their width. Space above each group
        // sets the groups apart; the first sits closer to the fold's button. Round 9 (requester, 2026-11-22): the titles
        // alone did not read as dividers, nor show which sliders they belong to.
        private Transform FineTuneGroup(Transform parent, string title, bool first = false)
        {
            var group = new GameObject("Fine-tune " + title + " group", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            group.transform.SetParent(parent, false);
            var layout = group.GetComponent<VerticalLayoutGroup>();
            layout.childControlHeight = false;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = true;
            layout.spacing = 10;
            float gap = first ? GroupGapFirst : GroupGap;
            layout.padding = new RectOffset(Mathf.RoundToInt(BandInset), 0, Mathf.RoundToInt(gap), GroupPadBottom);
            group.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var band = new GameObject("Band", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            band.transform.SetParent(group.transform, false);
            band.GetComponent<LayoutElement>().ignoreLayout = true;
            var image = band.GetComponent<Image>();
            var button = _tabPrefab.GetComponent<Image>();
            if (button != null && button.sprite != null) { image.sprite = button.sprite; image.type = Image.Type.Sliced; image.pixelsPerUnitMultiplier = button.pixelsPerUnitMultiplier; }
            image.color = new Color(1f, 1f, 1f, BandAlpha);
            image.raycastTarget = false;
            var rect = (RectTransform)band.transform;
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(0f, 0f);
            rect.offsetMax = new Vector2(BandInset, -gap + 2f);

            var label = CreateHeading(group.transform, title, Heading.Sub, 8f);
            label.name = "Fine-tune " + title;
            return group.transform;
        }

        // The Fine-tune groups: space above a group (outside its band), below its last row (inside it), the rows' inset
        // in the band (and its reach past their right end), and its white (the UI blends in linear colour: .02 shows as
        // about a 14 % grey on the black panel).
        private const float GroupGap = 16f, GroupGapFirst = 6f, BandInset = 8f, BandAlpha = .02f;
        private const int GroupPadBottom = 6;

        // Characters: Freckles on / off. Archetypes: Freckle chance.
        private void AddFreckleHeader(Transform parent)
        {
            float height = ((RectTransform)_tabPrefab.transform).rect.height;
            var row = Row(parent, "Freckle switch", height);
            var onOff = AddTab(row.transform, "Freckles on");
            AddTooltip(onOff.gameObject, "Show or hide freckles. \nOff keeps every setting and the painting, switching back on brings the same freckles.");
            onOff.Button.onClick.AddListener(() => Change(d => { d.FrecklesOff = !d.FrecklesOff; return d; }));

            var chance = AddSlider(parent, "Freckle chance", d => d.HasFreckleChance ? d.FreckleChance : SkinDetailSettings.DefaultFreckleChance,
                (d, v) => { d.FreckleChance = v; d.HasFreckleChance = true; return d; }, true,
                "");
            var chanceSlider = chance.GetComponent<UISkinDetailSlider>();
            chanceSlider.SingleValue = true;
            chanceSlider.RandomizeButton.gameObject.SetActive(false);

            OnFreckleRows(() =>
            {
                bool archetype = EditingArchetype;
                row.SetActive(!archetype);
                chance.SetActive(archetype);
                bool on = !CurrentDetails.FrecklesOff;
                onOff.Populate(on ? "Freckles on" : "Freckles off");
                onOff.SetSelected(on);
            });
        }

        // Look: the five looks in two rows (three, then two and the dice). Actions, not states: no button stays selected.
        private void AddFreckleLooks(Transform parent)
        {
            float height = ((RectTransform)_tabPrefab.transform).rect.height;
            var title = CreateHeading(parent, "Look", Heading.Section);
            title.name = "Look label";
            AddTooltip(title, "");
            var first = Row(parent, "Freckle looks 1", height);
            var second = Row(parent, "Freckle looks 2", height);
            for (int i = 0; i < LookButtons.Length; i++)
            {
                var (look, name, tip) = LookButtons[i];
                var button = AddTab((i < 3 ? first : second).transform, name);
                AddTooltip(button.gameObject, tip + LookTail);
                button.Button.onClick.AddListener(() => FreckleDice.Roll(look));
            }
            var dice = AddTab(second.transform, "Random look");
            dice.Populate("");
            AddTooltip(dice.gameObject, "Random, picked to suit the skin and hair, with a new amount, freckle size, tone and pattern.");
            dice.Button.onClick.AddListener(() => FreckleDice.Roll());
            // The dice icon of the sliders, in the middle of the button.
            var icon = Instantiate(_sliderPrefab.RandomizeButton, dice.transform);
            icon.name = "Dice";
            icon.enabled = false;
            foreach (var graphic in icon.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
            icon.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            var iconRect = (RectTransform)icon.transform;
            float iconSize = Mathf.Max(1f, ((RectTransform)_sliderPrefab.RandomizeButton.transform).rect.height);
            iconRect.anchorMin = iconRect.anchorMax = iconRect.pivot = new Vector2(.5f, .5f);
            iconRect.anchoredPosition = Vector2.zero;
            // The dice sprite fills about half of its box: a box a little taller than the button gives a dice the size of the text.
            iconRect.localScale = Vector3.one * (height * 1.15f / iconSize);
            // Each look button as wide as its name, the space left shared out evenly, so every name gets the same margin;
            // the dice a narrow button.
            foreach (var row in new[] { first, second })
            {
                var layout = row.GetComponent<HorizontalLayoutGroup>();
                layout.childForceExpandWidth = false;
                layout.spacing = 8;
                foreach (Transform child in row.transform)
                {
                    var element = child.GetComponent<LayoutElement>();
                    if (element == null) continue;
                    if (child == dice.transform) { element.preferredWidth = height * 1.4f; element.flexibleWidth = .5f; continue; }
                    var label = child.GetComponentInChildren<TMP_Text>(true);
                    float text = label != null ? label.GetPreferredValues(label.text).x : 0f;
                    element.preferredWidth = text > 0f ? text : 11f * child.name.Length;
                    element.flexibleWidth = 1f;
                }
            }
            OnFreckleRows(() =>
            {
                bool visible = !EditingArchetype && FrecklesShown;
                title.gameObject.SetActive(visible);
                first.SetActive(visible);
                second.SetActive(visible);
            });
        }

        private static GameObject Row(Transform parent, string name, float height)
        {
            var row = new GameObject(name, typeof(RectTransform), typeof(HorizontalLayoutGroup));
            row.transform.SetParent(parent, false);
            ((RectTransform)row.transform).sizeDelta = new Vector2(0f, height);
            row.AddComponent<LayoutElement>().preferredHeight = height;
            var layout = row.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = 12;
            layout.childControlHeight = layout.childControlWidth = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            return row;
        }

        // One change to the freckles (one undo step).
        private void Change(Func<SkinDetailSettings, SkinDetailSettings> change)
        {
            var manager = RecipeManager.Instance;
            if (manager == null || manager.CurrentRecipe == null) return;
            manager.UpgradeLegacyFreckles();
            var details = change(FrecklePainter.OnBoth(manager.CurrentRecipe.SkinColor.Details.Normalized()));
            if (details.FrecklesOff && _painter != null) _painter.SetPainting(false);
            manager.SetSkinDetails(details);
            UpdateFreckleRows();
        }
    }
}
