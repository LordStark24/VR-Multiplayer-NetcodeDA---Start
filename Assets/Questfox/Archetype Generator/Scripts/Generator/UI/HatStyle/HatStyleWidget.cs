using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Painter = QFS.HatStyleShapes.Painter;

namespace QFS
{
    // "Hat style" under the hats in the creator's accessories panel. Built entirely in code (no prefab or texture), so it
    // follows the panel's scaling and style. Character view: the hat style gizmo (HatStyleGizmo, shared with the floating
    // panel: a puck to tip the hat, a ring to turn it, sliders for depth, size and width), personality chips to try a
    // way of wearing it, and the "Random hats" switch for the creator's own rolls. Archetype view: how the archetype's
    // characters roll a style.
    internal class HatStyleWidget : MonoBehaviour
    {
        // ---------- look ----------
        static readonly Color Ink = new Color(1f, 1f, 1f, 0.95f);
        static readonly Color Soft = new Color(1f, 1f, 1f, 0.55f);
        static readonly Color Panel = new Color(1f, 1f, 1f, 0.10f);
        static readonly Color Accent = new Color(0.19f, 0.44f, 0.76f, 1f);

        const float ContentWidth = 430f;
        // The gizmo under the header, drawn this much bigger than its design; "Wear it as" under it.
        const float GizmoTop = 42f, GizmoScale = 1.2f;
        const float WearTop = GizmoTop + HatStyleGizmo.DesignHeight * GizmoScale + 3f;

        // ---------- state ----------
        RecipeManager _manager;
        TMP_FontAsset _font;
        bool _archetype;
        bool _hasHat;
        string _hatId;
        HatProfile _profile = HatProfiles.Other;
        HatStyle _style;
        string _personality = "";
        bool _editing;
        bool _built;

        RectTransform _content;
        LayoutElement _layout;
        HatStyleShapes _background;
        TextMeshProUGUI _title, _subtitle;
        string _gizmoHat;
        HatStyle? _gizmoStyle;
        HatStyleWidgetShown? _shown;

        // Character view parts.
        RectTransform _characterView;
        HatStyleGizmo _gizmo;
        CanvasGroup _controlsGroup;
        readonly List<(HatStyleControl Control, HatStyleShapes Shape, string Id, TextMeshProUGUI Label)> _wearChips = new List<(HatStyleControl, HatStyleShapes, string, TextMeshProUGUI)>();
        readonly List<(HatStyleControl Control, HatStyleShapes Shape, HatStyleMode Mode, TextMeshProUGUI Label)> _creatorModes = new List<(HatStyleControl, HatStyleShapes, HatStyleMode, TextMeshProUGUI)>();
        RectTransform _wearGrid;
        TextMeshProUGUI _noHatNote;

        // Archetype view parts.
        RectTransform _archetypeView;
        readonly List<(HatStyleControl Control, HatStyleShapes Shape, HatStyleMode Mode, TextMeshProUGUI Label)> _archetypeModes = new List<(HatStyleControl, HatStyleShapes, HatStyleMode, TextMeshProUGUI)>();
        readonly List<(HatStyleControl Control, HatStyleShapes Shape, string Id, TextMeshProUGUI Label)> _weightChips = new List<(HatStyleControl, HatStyleShapes, string, TextMeshProUGUI)>();
        RectTransform _weightGrid;
        TextMeshProUGUI _archetypeNote;

        // ---------- creation ----------

        // Adds the widget right after the hat options (or moves it there when the panel is rebuilt).
        public static HatStyleWidget Attach(Transform hatOptions, TMP_Text fontSource)
        {
            if (hatOptions == null || hatOptions.parent == null) return null;
            var parent = hatOptions.parent;
            var existing = parent.GetComponentInChildren<HatStyleWidget>(true);
            if (existing == null)
            {
                var go = new GameObject("Hat Style", typeof(RectTransform));
                go.layer = hatOptions.gameObject.layer;
                go.transform.SetParent(parent, false);
                existing = go.AddComponent<HatStyleWidget>();
                existing._font = fontSource != null ? fontSource.font : TMP_Settings.defaultFontAsset;
            }
            existing.transform.SetSiblingIndex(hatOptions.GetSiblingIndex() + 1);
            existing.Refresh();
            return existing;
        }

