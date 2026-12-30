using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Painter = QFS.HatStyleShapes.Painter;

namespace QFS
{
    // A placeholder: "Glasses style" under the glasses in the creator's accessories panel, shown only while
    // the character wears glasses. One slider for how far down the nose they sit (as made to low), a reset, a dice and a
    // padlock beside it (UILockToggle: locked, the dice and Randomize leave the position as it is, CreatorLocks).
    // Built in code from the hat style box's parts (HatStyleShapes, HatStyleControl, HatStyleGlyphs).
    internal class GlassesStyleWidget : MonoBehaviour
    {
        static readonly Color Ink = new Color(1f, 1f, 1f, 0.95f);
        static readonly Color Soft = new Color(1f, 1f, 1f, 0.55f);
        static readonly Color Panel = new Color(1f, 1f, 1f, 0.10f);
        static readonly Color Accent = new Color(0.19f, 0.44f, 0.76f, 1f);

        const float ContentWidth = 430f, ContentHeight = 112f;
        const float TrackLeft = 30f, TrackRight = 400f, TrackY = 66f;

        RecipeManager _manager;
        TMP_FontAsset _font;
        bool _built, _shown, _editing;
        float _down;

        RectTransform _content;
        LayoutElement _layout;
        HatStyleShapes _background, _track;
        TextMeshProUGUI _subtitle;
        HatStyleControl _dice;
        UILockToggle _lock;

        // Adds the box right after the glasses options (or moves it there when the panel is rebuilt).
        public static GlassesStyleWidget Attach(Transform glassesOptions, TMP_Text fontSource)
        {
            if (glassesOptions == null || glassesOptions.parent == null) return null;
            var parent = glassesOptions.parent;
            var existing = parent.GetComponentInChildren<GlassesStyleWidget>(true);
            if (existing == null)
            {
                var go = new GameObject("Glasses Style", typeof(RectTransform));
                go.layer = glassesOptions.gameObject.layer;
                go.transform.SetParent(parent, false);
                existing = go.AddComponent<GlassesStyleWidget>();
                existing._font = fontSource != null ? fontSource.font : TMP_Settings.defaultFontAsset;
            }
            existing.transform.SetSiblingIndex(glassesOptions.GetSiblingIndex() + 1);
            existing.Refresh();
            return existing;
        }

        void Awake()
        {
            var rect = (RectTransform)transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            _layout = gameObject.AddComponent<LayoutElement>();
            _layout.flexibleWidth = 1f;
            _background = Shapes(rect, "Background", Vector2.zero);
            _background.rectTransform.anchorMin = Vector2.zero; _background.rectTransform.anchorMax = Vector2.one;
            _background.rectTransform.offsetMin = _background.rectTransform.offsetMax = Vector2.zero;
            _background.raycastTarget = false;
            _background.Paint = p =>
            {
                if (!_shown) return;
                var r = _background.rectTransform.rect;
                var box = new Rect(r.xMin + 4f, r.yMin + 4f, r.width - 8f, r.height - 8f);
                p.Fill(Painter.RoundRect(box, 18f), Panel);
                p.Stroke(Painter.RoundRect(box, 18f), 1.5f, new Color(1f, 1f, 1f, 0.28f), true);
            };
            _content = new GameObject("Content", typeof(RectTransform)).GetComponent<RectTransform>();
            _content.gameObject.layer = gameObject.layer;
            _content.SetParent(rect, false);
            _content.anchorMin = _content.anchorMax = new Vector2(0.5f, 1f);
            _content.pivot = new Vector2(0.5f, 1f);
            _content.sizeDelta = new Vector2(ContentWidth, ContentHeight);
        }

