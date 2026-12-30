using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Painter = QFS.HatStyleShapes.Painter;

namespace QFS
{
    // A small hat panel that floats beside the character's head in the creator, opened from the view's right-click menu
    // ("Adjust hat" on the head or hat), and at once when the person picks a hat in the item list. The same values and
    // limits as the Hat style box under the hats: both write the recipe's HatStyle through RecipeManager and follow
    // each other live, and one drag is one undo step in either. It
    // reads without words: the Hat style box's gizmo (HatStyleGizmo, the same code): a puck to tip the hat, a ring to
    // turn it, sliders for depth, size and width. It fades back while the cursor is elsewhere, so the character stays in
    // view. It opens beside the head, then stays where it is until the person drags it by its header or closes it.
    // Built in code like the box (no prefab or texture). Input: uGUI events for the controls, and the preview's guarded
    // pointer read for hover and a click elsewhere, so the old Input Manager, the Input System and neither all work.
    [DefaultExecutionOrder(600)] // after Character Look (500) has posed the head this frame
    internal class HatStyleFloatingPanel : MonoBehaviour, IPointerDownHandler, IPointerClickHandler, IBeginDragHandler, IDragHandler, IScrollHandler
    {
        // ---------- look (the creator's: white on its blue, the Hat style box's accent) ----------
        static readonly Color Ink = new Color(1f, 1f, 1f, 0.95f);
        static readonly Color Soft = new Color(1f, 1f, 1f, 0.6f);
        static readonly Color Accent = new Color(0.19f, 0.44f, 0.76f, 1f);
        static readonly Color Backing = new Color(0.06f, 0.22f, 0.36f, 0.58f);

        const float Edge = 10f, HeaderHeight = 38f, WearHeight = 30f, ChipHeight = 26f, ChipGap = 5f;
        const int ChipColumns = 3;

        // The gizmo at its design size.
        const float MapsWidth = HatStyleGizmo.DesignWidth + 2f * Edge;

        // Not hovered: see-through, never gone. Just opened: full for a moment, so it is noticed.
        const float RestAlpha = 0.38f, FadeIn = 0.12f, FadeOut = 0.35f, ShowOnOpen = 0.9f;
        // Where the head is: the middle of the head this far above the head bone (metres), a right-click this close to
        // it counts as on the head or hat, and the panel keeps this far from it so it never covers the face or the brim.
        const float HeadAbove = 0.09f, HeadReach = 0.23f, HatClearance = 0.2f, Gap = 14f, ScreenMargin = 12f;

        internal static HatStyleFloatingPanel Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Instance = null;

        enum Motion { Tilt, Side, Turn, Depth, Size, Width }

        // ---------- state ----------
        GeneratorManager _generator;
        RawImage _view;
        RectTransform _rect;
        CanvasGroup _group;
        TMP_FontAsset _font;
        bool _built, _subscribed;
        bool _editing;
        bool _expanded;
        int _openedFrame;
        float _sinceOpen;
        bool _onRight = true;
        bool _placed;
        Vector2 _dragOffset;
        bool _dragging;

        string _hatId;
        HatProfile _profile = HatProfiles.Other;
        HatStyle _style;
        string _personality = "";

        HatStyleShapes _background;
        RectTransform _mapsView;
        HatStyleGizmo _gizmo;
        TextMeshProUGUI _wearCaption, _wearLabel;
        HatStyleShapes _wearPill;
        HatStyleControl _wearControl;
        RectTransform _chipGrid;
        readonly List<Action> _redraw = new List<Action>();
        readonly List<HatStyleControl> _controls = new List<HatStyleControl>();
        readonly List<(HatStyleControl Control, HatStyleShapes Shape, string Id, TextMeshProUGUI Label)> _chips = new List<(HatStyleControl, HatStyleShapes, string, TextMeshProUGUI)>();

        // ---------- opening ----------

        // The head (or the hat on it) is under this screen point in the generator's view.
        internal static bool IsOnHead(GeneratorManager generator, RawImage view, Vector2 screen)
        {
            if (!TryHead(generator, view, HeadReach, out var center, out var reach)) return false;
            return (screen - center).sqrMagnitude <= reach * reach;
        }