        void Awake()
        {
            var rect = (RectTransform)transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            gameObject.AddComponent<Canvas>();
            gameObject.AddComponent<GraphicRaycaster>();
            _layout = gameObject.AddComponent<LayoutElement>();
            _layout.flexibleWidth = 1f;
            _background = Shapes(rect, "Background", Vector2.zero, Vector2.zero);
            Stretch(_background.rectTransform);
            _background.raycastTarget = false;
            _background.Paint = p =>
            {
                var r = _background.rectTransform.rect;
                var box = new Rect(r.xMin + 4f, r.yMin + 4f, r.width - 8f, r.height - 8f);
                p.Fill(Painter.RoundRect(box, 18f), Panel);
                p.Stroke(Painter.RoundRect(box, 18f), 1.5f, new Color(1f, 1f, 1f, 0.28f), true);
            };
            _content = Child(rect, "Content");
            _content.anchorMin = _content.anchorMax = new Vector2(0.5f, 1f);
            _content.pivot = new Vector2(0.5f, 1f);
            _content.sizeDelta = new Vector2(ContentWidth, 10f);
        }

        void Start()
        {
            _manager = RecipeManager.Instance;
            if (_manager != null)
            {
                _manager.OnRecipeChanged += OnRecipeChanged;
                _manager.OnHatStyleChanged += OnHatStyleChanged;
                _manager.OnAccessoriesAdded += OnAccessoryChanged;
                _manager.OnAccessoriesRemoved += OnAccessoryChanged;
                _manager.OnEditorModeChanged += OnEditorModeChanged;
            }
            Refresh();
        }

        void OnDestroy()
        {
            if (ReferenceEquals(_manager, null)) return;
            _manager.OnRecipeChanged -= OnRecipeChanged;
            _manager.OnHatStyleChanged -= OnHatStyleChanged;
            _manager.OnAccessoriesAdded -= OnAccessoryChanged;
            _manager.OnAccessoriesRemoved -= OnAccessoryChanged;
            _manager.OnEditorModeChanged -= OnEditorModeChanged;
        }

        void OnEnable()
        {
            if (!s_shown.Contains(this)) s_shown.Add(this);
            Refresh();
        }

        void OnDisable() { EndEdit(); s_shown.Remove(this); }
        void OnRectTransformDimensionsChange() { if (_built) FitWidth(); }

        // ---------- where the cursor is (read by the preview character's gaze) ----------

        static readonly List<HatStyleWidget> s_shown = new List<HatStyleWidget>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_shown.Clear();

        // The box is in its character view with a hat to style (not the archetype view, not greyed out).
        internal bool Styles => !_archetype && _hasHat;

        // The cursor is on a box that styles a hat, in the part of its scroll list that is in view.
        internal static bool IsUnder(Vector2 screen)
        {
            foreach (var widget in s_shown)
            {
                if (widget == null || !widget.isActiveAndEnabled || !widget.Styles) continue;
                var canvas = widget.GetComponentInParent<Canvas>();
                canvas = canvas != null ? canvas.rootCanvas : null;
                var uiCam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
                if (!RectTransformUtility.RectangleContainsScreenPoint((RectTransform)widget.transform, screen, uiCam)) continue;
                var scroll = widget.GetComponentInParent<ScrollRect>();
                var viewport = scroll == null ? null : scroll.viewport != null ? scroll.viewport : (RectTransform)scroll.transform;
                if (viewport != null && !RectTransformUtility.RectangleContainsScreenPoint(viewport, screen, uiCam)) continue;
                return true;
            }
            return false;
        }

        void OnRecipeChanged(RecipeChange change) => Refresh();
        void OnHatStyleChanged(CharacterRecipeSO recipe) { if (!_editing) Refresh(); }
        void OnAccessoryChanged(CharacterRecipeSO recipe, DefinitionBaseSO definition) => Refresh();
        void OnEditorModeChanged(bool designer) => Refresh();

