using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Painter = QFS.HatStyleShapes.Painter;

namespace QFS
{
    // The hat style control itself, shared by the Hat style box and the floating Adjust hat panel: a round field with a
    // puck to tip the hat, a ring around it with a grip to turn it, a slider for how deep it sits, and two short sliders
    // for size and width. Nothing to aim at: a press anywhere in the field, on the ring or on a slider brings its grip
    // to the cursor, and dragging a grip itself keeps where it was taken. Shift while dragging moves at a quarter of
    // the speed; near "as made" every control snaps home; a double-click puts that part back as made; the small target
    // button re-centres the tip. The first time the gizmo is seen in a session, the puck and the turn grip make one
    // wide move, so the control reads as something to move; that is drawing only, the hat stays where it is.
    // It reads and writes nothing itself: the host gives it the style and the hat's limits, and takes each change
    // through its own Commit, so the hat math (HatProfile) stays in one place. Built in code like its hosts.
    internal class HatStyleGizmo : MonoBehaviour
    {
        internal enum Part { Tip, Turn, Depth, Size, Width }

        // ---------- the design, in its own units (x right, y down from the top-left; drawn at the host's scale) ----------
        internal const float DesignWidth = 340f, DesignHeight = 206f;

        static readonly Color Blue = new Color(0x2f / 255f, 0x62 / 255f, 0xc9 / 255f, 1f);
        static Color White(float alpha) => new Color(1f, 1f, 1f, alpha);
        static Color BlueAt(float alpha) => new Color(Blue.r, Blue.g, Blue.b, alpha);

        static readonly Vector2 Center = At(92f, 106f);
        const float FieldRadius = 54f, TipTravel = 33f, PuckRadius = 17f;
        const float RingRadius = 70f, RingWidth = 11f, RingHoverWidth = 4f, RingHitBand = RingWidth + 16f;
        // The ring is see-through blue; the part a round hat may turn through is brighter; a cap's whole ring is.
        const float RingAlpha = 0.55f, RangeAlpha = 0.7f, FullTurnRingAlpha = 0.75f, RingHoverAlpha = 0.2f;
        const float BeadRadius = 8f, TrackWidth = 3f, TrackHoverWidth = 4.5f, TrackHit = 20f;
        static readonly Vector2 RecenterAt = At(16f, 18f);
        const float RecenterRadius = 11f;

        // Snapping home, as shares of each control's reach (the turn in degrees), and Shift's slow move.
        const float TipSnap = 0.13f, SliderSnap = 0.1f, FullTurnSnap = 7f, TurnSnapShare = 0.09f, MinTurnSnap = 2f, Fine = 0.25f;
        // The intro move, once per session: the puck goes out to half the field, loops round the middle and comes back,
        // and the turn grip swings one way, the other, and back. It waits a moment after the gizmo comes into view.
        const float IntroDelay = 0.3f, IntroLength = 1.8f, IntroReach = FieldRadius * 0.5f, IntroSwing = 28f;

        // Design units to this control's local units (y up, (0, 0) in the middle).
        static Vector2 At(float x, float y) => new Vector2(x - DesignWidth * .5f, DesignHeight * .5f - y);

        sealed class Slider
        {
            public Part Part;
            public Vector2 A, E; // -1 at A, 1 at E
            public HatStyleShapes Track, Bead;
            public HatStyleControl TrackControl, BeadControl;
            public bool Hot => TrackControl.Hovered || TrackControl.Held || BeadControl.Hovered || BeadControl.Held;
            public Vector2 Point(float value) => Vector2.Lerp(A, E, (Mathf.Clamp(value, -1f, 1f) + 1f) * .5f);
            public float Target(Vector2 local)
            {
                var d = E - A;
                return 2f * Vector2.Dot(local - A, d) / d.sqrMagnitude - 1f;
            }
        }

        // ---------- the host ----------
        Func<HatStyle> _style;
        Func<HatProfile> _profile;
        Action<HatStyle> _commit;
        Action _begin, _end;
        Func<Part, string> _readout;

        // False while there is nothing to style (no hat): no intro move yet.
        internal bool CanIntro = true;