        internal static bool WearsHat(CharacterRecipeSO recipe) => HatOf(recipe) != null;

        static DefinitionBaseSO HatOf(CharacterRecipeSO recipe)
        {
            var hat = recipe?.AccessoryData.Find(slot => slot.AccessoryType == AccessoryTypeEnum.Hat)?.AvailableOptions.SelectedOption?.Definition;
            return hat != null && hat.HasPrefabTemplate ? hat : null;
        }

        internal static void Open(GeneratorManager generator, RawImage view)
        {
            var canvas = view != null && view.canvas != null ? view.canvas.rootCanvas : null;
            if (generator == null || canvas == null) return;
            if (Instance == null)
            {
                var go = new GameObject("Hat Style Floating Panel", typeof(RectTransform));
                go.layer = canvas.gameObject.layer;
                go.transform.SetParent(canvas.transform, false);
                Instance = go.AddComponent<HatStyleFloatingPanel>();
            }
            else if (Instance.transform.parent != canvas.transform) Instance.transform.SetParent(canvas.transform, false);
            Instance._generator = generator;
            Instance._view = view;
            Instance.Show();
        }

        // A hat the person just picked in the item list: show the panel at once, so it is clear the hat can be
        // adjusted. Hats put on another way (Randomize, undo, a load) don't open it. Already open: it stays where it
        // is and shows the new hat by itself.
        internal static void OpenForPickedHat(DefinitionBaseSO picked)
        {
            var recipe = Recipe;
            if (picked == null || recipe == null || recipe.IsArchetype || HatOf(recipe) != picked) return;
            if (Instance != null && Instance.isActiveAndEnabled) return;
            if (CharacterRecipeRightClickTrigger.TryCharacterView(out var generator, out var view)) Open(generator, view);
        }

        void Show()
        {
            gameObject.SetActive(true);
            transform.SetAsLastSibling(); // over the creator's panels
            Subscribe();
            _openedFrame = Time.frameCount;
            _sinceOpen = 0f;
            _group.alpha = 1f;
            _placed = false;
            Refresh();
            Follow();
        }

        internal void Close()
        {
            EndEdit();
            _expanded = false;
            gameObject.SetActive(false);
        }

        // The hat is being adjusted here or in the Hat style box: the cursor is on either, or a press begun on either
        // is still held (a drag that wandered off). The preview character keeps her eyes off the cursor meanwhile.
        internal static bool HoldsGaze(Vector2 screen)
        {
            var pressing = HatStyleControl.Pressing;
            if (pressing != null)
            {
                if (pressing.GetComponentInParent<HatStyleFloatingPanel>() != null) return true;
                var box = pressing.GetComponentInParent<HatStyleWidget>();
                if (box != null && box.Styles) return true;
            }
            var panel = Instance;
            if (panel != null && panel.isActiveAndEnabled && RectTransformUtility.RectangleContainsScreenPoint(panel._rect, screen, panel.UiCamera())) return true;
            return HatStyleWidget.IsUnder(screen);
        }

        // ---------- creation ----------

        void Awake()
        {
            _rect = (RectTransform)transform;
            _rect.anchorMin = _rect.anchorMax = new Vector2(0.5f, 0.5f);
            _rect.pivot = new Vector2(0.5f, 0.5f);
            _group = gameObject.AddComponent<CanvasGroup>();
            var fontSource = GetComponentInParent<Canvas>() != null ? GetComponentInParent<Canvas>().GetComponentInChildren<TMP_Text>(true) : null;
            _font = fontSource != null ? fontSource.font : TMP_Settings.defaultFontAsset;
            Build();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (!_subscribed || ReferenceEquals(RecipeManager.Instance, null)) return;
            var manager = RecipeManager.Instance;
            manager.OnRecipeChanged -= OnRecipeChanged;
            manager.OnHatStyleChanged -= OnHatStyleChanged;
            manager.OnAccessoriesAdded -= OnAccessoryChanged;
            manager.OnAccessoriesRemoved -= OnAccessoryChanged;
            manager.OnEditorModeChanged -= OnEditorModeChanged;
        }