        // ---------- reading the recipe ----------

        CharacterRecipeSO Recipe => RecipeManager.Instance != null ? RecipeManager.Instance.CurrentRecipe : null;

        public void Refresh()
        {
            var recipe = Recipe;
            if (recipe == null || _content == null) return;
            if (!_built) Build();
            _archetype = recipe.IsArchetype;
            var hat = recipe.AccessoryData.Find(slot => slot.AccessoryType == AccessoryTypeEnum.Hat)?.AvailableOptions.SelectedOption?.Definition;
            _hasHat = hat != null && hat.HasPrefabTemplate;
            _hatId = _hasHat ? hat.Id : null;
            _profile = HatProfiles.For(_hatId).Hand();
            if (!_editing)
            {
                _style = recipe.HatStyle.Style;
                _personality = HatPersonalities.Resolve(recipe.HatStyle.Personality) ?? "";
            }
            var shown = new HatStyleWidgetShown(_hasHat, _hatId, _style, _personality, CreatorHatStyle.Mode);
            if (!_archetype && _shown?.Equals(shown) == true) return;
            _shown = _archetype ? null : shown;
            _characterView.gameObject.SetActive(!_archetype);
            _archetypeView.gameObject.SetActive(_archetype);
            UpdateTexts();
            LayoutViews();
            Redraw();
        }

        void UpdateTexts()
        {
            _title.text = "Hat style";
            if (_archetype)
            {
                _subtitle.text = "";
                return;
            }
            string worn = !_hasHat ? "no hat on" : !string.IsNullOrEmpty(_personality) ? HatPersonalities.NameOf(_personality)
                : _style.IsDefault ? "normal" : "set by hand";
            _subtitle.text = worn;
            _noHatNote.gameObject.SetActive(!_hasHat);
            _controlsGroup.alpha = _hasHat ? 1f : 0.45f;
            _controlsGroup.interactable = _controlsGroup.blocksRaycasts = _hasHat;
            _gizmo.CanIntro = _hasHat;
        }

        // ---------- writing the recipe ----------

        void Commit(HatStyle style, string personality = "")
        {
            style = _profile.Clamp(style).Rounded();
            if (style == _style && personality == _personality) return;
            _style = style;
            bool changedPersonality = _personality != personality;
            _personality = personality;
            if (HatStyleRuntime.Enabled && !changedPersonality) RedrawGizmo(); else Redraw();
            UpdateTexts();
            RecipeManager.Instance?.SetHatStyle(style, personality);
        }

        void BeginEdit() { if (_editing) return; _editing = true; CharacterCreator.Instance?.BeginHatEdit(); RecipeHistory.Instance?.BeginGesture(); }
        void EndEdit() { if (!_editing) return; _editing = false; CharacterCreator.Instance?.EndHatEdit(); RecipeHistory.Instance?.EndGesture(); if (isActiveAndEnabled) Refresh(); }

        // ---------- layout ----------

        void Build()
        {
            _built = true;
            _title = Text(_content, "Title", 22f, FontStyles.Normal, TextAlignmentOptions.Left);
            Place(_title.rectTransform, 18f, 10f, 140f, 30f);
            _subtitle = Text(_content, "Subtitle", 16f, FontStyles.Italic, TextAlignmentOptions.Left);
            _subtitle.color = Soft;
            Place(_subtitle.rectTransform, 122f, 14f, 220f, 26f);
            BuildCharacterView();
            BuildArchetypeView();
        }