        // ---------- parts ----------
        RectTransform _root;
        HatStyleShapes _field, _ring, _puck, _grip, _recenter;
        HatStyleControl _fieldControl, _ringControl, _puckControl, _gripControl, _recenterControl;
        readonly List<Slider> _sliders = new List<Slider>();
        readonly List<HatStyleControl> _controls = new List<HatStyleControl>();

        // ---------- a drag ----------
        bool _dragging;
        Part _dragPart;
        Slider _dragSlider;
        Vector2 _tip, _tipOffset, _tipPrevious;
        float _value, _offset, _previous, _unwrapped;

        // The intro: how long the gizmo has been seen (-1: not now), then its clock (-1: not playing). The box and the
        // floating panel share one intro per session.
        float _seenFor = -1f, _introTime = -1f;
        static bool s_introDone;
        ScrollRect _scroll;
        bool _scrollFound;

        // Shift held, for dev checks that can't press keys (null: read the keyboard).
        internal static bool? ShiftOverride;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { ShiftOverride = null; s_introDone = false; }

        // ---------- creation ----------

        internal static HatStyleGizmo Create(RectTransform parent, TMP_FontAsset font, Func<HatStyle> style, Func<HatProfile> profile, Action<HatStyle> commit,
            Action begin, Action end, Func<Part, string> readout)
        {
            var rect = Child(parent, "Hat Gizmo");
            rect.sizeDelta = new Vector2(DesignWidth, DesignHeight);
            var gizmo = rect.gameObject.AddComponent<HatStyleGizmo>();
            gizmo._root = rect;
            gizmo._style = style;
            gizmo._profile = profile;
            gizmo._commit = commit;
            gizmo._begin = begin;
            gizmo._end = end;
            gizmo._readout = readout;
            gizmo.Build(font);
            return gizmo;
        }

        // x, y: the top-left corner in the parent (from its top-left, in its units), drawn at scale.
        internal void Place(float x, float y, float scale)
        {
            _root.anchorMin = _root.anchorMax = new Vector2(0f, 1f);
            _root.pivot = new Vector2(.5f, .5f);
            _root.localScale = new Vector3(scale, scale, 1f);
            _root.anchoredPosition = new Vector2(x + DesignWidth * scale * .5f, -(y + DesignHeight * scale * .5f));
        }

        void Build(TMP_FontAsset font)
        {
            // Back to front: the field, the ring, the sliders, then the grips on top, the button, the words.
            _field = Layer("Tip", out _fieldControl);
            _field.HitTest = local => (local - Center).magnitude <= FieldRadius;
            _field.Paint = PaintField;
            Bind(_fieldControl, Part.Tip, null, false);

            _ring = Layer("Turn", out _ringControl);
            _ring.HitTest = local => Mathf.Abs((local - Center).magnitude - RingRadius) <= RingHitBand * .5f;
            _ring.Paint = PaintRing;
            Bind(_ringControl, Part.Turn, null, false);

            AddSlider(Part.Depth, At(198f, 168f), At(198f, 46f), "Depth");
            AddSlider(Part.Size, At(246f, 82f), At(306f, 82f), "Size");
            AddSlider(Part.Width, At(246f, 160f), At(306f, 160f), "Width");

            _puck = Knob("Puck", new Vector2(PuckRadius * 2f + 6f, PuckRadius * 2f + 6f), out _puckControl);
            _puck.HitTest = local => local.magnitude <= PuckRadius + 1f;
            _puck.Paint = p => PaintBead(p, PuckRadius);
            Bind(_puckControl, Part.Tip, null, true);

            _grip = Knob("Turn Grip", new Vector2(44f, 23f), out _gripControl);
            _grip.Paint = PaintGrip;
            Bind(_gripControl, Part.Turn, null, true);

            foreach (var slider in _sliders)
            {
                slider.Bead = Knob(slider.Part + " Bead", new Vector2(BeadRadius * 2f + 8f, BeadRadius * 2f + 8f), out slider.BeadControl);
                slider.Bead.HitTest = local => local.magnitude <= BeadRadius + 4f;
                slider.Bead.Paint = p => PaintBead(p, BeadRadius);
                Bind(slider.BeadControl, slider.Part, slider, true);
                var s = slider;
                slider.BeadControl.StateChanged = () => { s.Track.SetVerticesDirty(); PlaceKnobs(); };
            }

            _recenter = Knob("Re-center", new Vector2(RecenterRadius * 2f + 4f, RecenterRadius * 2f + 4f), out _recenterControl);
            _recenter.rectTransform.anchoredPosition = RecenterAt;
            _recenter.HitTest = local => local.magnitude <= RecenterRadius + 2f;
            _recenter.Paint = PaintRecenter;
            _recenterControl.Clicked = _ => Recenter();
            _recenterControl.DoubleClicked = _ => Recenter();
            Tooltip(_recenter.gameObject, () => "Reset hat position and rotation." + Readout(Part.Tip));

            Label(font, "size", At(276f, 56.5f));
            Label(font, "width", At(276f, 134.5f));

            Tooltip(_field.gameObject, TipTip);
            Tooltip(_puck.gameObject, TipTip);
            Tooltip(_ring.gameObject, TurnTip);
            Tooltip(_grip.gameObject, TurnTip);
            _fieldControl.StateChanged = _puckControl.StateChanged = () => { _field.SetVerticesDirty(); PlaceKnobs(); };
            _ringControl.StateChanged = _gripControl.StateChanged = () => { _ring.SetVerticesDirty(); PlaceKnobs(); };
            Redraw();
        }