        void Subscribe()
        {
            var manager = RecipeManager.Instance;
            if (_subscribed || manager == null) return;
            _subscribed = true;
            manager.OnRecipeChanged += OnRecipeChanged;
            manager.OnHatStyleChanged += OnHatStyleChanged;
            manager.OnAccessoriesAdded += OnAccessoryChanged;
            manager.OnAccessoriesRemoved += OnAccessoryChanged;
            manager.OnEditorModeChanged += OnEditorModeChanged;
        }

        void OnRecipeChanged(RecipeChange change) { if (isActiveAndEnabled) Refresh(); }
        void OnHatStyleChanged(CharacterRecipeSO recipe) { if (isActiveAndEnabled && !_editing) Refresh(); }
        void OnAccessoryChanged(CharacterRecipeSO recipe, DefinitionBaseSO definition) { if (isActiveAndEnabled) Refresh(); }
        void OnEditorModeChanged(bool designer) { if (designer && isActiveAndEnabled) Close(); }

        // ---------- reading and writing the recipe (as the Hat style box does) ----------

        static CharacterRecipeSO Recipe => RecipeManager.Instance != null ? RecipeManager.Instance.CurrentRecipe : null;

        void Refresh()
        {
            var recipe = Recipe;
            var hat = HatOf(recipe);
            if (recipe == null || recipe.IsArchetype || hat == null) { Close(); return; }
            _hatId = hat.Id;
            _profile = HatProfiles.For(_hatId).Hand();
            if (!_editing)
            {
                _style = recipe.HatStyle.Style;
                _personality = HatPersonalities.Resolve(recipe.HatStyle.Personality) ?? "";
            }
            LayOut();
            Redraw();
        }

        void Commit(HatStyle style, string personality = "")
        {
            style = _profile.Clamp(style).Rounded();
            if (style == _style && personality == _personality) return;
            _style = style;
            _personality = personality;
            Redraw();
            RecipeManager.Instance?.SetHatStyle(style, personality);
        }

        void BeginEdit() { if (_editing) return; _editing = true; CharacterCreator.Instance?.BeginHatEdit(); RecipeHistory.Instance?.BeginGesture(); }
        void EndEdit() { if (!_editing) return; _editing = false; CharacterCreator.Instance?.EndHatEdit(); RecipeHistory.Instance?.EndGesture(); if (isActiveAndEnabled) Refresh(); }

        void Roll(string personalityId)
        {
            RecipeManager.Instance?.RollHatStyle(personalityId);
            Refresh();
        }

        string Readout(Motion motion)
        {
            var c = CultureInfo.InvariantCulture;
            switch (motion)
            {
                case Motion.Tilt: return string.Format(c, "", _style.TiltForward);
                case Motion.Side: return string.Format(c, "", _style.TiltSide);
                case Motion.Turn: return string.Format(c, "Turn: {0:+0;-0;0}°", _style.Turn);
                case Motion.Depth: return string.Format(c, "", _style.Raise);
                case Motion.Size: return string.Format(c, "Smaller or bigger: {0:+0;-0;0}%", _style.Size);
                default: return string.Format(c, "Narrower or wider: {0:+0;-0;0}%", _style.Width);
            }
        }

        string GizmoReadout(HatStyleGizmo.Part part)
        {
            switch (part)
            {
                case HatStyleGizmo.Part.Tip: { string tilt = Readout(Motion.Tilt), side = Readout(Motion.Side); return tilt.Length > 0 && side.Length > 0 ? tilt + "\n" + side : tilt + side; }
                case HatStyleGizmo.Part.Turn: return Readout(Motion.Turn);
                case HatStyleGizmo.Part.Depth: return Readout(Motion.Depth);
                case HatStyleGizmo.Part.Size: return Readout(Motion.Size);
                default: return Readout(Motion.Width);
            }
        }

        // ---------- building ----------