        void LayoutViews()
        {
            float height;
            if (_archetype)
            {
                int shown = LayoutChips(_weightGrid, _weightChips.Select(chip => chip.Control.gameObject).ToList(), 4);
                bool personalities = ArchetypeMode == HatStyleMode.Personalities;
                _archetypeNote.text = personalities ? "Dots: how often (none = never)." : "";
                _weightGrid.gameObject.SetActive(personalities);
                float gridHeight = personalities ? Rows(shown, 4) * 36f : 0f;
                _archetypeNote.rectTransform.anchoredPosition = new Vector2(18f, -(96f + gridHeight + 4f));
                height = 96f + gridHeight + 56f;
            }
            else
            {
                var visible = _wearChips.Where(chip => Suits(chip.Id)).Select(chip => chip.Control.gameObject).ToList();
                foreach (var chip in _wearChips) chip.Control.gameObject.SetActive(Suits(chip.Id));
                int rows = Rows(LayoutChips(_wearGrid, visible, 4), 4);
                float gridBottom = WearTop + 38f + rows * 36f;
                var footer = (RectTransform)_creatorModes[0].Control.transform.parent;
                footer.anchoredPosition = new Vector2(0f, -(gridBottom + 8f));
                height = gridBottom + 8f + 44f + 10f;
            }
            _content.sizeDelta = new Vector2(ContentWidth, height);
            FitWidth();
        }

        bool Suits(string personalityId)
        {
            var personality = HatPersonalities.Find(personalityId);
            return personality == null || (personality.Suits & (_hasHat ? _profile.Kind : HatKind.Hats)) != 0;
        }

        static int Rows(int count, int columns) => Math.Max(1, (count + columns - 1) / columns);

        static int LayoutChips(RectTransform grid, List<GameObject> chips, int columns)
        {
            const float width = 98f, height = 30f, gap = 6f;
            int index = 0;
            foreach (var chip in chips)
            {
                if (!chip.activeSelf) continue;
                var rect = (RectTransform)chip.transform;
                rect.anchoredPosition = new Vector2(index % columns * (width + gap), -(index / columns) * (height + gap));
                rect.sizeDelta = new Vector2(width, height);
                index++;
            }
            return index;
        }

        // The design is ContentWidth wide; a narrower panel shrinks it evenly so nothing overlaps.
        void FitWidth()
        {
            var rect = (RectTransform)transform;
            float available = rect.rect.width > 1f ? rect.rect.width : ContentWidth;
            float scale = Mathf.Min(1f, (available - 8f) / ContentWidth);
            _content.localScale = new Vector3(scale, scale, 1f);
            _layout.preferredHeight = _layout.minHeight = _content.sizeDelta.y * scale;
        }

        // ---------- character view ----------