        void Start()
        {
            _manager = RecipeManager.Instance;
            if (_manager != null)
            {
                _manager.OnRecipeChanged += OnRecipeChanged;
                _manager.OnGlassesStyleChanged += OnGlassesStyleChanged;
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
            _manager.OnGlassesStyleChanged -= OnGlassesStyleChanged;
            _manager.OnAccessoriesAdded -= OnAccessoryChanged;
            _manager.OnAccessoriesRemoved -= OnAccessoryChanged;
            _manager.OnEditorModeChanged -= OnEditorModeChanged;
        }

        void OnEnable() => Refresh();

        // The creator builds the character after the recipe changes (sometimes a frame or more later): the state line
        // reads her face and glasses, so it is written again once she is built.
        object _seen;
        void Update()
        {
            if (!_shown || _editing) return;
            var generator = CharacterCreator.Instance != null ? CharacterCreator.Instance.ActiveGenerator : null;
            var current = generator != null && generator.Assembly != null ? generator.Assembly.Current : null;
            if (ReferenceEquals(current, _seen)) return;
            _seen = current;
            Refresh();
        }
        void OnRectTransformDimensionsChange() { if (_built) FitWidth(); }
        void OnRecipeChanged(RecipeChange change) => Refresh();
        void OnGlassesStyleChanged(CharacterRecipeSO recipe) { if (!_editing) Refresh(); }
        void OnAccessoryChanged(CharacterRecipeSO recipe, DefinitionBaseSO definition) => Refresh();
        void OnEditorModeChanged(bool designer) => Refresh();

        static CharacterRecipeSO Recipe => RecipeManager.Instance != null ? RecipeManager.Instance.CurrentRecipe : null;

        public void Refresh()
        {
            var recipe = Recipe;
            if (recipe == null || _content == null) return;
            if (!_built) Build();
            var glasses = recipe.AccessoryData.Find(slot => slot.AccessoryType == AccessoryTypeEnum.Glasses)?.AvailableOptions.SelectedOption?.Definition;
            _shown = !recipe.IsArchetype && glasses != null && glasses.HasPrefabTemplate;
            if (!_editing) _down = recipe.GlassesStyle.Down;
            _content.gameObject.SetActive(_shown);
            float chin = 0f, drop = 0f; bool stopsShort = false;
            if (_shown) State(_down, out chin, out drop, out stopsShort);
            _subtitle.text = StateLine(_down, chin, drop, stopsShort);
            FitWidth();
            _track.SetVerticesDirty();
            _background.SetVerticesDirty();
        }

        // What the buyer gets on this face, in plain words: how far down the nose, and the chin once it tips. It never says
        // "low" for glasses this nose stops before the look, nor anything but "held up" when the frame hardly moves.
        internal static string StateLine(float down, float chin, float dropMm, bool stopsShort)
        {
            if (down <= 0f) return "normal";
            if (dropMm < HardlyMm) return "the nose holds them up";
            bool chinDown = chin >= 2f; // a degree or so doesn't show yet
            if (down >= 1f)
            {
                if (stopsShort) return chinDown ? "nose stops, chin down" : "the nose stops them";
                return chinDown ? "low, chin down" : "low on the nose";
            }
            return string.Format(CultureInfo.InvariantCulture, chinDown ? "{0:0}% down, chin down" : "{0:0}% down the nose", down * 100f);
        }

        // Below this the frame has hardly moved (mm, the bridge's drop).
        const float HardlyMm = 2f;

        // The chin this value gives the character in the creator, how far the frame comes down, and whether the nose stops
        // it before the look (on her face and glasses).
        static void State(float down, out float chin, out float dropMm, out bool stopsShort)
        {
            var generator = CharacterCreator.Instance != null ? CharacterCreator.Instance.ActiveGenerator : null;
            var resolved = generator != null && generator.Assembly != null ? generator.Assembly.Current : null;
            GlassesPlacement.BoxState(resolved, CharacterContent.LoadCatalog(), down, out chin, out dropMm, out stopsShort);
        }

        void FitWidth()
        {
            var rect = (RectTransform)transform;
            float available = rect.rect.width > 1f ? rect.rect.width : ContentWidth;
            float scale = Mathf.Min(1f, (available - 8f) / ContentWidth);
            _content.localScale = new Vector3(scale, scale, 1f);
            _layout.preferredHeight = _layout.minHeight = _shown ? ContentHeight * scale : 0f;
        }

        void Commit(float down)
        {
            down = GlassesStyleSettings.Clean(down);
            if (down == _down && Recipe != null && Recipe.GlassesStyle.Down == down) return;
            _down = down;
            RecipeManager.Instance?.SetGlassesDown(down);
            Refresh();
        }

        void BeginEdit() { _editing = true; RecipeHistory.Instance?.BeginGesture(); }
        void EndEdit() { if (!_editing) return; _editing = false; RecipeHistory.Instance?.EndGesture(); Refresh(); }

        void Build()
        {
            _built = true;
            var title = Text(_content, "Title", 22f, FontStyles.Normal, TextAlignmentOptions.Left);
            title.text = "Glasses style";
            Place(title.rectTransform, 18f, 10f, 160f, 30f);
            _subtitle = Text(_content, "Subtitle", 16f, FontStyles.Italic, TextAlignmentOptions.Left);
            _subtitle.color = Soft;
            // Ends short of the padlock; a long state line gets smaller rather than run under it.
            Place(_subtitle.rectTransform, 160f, 14f, 156f, 26f);
            _subtitle.enableAutoSizing = true;
            _subtitle.fontSizeMin = 12f;
            _subtitle.fontSizeMax = 16f;

            var dice = Button("Roll", 352f, 8f, (p, hover, held) => HatStyleGlyphs.Dice(p, Vector2.zero, 10f, DiceLocked ? new Color(1f, 1f, 1f, DimDice) : Ink), "Random glasses position on the nose.");
            _dice = dice;
            // A roll, like a random character's: past halfway it goes all the way down (GlassesStyleSettings.SnapAbove).
            dice.Clicked = _ => Commit(GlassesStyleSettings.Snapped(GlassesStyleSettings.Clean(UnityEngine.Random.value)));
            var reset = Button("Reset", 390f, 8f, (p, hover, held) => HatStyleGlyphs.ResetAll(p, Vector2.zero, 11f, Ink), "Reset glasses position.");
            reset.Clicked = _ => Commit(0f);
            _lock = UILockToggle.Create(_content, CreatorLocks.GlassesDown);
            Place(_lock.Rect, 320f, 8f, 28f, 32f);
            Tooltip(_lock.gameObject, () => "Lock: dice and Randomize keep this position.");
            _lock.Changed = _ => ShowLock();
            ShowLock();

            _track = Shapes(_content, "Down the nose", new Vector2(TrackRight - TrackLeft + 24f, 40f));
            Place(_track.rectTransform, TrackLeft - 12f, TrackY - 20f, TrackRight - TrackLeft + 24f, 40f);
            _track.Paint = PaintTrack;
            var control = _track.gameObject.AddComponent<HatStyleControl>();
            control.Pressed = e => { BeginEdit(); DragTo(control.Local(e)); };
            control.Dragged = e => DragTo(control.Local(e));
            control.Released = _ => EndEdit();
            control.DoubleClicked = _ => Commit(0f);
            control.StateChanged = _track.SetVerticesDirty;
            Tooltip(_track.gameObject, () => "Glasses position on the nose. \nLower slightly tilts head down. \n(look over glasses)");

            var made = Text(_content, "As made", 14f, FontStyles.Normal, TextAlignmentOptions.Left);
            made.text = "normal"; made.color = Soft;
            Place(made.rectTransform, TrackLeft - 8f, TrackY + 18f, 120f, 22f);
            var low = Text(_content, "Low", 14f, FontStyles.Normal, TextAlignmentOptions.Right);
            low.text = "low"; low.color = Soft;
            Place(low.rectTransform, TrackRight - 112f, TrackY + 18f, 120f, 22f);
        }

        // Locked: the dice goes dim and does nothing (dragging and reset still work).
        bool DiceLocked => CreatorLocks.IsLocked(CreatorLocks.GlassesDown);
        const float DimDice = 0.3f;

        void ShowLock()
        {
            if (_dice == null) return;
            _dice.Interactable = !DiceLocked;
            _dice.GetComponent<HatStyleShapes>().SetVerticesDirty();
            _lock.Refresh();
        }

        void DragTo(Vector2 local)
        {
            float half = (TrackRight - TrackLeft) * 0.5f;
            Commit(Mathf.Clamp01((local.x + half) / (2f * half)));
        }

        void PaintTrack(Painter p)
        {
            var control = _track.GetComponent<HatStyleControl>();
            bool hover = control != null && control.Hovered;
            float half = (TrackRight - TrackLeft) * 0.5f;
            p.Fill(Painter.RoundRect(new Rect(-half, -4f, 2f * half, 8f), 4f), new Color(1f, 1f, 1f, hover ? 0.22f : 0.14f));
            float x = -half + 2f * half * Mathf.Clamp01(_down);
            if (x > -half + 1f) p.Fill(Painter.RoundRect(new Rect(-half, -4f, x + half, 8f), 4f), Accent);
            for (int i = 0; i <= 4; i++) p.Line(new Vector2(-half + i * half * 0.5f, -10f), new Vector2(-half + i * half * 0.5f, -7f), 1f, Soft);
            p.Disc(new Vector2(x, 0f), 11f, Ink);
            p.Disc(new Vector2(x, 0f), 6f, Accent);
        }

        // ---------- small builders ----------

        static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(.5f, .5f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x + width * .5f, -(y + height * .5f));
        }