        void Build()
        {
            _built = true;
            _background = Shapes(_rect, "Background", Vector2.zero);
            Stretch(_background.rectTransform);
            _background.Paint = p =>
            {
                var r = _background.rectTransform.rect;
                var box = Painter.RoundRect(r, 18f);
                p.Fill(box, Backing);
                p.Fill(box, new Color(1f, 1f, 1f, 0.10f));
                p.Stroke(box, 1.5f, new Color(1f, 1f, 1f, 0.38f), true);
            };

            // Header: a small hat, then roll, reset and close (kept at the top-right corner whatever the panel's width).
            // The header is also the handle for dragging the panel.
            var title = Shapes(_rect, "Title", new Vector2(30f, 30f));
            Place(title.rectTransform, Edge, 4f, 30f, 30f);
            title.raycastTarget = false;
            title.Paint = p => HatStyleGlyphs.SmallHat(p, new Vector2(0f, 2f), 1f, Ink);
            var titleText = Text(_rect, "Title Text", 16f, TextAlignmentOptions.Left);
            titleText.text = "Hat";
            Place(titleText.rectTransform, Edge + 32f, 7f, 60f, 24f);

            var header = Child(_rect, "Header Buttons");
            header.anchorMin = header.anchorMax = new Vector2(1f, 1f);
            header.pivot = new Vector2(1f, 1f);
            header.sizeDelta = new Vector2(96f, HeaderHeight);
            header.anchoredPosition = new Vector2(-(Edge + 2f), 0f);
            var dice = Button(header, "Roll", 0f, 6f, 28f, 28f, (p, c) => HatStyleGlyphs.Dice(p, Vector2.zero, 8.5f, Ink),
                () => "Rolls on \"Random hats\" choice.");
            dice.Clicked = _ => Roll(null);
            var reset = Button(header, "Reset all", 34f, 6f, 28f, 28f, (p, c) => HatStyleGlyphs.ResetAll(p, Vector2.zero, 9.5f, Ink),
                () => "Reset hat position.");
            reset.Clicked = _ => Commit(default);
            var close = Button(header, "Close", 68f, 6f, 28f, 28f, (p, c) => HatStyleGlyphs.Cross(p, Vector2.zero, 5f, Ink), () => "Close (Esc)");
            close.Clicked = _ => Close();

            // The gizmo fills the panel (so its parts are placed from its top-left).
            _mapsView = Child(_rect, "Maps");
            Stretch(_mapsView);

            BuildMaps();

            // "Wear it as": a pill with the current way; it opens the personalities that suit this hat. Placed by LayOut
            // under the gizmo.
            _wearCaption = Text(_rect, "Wear as", 13f, TextAlignmentOptions.Left);
            _wearCaption.text = "Wear as";
            _wearCaption.color = Soft;
            _wearPill = Shapes(_rect, "Wear it as", Vector2.zero);
            _wearControl = _wearPill.gameObject.AddComponent<HatStyleControl>();
            _wearControl.StateChanged = _wearPill.SetVerticesDirty;
            _wearControl.Clicked = _ => { _expanded = !_expanded; LayOut(); Redraw(); };
            _controls.Add(_wearControl);
            _wearPill.Paint = p =>
            {
                var r = _wearPill.rectTransform.rect;
                p.Fill(Painter.RoundRect(r, r.height * .5f), new Color(1f, 1f, 1f, _wearControl.Hovered || _expanded ? 0.30f : 0.18f));
                p.Triangle(new Vector2(r.xMax - 14f, 0f), new Vector2(0f, _expanded ? 1f : -1f), 7f, Ink);
            };
            _wearLabel = Text(_wearPill.rectTransform, "Label", 14f, TextAlignmentOptions.Left);
            Stretch(_wearLabel.rectTransform);
            _wearLabel.rectTransform.offsetMin = new Vector2(12f, 0f);
            _wearLabel.rectTransform.offsetMax = new Vector2(-26f, 0f);
            Tooltip(_wearPill.gameObject, () => "Hat wear personality.");

            _chipGrid = Child(_rect, "Personalities");
            _chipGrid.anchorMin = _chipGrid.anchorMax = new Vector2(0f, 1f);
            _chipGrid.pivot = new Vector2(0f, 1f);
            foreach (var personality in HatPersonalities.All)
            {
                var personalityId = personality.Id;
                var look = personality.Look;
                var shapes = Shapes(_chipGrid, personality.Name, Vector2.zero);
                var r = shapes.rectTransform;
                r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
                r.pivot = new Vector2(0f, 1f);
                var control = shapes.gameObject.AddComponent<HatStyleControl>();
                control.StateChanged = shapes.SetVerticesDirty;
                control.Clicked = _ => Roll(personalityId);
                _controls.Add(control);
                shapes.Paint = p =>
                {
                    var rect = shapes.rectTransform.rect;
                    bool on = _personality == personalityId;
                    p.Fill(Painter.RoundRect(rect, rect.height * .5f), new Color(1f, 1f, 1f, on ? 0.95f : control.Hovered ? 0.30f : 0.15f));
                };
                var label = Text(r, "Label", 13f, TextAlignmentOptions.Center);
                label.text = personality.Name;
                label.enableAutoSizing = true;
                label.fontSizeMin = 10f;
                label.fontSizeMax = 13f;
                Stretch(label.rectTransform);
                label.rectTransform.offsetMin = new Vector2(3f, 0f);
                label.rectTransform.offsetMax = new Vector2(-3f, 0f);
                Tooltip(shapes.gameObject, () => look + "\nClick again for another take.");
                _chips.Add((control, shapes, personalityId, label));
            }

        }