        string TipTip() => "Drag circle to move hat."
            + "\nShift: fine control. Double click: reset" + Readout(Part.Tip);

        string TurnTip() => (_profile().TurnsFully ? "Turns the hat around." : "Turns the hat around.")
            + "\nShift: fine control. Double click: reset" + Readout(Part.Turn);

        string Readout(Part part)
        {
            string text = _readout?.Invoke(part);
            return string.IsNullOrEmpty(text) ? "" : "\n" + text;
        }

        void AddSlider(Part part, Vector2 a, Vector2 e, string name)
        {
            var slider = new Slider { Part = part, A = a, E = e };
            slider.Track = Layer(name, out slider.TrackControl);
            slider.Track.HitTest = local => DistanceToSegment(local, a, e) <= TrackHit * .5f;
            slider.Track.Paint = p => PaintSlider(p, slider);
            Bind(slider.TrackControl, part, slider, false);
            slider.TrackControl.StateChanged = slider.Track.SetVerticesDirty;
            string tip = part == Part.Depth ? "Depth: up to sit the hat higher, down to pull it on deeper."
                : part == Part.Size ? "Size: left for a smaller hat, right for a bigger one."
                : "Width: left for a narrower hat, right for a wider one.";
            Tooltip(slider.Track.gameObject, () => tip + "\nShift: fine control. Double click: reset" + Readout(part));
            _sliders.Add(slider);
        }

        // Each control: a press in its zone brings the grip there, a press on the grip keeps where it was taken.
        void Bind(HatStyleControl control, Part part, Slider slider, bool grip)
        {
            control.Pressed = e => Press(part, slider, grip, Local(e));
            control.Dragged = e => DragTo(Local(e));
            control.Released = _ => Release();
            control.DoubleClicked = _ => Reset(part, slider);
        }

        // ---------- values (the hosts' mapping: fractions of the hat's own limits) ----------

        HatStyle Style => _style();
        HatProfile Profile => _profile();

        static float Fraction(float value, float limit) => limit > 0f ? value / limit : 0f;

        // The tip as a point in the field: x = screen right (her left, so -side), y = screen up (pushed back).
        Vector2 TipValue
        {
            get
            {
                var s = Style;
                var p = Profile;
                return new Vector2(-Fraction(s.TiltSide, p.TiltSide), -p.TiltFraction(s.TiltForward));
            }
        }

        HatStyle WithTip(HatStyle s, Vector2 tip)
        {
            var p = Profile;
            if (tip.sqrMagnitude > 1f) tip.Normalize();
            s.TiltSide = -tip.x * p.TiltSide;
            s.TiltForward = p.TiltFrom(-tip.y);
            return s;
        }

        float SliderValue(Part part)
        {
            var s = Style;
            var p = Profile;
            switch (part)
            {
                case Part.Depth: return p.RaiseFraction(s.Raise);
                case Part.Size: return p.SizeFraction(s.Size);
                default: return Fraction(s.Width, p.Width);
            }
        }