        void BuildCharacterView()
        {
            _characterView = Child(_content, "Character");
            Stretch(_characterView);
            var controls = Child(_characterView, "Controls");
            Stretch(controls);
            _controlsGroup = controls.gameObject.AddComponent<CanvasGroup>();

            // Header buttons: roll a new style, reset everything.
            var dice = Button(_characterView, "Roll", 352f, 8f, 32f, 32f, (p, hover, held) => HatStyleGlyphs.Dice(p, Vector2.zero, 10f, Ink),
                "Randomize hat position. \n(set by 'Random Hats' at bottom)");
            dice.Clicked = _ => Roll(null);
            var reset = Button(_characterView, "Reset all", 390f, 8f, 32f, 32f, (p, hover, held) => HatStyleGlyphs.ResetAll(p, Vector2.zero, 11f, Ink), "Reset hat position.");
            reset.Clicked = _ => Commit(default);

            // The gizmo: tip, turn, depth, size and width, with the hat math left to this box's Commit.
            _gizmo = HatStyleGizmo.Create(controls, _font, () => _style, () => _profile, s => Commit(s), BeginEdit, EndEdit, _ => Readout());
            _gizmo.Place((ContentWidth - HatStyleGizmo.DesignWidth * GizmoScale) * .5f, GizmoTop, GizmoScale);

            _noHatNote = Text(_characterView, "No hat", 17f, FontStyles.Italic, TextAlignmentOptions.Center);
            _noHatNote.text = "Pick a hat above to style it";
            _noHatNote.color = Ink;
            Place(_noHatNote.rectTransform, 6f, GizmoTop + 110f, 230f, 30f);

            // Personalities to try.
            var wear = Caption(_characterView, "Wear it as", 18f, WearTop, 300f);
            wear.alignment = TextAlignmentOptions.Left;
            Tooltip(wear.gameObject, () => "Hat wear personality. Click it again for another take.");
            _wearGrid = Child(_characterView, "Wear as");
            Place(_wearGrid, 8f, WearTop + 30f, 414f, 110f);
            foreach (var personality in HatPersonalities.All)
            {
                var p = personality;
                var chip = Chip(_wearGrid, p.Name, () => _personality == p.Id, () => p.Look + "\nClick again for another take.");
                chip.Control.Clicked = _ => Roll(p.Id);
                _wearChips.Add((chip.Control, chip.Shape, p.Id, chip.Label));
            }

            // The creator's "Random hats" switch.
            var footer = Child(_characterView, "Random hats");
            footer.anchorMin = footer.anchorMax = new Vector2(0f, 1f);
            footer.pivot = new Vector2(0f, 1f);
            footer.sizeDelta = new Vector2(ContentWidth, 44f);
            var label = Caption(footer, "Random hats", 18f, 8f, 120f);
            label.alignment = TextAlignmentOptions.Left;
            Tooltip(label.gameObject, () => "Determines hat style when randomized\nArchetype uses its own choice instead.");
            var modes = new[] { (HatStyleMode.PureRandom, "Random", "Complete random hat wear. Might look funny.\nOr not."),
                (HatStyleMode.Personalities, "Personalities", "Pick between the pre-existing hat wear styles.") };
            float x = 132f;
            foreach (var (mode, text, tip) in modes)
            {
                var m = mode;
                float width = text.Length > 8 ? 120f : 78f;
                var pill = Pill(footer, text, x, 6f, width, () => CreatorHatStyle.Mode == m, tip);
                pill.Control.Clicked = _ => { CreatorHatStyle.Mode = m; Redraw(); };
                _creatorModes.Add((pill.Control, pill.Shape, m, pill.Label));
                x += width + 6f;
            }
        }

        void Roll(string personalityId)
        {
            if (!_hasHat && personalityId != null) return;
            RecipeManager.Instance?.RollHatStyle(personalityId);
            Refresh();
        }

        // ---------- painting ----------

        void RedrawGizmo()
        {
            if (_gizmoStyle == _style && string.Equals(_gizmoHat, _hatId, StringComparison.Ordinal)) return;
            _gizmoHat = _hatId;
            _gizmoStyle = _style;
            _gizmo.Redraw();
        }

        void Redraw()
        {
            RedrawGizmo();
            foreach (var chip in _wearChips) { bool on = _personality == chip.Id; chip.Shape.Show(on ? 1 : 0); chip.Label.color = on ? Accent : Ink; }
            foreach (var pill in _creatorModes) { bool on = CreatorHatStyle.Mode == pill.Mode; pill.Shape.Show(on ? 1 : 0); pill.Label.color = on ? Accent : Ink; }
            var archetypeMode = ArchetypeMode;
            foreach (var pill in _archetypeModes) { bool on = archetypeMode == pill.Mode; pill.Shape.Show(on ? 1 : 0); pill.Label.color = on ? Accent : Ink; }
            foreach (var chip in _weightChips) { int level = WeightLevel(chip.Id); chip.Shape.Show(level); chip.Label.color = level == 0 ? Soft : Ink; }
        }

        // ---------- archetype view ----------

        // The archetype panel offers Random and Personalities only. What it shows is what the archetype's characters roll
        // (HatPersonalities.ArchetypeRule): an archetype with no rule (or one saved as Spawner/Default or Off) shows
        // Personalities with the mild mix. The body's built-in base archetype follows the tool's own setting instead (the
        // creator's Random hats switch, a spawner's Hat Style), so with no rule it shows every personality as usual.
        bool IsBaseArchetype
        {
            get
            {
                var recipe = Recipe;
                if (recipe == null || DefinitionsManager.Instance == null || string.IsNullOrEmpty(recipe.Id)) return false;
                var baseArchetype = DefinitionsManager.Instance.GetFirstDefaultArchetypesForBodyType(recipe.BodyDefinitionData);
                return baseArchetype != null && baseArchetype.Id == recipe.Id;
            }
        }