        void BuildMaps()
        {
            _gizmo = HatStyleGizmo.Create(_mapsView, _font, () => _style, () => _profile, style => Commit(style), BeginEdit, EndEdit, GizmoReadout);
            _gizmo.Place(Edge, HeaderHeight, 1f);
            _redraw.Add(_gizmo.Redraw);
        }

        // ---------- size and the "Wear as" row ----------

        // Width and height: the gizmo, with the "Wear as" row under it and the personality chips that suit
        // the worn hat.
        void LayOut()
        {
            float panelWidth = MapsWidth;
            float wearTop = HeaderHeight + HatStyleGizmo.DesignHeight + 6f;
            Place(_wearCaption.rectTransform, Edge + 4f, wearTop + 4f, 70f, 22f);
            Place(_wearPill.rectTransform, Edge + 74f, wearTop, panelWidth - 2f * Edge - 74f, WearHeight);
            _chipGrid.anchoredPosition = new Vector2(Edge, -(wearTop + WearHeight + 6f));
            _chipGrid.sizeDelta = new Vector2(panelWidth - 2f * Edge, 10f);

            float height = wearTop + WearHeight + Edge;
            _chipGrid.gameObject.SetActive(_expanded);
            if (_expanded)
            {
                float width = (panelWidth - 2f * Edge - (ChipColumns - 1) * ChipGap) / ChipColumns;
                int shown = 0;
                foreach (var chip in _chips)
                {
                    var personality = HatPersonalities.Find(chip.Id);
                    bool suits = personality == null || (personality.Suits & _profile.Kind) != 0;
                    chip.Control.gameObject.SetActive(suits);
                    if (!suits) continue;
                    var r = (RectTransform)chip.Control.transform;
                    r.sizeDelta = new Vector2(width, ChipHeight);
                    r.anchoredPosition = new Vector2(shown % ChipColumns * (width + ChipGap), -(shown / ChipColumns) * (ChipHeight + ChipGap));
                    shown++;
                }
                int rows = (shown + ChipColumns - 1) / ChipColumns;
                height += 6f + rows * (ChipHeight + ChipGap) - ChipGap;
            }
            _rect.sizeDelta = new Vector2(panelWidth, height);
        }