        HatStyle WithSlider(HatStyle s, Part part, float value)
        {
            var p = Profile;
            value = Mathf.Clamp(value, -1f, 1f);
            switch (part)
            {
                case Part.Depth: s.Raise = p.RaiseFrom(value); break;
                case Part.Size: s.Size = p.SizeFrom(value); break;
                default: s.Width = value * p.Width; break;
            }
            return s;
        }

        // The turn from where the pointer is on the ring: the hat's front points at it. The front is at the bottom (her
        // face, as the camera sees her); clockwise on screen swings it to her right, + turn.
        static float TurnTarget(Vector2 local)
        {
            var d = local - Center;
            float angle = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
            return Mathf.DeltaAngle(0f, -90f - angle);
        }

        float LimitTurn(float turn) => Profile.TurnsFully ? turn : Mathf.Clamp(turn, -Profile.Turn, Profile.Turn);

        float SnapTurn(float turn)
        {
            float wrapped = HatStyle.WrapTurn(turn);
            float near = Profile.TurnsFully ? FullTurnSnap : Mathf.Max(MinTurnSnap, Profile.Turn * TurnSnapShare);
            return Mathf.Abs(wrapped) < near ? turn - wrapped : turn;
        }

        static Vector2 LimitTip(Vector2 tip) => tip.sqrMagnitude > 1f ? tip.normalized : tip;
        static Vector2 SnapTip(Vector2 tip) => tip.magnitude < TipSnap ? Vector2.zero : tip;
        static float SnapSlider(float value) => Mathf.Abs(value) < SliderSnap ? 0f : value;

        // ---------- input ----------