        (HatStyleMode Mode, List<HatPersonalityChoice> Personalities) ShownRule
        {
            get
            {
                var rules = Recipe?.HatStyle;
                if (!IsBaseArchetype) return HatPersonalities.ArchetypeRule(rules);
                var list = rules?.Personalities ?? new List<HatPersonalityChoice>();
                return (rules != null && rules.Mode == HatStyleMode.PureRandom ? HatStyleMode.PureRandom : HatStyleMode.Personalities, list);
            }
        }

        HatStyleMode ArchetypeMode => ShownRule.Mode;
        bool NoRuleSet => !IsBaseArchetype && Recipe != null && Recipe.HatStyle.Mode != HatStyleMode.PureRandom && Recipe.HatStyle.Mode != HatStyleMode.Personalities
            && (Recipe.HatStyle.Mode == HatStyleMode.Off || Recipe.HatStyle.Personalities == null || Recipe.HatStyle.Personalities.Count == 0);

        void BuildArchetypeView()
        {
            _archetypeView = Child(_content, "Archetype");
            Stretch(_archetypeView);
            var modes = new[]
            {
                (HatStyleMode.PureRandom, "Random", "Complete random hat wear. Might look funny.\nOr not."),
                (HatStyleMode.Personalities, "Personalities", "Randomly picks between the assigned weights below. (Neat, Artsy, etc.)")
            };
            float x = 14f;
            foreach (var (mode, text, tip) in modes)
            {
                var m = mode;
                float width = text.Length > 8 ? 118f : 90f;
                var pill = Pill(_archetypeView, text, x, 48f, width, () => ArchetypeMode == m, tip);
                // The weights shown go with the choice, so picking the lit pill changes nothing and Random -> Personalities
                // comes back to the same weights.
                pill.Control.Clicked = _ => SetArchetype(m, ShownRule.Personalities.ConvertAll(choice => choice.Copy()));
                _archetypeModes.Add((pill.Control, pill.Shape, m, pill.Label));
                x += width + 6f;
            }
            _weightGrid = Child(_archetypeView, "Weights");
            Place(_weightGrid, 8f, 96f, 414f, 150f);
            foreach (var personality in HatPersonalities.All)
            {
                var p = personality;
                var chip = Chip(_weightGrid, p.Name, () => false, () => p.Look + "\nClick to change how often: " + LevelName(WeightLevel(p.Id)) + "."
                    + ((p.Suits & HatKind.Hats) != HatKind.Hats ? "\nOnly for " + KindsText(p.Suits) + "." : ""), () => WeightLevel(p.Id));
                chip.Control.Clicked = _ => CycleWeight(p.Id);
                _weightChips.Add((chip.Control, chip.Shape, p.Id, chip.Label));
            }
            _archetypeNote = Text(_archetypeView, "Note", 15f, FontStyles.Italic, TextAlignmentOptions.TopLeft);
            _archetypeNote.color = Soft;
            _archetypeNote.text = "Dots: how often (none = never).";
            _archetypeNote.rectTransform.anchorMin = _archetypeNote.rectTransform.anchorMax = new Vector2(0f, 1f);
            _archetypeNote.rectTransform.pivot = new Vector2(0f, 1f);
            _archetypeNote.rectTransform.sizeDelta = new Vector2(400f, 44f);
        }

        static string KindsText(HatKind kinds) => kinds == HatKind.Cap ? "caps" : string.Join(", ", Enum.GetValues(typeof(HatKind)).Cast<HatKind>()
            .Where(k => k != HatKind.None && k != HatKind.All && k != HatKind.Hats && (kinds & k) != 0).Select(k => k.ToString().ToLowerInvariant()));

