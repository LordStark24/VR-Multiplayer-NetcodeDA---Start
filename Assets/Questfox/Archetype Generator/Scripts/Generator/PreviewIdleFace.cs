// Idle life for the creator's preview character, while someone uses the generator: the eyes follow the cursor, the
// character blinks, reacts to a pick once the clicking stops (a nod, a smile for what she likes, now and then a
// wink), at most one pick reaction every EmoteGap seconds. The eyes,
// lids, head and face are Character Look's (the component buyers put on their own characters); this only decides
// what the preview character attends to:
//   - Gaze: the eyes follow the cursor, smoothly when it moves slowly and in jumps after a fast move. When the cursor
//     rests, attention drifts back to the viewer, with an occasional glance aside.
//   - Reactions: resting the cursor on an item tile for a moment gets a small, mostly positive reaction that depends
//     on the item (soft smile, curious brows with a head tilt, or a slight doubt); picking it gets a small nod. Faces
//     stay at 10-45 %, never full expressions.
//   - Now and then (female characters, 12-50 % of picks, at most every 25 s) a wink instead of the nod: the head turns
//     toward the item picked, the eyes come back to the viewer, a lopsided smile grows as the head tips and the eye
//     nearer the viewer winks; the smile fades slowly after.
//   - A spot to look at (the gaze hold): double-clicking an empty part of the view gives the character something to
//     study (Character Look's Examine). It is the user's own choice, so nothing automatic pulls it off: not the cursor,
//     not hovering items, not edit focus, not the freckle brush. Double-clicking elsewhere moves it; double-clicking
//     her face, double-clicking its marker or a quick right-click on the view ends it. With the freckle brush on, a
//     double-click on the paintable face paints (two dabs) and leaves the hold alone; anywhere else it works as
//     without the brush. A short ripple marks where it was set, and a ring closing in marks where it ended; while it
//     holds, a small still marker (a ring with a dot) stays on the spot, pinned to the edge of the open part of the
//     view (clear of the panels) when the spot is outside it, with a tooltip on how to release it. All drawn in code, on the screen only (never in the
//     character's own pictures: thumbnails, the filmstrip and exports are rendered by other cameras).
//   - Edit focus: following the cursor into the right-hand panel is fine, but once the user starts designing there
//     (drags a slider, a colour picker or the emotion pad, clicks a colour swatch such as a skin or eye colour, picks a
//     face preset, or uses any control of the Freckles panel) she stops following the cursor and
//     holds still, looking straight ahead of her own body (toward the camera while the view is not turned; turned,
//     the camera sees the side of her face), so the character can be judged while it changes. Turning or zooming the
//     view while it is close on her face counts as working on her too (at full-body distance it does not). She stays
//     like that while the
//     user works in that tab, even if the cursor wanders a little; switching to another tab ends it (the sub-tabs
//     inside one tab don't), and so does the cursor staying away from the panel for a while (Idle Tuning). In the Hair,
//     Clothes and Emotions tabs, where the user mostly clicks tiles and scrolls long lists, clicking anything in the
//     tab's list (a tile, its colour or weight, a button) or scrolling it (wheel or scrollbar) starts it too; scrolling
//     a long list puts the cursor low, and she would look down with it. In the Face and Emotions tabs and in Facial Hair
//     (judged on the face) she gets fully still: no expressive head, no face touches, no hover reactions, nods or winks.
//     In the other tabs a gentler version. Everything eases in and out; blinks go on.
//   - Adjusting the hat: while the cursor is on the floating hat panel or the Hat style box (or a drag begun on either
//     is held), she stops following it and eases back to the viewer, so the hat is judged on a face that holds still;
//     once it leaves, she picks the cursor up again, eased in.
//   - The archetype view: each of its eight characters has its own Preview Idle Face. Only the one whose picture the
//     cursor is over follows it; the others keep their own idle, and now and then one of them looks over at her for a
//     second or so (Idle Tuning's Archetype Gaze; 0 = all eight follow the cursor, as before). Each character draws its
//     own random numbers, so their blinks and glances don't fall in step.
// Added by the GeneratorManager that has a camera rig (the creator's preview), in Play Mode; its Preview Idle Face
// switch turns it off.
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace QFS
{
    [DefaultExecutionOrder(490)] // before CharacterLook (500), which it steers each frame
    [AddComponentMenu("")]
    internal sealed class PreviewIdleFace : MonoBehaviour
    {
        // Set each frame by a scripted capture (screen pixels, bottom-left origin); null = the real pointer. With it, the
        // capture also sets the buttons it holds (1 left, 2 right) and the wheel this frame.
        internal static Vector2? VirtualPointer;
        internal static int VirtualButtons; internal static float VirtualScroll;
        // Logs hovers, picks, winks and the look spot, for scripted captures.
        internal static bool Verbose;
        internal static PreviewIdleFace Instance { get; private set; }

        [Header("Attention")]
        public float AttentionHold = 2.2f;          // cursor still this long: attention goes back to the viewer
        [Header("Looking down at the bottom of the screen")]
        [Tooltip("When the cursor enters the filmstrip area or the left panel, she glances at it once, then looks back at the viewer and ignores it while it stays in those areas. Leaving them resets it.")]
        public bool LimitGazeDown = true;
        [Tooltip("The glance lasts a random time between these, in seconds.")]
        public float DownHoldMin = 1f, DownHoldMax = 1.8f;
        [Tooltip("Below this line, as a share of the screen height from the top, is the bottom area (the filmstrip).")]
        [Range(0.3f, 1f)] public float BottomZoneFromTop = 0.7f;
        [Tooltip("The left panel (Randomize), as shares of the screen: it covers x from 0 to Left Zone Width, and from Left Zone From Top down to the bottom.")]
        [Range(0f, 0.5f)] public float LeftZoneWidth = 0.16f;
        [Range(0f, 1f)] public float LeftZoneFromTop = 0.42f;
        [Tooltip("Coming back out of those areas, she does not pick the cursor up at once: she keeps her look for a random time between these, in seconds, and only then follows it, if it is still moving.")]
        public float ReacquireDelayMin = 0.6f, ReacquireDelayMax = 1.5f;
        [Header("Nod on a pick")]
        public float NodGap = 5f;      // seconds between two nods at least
        public float EmoteGap = 5f;    // after a pick reaction (nod or smile), no other pick reaction for this many seconds
        public float NodPause = 1.5f;  // picks closer together than this are browsing: no nod until the user slows down
        public float PickSettle = 1.5f; // a pick waits this long for the next click; she reacts only to the last one
        [Header("Wink (female characters, on a pick)")]
        public float WinkCooldown = 25f;                    // never sooner than this after the last one
        public float WinkLikely = 60f;                      // by this long after the last one, the chance has grown to WinkChanceLate
        [Range(0, 1)] public float WinkChance = 0.12f, WinkChanceLate = 0.5f;

        // generator
        GeneratorManager _manager;
        Camera _cam;
        RawImage _view; Texture _viewTexture;
        CharacterLook _look;
        IdleVariety _idle;
        float _nextScan;
        static bool _forceWink;
        RectTransform _filmstrip; Canvas _filmstripCanvas; bool _filmstripSearched;

        // attention
        Vector2 _lastPointer; float _lastMove = -99f;
        float _attention; // 0 = viewer, 1 = cursor
        bool _wasAttending;
        float _downSince = -1f, _downLimit; bool _downSpent; // the one glance at the bottom or left area
        bool _wasInZone; float _reacquireUntil = -1f;
        internal bool DownSpent => _downSpent;  // read by test tools
        // Her random sequence, shared with her Character Look (blinks, glances). The first character keeps the seed it
        // always had; every later one (the archetype view's eight) gets its own, or they all drew the same numbers and
        // blinked and glanced in step (measured 2026-11-13: four of eight starting a blink within 0.1 s).
        System.Random _rng = new System.Random(20261027);
        static int s_attached;

        // reactions
        UIAppearanceOptionButton _hoverTile; float _hoverSince; bool _hoverReacted; bool _hoverSelected;
        PointerEventData _ped; readonly List<RaycastResult> _hits = new List<RaycastResult>();
        Vector2 _lastRayPointer = new Vector2(-1, -1); int _rayFrame;
        float _cooldownUntil;
        LookReaction _pickMood;
        bool _pickPending, _pickBrowsing; float _pickAt, _lastEmote = -99f; Object _pickItem;

        // look spot
        float _pressTime = -99f, _rPressTime = -99f, _lastClick = -99f; Vector2 _pressPos, _rPressPos, _lastClickPos;
        bool _pressPaints; Vector3 _spotWorld; bool? _archetypeView;

        // wink
        float _lastWink = -99f, _lastPick = -99f, _lastNod = -99f; bool _winkPending; float _winkAt;
        Vector2 _winkPointer;

        // edit focus
        UICategoriesHandler _tabs; float _nextTabSearch; RectTransform _panel; Canvas _panelCanvas;
        // The camera a canvas is drawn with, asked when used: a canvas can change its render mode after it was found
        // (a scripted capture turns overlay canvases into camera canvases), and a stale camera puts every rectangle test off.
        static Camera UiCam(Canvas canvas) => canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        CategorySO _tab; SubcategorySO _subTab; bool _editing, _pressInPanel; float _editFocus, _awaySince = -1f;
        internal bool Editing => _editing;          // read by test tools
        internal float EditFocusNow => _editFocus;  // 0-1, eased
        // Edit focus begun or kept by turning or zooming the view close on her face (still as in the face tabs then), the
        // view's angle last frame, and how far "straight" has turned from the camera to straight ahead of her body (0-1, eased).
        bool _viewWork; float _lastViewAngle = float.NaN, _straight;
        internal float StraightAhead => _straight;  // read by test tools
        // The Face and Emotions tabs, and Facial Hair (a sub-tab of Hair): there she has to be still enough to judge the face.
        bool FaceTab => FrecklePainter.Active || (_tab != null && (_tab.Category == BlendShapeTranslationSO.Categories.Face || _tab.Category == BlendShapeTranslationSO.Categories.Expressions))
                        || (_subTab != null && _subTab.Category == BlendShapeTranslationSO.Categories.FacialHair);
        // The Hair, Clothes and Emotions tabs: mostly tiles and long lists, so a click in the list or scrolling it starts
        // edit focus too.
        bool TileTab => _tab != null && (_tab.Category == BlendShapeTranslationSO.Categories.Hairs || _tab.Category == BlendShapeTranslationSO.Categories.Clothing
                        || _tab.Category == BlendShapeTranslationSO.Categories.Expressions);
        // The tabs whose camera comes in close on her face: the face tabs and Hair.
        bool CloseUpTab => FaceTab || (_tab != null && _tab.Category == BlendShapeTranslationSO.Categories.Hairs);
        // Designing the face: no reactions that move the face or the head.
        bool StillFace => _editing && FaceTab && IdleTuning.Current.EditFocusFace >= 0.5f;

        internal static void Attach(GeneratorManager manager)
        {
            if (Instance != null && Instance._manager == manager) return;
            var go = new GameObject("Preview Idle Face");
            var face = go.AddComponent<PreviewIdleFace>();
            face._manager = manager;
            if (s_attached++ > 0) face._rng = new System.Random(unchecked(20261027 + s_attached * 7919));
        }

        // The next pick winks regardless of chance and cooldown (for scripted captures).
        internal static void ForceWink() => _forceWink = true;

        // A look spot from a scripted capture (its clicks are UI events, not the pointer): screen pixels, or null to end it.
        internal static void Spot(Vector2? screen)
        {
            if (Instance == null || Instance._look == null) return;
            if (screen == null) { if (Instance._look.IsExamining) Instance.ShowMarker(Instance._spotScreen, false); Instance._look.StopExamining(); return; }
            Instance.SetSpot(screen.Value, Time.time);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            VirtualPointer = null; VirtualButtons = 0; VirtualScroll = 0f; s_vFrame = -1; s_vNow = s_vPrev = 0;
            _forceWink = false; Verbose = false; Instance = null; s_attached = 0;
            s_shown.Clear(); s_crowdFrame = -1; s_crowd = 0; s_hovered = null; s_lastNotice = -99f;
        }

        void OnEnable()
        {
            Instance = this;
            if (!s_shown.Contains(this)) s_shown.Add(this);
            if (_look != null) _look.enabled = true;
        }

        void OnDisable()
        {
            s_shown.Remove(this);
            if (s_hovered == this) s_hovered = null;
            if (_marker != null) _marker.gameObject.SetActive(false);
            HideHold();
            // Off: the character as the generator has it.
            if (_look != null) _look.enabled = false;
            _editing = false; _editFocus = 0f;
            if (_idle != null) _idle.EditFocus = 0f;
            if (Instance == this) Instance = null;
        }

        static void Log(string message) { if (Verbose) Debug.Log("[PreviewIdleFace] " + message); }

        // ---------- finding the generator's view ----------
        // Twice a second, and cheap: no scene-wide searches once the view is found (they cost a visible hitch).
        void Scan()
        {
            _nextScan = Time.time + 0.5f;
            _cam = _manager.Camera != null ? _manager.Camera.Camera : null;
            var rt = _cam != null ? _cam.targetTexture : null;
            if (rt != _viewTexture || (_view == null && rt != null))
            {
                _viewTexture = rt;
                _view = rt != null ? UnityFind.All<RawImage>().FirstOrDefault(i => i.texture == rt) : null;
            }
            // Searched once, not twice a second: a scene-wide search costs a visible hitch.
            if (!_filmstripSearched)
            {
                _filmstripSearched = true;
                var strip = UnityFind.All<VersionHistoryPanel>(includeInactive: true).FirstOrDefault();
                _filmstrip = strip != null ? strip.transform as RectTransform : null;
                var canvas = strip != null ? strip.GetComponentInParent<Canvas>(true) : null;
                _filmstripCanvas = canvas;
            }
            if (_look == null)
            {
                if (!_manager.TryGetComponent(out _look)) _look = _manager.gameObject.AddComponent<CharacterLook>();
                // One random sequence for both, so a seed sets the whole preview.
                _look.Rng = _rng;
            }
            if (_idle == null) _manager.TryGetComponent(out _idle);
            // The generator's tabs and the right-hand panel, for edit focus (searched now and then until found: a
            // scene-wide search costs a visible hitch).
            if (_tabs == null && Time.time >= _nextTabSearch)
            {
                _nextTabSearch = Time.time + 5f;
                _tabs = UnityFind.All<UICategoriesHandler>(includeInactive: true).FirstOrDefault();
                var content = _tabs != null ? _tabs.ContentPanel : null;
                _panel = content != null ? content.parent as RectTransform : null; // the tabs and their content
                var canvas = _panel != null ? _panel.GetComponentInParent<Canvas>(true) : null;
                _panelCanvas = canvas;
            }
            // The viewer is the person at the generator, behind its camera; always noticed, always in range.
            _look.Player = _cam != null ? _cam.transform : null;
            _look.NoticeDistance = 0f;
            _look.MaxDistance = 0f;
            _look.OnlyWhenVisible = false;
            _look.Temperament = LookTemperament.Friendly;
            // The preview keeps the idle's own looking around under its gaze, and parallel eyes, as it was tuned
            // (2026-10-27 to 2026-11-04); Character Look's defaults take the idle's head turns out and converge the eyes.
            _look.KeepAnimatedHeadTurn = 90f;
            _look.EyesConverge = false;
        }

        // ---------- every frame, before CharacterLook ----------
        void LateUpdate()
        {
            if (_manager == null) { Destroy(gameObject); return; }
            UpdateMarker();
            if (Time.time >= _nextScan) Scan();
            if (_look == null || !_look.IsBound || _cam == null) { HideHold(); return; }
            if (!ReadPointer(out Vector2 pointer)) { HideHold(); return; } // no mouse (touch only): the preview is left to Character Look
            float now = Time.time;
            if ((pointer - _lastPointer).sqrMagnitude > 9f) _lastMove = now;
            _lastPointer = pointer;

            UpdateViewSwitch(now);
            UpdateEditFocus(pointer, now);
            UpdateHover(pointer, now);
            UpdatePick(now);
            UpdateSpot(pointer, now);
            UpdateWink(now);
            UpdateAttention(pointer, now);
            UpdateHold(pointer);
        }

        // ---------- the pointer, with either input system ----------
        // Also read by the floating hat panel (hover, a click elsewhere), so a scripted capture's pointer drives it too.
        internal static bool ReadPointer(out Vector2 pointer)
        {
            if (VirtualPointer.HasValue) { pointer = VirtualPointer.Value; return true; }
#if ENABLE_LEGACY_INPUT_MANAGER
            pointer = Input.mousePosition;
            return true;
#elif QFS_INPUT_SYSTEM
            // Mouse.current is null on devices without a mouse (touch-only, gamepad-only).
            var mouse = UnityEngine.InputSystem.Mouse.current;
            pointer = mouse != null ? mouse.position.ReadValue() : Vector2.zero;
            return mouse != null;
#else
            pointer = Vector2.zero;
            return false;
#endif
        }

        // A scripted capture's buttons, this frame and the frame before (read every frame by the edit focus and the look
        // spot, so no press or release is missed).
        static int s_vFrame = -1, s_vNow, s_vPrev;
        static int VButtons()
        {
            if (Time.frameCount != s_vFrame) { s_vFrame = Time.frameCount; s_vPrev = s_vNow; s_vNow = VirtualButtons; }
            return s_vNow;
        }

        internal static bool ButtonDown(int button)
        {
            if (VirtualPointer.HasValue) return (VButtons() & ~s_vPrev & (1 << button)) != 0;
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetMouseButtonDown(button);
#elif QFS_INPUT_SYSTEM
            var mouse = UnityEngine.InputSystem.Mouse.current;
            return mouse != null && (button == 0 ? mouse.leftButton : mouse.rightButton).wasPressedThisFrame;
#else
            return false;
#endif
        }

        internal static bool ButtonHeld(int button)
        {
            if (VirtualPointer.HasValue) return (VButtons() & (1 << button)) != 0;
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetMouseButton(button);
#elif QFS_INPUT_SYSTEM
            var mouse = UnityEngine.InputSystem.Mouse.current;
            return mouse != null && (button == 0 ? mouse.leftButton : mouse.rightButton).isPressed;
#else
            return false;
#endif
        }

        static bool Scrolled()
        {
            if (VirtualPointer.HasValue) return VirtualScroll != 0f;
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.mouseScrollDelta.sqrMagnitude > 0f;
#elif QFS_INPUT_SYSTEM
            var mouse = UnityEngine.InputSystem.Mouse.current;
            return mouse != null && mouse.scroll.ReadValue().sqrMagnitude > 0f;
#else
            return false;
#endif
        }

        static bool ButtonUp(int button)
        {
            if (VirtualPointer.HasValue) { int held = VButtons(); return (s_vPrev & ~held & (1 << button)) != 0; }
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetMouseButtonUp(button);
#elif QFS_INPUT_SYSTEM
            var mouse = UnityEngine.InputSystem.Mouse.current;
            return mouse != null && (button == 0 ? mouse.leftButton : mouse.rightButton).wasReleasedThisFrame;
#else
            return false;
#endif
        }

        // ---------- attention: the cursor or the viewer ----------
        void UpdateAttention(Vector2 pointer, float now)
        {
            // The archetype view (more than one character on show): only the one whose cell the cursor is over follows
            // it (Idle Tuning's Archetype Gaze; 0 = all of them, as before).
            UpdateCrowd(pointer, now);
            int gazeMode = IdleTuning.Current.ArchetypeGaze;
            bool crowd = s_crowd > 1 && gazeMode > 0, hovered = crowd && s_hovered == this;
            // Adjusting the hat (the cursor on the floating hat panel or the Hat style box, or a drag begun on either still
            // held): she stops following the cursor and eases back to the viewer, so the hat is judged on a face that
            // holds still. When the cursor leaves, she picks it up again, more slowly than usual.
            bool hat = HatStyleFloatingPanel.HoldsGaze(pointer);
            if (_wasHat && !hat) _hatEaseUntil = now + HatEaseIn * 2f;
            _wasHat = hat;
            // Picked up after a short delay of her own, so moving across the cells doesn't hand the gaze on like a relay.
            if (hovered && !_wasHovered) _reacquireUntil = Mathf.Max(_reacquireUntil, now + Mathf.Lerp(0.12f, 0.45f, (float)_rng.NextDouble()));
            _wasHovered = hovered;
            // Over the filmstrip the user is browsing characters: she looks back at the viewer instead of down at the strip.
            // A look spot set by double-click still wins (Character Look puts Examine before a per-frame look).
            // In edit focus the cursor is not followed at all.
            bool attending = now - _lastMove < AttentionHold && (LimitGazeDown || !OverFilmstrip(pointer)) && !_editing && !hat && (!crowd || hovered);
            // Back to the viewer slowly, onto the cursor quickly: something moving catches the eye.
            // In the bottom or left area she glances once, then the viewer again, smoothly, like any other return. In the
            // archetype view the one that follows has the cursor over her own cell, so the area rule doesn't apply.
            bool expired = !crowd && GazeZoneExpired(pointer, now); // every frame, it tracks entering and leaving
            bool follows = attending && !expired;
            if (now < _reacquireUntil) follows = false; // just came out of an area: not glued to the cursor again at once
            float rise = now < _hatEaseUntil ? HatEaseIn : 0.15f;
            _attention = Mathf.MoveTowards(_attention, follows ? 1f : 0f, Time.deltaTime / (follows ? rise : 0.6f));

            if (_wasAttending && !attending && !_editing && !hat && _rng.NextDouble() < 0.35) _look.Smile(1.6f); // a friendly look back
            _wasAttending = attending;

            // The archetype view: now and then one of the others looks over at the one the cursor is on.
            bool noticing = crowd && gazeMode >= 2 && !hovered && UpdateNotice(now);
            if (!noticing) _noticeUntil = Mathf.Min(_noticeUntil, now);
            _notice = Mathf.MoveTowards(_notice, noticing ? 1f : 0f, Time.deltaTime / (noticing ? 0.25f : 0.5f));

            // While she looks at the viewer, the idle's look-around may send the eyes and head elsewhere for a moment.
            bool free = !attending && _attention < 0.05f && _notice < 0.05f && !_look.IsExamining && !_look.IsWinking && !_winkPending && now >= _cooldownUntil && !_editing && !hat;
            // In edit focus "straight" is straight ahead of her own body, not the camera: the camera as it sits when the
            // view is not turned, turned along with her. Unturned it is the camera itself; turned, she keeps facing where
            // her body faces, so the view shows the side of her face (a cheek to paint, the profile to judge).
            _straight = Mathf.MoveTowards(_straight, _editing ? 1f : 0f, Time.deltaTime / (_editing ? 0.35f : 0.8f));
            Vector3 viewer = StraightPoint(_cam.transform.position, _straight); bool busy = false;
            // Her eyes on the viewer, nothing else pulling them: the idle's expressive head may move her head meanwhile.
            bool onViewer = _attention < 0.05f && _notice < 0.05f && !_look.IsExamining && !_look.IsWinking && !_winkPending;
            if (_idle != null && _idle.isActiveAndEnabled) viewer = _idle.ViewerLook(viewer, _look, free, onViewer, out busy);
            else _look.HeadNudge = Vector3.zero;
            Vector3 desired = Vector3.Lerp(viewer, CursorWorldPoint(pointer), _attention);
            if (_notice > 0f) desired = Vector3.Lerp(desired, _noticePoint, _notice * _notice * (3f - 2f * _notice));
            // The occasional glance aside only while nobody moves the cursor, and not over a look-around. With the idle's
            // look-around on, it gives the eyes their glances, on the Look-around rate's clock (2026-11-13): Character
            // Look's own, on a clock of their own, made the rate barely change how often she broke eye contact.
            bool idleGlances = _idle != null && _idle.isActiveAndEnabled && _idle.OwnsGlances;
            _look.LookAtThisFrame(desired, glances: !attending && _attention < 0.05f && _notice < 0.05f && !busy && !_editing && !hat && !idleGlances);
        }

        // The camera's place turned with her body by share (0 = the camera, 1 = where the camera would be if the view were
        // not turned): the view turns her, not the camera, about her root (the generator's active target).
        Vector3 StraightPoint(Vector3 camera, float share)
        {
            var root = _manager != null ? _manager.ActiveTarget : null;
            if (share <= 0f || root == null) return camera;
            var turn = Quaternion.Euler(0f, root.eulerAngles.y, 0f);
            return root.position + Quaternion.Slerp(Quaternion.identity, turn, share) * (camera - root.position);
        }

        // Adjusting the hat: how long the gaze takes to come back onto the cursor afterwards (seconds, against 0.15 usually).
        const float HatEaseIn = 0.45f;
        bool _wasHat; float _hatEaseUntil = -1f;

        // ---------- the archetype view: eight characters, one cursor ----------
        // Each character on show has its own PreviewIdleFace (the creator's one; in the archetype view eight, each drawn in
        // its own cell). Before, all of them followed the cursor at once, which read as robotic. Now (Archetype Gaze 1 or
        // 2) only the one whose cell the cursor is over follows it; the others keep their own idle (looking at the
        // viewer, their own look-arounds). With 2, now and then one of them looks over at the one the cursor is on, for
        // a second or so: a neighbour more often than one further away, at most two at a time, never two starting
        // together. The creator's single character is unchanged.
        static readonly List<PreviewIdleFace> s_shown = new List<PreviewIdleFace>();
        static int s_crowdFrame = -1, s_crowd; static PreviewIdleFace s_hovered; static float s_hoveredSince, s_lastNotice = -99f;
        bool _wasHovered; float _notice, _noticeUntil = -1f, _nextNotice = -1f; PreviewIdleFace _noticeOf; Vector3 _noticePoint;
        internal static PreviewIdleFace Hovered => s_hovered;   // read by test tools
        internal bool Noticing => _noticeUntil > Time.time;     // read by test tools

        // Once a frame, for all of them: how many are on show and whose cell the cursor is over.
        void UpdateCrowd(Vector2 pointer, float now)
        {
            if (s_crowdFrame == Time.frameCount) return;
            s_crowdFrame = Time.frameCount;
            s_crowd = 0; PreviewIdleFace over = null;
            foreach (var f in s_shown)
            {
                if (f == null || !f.isActiveAndEnabled || f._look == null || !f._look.IsBound || f._view == null || !f._view.isActiveAndEnabled) continue;
                s_crowd++;
                if (over == null && f.InOwnCell(pointer)) over = f;
            }
            if (over != s_hovered)
            {
                s_hovered = over; s_hoveredSince = now;
                if (s_crowd > 1) Log("archetype view: cursor over " + (over != null ? over._manager.name : "no character"));
            }
        }

        bool InOwnCell(Vector2 screen)
        {
            var canvas = _view.canvas;
            var uiCam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            return RectTransformUtility.RectangleContainsScreenPoint(_view.rectTransform, screen, uiCam);
        }

        // Looking over at the one the cursor is on: whether she does now, and where (_noticePoint, that one's eyes as this
        // character's view would show them, so she looks across the cells toward her).
        bool UpdateNotice(float now)
        {
            var target = s_hovered;
            bool on = _noticeUntil > now && _noticeOf != null && _noticeOf == target;
            if (!on && _noticeOf != null) { _noticeOf = null; _nextNotice = now + Mathf.Lerp(4f, 9f, (float)_rng.NextDouble()); } // just ended
            float rate = Mathf.Max(0f, IdleTuning.Current.ArchetypeNotice);
            if (!on && target != null && rate > 0f && now >= _nextNotice && now - s_hoveredSince > 0.7f && now - s_lastNotice > 0.6f
                && !_editing && !_look.IsExamining && !_look.IsWinking && !_winkPending && (_idle == null || (!_idle.LookingAway && !_idle.Glancing)))
            {
                int others = 0;
                foreach (var f in s_shown) if (f != null && f != this && f._noticeUntil > now) others++;
                // At rate 1, a neighbour (an adjacent cell) about every 15 s, one further away every 50 s: with eight on
                // show, about one look over every 4 s in all while the cursor rests on one of them.
                float cells = CellsBetween(target);
                float perSecond = rate * (cells < 1.6f ? 0.066f : 0.02f);
                if (others < 2 && cells > 0f && _rng.NextDouble() < perSecond * Time.deltaTime)
                {
                    on = true; _noticeOf = target; s_lastNotice = now;
                    _noticeUntil = now + Mathf.Lerp(0.8f, 1.8f, (float)_rng.NextDouble());
                    if (_rng.NextDouble() < 0.3) _look.Smile(1.4f);
                    Log($"archetype view: {_manager.name} looks over at {target._manager.name}");
                }
            }
            if (on)
            {
                var eyes = target._cam != null && target._look.IsBound ? target.ScreenOf(target._look.EyeCenter) : null;
                if (eyes.HasValue) _noticePoint = CursorWorldPoint(eyes.Value);
                else on = false;
            }
            return on;
        }

        // How far the other's cell is from this one, in cells (centre to centre over this cell's width; 0 if unknown).
        float CellsBetween(PreviewIdleFace other)
        {
            if (other == null || other._view == null || _view == null) return 0f;
            var a = ScreenRectOf(_view.rectTransform); var b = ScreenRectOf(other._view.rectTransform);
            return a.width > 1f ? Vector2.Distance(a.center, b.center) / a.width : 0f;
        }

        static readonly Vector3[] s_corners = new Vector3[4];
        static Rect ScreenRectOf(RectTransform rt)
        {
            var canvas = rt.GetComponentInParent<Canvas>();
            var uiCam = canvas == null || canvas.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.rootCanvas.worldCamera;
            rt.GetWorldCorners(s_corners);
            Vector2 a = RectTransformUtility.WorldToScreenPoint(uiCam, s_corners[0]), b = RectTransformUtility.WorldToScreenPoint(uiCam, s_corners[2]);
            return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
        }

        // ---------- the switch between the character view and the archetype view ----------
        // The first character is kept across the switch (she is the archetype view's first cell), so what she was doing
        // came along: a gaze hold went on at a spot from the other view, her marker pinned to her cell's edge, and edit
        // focus kept her alone of the eight straight ahead until the cursor had been away from the panel for a while
        // (2026-11-24). Like a change of tab, the switch ends both; the others start fresh anyway.
        void UpdateViewSwitch(float now)
        {
            bool archetypeView = RecipeSelectionPanel.Instance != null && RecipeSelectionPanel.Instance.IsInArchetypeDesigner;
            if (_archetypeView.HasValue && _archetypeView.Value != archetypeView)
            {
                if (_look.IsExamining) { Log("look spot off (the view switched)"); _look.StopExamining(); HideHold(); }
                if (_editing) EndEdit(now, "the view switched");
            }
            _archetypeView = archetypeView;
        }

        // ---------- edit focus: still, straight ahead of her body, while the user designs ----------
        void UpdateEditFocus(Vector2 pointer, float now)
        {
            var tune = IdleTuning.Current;
            var tab = _tabs != null ? _tabs.SelectedCategory : null;
            var sub = _tabs != null ? _tabs.SelectedSubcategory : null;
            bool tabChanged = tab != _tab, subChanged = sub != _subTab;
            _tab = tab; _subTab = sub;
            if (tabChanged && _editing) EndEdit(now, "another tab");
            // A sub-tab keeps edit focus; into Facial Hair it gets as still as the face tabs.
            else if (subChanged && _editing && FaceTab) { _look.EndReaction(); _winkPending = false; }
            // The tabs that show her in a close-up (Face, Hair with Facial Hair, Emotions) still from the moment they open
            // (Idle Tuning, off by default): following the cursor to the tab's buttons and tiles put her eyes in their
            // corners, filling the screen, just as the user came to look at her face.
            if ((tabChanged || subChanged) && !_editing && tune.EditFocus && tune.EditFocusCloseUps && CloseUpTab) StartEdit("opened a close-up tab");
            // A press in the generator's right-hand UI: while it is held (a drag), the cursor may leave the panel. A press
            // anywhere else (the view, the F8 dev panel) no longer counts as being near it.
            if (ButtonDown(0)) _pressInPanel = InPanelUi(pointer);
            if (!tune.EditFocus && !FrecklePainter.Active) { if (_editing) EndEdit(now, "off"); }
            else
            {
                if (ButtonDown(0) && OnEditControl(pointer)) StartEdit("a control");
                // Hair, Clothes and Emotions: a click in the tab's list (a right-click randomizes a tile's colour) or
                // scrolling it. Before that, following the cursor into the panel stays as it is.
                else if (TileTab && ((ButtonDown(0) && OnTabList(pointer, false)) || (ButtonDown(1) && OnTabList(pointer, true)))) StartEdit("a click in the list");
                else if (TileTab && !_editing && Scrolled() && OnTabList(pointer, false, scroll: true)) StartEdit("scrolling the list");
                // Turning or zooming the view while it is close on her face: the user is looking her over (a cheek, the
                // profile), so she holds still instead of chasing the cursor around her face. At full-body distance this
                // stays as it was. The turn is read from the view's angle (only a right-drag changes it), the zoom from the
                // wheel over the view.
                if (ViewWorkedClose(pointer)) { if (!_editing) StartEdit("turning or zooming the view close on the face"); _viewWork = true; _awaySince = -1f; }
                // A drag may leave the panel; only the cursor resting elsewhere for a while ends it. With no panel found
                // (a changed generator UI) only a drag counts as near, so it still ends instead of staying on for good.
                if (_editing)
                {
                    bool near = (_pressInPanel && ButtonHeld(0)) || (_panel != null && RectTransformUtility.RectangleContainsScreenPoint(_panel, pointer, UiCam(_panelCanvas)));
                    if (near) _awaySince = -1f;
                    else if (_awaySince < 0f) _awaySince = now;
                    else if (tune.EditFocusAwaySeconds > 0f && now - _awaySince > tune.EditFocusAwaySeconds) EndEdit(now, "cursor away from the panel");
                }
            }
            // The freckle brush is on: still for as long as it is, wherever the cursor goes.
            if (FrecklePainter.Active) { if (!_editing) StartEdit("freckle brush"); _awaySince = -1f; }
            // How still she gets: eased in over about half a second, out over about a second.
            bool faceStill = FaceTab || (_viewWork && CameraManager.Instance.IsCloseOnFace);
            float target = _editing ? Mathf.Clamp01(faceStill ? tune.EditFocusFace : tune.EditFocusOther) : 0f;
            _editFocus = Mathf.MoveTowards(_editFocus, target, Time.deltaTime / (target > _editFocus ? 0.5f : 1.2f));
            if (_idle != null) _idle.EditFocus = _editFocus;
        }

        void StartEdit(string how)
        {
            if (!_editing) Log("edit focus on (" + (_tab != null ? _tab.CategoryName : "?") + (_subTab != null ? " / " + _subTab.Name : "") + ", " + how + ")");
            _editing = true; _awaySince = -1f;
            if (FaceTab) { _look.EndReaction(); _winkPending = false; }
        }

        // The view turned (a right-drag) or zoomed (the wheel over the view) this frame while it is close on her face.
        bool ViewWorkedClose(Vector2 pointer)
        {
            var view = CameraManager.Instance;
            float angle = view.CurrentAngle;
            bool turned = !float.IsNaN(_lastViewAngle) && Mathf.Abs(Mathf.DeltaAngle(angle, _lastViewAngle)) > 0.05f;
            _lastViewAngle = angle;
            if (!view.IsCloseOnFace) return false;
            return turned || (Scrolled() && OverView(pointer));
        }

        void EndEdit(float now, string why)
        {
            _editing = false; _awaySince = -1f; _viewWork = false;
            // Not glued to the cursor again at once, as when it comes out of the bottom or left area.
            _reacquireUntil = now + Mathf.Lerp(ReacquireDelayMin, Mathf.Max(ReacquireDelayMin, ReacquireDelayMax), (float)_rng.NextDouble());
            Log("edit focus off: " + why);
        }

        // The topmost UI under the point belongs to the right-hand panel or a colour picker (the F8 dev panel's
        // click-catcher sits over everything, so a press on it is not).
        bool InPanelUi(Vector2 screen)
        {
            var top = TopHit(screen);
            return top != null && ((_panel != null && top.transform.IsChildOf(_panel)) || top.GetComponentInParent<UICategoryBase>() != null
                                   || top.GetComponentInParent<UIPaintPanel>() != null);
        }

        // The press landed on a control that changes the character in the right-hand panel: a slider, a colour picker,
        // the emotion pad (anything dragged that is not a scroll list, a scrollbar or a text field), a colour swatch (the
        // Body tab's skin, eye and lip colours are clicks, not drags, and Body is not a tile tab), a face preset, or any
        // button, slider or text field of the Freckles panel.
        bool OnEditControl(Vector2 screen)
        {
            var top = TopHit(screen);
            if (top == null) return false;
            var drag = ExecuteEvents.GetEventHandler<IDragHandler>(top);
            bool control = drag != null && drag.GetComponent<ScrollRect>() == null && drag.GetComponent<Scrollbar>() == null
                           && drag.GetComponent<InputField>() == null && drag.GetComponent<TMPro.TMP_InputField>() == null;
            bool swatch = top.GetComponentInParent<UIColorPalleteButton>() != null;
            // The Freckles panel: every control in it, not only its sliders. Most of them are clicks (the looks and their
            // dice, the switch, the Fine-tune fold, Paint, Erase, Mirror, Remove touch-ups, Pattern ID and its dice), and
            // she kept following the cursor over them (requester, 2026-11-22).
            bool freckles = top.GetComponentInParent<UISkinDetailControls>() != null
                            && (control || ExecuteEvents.GetEventHandler<IPointerClickHandler>(top) != null
                                || top.GetComponentInParent<TMPro.TMP_InputField>() != null);
            if (!control && !swatch && !freckles && top.GetComponentInParent<UIFacePresetButton>() == null) return false;
            return (_panel != null && top.transform.IsChildOf(_panel)) || top.GetComponentInParent<UICategoryBase>() != null || top.GetComponentInParent<UIPaintPanel>() != null;
        }

        // The press (or the wheel) landed in the open tab's list in the right-hand panel, not on its tab or sub-tab
        // buttons: anything there that takes a click, a drag or the wheel (a tile, its colour or weight, a button, the
        // list or its scrollbar), but not a text field. tileOnly: only an item tile (a right-click). scroll: only
        // something the wheel scrolls.
        bool OnTabList(Vector2 screen, bool tileOnly, bool scroll = false)
        {
            var content = _tabs != null ? _tabs.ContentPanel : null;
            if (content == null) return false;
            var top = TopHit(screen);
            if (top == null) return false;
            bool inList = top.transform.IsChildOf(content) || top.GetComponentInParent<UIPaintPanel>() != null;
            if (!inList) return false;
            if (tileOnly) return top.GetComponentInParent<UIAppearanceOptionButton>() != null;
            if (scroll) return ExecuteEvents.GetEventHandler<IScrollHandler>(top) != null;
            if (top.GetComponentInParent<InputField>() != null || top.GetComponentInParent<TMPro.TMP_InputField>() != null) return false;
            return ExecuteEvents.GetEventHandler<IPointerClickHandler>(top) != null || ExecuteEvents.GetEventHandler<IPointerDownHandler>(top) != null
                   || ExecuteEvents.GetEventHandler<IDragHandler>(top) != null || ExecuteEvents.GetEventHandler<IScrollHandler>(top) != null;
        }

        // The topmost UI element under a screen point (none: null).
        GameObject TopHit(Vector2 screen)
        {
            var es = EventSystem.current;
            if (es == null) return null;
            if (_ped == null) _ped = new PointerEventData(es);
            _ped.position = screen;
            _hits.Clear();
            es.RaycastAll(_ped, _hits);
            _lastRayPointer = new Vector2(-1, -1); // the hover's own raycast shares these lists: let it run again
            foreach (var h in _hits) if (h.gameObject != null) return h.gameObject;
            return null;
        }

        // The bottom area (the filmstrip and below the character's knees) and the left panel, from screen fractions.
        bool InGazeZone(Vector2 pointer)
        {
            if (Screen.height <= 0 || Screen.width <= 0) return false;
            float x = pointer.x / Screen.width, fromTop = 1f - pointer.y / Screen.height;
            return fromTop > BottomZoneFromTop || (x < LeftZoneWidth && fromTop > LeftZoneFromTop) || OverFilmstrip(pointer);
        }

        // True while she should be looking back at the viewer instead of the cursor in the bottom or left area. Entering
        // the areas gives one glance of a random 1-1.8 s (the preview's seeded random); after that the cursor is ignored,
        // moving or not, between the areas too, until it has left them. Leaving them starts the re-acquire delay.
        bool GazeZoneExpired(Vector2 pointer, float now)
        {
            if (!LimitGazeDown) { _downSince = -1f; _downSpent = false; _wasInZone = false; return false; }
            bool inZone = InGazeZone(pointer);
            if (!inZone)
            {
                if (_wasInZone) _reacquireUntil = now + Mathf.Lerp(ReacquireDelayMin, Mathf.Max(ReacquireDelayMin, ReacquireDelayMax), (float)_rng.NextDouble());
                _wasInZone = false; _downSince = -1f; _downSpent = false;
                return false;
            }
            if (!_wasInZone)
            {
                _wasInZone = true; _downSpent = false; _downSince = now;
                _downLimit = Mathf.Lerp(DownHoldMin, Mathf.Max(DownHoldMin, DownHoldMax), (float)_rng.NextDouble());
            }
            if (_downSpent) return true;
            if (now - _downSince < _downLimit) return false;
            _downSpent = true;
            Log("gaze limit: back to the viewer");
            return true;
        }

        bool OverFilmstrip(Vector2 pointer) =>
            _filmstrip != null && _filmstrip.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(_filmstrip, pointer, UiCam(_filmstripCanvas));

        // ---------- the look spot ----------
        void UpdateSpot(Vector2 pointer, float now)
        {
            // A double-click: two clicks (short and nearly still, not a drag) close together in time and place. With the
            // freckle brush on, a press on the face it can paint is a dab of the brush: it never counts as a click here,
            // so a double-click there paints twice and leaves the hold as it is. Everywhere else the clicks work as
            // without the brush (until 2026-11-22 the brush switched every double-click off, and a hold could be neither
            // set nor ended while painting). The hold's marker wins over the brush: a press on it is a click, also where
            // zooming has moved it onto the face, so a double-click there releases the hold (2026-11-24).
            // While the colour picker or a similar floating panel is open, or was a moment ago, the hold is left alone:
            // a double-click in the picker (on the hex value, to select it) set or released it (requester, 2026-11-24).
            // The eyes still follow the cursor meanwhile, as before.
            if (FloatingPanelLately(now)) { _lastClick = _pressTime = _rPressTime = -99f; return; }
            if (ButtonDown(0)) { _pressPos = pointer; _pressTime = now; _pressPaints = FrecklePainter.OverPaintable && !OnAnyHoldMarker(pointer); }
            if (ButtonUp(0) && now - _pressTime < 0.4f && (pointer - _pressPos).sqrMagnitude < 64f)
            {
                if (_pressPaints) _lastClick = -99f;
                else
                {
                    bool second = now - _lastClick < 0.4f && (pointer - _lastClickPos).sqrMagnitude < 144f;
                    _lastClick = second ? -99f : now; _lastClickPos = pointer;
                    // On the hold's marker: it ends (also where the marker sits over the panel, pinned to the view's edge).
                    // Not where a button, field or list of the UI lies under it: the double-click is theirs.
                    if (second && _look.IsExamining && OnHoldMarker(pointer) && !OnUiControl(pointer)) EndSpot(pointer, "marker double-clicked");
                    else if (second && OverView(pointer))
                    {
                        if (OnFace(pointer))
                        {
                            // On the face: back to the viewer, with a smile.
                            if (_look.IsExamining) EndSpot(pointer, "face double-clicked");
                            _look.StopExamining();
                            if (!_look.IsWinking) _look.Smile(1.6f);
                        }
                        else SetSpot(pointer, now);
                    }
                }
            }
            // A quick right-click ends it; a right-drag turns the view and leaves it be.
            if (ButtonDown(1)) { _rPressPos = pointer; _rPressTime = now; }
            if (ButtonUp(1) && now - _rPressTime < 0.4f && (pointer - _rPressPos).sqrMagnitude < 64f && OverView(pointer))
            {
                if (_look.IsExamining) EndSpot(pointer, "right-click");
                _look.StopExamining();
            }
        }

        // ---------- floating panels: the colour picker and the like ----------
        // A click outside the colour picker closes it on the press, before this runs, so "a moment ago" counts too: the
        // second click of a double-click that closed it doesn't set a hold either.
        float _floatingSeen = -99f;
        internal static bool FloatingPanelOpen => UIColorWheelPanel.AnyOpen || ColorPickerTool.IsActive || ModalWindow.IsShowing;
        bool FloatingPanelLately(float now)
        {
            if (FloatingPanelOpen) _floatingSeen = now;
            return now - _floatingSeen < 0.5f;
        }

        // Part of a panel or window over the view: the colour picker, a message window, a popup, the floating hat panel,
        // a paint panel, or (withPanel) the right-hand panel. Their plain backgrounds take no clicks, so the view's own
        // rule let a double-click on them through.
        bool InPanelOrWindow(GameObject go, bool withPanel)
        {
            if (go == null) return false;
            if (withPanel && _panel != null && go.transform.IsChildOf(_panel)) return true;
            return go.GetComponentInParent<UIColorWheelPanel>() != null || go.GetComponentInParent<ModalWindow>() != null
                   || go.GetComponentInParent<PopupPanel>() != null || go.GetComponentInParent<HatStyleFloatingPanel>() != null
                   || go.GetComponentInParent<UIPaintPanel>() != null;
        }

        // The topmost UI under the point takes clicks (a button, a field, a list) or is part of a floating panel; the
        // character's own view does not count.
        bool OnUiControl(Vector2 screen)
        {
            var top = TopHit(screen);
            if (top == null) return false;
            for (var t = top.transform; t != null; t = t.parent)
                if ((_view != null && t == _view.transform) || t.GetComponent<CharacterRenderTextureInstance>() != null) return false;
            return InPanelOrWindow(top, false) || ExecuteEvents.GetEventHandler<IPointerClickHandler>(top) != null || ExecuteEvents.GetEventHandler<IPointerDownHandler>(top) != null
                   || ExecuteEvents.GetEventHandler<IScrollHandler>(top) != null || ExecuteEvents.GetEventHandler<IDragHandler>(top) != null;
        }

        // Ends the hold, with the closing ring where it ended.
        void EndSpot(Vector2 screen, string how)
        {
            Log("look spot off (" + how + ")");
            ShowMarker(screen, false);
            _look.StopExamining();
        }

        void SetSpot(Vector2 screen, float now)
        {
            if (!_look.IsExamining) Log("look spot on");
            // Held in the world, so turning the view doesn't drag the gaze along with the screen.
            bool winking = _look.IsWinking;
            _spotWorld = CursorWorldPoint(screen);
            _look.Examine(_spotWorld);
            _spotScreen = screen;
            ShowMarker(screen, true);
            // Examine raises the brows a little; no hover reaction over that.
            if (!winking) { _cooldownUntil = now + 1.4f; _hoverReacted = true; }
        }

        // ---------- the look spot's marker: a ripple where it was set, a closing ring where it ended ----------
        // Drawn in code (no assets) and only for a moment, so screenshots stay clean. White like the generator's panels,
        // over a faint navy halo so it also reads on light clothes and backdrops. Sizes are for a 1080-pixel-high view.
        RectTransform _marker; RawImage _markerHalo, _markerRing, _markerEcho, _markerDot;
        float _markerStart = -99f; bool _markerOpen; Vector2 _spotScreen;
        static Texture2D _ringTex, _haloTex, _dotTex;
        const float MarkerHaloAlpha = 0.22f;

        void ShowMarker(Vector2 screen, bool open)
        {
            if (_marker == null) BuildMarker();
            _marker.anchoredPosition = CanvasPoint(screen);
            _markerStart = Time.time; _markerOpen = open;
            _marker.gameObject.SetActive(true);
            UpdateMarker();
        }

        // A screen point in the marker canvas's units, from its bottom-left corner (the markers are anchored there).
        Vector2 CanvasPoint(Vector2 screen)
        {
            var root = (RectTransform)_marker.parent;
            var canvas = root.GetComponent<Canvas>();
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screen, canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera, out var local);
            return local - root.rect.min;
        }

        void BuildMarker()
        {
            var root = new GameObject("Look spot marker", typeof(Canvas));
            root.transform.SetParent(transform, false);
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 500; // over the generator's UI; no raycaster, so clicks pass
            _marker = new GameObject("Marker", typeof(RectTransform)).GetComponent<RectTransform>();
            _marker.SetParent(root.transform, false);
            _marker.anchorMin = _marker.anchorMax = Vector2.zero; _marker.sizeDelta = Vector2.zero;
            if (_ringTex == null) { _ringTex = RoundTexture(0.84f, 0.07f, 0.035f); _haloTex = RoundTexture(0.84f, 0.16f, 0.14f); _dotTex = RoundTexture(0f, 0.62f, 0.12f); }
            _markerHalo = MarkerImage(_haloTex, new Color(0.04f, 0.11f, 0.22f, MarkerHaloAlpha));
            _markerEcho = MarkerImage(_ringTex, Color.white);
            _markerRing = MarkerImage(_ringTex, Color.white);
            _markerDot = MarkerImage(_dotTex, Color.white);
            _marker.gameObject.SetActive(false);
            // The hold's marker, under the ripple (which plays over it as the hold is set).
            _hold = new GameObject("Gaze hold", typeof(RectTransform), typeof(RawImage)).GetComponent<RectTransform>();
            _hold.SetParent(root.transform, false);
            _hold.SetAsFirstSibling();
            _hold.anchorMin = _hold.anchorMax = Vector2.zero; _hold.pivot = new Vector2(0.5f, 0.5f);
            _holdImage = _hold.GetComponent<RawImage>();
            _holdImage.texture = _holdTex != null ? _holdTex : _holdTex = HoldTexture();
            _holdImage.raycastTarget = false;
            _hold.gameObject.SetActive(false);
        }

        RawImage MarkerImage(Texture2D texture, Color color)
        {
            var img = new GameObject(texture == _dotTex ? "Dot" : texture == _haloTex ? "Halo" : "Ring", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            img.rectTransform.SetParent(_marker, false);
            img.texture = texture; img.color = color; img.raycastTarget = false;
            return img;
        }

        void UpdateMarker()
        {
            if (_marker == null || !_marker.gameObject.activeSelf) return;
            float t = Time.time - _markerStart, u = ((RectTransform)_marker.parent).rect.height / 1080f;
            if (_markerOpen)
            {
                // Set: a ring ripples out with a softer echo a beat behind, and a dot pops in at the point and fades last.
                if (t > 0.75f) { _marker.gameObject.SetActive(false); return; }
                float k = t / 0.55f, e = 1f - Cube(1f - Mathf.Clamp01(k));
                Mark(_markerRing, Mathf.Lerp(18f, 66f, e) * u, RippleAlpha(k));
                Mark(_markerHalo, Mathf.Lerp(18f, 66f, e) * u, RippleAlpha(k));
                float k2 = (t - 0.1f) / 0.55f;
                Mark(_markerEcho, Mathf.Lerp(14f, 44f, 1f - Cube(1f - Mathf.Clamp01(k2))) * u, 0.55f * RippleAlpha(k2));
                float pop = Mathf.Clamp01(t / 0.16f);
                Mark(_markerDot, 10f * u * (1f + 0.35f * Mathf.Sin(pop * Mathf.PI)) * pop, Mathf.Clamp01((0.75f - t) / 0.35f));
            }
            else
            {
                // Ended: one ring closes in on the point and is gone.
                if (t > 0.32f) { _marker.gameObject.SetActive(false); return; }
                float k = t / 0.32f, e = 1f - Cube(1f - k);
                Mark(_markerRing, Mathf.Lerp(48f, 10f, e) * u, 0.9f * (1f - k * k));
                Mark(_markerHalo, Mathf.Lerp(48f, 10f, e) * u, 1f - k * k);
                Mark(_markerEcho, 0f, 0f); Mark(_markerDot, 0f, 0f);
            }
        }

        static float Cube(float x) => x * x * x;
        static float RippleAlpha(float k) => k <= 0f || k >= 1f ? 0f : Mathf.Clamp01(k * 8f) * (1f - k) * (1f - k * 0.3f);

        void Mark(RawImage img, float size, float alpha)
        {
            img.rectTransform.sizeDelta = new Vector2(size, size);
            var c = img.color; c.a = alpha * (img == _markerHalo ? MarkerHaloAlpha : 1f); img.color = c;
        }

        // A white disc or ring with soft edges: radius and half-width as shares of the texture's half size.
        static Texture2D RoundTexture(float radius, float halfWidth, float soft)
        {
            const int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Look spot marker" };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float d = Mathf.Abs(Mathf.Sqrt(dx * dx + dy * dy) - radius);
                    float a = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(halfWidth - soft, halfWidth + soft, d));
                    px[y * n + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(a)));
                }
            tex.SetPixels32(px); tex.Apply(false, true);
            return tex;
        }

        // ---------- the hold's marker: a still ring with a dot on the spot she holds her gaze on ----------
        // While the gaze is held, so the user remembers she is "stuck" and where she looks (requester, 2026-11-22). Quiet
        // and still: an off-white ring and dot with a thin dark edge (reads on light and dark), about the size of a
        // slider knob, a short fade in and out and nothing else. It sits on the spot as the view shows it (the spot lives
        // in the scene: zooming moves it on screen), and at the nearest edge of the open part of the view (clear of the
        // panels and the filmstrip) while the spot is outside it.
        // Hovering it explains it with the generator's tooltip; it takes no clicks (no raycaster), so the view, the
        // brush and the panel under it keep theirs. On the screen only: the character's thumbnails, the filmstrip and
        // exports are rendered by their own cameras, without the creator's UI.
        RectTransform _hold; RawImage _holdImage; static Texture2D _holdTex;
        float _holdAlpha, _holdHoverSince = -1f, _holdRadius; bool _holdPinned, _holdTip; Vector2 _holdScreen;
        const float HoldSize = 24f;          // its diameter, canvas units for a 1080-high screen
        const float HoldTipDelay = 0.5f;     // as the generator's own tooltips
        internal bool HoldShown => _hold != null && _hold.gameObject.activeSelf && _holdAlpha > 0.5f;   // read by test tools
        internal Vector2 HoldScreen => _holdScreen;
        internal bool HoldPinned => _holdPinned;
        internal Vector3 HoldSpot => _spotWorld;
        internal static string HoldTip => $"Gaze held here. {UISkinDetailControls.Key("Double-click")} to release.";

        void UpdateHold(Vector2 pointer)
        {
            bool held = _look.IsExamining;
            if (_hold == null) { if (!held) return; BuildMarker(); }
            _holdAlpha = Mathf.MoveTowards(_holdAlpha, held ? 1f : 0f, Time.unscaledDeltaTime / (held ? 0.15f : 0.12f));
            if (_holdAlpha <= 0f) { HideHold(); return; }
            var root = (RectTransform)_hold.parent;
            var canvas = root.GetComponent<Canvas>();
            float scale = root.rect.height / 1080f;
            // Its size on screen (pixels), for the clamp and the hover.
            _holdRadius = HoldSize * canvas.pixelRect.height / 1080f * 0.5f;
            // Where the spot is on screen, kept inside the open part of the view by the marker's radius and a margin.
            var area = OpenViewArea(canvas.pixelRect);
            float inset = _holdRadius + 6f;
            var inner = Rect.MinMaxRect(area.xMin + inset, area.yMin + inset, Mathf.Max(area.xMin + inset, area.xMax - inset), Mathf.Max(area.yMin + inset, area.yMax - inset));
            var spot = ScreenOfAny(_spotWorld);
            var at = new Vector2(Mathf.Clamp(spot.x, inner.xMin, inner.xMax), Mathf.Clamp(spot.y, inner.yMin, inner.yMax));
            _holdPinned = (at - spot).sqrMagnitude > 0.25f;
            _holdScreen = at;
            _hold.gameObject.SetActive(true);
            _hold.anchoredPosition = CanvasPoint(at);
            _hold.sizeDelta = new Vector2(HoldSize * scale, HoldSize * scale);
            _holdImage.color = new Color(1f, 1f, 1f, _holdAlpha * (_holdPinned ? 0.85f : 1f));
            // The tooltip after half a second over it, gone when the pointer leaves (or the hold ends).
            bool over = held && OnHoldMarker(pointer);
            if (!over) { _holdHoverSince = -1f; if (_holdTip) { UITooltip.Instance?.Hide(); _holdTip = false; } }
            else if (_holdHoverSince < 0f) _holdHoverSince = Time.unscaledTime;
            else if (!_holdTip && Time.unscaledTime - _holdHoverSince >= HoldTipDelay && UITooltip.Instance != null)
            {
                UITooltip.Instance.Show(HoldTip, 300f, true);
                _holdTip = true;
            }
        }

        // The part of the view the panels leave open (screen pixels): the view and the screen, less the left column
        // (Left Zone Width), the right-hand panel, the filmstrip and the top bar's buttons. A marker for a spot outside it
        // is pinned at its edge, where it is seen and can be double-clicked, never under or over a panel.
        Rect OpenViewArea(Rect screen)
        {
            var area = screen;
            if (_view != null)
            {
                var v = ScreenRectOf(_view.rectTransform);
                area = Rect.MinMaxRect(Mathf.Max(area.xMin, v.xMin), Mathf.Max(area.yMin, v.yMin), Mathf.Min(area.xMax, v.xMax), Mathf.Min(area.yMax, v.yMax));
            }
            float xMin = Mathf.Max(area.xMin, screen.xMin + LeftZoneWidth * screen.width), xMax = area.xMax;
            float yMin = area.yMin, yMax = Mathf.Min(area.yMax, screen.yMax - 0.1f * screen.height);
            if (_panel != null && _panel.gameObject.activeInHierarchy) { var p = ScreenRectOf(_panel); if (p.xMin > xMin + 100f && p.xMin < xMax) xMax = p.xMin; }
            if (_filmstrip != null && _filmstrip.gameObject.activeInHierarchy) { var f = ScreenRectOf(_filmstrip); if (f.yMax > yMin && f.yMax < yMax - 100f) yMin = f.yMax; }
            return xMax - xMin > 60f && yMax - yMin > 60f ? Rect.MinMaxRect(xMin, yMin, xMax, yMax) : area;
        }

        void HideHold()
        {
            if (_holdTip) { UITooltip.Instance?.Hide(); _holdTip = false; }
            _holdHoverSince = -1f;
            if (_look == null || !_look.IsExamining) _holdAlpha = 0f;
            if (_hold != null && _hold.gameObject.activeSelf) _hold.gameObject.SetActive(false);
        }

        // The pointer is on the hold's marker (a little beyond its ring, so it is easy to hit).
        bool OnHoldMarker(Vector2 screen) => _hold != null && _hold.gameObject.activeSelf && (screen - _holdScreen).magnitude <= _holdRadius + 5f;

        // On the marker of any character's held gaze (the archetype view has one per character): the freckle brush makes
        // way there, so a click or double-click on a marker that sits over the face never paints.
        internal static bool OnAnyHoldMarker(Vector2 screen)
        {
            foreach (var f in s_shown)
                if (f != null && f.isActiveAndEnabled && f._look != null && f._look.IsExamining && f.OnHoldMarker(screen)) return true;
            return false;
        }

        // A world point on the screen like ScreenOf, also behind the camera (then mirrored and pushed far out, so the
        // clamp puts the marker on the edge toward it).
        Vector2 ScreenOfAny(Vector3 world)
        {
            var vp = _cam.WorldToViewportPoint(world);
            if (vp.z <= 0f) { vp.x = 0.5f + (0.5f - vp.x) * 1000f; vp.y = 0.5f + (0.5f - vp.y) * 1000f; }
            if (_view == null) return new Vector2(vp.x * Screen.width, vp.y * Screen.height);
            var uv = new Vector2((vp.x - _view.uvRect.x) / _view.uvRect.width, (vp.y - _view.uvRect.y) / _view.uvRect.height);
            var rect = _view.rectTransform.rect;
            var canvas = _view.canvas;
            var uiCam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            return RectTransformUtility.WorldToScreenPoint(uiCam, _view.rectTransform.TransformPoint(new Vector2(rect.xMin + uv.x * rect.width, rect.yMin + uv.y * rect.height)));
        }

        // An off-white ring and centre dot, each with a thin dark edge (the brush ring's way of reading on light and dark
        // skin and backdrops), mipmapped so it stays clean at the small size it is drawn.
        static Texture2D HoldTexture()
        {
            const int n = 64;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "Gaze hold marker", hideFlags = HideFlags.DontSave };
            var px = new Color32[n * n];
            var light = new Color(0.96f, 0.95f, 0.92f); var dark = new Color(0.05f, 0.07f, 0.11f);
            float half = n * 0.5f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float r = new Vector2(x + 0.5f - half, y + 0.5f - half).magnitude;
                    // ring: centre radius 23 px of 32, 5 px wide; dot: 6 px radius; dark edges 2.5 px around both
                    float ring = Mathf.Clamp01(3.2f - Mathf.Abs(r - 23f)), ringEdge = Mathf.Clamp01(5.7f - Mathf.Abs(r - 23f));
                    float dot = Mathf.Clamp01(6.5f - r), dotEdge = Mathf.Clamp01(9f - r);
                    float l = Mathf.Max(ring, dot), d = Mathf.Max(ringEdge, dotEdge) * 0.8f;
                    float a = Mathf.Max(l, d);
                    var c = a > 0f ? Color.Lerp(dark, light, l / a) : light;
                    px[y * n + x] = new Color32((byte)(255f * c.r), (byte)(255f * c.g), (byte)(255f * c.b), (byte)Mathf.RoundToInt(255f * a));
                }
            tex.SetPixels32(px); tex.Apply(true, true);
            return tex;
        }

        // The click landed on the character's view, not on a button, list or slider over it. The top hit is often not
        // the view's own image but its frame (CharacterRenderTextureInstance) or a plain backdrop, so like the
        // generator's own zoom check, only something that takes clicks or scrolling counts as in the way.
        bool OverView(Vector2 screen)
        {
            var es = EventSystem.current;
            if (es == null) return true;
            if (_view == null) return !es.IsPointerOverGameObject();
            var canvas = _view.canvas;
            var uiCam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            if (!RectTransformUtility.RectangleContainsScreenPoint(_view.rectTransform, screen, uiCam)) return false;
            if (_ped == null) _ped = new PointerEventData(es);
            _ped.position = screen;
            _hits.Clear();
            es.RaycastAll(_ped, _hits);
            _lastRayPointer = new Vector2(-1, -1); // the hover's own raycast shares these lists: let it run again
            // Anywhere on a panel or window over the view, its plain background too (2026-11-24).
            foreach (var h in _hits)
                if (InPanelOrWindow(h.gameObject, true)) { Log($"look spot: click went to the panel ({h.gameObject.name})"); return false; }
            foreach (var h in _hits)
            {
                if (h.gameObject == null) continue;
                for (var t = h.gameObject.transform; t != null; t = t.parent)
                    if (t == _view.transform || t.GetComponent<CharacterRenderTextureInstance>() != null) return true;
                var go = h.gameObject;
                bool blocks = ExecuteEvents.GetEventHandler<IPointerClickHandler>(go) != null || ExecuteEvents.GetEventHandler<IPointerDownHandler>(go) != null
                    || ExecuteEvents.GetEventHandler<IScrollHandler>(go) != null || ExecuteEvents.GetEventHandler<IDragHandler>(go) != null;
                if (blocks) Log($"look spot: click went to {go.name}");
                return !blocks;
            }
            return true;
        }

        // Within about a head's width of the eyes on screen.
        bool OnFace(Vector2 screen)
        {
            var c = ScreenOf(_look.EyeCenter); var edge = ScreenOf(_look.EyeCenter + _cam.transform.right * 0.12f);
            return c.HasValue && edge.HasValue && (screen - c.Value).magnitude < (edge.Value - c.Value).magnitude;
        }

        // The inverse of CursorWorldPoint's mapping: a world point to screen pixels, through the view's image.
        Vector2? ScreenOf(Vector3 world)
        {
            var vp = _cam.WorldToViewportPoint(world);
            if (vp.z <= 0f) return null;
            if (_view == null) return new Vector2(vp.x * Screen.width, vp.y * Screen.height);
            var uv = new Vector2((vp.x - _view.uvRect.x) / _view.uvRect.width, (vp.y - _view.uvRect.y) / _view.uvRect.height);
            var rect = _view.rectTransform.rect;
            var canvas = _view.canvas;
            var uiCam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            return RectTransformUtility.WorldToScreenPoint(uiCam, _view.rectTransform.TransformPoint(new Vector2(rect.xMin + uv.x * rect.width, rect.yMin + uv.y * rect.height)));
        }

        // Where the cursor is, as a point "on the glass": on the camera's ray through it, close to the camera, so a
        // cursor on the character's face means eye contact and one over the side panel a look to that side.
        Vector3 CursorWorldPoint(Vector2 screen)
        {
            Vector2 viewport;
            if (_view != null)
            {
                var canvas = _view.canvas;
                var uiCam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
                RectTransformUtility.ScreenPointToLocalPointInRectangle(_view.rectTransform, screen, uiCam, out var local);
                var rect = _view.rectTransform.rect;
                var uv = new Vector2((local.x - rect.xMin) / rect.width, (local.y - rect.yMin) / rect.height);
                viewport = _view.uvRect.position + Vector2.Scale(uv, _view.uvRect.size);
            }
            else viewport = new Vector2(screen.x / Screen.width, screen.y / Screen.height);
            var ray = _cam.ViewportPointToRay(new Vector3(viewport.x, viewport.y, 0f));
            float d = Vector3.Distance(_cam.transform.position, _look.HeadBone.position) * 0.45f;
            return ray.GetPoint(d);
        }

        // ---------- hover and pick: what is about to be chosen ----------
        void UpdateHover(Vector2 pointer, float now)
        {
            // Raycast the UI only when the cursor moved (or every 10 frames, for lists that scroll under it).
            var es = EventSystem.current;
            if (es != null && ((pointer - _lastRayPointer).sqrMagnitude > 0.25f || Time.frameCount - _rayFrame >= 10))
            {
                _lastRayPointer = pointer; _rayFrame = Time.frameCount;
                if (_ped == null) _ped = new PointerEventData(es);
                _ped.position = pointer;
                _hits.Clear();
                es.RaycastAll(_ped, _hits);
                GameObject top = null;
                foreach (var h in _hits) if (h.gameObject != null) { top = h.gameObject; break; }
                var tile = top != null ? top.GetComponentInParent<UIAppearanceOptionButton>() : null;
                if (tile != _hoverTile)
                {
                    if (_hoverTile != null && _hoverReacted) _look.EndReaction(); // leaving a tile lets the reaction fade
                    _hoverTile = tile; _hoverSince = now; _hoverReacted = false;
                    _hoverSelected = tile != null && tile.Selected;
                }
            }
            if (_hoverTile == null) return;

            var item = _hoverTile.DefinitionBaseSO;
            bool selected = _hoverTile.Selected;
            if (selected && !_hoverSelected) Picked(item, now);
            _hoverSelected = selected;
            // No reaction to hovering (requester, 2026-11-14: she emoted at every tile the cursor rested on); she
            // reacts only to picks, once the clicking has stopped.
        }

        // A pick waits for the clicking to stop: every click only restarts the wait, so a fast click-through gets one
        // reaction, to the last item, once the user pauses, instead of a face restarted on every click.
        void Picked(Object item, float now)
        {
            if (!_pickPending) _look.EndReaction(); // the face from before the clicking fades instead of restarting
            _pickBrowsing = now - _lastPick < NodPause; // this click came quickly after the one before: a click-through
            _lastPick = now;
            _pickItem = item; _pickPending = true; _pickAt = now + PickSettle;
            _hoverReacted = true; // the tile's own hover reaction waits for the pick too
            Log($"picked {(item != null ? item.name : "?")}, waiting for the clicking to stop");
        }

        // The cooldown for pick reactions only, so she reacts to picks like someone with opinions, not a reflex.
        bool CanEmote(float now) => now - _lastEmote >= EmoteGap;

        void UpdatePick(float now)
        {
            if (!_pickPending || now < _pickAt) return;
            _pickPending = false;
            ReactToPick(_pickItem, now);
        }

        void ReactToPick(Object item, float now)
        {
            _pickMood = item != null ? MoodFor(item.name) : LookReaction.Like;
            // She reacts once the clicking has stopped. A single, deliberate pick: a nod (now and then a wink instead),
            // and a smile for what she likes. The end of a click-through: only the smile for what she likes.
            bool browsing = _pickBrowsing;
            // The wink comes now and then: never within WinkCooldown of the last one, then likelier the longer it has
            // been, so it is neither a habit nor forgotten. The first one is possible a little after the first pick.
            if (_lastWink < -50f) _lastWink = now - WinkCooldown + 8f;
            float since = now - _lastWink;
            float chance = Mathf.Lerp(WinkChance, WinkChanceLate, Mathf.InverseLerp(WinkCooldown, WinkLikely, since));
            bool wink = _look.CanWink && !StillFace && (_forceWink || (!browsing && since > WinkCooldown && _rng.NextDouble() < chance));
            if (wink) QueueWink(now, 0.45f); // wait for the new item to appear first: the pick rebuilds the character's meshes
            else
            {
                // At most one pick reaction every EmoteGap seconds, so she reacts like someone with opinions, not a reflex.
                bool quiet = StillFace || !CanEmote(now);
                if (!browsing && !quiet && now - _lastNod >= NodGap) { _look.Nod(_pickMood == LookReaction.Unsure ? 2.5f / 4.5f : 1f); _lastNod = now; _lastEmote = now; }
                // Picking what they liked: the smile settles a little higher, briefly.
                if (_pickMood == LookReaction.Like && !quiet) { _look.React(LookReaction.Like, 1.1f, 1.4f); _hoverReacted = true; _lastEmote = now; }
            }
            Log($"reacting to {(item != null ? item.name : "?")} ({_pickMood}{(wink ? ", wink" : "")})");
        }

        // A stable, item-specific preference: half the items are liked, a third get curiosity, the rest slight doubt.
        static LookReaction MoodFor(string item)
        {
            uint h = 2166136261;
            foreach (char c in item) h = (h ^ c) * 16777619;
            int v = (int)(h % 100);
            return v < 50 ? LookReaction.Like : v < 82 ? LookReaction.Curious : LookReaction.Unsure;
        }

        // ---------- the wink ----------
        void QueueWink(float now, float delay)
        {
            _forceWink = false; _winkPending = true; _winkAt = now + delay; _lastWink = now;
            _winkPointer = _lastPointer;
            _look.EndReaction(); _cooldownUntil = now + delay + 4f; // no hover reaction over the wink's smile
        }

        void UpdateWink(float now)
        {
            if (!_winkPending || now < _winkAt) return;
            _winkPending = false;
            // Toward the picked item: the eye away from it winks (or, turned away from the camera, the nearer eye).
            if (_look.WinkToward(CursorWorldPoint(_winkPointer))) Log("wink");
        }
    }
}