        void Redraw()
        {
            if (!_built) return;
            foreach (var redraw in _redraw) redraw();
            foreach (var chip in _chips) { chip.Shape.SetVerticesDirty(); chip.Label.color = _personality == chip.Id ? Accent : Ink; }
            _wearLabel.text = !string.IsNullOrEmpty(_personality) ? HatPersonalities.NameOf(_personality) : _style.IsDefault ? "normal" : "by hand";
            _wearPill.SetVerticesDirty();
            _background.SetVerticesDirty();
        }

        // ---------- every frame: close, fade, follow ----------

        void LateUpdate()
        {
            if (_generator == null || _view == null || !_view.isActiveAndEnabled || Recipe == null || Recipe.IsArchetype || HatOf(Recipe) == null) { Close(); return; }
            if (EscapePressed() && !ModalWindow.IsShowing) { Close(); return; }

            bool hasPointer = PreviewIdleFace.ReadPointer(out var pointer);
            var uiCam = UiCamera();
            bool over = hasPointer && RectTransformUtility.RectangleContainsScreenPoint(_rect, pointer, uiCam);
            // A left click on the character or the empty view closes it; on the creator's own panels it stays, so both
            // hat controls can be used side by side.
            if (hasPointer && !over && Time.frameCount != _openedFrame && PreviewIdleFace.ButtonDown(0) && OnEmptySpace(pointer)) { Close(); return; }

            bool busy = _editing || _controls.Exists(c => c.Held) || (_gizmo != null && _gizmo.Busy);
            _sinceOpen += Delta;
            bool full = over || busy || _sinceOpen < ShowOnOpen;
            _group.alpha = Mathf.MoveTowards(_group.alpha, full ? 1f : RestAlpha, Delta * (1f - RestAlpha) / (full ? FadeIn : FadeOut));

            // It stays where it was put (opened beside the head, or dragged); only kept on screen, e.g. when the chips open.
            KeepOnScreen();
        }

        void Follow()
        {
            var canvas = _rect.parent as RectTransform;
            if (canvas == null || !TryHead(_generator, _view, HatClearance, out var head, out var clearance)) return;
            var uiCam = UiCamera();
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, head, uiCam, out var center)) return;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, head + new Vector2(clearance, 0f), uiCam, out var edge);
            float reach = Mathf.Abs(edge.x - center.x);
            var bounds = canvas.rect;
            var size = _rect.sizeDelta;

            // The side with more room, kept while it still fits so the panel doesn't hop as the camera turns.
            float roomRight = bounds.xMax - (center.x + reach), roomLeft = (center.x - reach) - bounds.xMin;
            float need = size.x + Gap + ScreenMargin;
            if (!_placed || (_onRight ? roomRight < need && roomLeft > roomRight : roomLeft < need && roomRight > roomLeft))
                _onRight = !_placed ? roomRight >= roomLeft : !_onRight;

            var target = new Vector2(center.x + (_onRight ? 1f : -1f) * (reach + Gap + size.x * .5f), center.y);
            target.x = Mathf.Clamp(target.x, bounds.xMin + ScreenMargin + size.x * .5f, Mathf.Max(bounds.xMin + ScreenMargin + size.x * .5f, bounds.xMax - ScreenMargin - size.x * .5f));
            target.y = Mathf.Clamp(target.y, bounds.yMin + ScreenMargin + size.y * .5f, Mathf.Max(bounds.yMin + ScreenMargin + size.y * .5f, bounds.yMax - ScreenMargin - size.y * .5f));
            _rect.anchoredPosition = target;
            _placed = true;
        }

        // Fully on screen, whatever the panel's size or the window's.
        void KeepOnScreen()
        {
            var canvas = _rect.parent as RectTransform;
            if (canvas == null) return;
            var bounds = canvas.rect;
            var size = _rect.sizeDelta;
            var at = _rect.anchoredPosition;
            at.x = Mathf.Clamp(at.x, bounds.xMin + size.x * .5f, Mathf.Max(bounds.xMin + size.x * .5f, bounds.xMax - size.x * .5f));
            at.y = Mathf.Clamp(at.y, bounds.yMin + size.y * .5f, Mathf.Max(bounds.yMin + size.y * .5f, bounds.yMax - size.y * .5f));
            _rect.anchoredPosition = at;
        }

        // Real time, so a paused game still fades and follows; a recorded run (fixed capture frame rate) uses its game clock.
        static float Delta => Time.captureFramerate > 0 ? Time.deltaTime : Time.unscaledDeltaTime;

        Camera UiCamera()
        {
            var canvas = _rect.GetComponentInParent<Canvas>();
            canvas = canvas != null ? canvas.rootCanvas : null;
            return canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        }

        // What a left click outside the panel landed on: the character's view, or nothing that takes clicks.
        readonly List<RaycastResult> _hits = new List<RaycastResult>();
        PointerEventData _pointerData;
        bool OnEmptySpace(Vector2 screen)
        {
            var es = EventSystem.current;
            if (es == null) return true;
            if (_pointerData == null) _pointerData = new PointerEventData(es);
            _pointerData.position = screen;
            _hits.Clear();
            es.RaycastAll(_pointerData, _hits);
            foreach (var hit in _hits)
            {
                var go = hit.gameObject;
                if (go == null) continue;
                if (go.transform.IsChildOf(transform)) return false;
                if (go.GetComponentInParent<CharacterRenderTextureInstance>() != null || go.transform == _view.transform) return true;
                return ExecuteEvents.GetEventHandler<IPointerClickHandler>(go) == null && ExecuteEvents.GetEventHandler<IPointerDownHandler>(go) == null
                       && ExecuteEvents.GetEventHandler<IDragHandler>(go) == null && ExecuteEvents.GetEventHandler<IScrollHandler>(go) == null;
            }
            return true;
        }

        static bool EscapePressed()
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKeyDown(KeyCode.Escape);
#elif QFS_INPUT_SYSTEM
            // Keyboard.current is null on devices without a keyboard (touch-only, gamepad-only).
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            return keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
#else
            return false;