        // 0 never, 1 less often, 2 as usual, 3 more often.
        int WeightLevel(string id)
        {
            var list = ShownRule.Personalities;
            var personality = HatPersonalities.Find(id);
            if (list == null || list.Count == 0 || personality == null) return 2;
            var choice = list.Find(item => item.Id == id);
            if (choice == null || choice.Weight <= 0f) return 0;
            float ratio = choice.Weight / personality.Weight;
            return ratio < 0.75f ? 1 : ratio > 1.5f ? 3 : 2;
        }

        static string LevelName(int level) => level == 0 ? "never" : level == 1 ? "less often" : level == 3 ? "more often" : "as usual";
        static readonly float[] LevelFactor = { 0f, 0.5f, 1f, 2f };

        void CycleWeight(string id)
        {
            // as usual -> more -> never -> less -> as usual
            int level = WeightLevel(id);
            int next = level == 2 ? 3 : level == 3 ? 0 : level == 0 ? 1 : 2;
            // The other personalities keep the weights shown (the mild mix's own numbers too); only this one moves.
            var shown = ShownRule.Personalities;
            bool listed = shown != null && shown.Count > 0;
            var list = HatPersonalities.All.Select(p => new HatPersonalityChoice { Id = p.Id, Weight = p.Id == id ? p.Weight * LevelFactor[next]
                : listed ? Mathf.Max(0f, shown.Find(c => c.Id == p.Id)?.Weight ?? 0f) : p.Weight }).ToList();
            // All as usual is the same as no list (with Personalities set): every personality at its own weight.
            if (HatPersonalities.All.All(p => Mathf.Approximately(list.Find(c => c.Id == p.Id).Weight, p.Weight))) list.Clear();
            SetArchetype(HatStyleMode.Personalities, list);
        }

        void SetArchetype(HatStyleMode mode, List<HatPersonalityChoice> personalities)
        {
            RecipeManager.Instance?.SetArchetypeHatStyle(mode, personalities);
            LayoutViews();
            Redraw();
        }

        // ---------- small builders ----------

        string Readout()
        {
            if (!_hasHat) return "";
            return string.Format(CultureInfo.InvariantCulture, "<size=80%><color=#FFE7A0>tilt {0:+0.#;-0.#;0}°  side {1:+0.#;-0.#;0}°  turn {2:+0;-0;0}°  depth {3:+0.0;-0.0;0} cm  size {4:+0;-0;0}%  width {5:+0;-0;0}%</color></size>",
                _style.TiltForward, _style.TiltSide, _style.Turn, _style.Raise, _style.Size, _style.Width);
        }

        static RectTransform Child(RectTransform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        static void Stretch(RectTransform rect, float inset = 0f)
        {
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(inset, inset); rect.offsetMax = new Vector2(-inset, -inset);
        }

        // x, y from the top-left of the parent, in its units; the pivot is the middle.
        static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(.5f, .5f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x + width * .5f, -(y + height * .5f));
        }

        static HatStyleShapes Shapes(RectTransform parent, string name, Vector2 position, Vector2 size)
        {
            var rect = Child(parent, name);
            rect.sizeDelta = size;
            rect.anchoredPosition = position;
            // Graphics made from code need their CanvasRenderer added first (AddComponent doesn't bring it here).
            if (rect.GetComponent<CanvasRenderer>() == null) rect.gameObject.AddComponent<CanvasRenderer>();
            var shapes = rect.gameObject.AddComponent<HatStyleShapes>();
            shapes.color = Color.white;
            return shapes;
        }

        TextMeshProUGUI Text(RectTransform parent, string name, float size, FontStyles style, TextAlignmentOptions alignment)
        {
            var rect = Child(parent, name);
            if (rect.GetComponent<CanvasRenderer>() == null) rect.gameObject.AddComponent<CanvasRenderer>();
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            if (_font != null) text.font = _font;
            text.fontSize = size;
            text.fontStyle = style;
            text.alignment = alignment;
            text.color = Ink;
            text.raycastTarget = false;
#if UNITY_6000_0_OR_NEWER
            text.textWrappingMode = TextWrappingModes.Normal;
#else
            text.enableWordWrapping = true;
#endif
            text.overflowMode = TextOverflowModes.Overflow;
            return text;
        }