        Vector2 Local(PointerEventData e)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_root, e.position, e.pressEventCamera ?? e.enterEventCamera, out var local);
            return local;
        }

        void Press(Part part, Slider slider, bool grip, Vector2 local)
        {
            _begin?.Invoke();
            _dragging = true;
            _dragPart = part;
            _dragSlider = slider;
            switch (part)
            {
                case Part.Tip:
                {
                    var target = (local - Center) / TipTravel;
                    _tip = grip ? TipValue : SnapTip(LimitTip(target));
                    _tipOffset = grip ? _tip - target : Vector2.zero;
                    _tipPrevious = target;
                    CommitDrag();
                    return;
                }
                case Part.Turn:
                {
                    float target = TurnTarget(local);
                    _unwrapped = _previous = target;
                    _value = grip ? Style.Turn : SnapTurn(LimitTurn(target));
                    _offset = grip ? _value - target : 0f;
                    CommitDrag();
                    return;
                }
                default:
                {
                    float target = slider.Target(local);
                    _previous = target;
                    _value = grip ? SliderValue(part) : SnapSlider(Mathf.Clamp(target, -1f, 1f));
                    _offset = grip ? _value - target : 0f;
                    CommitDrag();
                    return;
                }
            }
        }

        void DragTo(Vector2 local)
        {
            if (!_dragging) return;
            bool fine = ShiftHeld();
            switch (_dragPart)
            {
                case Part.Tip:
                {
                    var target = (local - Center) / TipTravel;
                    if (fine) { _tip = LimitTip(_tip + (target - _tipPrevious) * Fine); _tipOffset = _tip - target; }
                    else _tip = SnapTip(LimitTip(target + _tipOffset));
                    _tipPrevious = target;
                    break;
                }
                case Part.Turn:
                {
                    // Followed round without a jump where the angle wraps, so a round hat stops at its limit and comes back.
                    float target = TurnTarget(local);
                    float step = Mathf.DeltaAngle(_previous, target);
                    _unwrapped += step;
                    if (fine) { _value = LimitTurn(_value + step * Fine); _offset = _value - _unwrapped; }
                    else _value = SnapTurn(LimitTurn(_unwrapped + _offset));
                    _previous = target;
                    break;
                }
                default:
                {
                    float target = _dragSlider.Target(local);
                    if (fine) { _value = Mathf.Clamp(_value + (target - _previous) * Fine, -1f, 1f); _offset = _value - target; }
                    else _value = SnapSlider(Mathf.Clamp(target + _offset, -1f, 1f));
                    _previous = target;
                    break;
                }
            }
            CommitDrag();
        }

        // The drag keeps its own value, so a slow Shift move isn't lost to the recipe's rounding.
        void CommitDrag()
        {
            var s = Style;
            switch (_dragPart)
            {
                case Part.Tip: s = WithTip(s, _tip); break;
                case Part.Turn: s.Turn = Profile.TurnsFully ? HatStyle.WrapTurn(_value) : _value; break;
                default: s = WithSlider(s, _dragPart, _value); break;
            }
            _commit?.Invoke(s);
        }

        void Release()
        {
            if (!_dragging) return;
            _dragging = false;
            _dragSlider = null;
            _end?.Invoke();
        }

        void Reset(Part part, Slider slider)
        {
            var s = Style;
            switch (part)
            {
                case Part.Tip: s = WithTip(s, Vector2.zero); break;
                case Part.Turn: s.Turn = 0f; break;
                default: s = WithSlider(s, part, 0f); break;
            }
            _commit?.Invoke(s);
        }

        // The re-center button puts the hat back where it was made, in one step: the tip (tilt and side), the turn and
        // the depth. Size and width are the hat's shape, not where it sits, so they stay (the header's reset does all).
        internal static HatStyle Recentered(HatStyle s)
        {
            s.TiltForward = 0f;
            s.TiltSide = 0f;
            s.Turn = 0f;
            s.Raise = 0f;
            return s;
        }

        bool Placed => Recentered(Style) != Style;

        void Recenter()
        {
            if (!Placed) return;
            _commit?.Invoke(Recentered(Style));
        }

        static bool ShiftHeld()
        {
            if (ShiftOverride.HasValue) return ShiftOverride.Value;
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
#elif QFS_INPUT_SYSTEM
            // Keyboard.current is null on devices without a keyboard (touch-only, gamepad-only).
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            return keyboard != null && (keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed);
#else
            return false;
#endif
        }

        // A press is held on one of the gizmo's parts.
        internal bool Busy
        {
            get
            {
                if (_dragging) return true;
                foreach (var control in _controls) if (control.Held) return true;
                return false;
            }
        }

        bool Hovered
        {
            get
            {
                foreach (var control in _controls) if (control.Hovered) return true;
                if (!PreviewIdleFace.ReadPointer(out var pointer)) return false;
                var canvas = GetComponentInParent<Canvas>();
                canvas = canvas != null ? canvas.rootCanvas : null;
                var uiCam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
                return RectTransformUtility.RectangleContainsScreenPoint(_root, pointer, uiCam);
            }
        }

        // ---------- every frame: the intro move ----------

        void OnDisable()
        {
            if (_dragging) Release();
            _seenFor = -1f;
            if (_introTime >= 0f) StopIntro();
        }

        void Update()
        {
            if (s_introDone && _introTime < 0f) return;
            // Real time, so a paused game still plays it; a recorded run (fixed capture frame rate) uses its game clock.
            float delta = Time.captureFramerate > 0 ? Time.deltaTime : Time.unscaledDeltaTime;
            if (_introTime >= 0f)
            {
                // The person reaches for it: stop at once and snap back.
                if (Busy || Hovered) { StopIntro(); return; }
                _introTime += delta;
                if (_introTime >= IntroLength) StopIntro();
                else PlaceKnobs();
                return;
            }
            if (!CanIntro || !Centred()) { _seenFor = -1f; return; }
            _seenFor = _seenFor < 0f ? 0f : _seenFor + delta;
            if (_seenFor < IntroDelay || Busy || Hovered) return;
            s_introDone = true;
            _introTime = 0f;
        }

        void StopIntro()
        {
            _introTime = -1f;
            PlaceKnobs();
        }

        // In a scroll list (the box): its middle sits in the middle half of the list's visible part. Elsewhere (the
        // floating panel, opened on purpose): shown is seen.
        bool Centred()
        {
            if (!_scrollFound) { _scroll = GetComponentInParent<ScrollRect>(); _scrollFound = true; }
            if (_scroll == null) return true;
            var viewport = _scroll.viewport != null ? _scroll.viewport : (RectTransform)_scroll.transform;
            var rect = viewport.rect;
            Vector2 middle = viewport.InverseTransformPoint(_root.TransformPoint(Vector3.zero));
            return Mathf.Abs(middle.y - rect.center.y) <= rect.height * .25f && rect.xMin <= middle.x && middle.x <= rect.xMax;
        }

        // ---------- drawing ----------

        // Everything again, after the style or the hat changed.
        internal void Redraw()
        {
            if (_field == null) return;
            // A hat that may not turn (turn limit 0) shows no ring and no grip: nothing to drag that does nothing.
            bool turns = Profile.TurnsFully || Profile.Turn > 0f;
            if (_ring.gameObject.activeSelf != turns) { _ring.gameObject.SetActive(turns); _grip.gameObject.SetActive(turns); }
            _field.SetVerticesDirty();
            _ring.SetVerticesDirty();
            _recenter.SetVerticesDirty();
            foreach (var slider in _sliders) slider.Track.SetVerticesDirty();
            PlaceKnobs();
        }

        bool TipHot => _fieldControl.Hovered || _fieldControl.Held || _puckControl.Hovered || _puckControl.Held;
        bool TurnHot => _ringControl.Hovered || _ringControl.Held || _gripControl.Hovered || _gripControl.Held;

        // Where the intro has the puck and the grip now (zero when it isn't playing). The puck eases out to the right,
        // loops once round the middle while out there, and eases back; the grip swings with one eased sine.
        Vector2 IntroOffset
        {
            get
            {
                if (_introTime < 0f) return Vector2.zero;
                float t = Mathf.Clamp01(_introTime / IntroLength);
                float reach = IntroReach * Smooth(Mathf.Clamp01(t / 0.25f)) * (1f - Smooth(Mathf.Clamp01((t - 0.75f) / 0.25f)));
                float angle = 2f * Mathf.PI * Smooth(Mathf.Clamp01((t - 0.15f) / 0.7f));
                return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * reach;
            }
        }

        float IntroAngle => _introTime < 0f ? 0f : IntroSwing * Mathf.Sin(2f * Mathf.PI * Smooth(Mathf.Clamp01(_introTime / IntroLength)));
        static float Smooth(float t) => t * t * (3f - 2f * t);

        // The grips are their own small graphics, moved rather than redrawn.
        void PlaceKnobs()
        {
            if (_puck == null) return;
            _puck.rectTransform.anchoredPosition = Center + LimitTip(TipValue) * TipTravel + IntroOffset;
            float swell = TipHot ? 1.1f : 1f;
            _puck.rectTransform.localScale = new Vector3(swell, swell, 1f);
            float angle = -90f - Style.Turn + IntroAngle;
            float radians = angle * Mathf.Deg2Rad;
            _grip.rectTransform.anchoredPosition = Center + new Vector2(Mathf.Cos(radians), Mathf.Sin(radians)) * RingRadius;
            _grip.rectTransform.localEulerAngles = new Vector3(0f, 0f, angle + 90f);
            foreach (var slider in _sliders)
                if (slider.Bead != null) slider.Bead.rectTransform.anchoredPosition = slider.Point(SliderValue(slider.Part));
        }

        void PaintField(Painter p)
        {
            p.Disc(Center, FieldRadius, White(TipHot ? 0.16f : 0.08f));
            var tip = LimitTip(TipValue);
            float length = tip.magnitude;
            // A line back to the middle once the puck is well off it, and the middle's mark once it is far.
            float line = 0.65f * Mathf.Clamp01((length - 0.3f) / 0.3f);
            if (line > 0f) p.Line(Center, Center + tip * TipTravel, 3f, BlueAt(line));
            float far = 0.9f * Mathf.Clamp01((length - 0.5f) / 0.2f);
            if (far > 0f)
            {
                p.Circle(Center, 5f, 1.5f, White(far));
                p.Disc(Center, 1.4f, White(far));
            }
        }

        void PaintRing(Painter p)
        {
            var profile = Profile;
            bool hot = TurnHot;
            float width = hot ? RingWidth + RingHoverWidth : RingWidth;
            float alpha = (profile.TurnsFully ? FullTurnRingAlpha : RingAlpha) + (hot ? RingHoverAlpha : 0f);
            p.Circle(Center, RingRadius, width, BlueAt(Mathf.Min(1f, alpha)));
            if (!profile.TurnsFully && profile.Turn > 0f)
            {
                // The part this hat may turn through (its front at the bottom), with round ends.
                float from = -90f - profile.Turn, to = -90f + profile.Turn;
                var range = BlueAt(RangeAlpha);
                p.Stroke(Painter.Arc(Center, RingRadius, from, to, 40), width, range);
                RoundEnd(p, Center + Direction(to) * RingRadius, new Vector2(-Mathf.Sin(to * Mathf.Deg2Rad), Mathf.Cos(to * Mathf.Deg2Rad)), width * .5f, range);
                RoundEnd(p, Center + Direction(from) * RingRadius, new Vector2(Mathf.Sin(from * Mathf.Deg2Rad), -Mathf.Cos(from * Mathf.Deg2Rad)), width * .5f, range);
            }
            // "As made": a tick under the ring's front.
            float top = RingRadius + RingWidth * .5f + 5f;
            p.Line(Center + new Vector2(0f, -top), Center + new Vector2(0f, -top - 6f), 1.8f, White(Mathf.Abs(Style.Turn) > 0.001f ? 0.9f : 0.35f));
        }

        static Vector2 Direction(float degrees) => new Vector2(Mathf.Cos(degrees * Mathf.Deg2Rad), Mathf.Sin(degrees * Mathf.Deg2Rad));

        // A half disc on a stroke's end, pushed a hair into the stroke so no seam shows.
        static void RoundEnd(Painter p, Vector2 end, Vector2 outward, float radius, Color color)
        {
            outward.Normalize();
            float baseAngle = Mathf.Atan2(outward.y, outward.x) * Mathf.Rad2Deg;
            var points = new List<Vector2>(14);
            var back = -outward * p.Feather * .5f;
            for (int i = 0; i <= 12; i++)
                points.Add(end + back + Direction(baseAngle - 90f + 180f * i / 12f) * radius);
            p.Fill(points, color);
        }

        void PaintSlider(Painter p, Slider slider)
        {
            bool hot = slider.Hot;
            float width = hot ? TrackHoverWidth : TrackWidth;
            var track = White(hot ? 0.5f : 0.3f);
            p.Line(slider.A, slider.E, width, track);
            var along = (slider.E - slider.A).normalized;
            RoundEnd(p, slider.E, along, width * .5f, track);
            RoundEnd(p, slider.A, -along, width * .5f, track);

            float value = Mathf.Clamp(SliderValue(slider.Part), -1f, 1f);
            var middle = (slider.A + slider.E) * .5f;
            bool moved = Mathf.Abs(value) > 0.001f;
            // Moved: a blue line from the middle ("as made") to the bead.
            if (moved)
            {
                p.Line(middle, slider.Point(value), TrackWidth, Blue);
                p.Disc(middle, TrackWidth * .5f, Blue);
            }
            var across = new Vector2(-along.y, along.x);
            p.Line(middle - across * 5.5f, middle + across * 5.5f, 1.5f, White(moved ? 0.9f : 0.5f));

            switch (slider.Part)
            {
                case Part.Depth:
                    HatStyleGlyphs.DepthIcon(p, At(198f, 28f), true);
                    HatStyleGlyphs.DepthIcon(p, At(198f, 190f), false);
                    break;
                case Part.Size:
                    HatStyleGlyphs.HatIcon(p, At(230f, 85f), 0.6f, 1f, 0.75f);
                    HatStyleGlyphs.HatIcon(p, At(325f, 87f), 1.05f, 1f, 0.75f);
                    break;
                default:
                    HatStyleGlyphs.HatIcon(p, At(230f, 163f), 0.8f, 0.62f, 0.75f);
                    HatStyleGlyphs.HatIcon(p, At(325f, 163f), 0.8f, 1.45f, 0.75f);
                    break;
            }
        }

        // The puck and the slider beads: solid blue with a soft shadow, one size whatever the value.
        static void PaintBead(Painter p, float radius)
        {
            p.Disc(new Vector2(0f, -2.5f), radius, new Color(0f, 0f, 0f, 0.14f));
            p.Disc(Vector2.zero, radius, Blue);
        }

        // The ring's grip: a white pill with small blue arrows (drawn level; the grip's transform turns it).
        static void PaintGrip(Painter p)
        {
            p.Fill(Painter.RoundRect(new Rect(-21f, -10.5f, 42f, 21f), 10.5f), White(1f));
            foreach (float side in new[] { -1f, 1f })
                p.Stroke(new[] { new Vector2(side * 10.5f, 3.6f), new Vector2(side * 14.5f, 0f), new Vector2(side * 10.5f, -3.6f) }, 1.9f, Blue);
            p.Disc(Vector2.zero, 1.8f, Blue);
        }

        // The re-center button: a small target, dim while the hat sits where it was made (tip, turn and depth).
        void PaintRecenter(Painter p)
        {
            float alpha = Placed ? 1f : 0.35f;
            p.Disc(Vector2.zero, RecenterRadius, White(0.14f * alpha));
            p.Circle(Vector2.zero, RecenterRadius, 1.2f, White(0.45f * alpha));
            HatStyleGlyphs.Target(p, Vector2.zero, White(alpha));
        }

        static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var d = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(point - a, d) / d.sqrMagnitude);
            return (point - (a + d * t)).magnitude;
        }

        // ---------- small builders ----------

        static RectTransform Child(RectTransform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            return rect;
        }

        HatStyleShapes Shapes(string name, Vector2 size)
        {
            var rect = Child(_root, name);
            rect.sizeDelta = size;
            // Graphics made from code need their CanvasRenderer added first (AddComponent doesn't bring it here).
            if (rect.GetComponent<CanvasRenderer>() == null) rect.gameObject.AddComponent<CanvasRenderer>();
            var shapes = rect.gameObject.AddComponent<HatStyleShapes>();
            shapes.color = Color.white;
            return shapes;
        }

        // A layer the size of the whole gizmo, so it draws in the gizmo's own units; its HitTest says where it takes presses.
        HatStyleShapes Layer(string name, out HatStyleControl control)
        {
            var shapes = Shapes(name, new Vector2(DesignWidth, DesignHeight));
            control = shapes.gameObject.AddComponent<HatStyleControl>();
            _controls.Add(control);
            return shapes;
        }

        HatStyleShapes Knob(string name, Vector2 size, out HatStyleControl control)
        {
            var shapes = Shapes(name, size);
            control = shapes.gameObject.AddComponent<HatStyleControl>();
            _controls.Add(control);
            return shapes;
        }

        void Label(TMP_FontAsset font, string text, Vector2 at)
        {
            var rect = Child(_root, text);
            if (rect.GetComponent<CanvasRenderer>() == null) rect.gameObject.AddComponent<CanvasRenderer>();
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) label.font = font;
            label.text = text;
            label.fontSize = 10.5f;
            label.alignment = TextAlignmentOptions.Center;
            label.color = White(0.55f);
            label.raycastTarget = false;
            rect.sizeDelta = new Vector2(60f, 14f);
            rect.anchoredPosition = at;
        }

        static void Tooltip(GameObject target, Func<string> text)
        {
            var trigger = target.AddComponent<UITooltipTrigger>();
            trigger.SetDynamicText(text);
        }

        // ---------- for checks (dev tools) ----------

        // A point given in the design's units (x right, y down from the top-left), on the screen.
        internal Vector2 ScreenPoint(float x, float y)
        {
            var canvas = GetComponentInParent<Canvas>();
            canvas = canvas != null ? canvas.rootCanvas : null;
            var uiCam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            return RectTransformUtility.WorldToScreenPoint(uiCam, _root.TransformPoint(At(x, y)));
        }

        // Where a part's grip is drawn now, in the design's units.
        internal Vector2 DrawnAt(string part)
        {
            var rect = part == "Puck" ? _puck.rectTransform : part == "Grip" ? _grip.rectTransform : _sliders.Find(s => s.Part.ToString() == part)?.Bead.rectTransform;
            if (rect == null) return Vector2.zero;
            var local = rect.anchoredPosition;
            return new Vector2(local.x + DesignWidth * .5f, DesignHeight * .5f - local.y);
        }

        // The intro is playing now, and whether this session has had it.
        internal bool IntroPlaying => _introTime >= 0f;
        internal static bool IntroDone { get => s_introDone; set => s_introDone = value; }
    }
}