        static HatStyleShapes Shapes(RectTransform parent, string name, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.sizeDelta = size;
            if (rect.GetComponent<CanvasRenderer>() == null) go.AddComponent<CanvasRenderer>();
            var shapes = go.AddComponent<HatStyleShapes>();
            shapes.color = Color.white;
            return shapes;
        }

        TextMeshProUGUI Text(RectTransform parent, string name, float size, FontStyles style, TextAlignmentOptions alignment)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            if (go.GetComponent<CanvasRenderer>() == null) go.AddComponent<CanvasRenderer>();
            var text = go.AddComponent<TextMeshProUGUI>();
            if (_font != null) text.font = _font;
            text.fontSize = size;
            text.fontStyle = style;
            text.alignment = alignment;
            text.color = Ink;
            text.raycastTarget = false;
            return text;
        }

        HatStyleControl Button(string name, float x, float y, Action<Painter, bool, bool> glyph, string tip)
        {
            var shapes = Shapes(_content, name, new Vector2(32f, 32f));
            Place(shapes.rectTransform, x, y, 32f, 32f);
            var control = shapes.gameObject.AddComponent<HatStyleControl>();
            shapes.Paint = p =>
            {
                var r = shapes.rectTransform.rect;
                float alpha = !control.Interactable ? 0.06f : control.Held ? 0.42f : control.Hovered ? 0.28f : 0.14f;
                p.Fill(Painter.RoundRect(r, r.width * .32f), new Color(1f, 1f, 1f, alpha));
                glyph(p, control.Hovered, control.Held);
            };
            control.StateChanged = shapes.SetVerticesDirty;
            Tooltip(shapes.gameObject, () => tip);
            return control;
        }

        static void Tooltip(GameObject target, Func<string> text) => target.AddComponent<UITooltipTrigger>().SetDynamicText(text);

        // ---------- for checks (dev tools) ----------
        internal RectTransform TrackRect => _track != null ? _track.rectTransform : null;
        internal bool Shown => _shown;
        internal float ShownDown => _down;
        internal UILockToggle Lock => _lock;
    }
}