        TextMeshProUGUI Caption(RectTransform parent, string text, float x, float y, float width)
        {
            var caption = Text(parent, text, 15f, FontStyles.Normal, TextAlignmentOptions.Center);
            caption.text = text;
            caption.color = Soft;
            Place(caption.rectTransform, x, y, width, 22f);
            caption.raycastTarget = true;
            return caption;
        }

        HatStyleControl Button(RectTransform parent, string name, float x, float y, float width, float height, Action<Painter, bool, bool> glyph, string tip)
        {
            var shapes = Shapes(parent, name, Vector2.zero, new Vector2(width, height));
            Place(shapes.rectTransform, x, y, width, height);
            var control = shapes.gameObject.AddComponent<HatStyleControl>();
            shapes.Paint = p =>
            {
                var r = shapes.rectTransform.rect;
                float alpha = control.Held ? 0.42f : control.Hovered ? 0.28f : 0.14f;
                p.Fill(Painter.RoundRect(r, Mathf.Min(r.width, r.height) * .32f), new Color(1f, 1f, 1f, alpha));
                glyph(p, control.Hovered, control.Held);
            };
            control.StateChanged = shapes.SetVerticesDirty;
            Tooltip(shapes.gameObject, () => tip + (string.IsNullOrEmpty(Readout()) ? "" : "\n" + Readout()));
            return control;
        }

        (HatStyleControl Control, HatStyleShapes Shape, TextMeshProUGUI Label) Chip(RectTransform parent, string text, Func<bool> selected, Func<string> tip, Func<int> dots = null)
        {
            var shapes = Shapes(parent, text, Vector2.zero, new Vector2(98f, 30f));
            var rect = shapes.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            var control = shapes.gameObject.AddComponent<HatStyleControl>();
            control.StateChanged = shapes.SetVerticesDirty;
            shapes.Paint = p =>
            {
                var r = shapes.rectTransform.rect;
                bool on = selected();
                int level = dots != null ? dots() : -1;
                float alpha = on ? 0.95f : control.Hovered ? 0.30f : level == 0 ? 0.06f : 0.16f;
                p.Fill(Painter.RoundRect(r, r.height * .5f), new Color(1f, 1f, 1f, alpha));
                if (level >= 0)
                    for (int i = 0; i < 3; i++)
                        p.Disc(new Vector2(r.xMax - 22f + i * 7f, r.yMin + 7f), 2.2f, new Color(1f, 1f, 1f, i < level ? 0.95f : 0.2f));
            };
            var label = Text(rect, "Label", 15f, FontStyles.Normal, TextAlignmentOptions.Center);
            label.text = text;
#if UNITY_6000_0_OR_NEWER
            label.textWrappingMode = TextWrappingModes.NoWrap;
#else
            label.enableWordWrapping = false;
#endif
            label.overflowMode = TextOverflowModes.Ellipsis;
            // Long names (Laid-back, Backwards) shrink a little instead of being cut.
            label.enableAutoSizing = true;
            label.fontSizeMin = 11f;
            label.fontSizeMax = 15f;
            Stretch(label.rectTransform, 2f);
            if (dots != null) label.rectTransform.offsetMin = new Vector2(2f, 6f);
            Tooltip(shapes.gameObject, tip);
            return (control, shapes, label);
        }

        (HatStyleControl Control, HatStyleShapes Shape, TextMeshProUGUI Label) Pill(RectTransform parent, string text, float x, float y, float width, Func<bool> selected, string tip)
        {
            var chip = Chip(parent, text, selected, () => tip);
            Place(chip.Shape.rectTransform, x, y, width, 32f);
            return chip;
        }

        static void Tooltip(GameObject target, Func<string> text)
        {
            var trigger = target.AddComponent<UITooltipTrigger>();
            trigger.SetDynamicText(text);
        }

        // ---------- for checks (dev tools) ----------
        internal HatStyleGizmo Gizmo => _gizmo;
        internal HatStyle ShownStyle => _style;
    }
}