#endif
        }

        // ---------- the head on screen ----------

        // The middle of the head in screen pixels, and how many pixels worldRadius metres beside it make there.
        static bool TryHead(GeneratorManager generator, RawImage view, float worldRadius, out Vector2 center, out float radius)
        {
            center = default;
            radius = 0f;
            var cam = generator != null && generator.Camera != null ? generator.Camera.Camera : null;
            var rig = generator != null ? generator.Assembly?.Rig : null;
            if (cam == null || rig == null || !rig.IsBound || rig.Body == null) return false;
            var head = rig.FindBone(rig.Body.HeadIndex);
            if (head == null) return false;
            var root = rig.Root;
            float scale = root != null ? Mathf.Abs(root.lossyScale.y) : 1f;
            var middle = head.position + (root != null ? root.up : Vector3.up) * HeadAbove * scale;
            var a = ToScreen(cam, view, middle);
            var b = ToScreen(cam, view, middle + cam.transform.right * worldRadius * scale);
            if (a == null || b == null) return false;
            center = a.Value;
            radius = (b.Value - a.Value).magnitude;
            return true;
        }

        // A world point to screen pixels, through the image that shows the camera's picture.
        static Vector2? ToScreen(Camera cam, RawImage view, Vector3 world)
        {
            var vp = cam.WorldToViewportPoint(world);
            if (vp.z <= 0f) return null;
            if (view == null) return new Vector2(vp.x * Screen.width, vp.y * Screen.height);
            var uvRect = view.uvRect;
            var uv = new Vector2((vp.x - uvRect.x) / uvRect.width, (vp.y - uvRect.y) / uvRect.height);
            var rect = view.rectTransform.rect;
            var canvas = view.canvas;
            var uiCam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            return RectTransformUtility.WorldToScreenPoint(uiCam, view.rectTransform.TransformPoint(new Vector2(rect.xMin + uv.x * rect.width, rect.yMin + uv.y * rect.height)));
        }

        // ---------- the panel takes its own clicks, drags and wheel (not the camera's zoom, not the look spot) ----------
        public void OnPointerDown(PointerEventData eventData) { }
        public void OnPointerClick(PointerEventData eventData) { }
        // A drag that starts on the header (not on a button, which takes its own) moves the panel. Buttons and the gizmo
        // handle their own drags, so only a press on the bare header or the panel's backing gets here.
        public void OnBeginDrag(PointerEventData eventData)
        {
            _dragging = false;
            if (eventData.button != PointerEventData.InputButton.Left) return;
            var canvas = _rect.parent as RectTransform;
            var cam = eventData.pressEventCamera;
            if (canvas == null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(_rect, eventData.pressPosition, cam, out var inPanel)) return;
            if (inPanel.y < _rect.rect.yMax - HeaderHeight) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, eventData.position, cam, out var at)) return;
            _dragging = true;
            _dragOffset = _rect.anchoredPosition - at;
        }

        public void OnDrag(PointerEventData eventData)
        {
            var canvas = _rect.parent as RectTransform;
            if (!_dragging || canvas == null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, eventData.position, eventData.pressEventCamera, out var at)) return;
            _rect.anchoredPosition = at + _dragOffset;
            KeepOnScreen();
        }
        public void OnScroll(PointerEventData eventData) { }

        // ---------- small builders ----------

        static RectTransform Child(RectTransform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero; rect.offsetMax = Vector2.zero;
        }

        // x, y from the parent's top-left, in its units; the pivot is the middle.
        static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(.5f, .5f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x + width * .5f, -(y + height * .5f));
        }

        static HatStyleShapes Shapes(RectTransform parent, string name, Vector2 size)
        {
            var rect = Child(parent, name);
            rect.sizeDelta = size;
            // Graphics made from code need their CanvasRenderer added first (AddComponent doesn't bring it here).
            if (rect.GetComponent<CanvasRenderer>() == null) rect.gameObject.AddComponent<CanvasRenderer>();
            var shapes = rect.gameObject.AddComponent<HatStyleShapes>();
            shapes.color = Color.white;
            return shapes;
        }

        TextMeshProUGUI Text(RectTransform parent, string name, float size, TextAlignmentOptions alignment)
        {
            var rect = Child(parent, name);
            if (rect.GetComponent<CanvasRenderer>() == null) rect.gameObject.AddComponent<CanvasRenderer>();
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            if (_font != null) text.font = _font;
            text.fontSize = size;
            text.alignment = alignment;
            text.color = Ink;
            text.raycastTarget = false;
            text.overflowMode = TextOverflowModes.Ellipsis;
            return text;
        }

        // A round button drawn in code. quiet: no backing until hovered (the slider and pad ends). shown: hidden and
        // not clickable while false (a reset when nothing moved).
        HatStyleControl Button(RectTransform parent, string name, float x, float y, float width, float height, Action<Painter, HatStyleControl> glyph,
            Func<string> tip, bool quiet = false, Func<bool> shown = null)
        {
            var shapes = Shapes(parent, name, Vector2.zero);
            Place(shapes.rectTransform, x, y, width, height);
            var control = shapes.gameObject.AddComponent<HatStyleControl>();
            _controls.Add(control);
            shapes.Paint = p =>
            {
                bool visible = shown == null || shown();
                control.Interactable = visible;
                if (!visible) return;
                var r = shapes.rectTransform.rect;
                float alpha = control.Held ? 0.42f : control.Hovered ? 0.28f : quiet ? 0f : 0.14f;
                p.Fill(Painter.RoundRect(r, Mathf.Min(r.width, r.height) * .5f), new Color(1f, 1f, 1f, alpha));
                glyph(p, control);
            };
            control.StateChanged = shapes.SetVerticesDirty;
            _redraw.Add(shapes.SetVerticesDirty);
            Tooltip(shapes.gameObject, tip);
            return control;
        }

        static void Tooltip(GameObject target, Func<string> text)
        {
            var trigger = target.AddComponent<UITooltipTrigger>();
            trigger.SetDynamicText(text);
        }

        // ---------- for checks (dev tools) ----------
        internal HatStyle ShownStyle => _style;
        internal bool Expanded => _expanded;
        internal bool Dragging => _dragging;
        internal HatStyleGizmo Gizmo => _gizmo;
    }
}
