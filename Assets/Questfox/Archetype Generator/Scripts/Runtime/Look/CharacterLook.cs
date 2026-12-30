// Lifelike eyes, lids and head for the generator's characters: blinks, small looks around, noticing the player,
// looking at things and people, studying an object, a wink, a nod and small reactions.
//
// Put it on a spawned character (the Character Spawner adds it unless its Face And Gaze is off), on a character
// exported as a prefab (its root), or anywhere above a character; it finds the character's humanoid Animator below
// it and follows it through body switches and outfit changes.
//
// It works on top of what the character already does: the head turns on top of the animated pose, so the
// Animator's idle, walk or talk motion stays; a blink closes only what the expression left open, so expressions set
// through the spawner keep working. It never needs the scene to be set up a certain way: with nothing assigned it
// notices the main camera when it comes close, looks at it part of the time, and looks around otherwise.
//
// Three ways to use it, from none to full control:
//   1. Leave it be: the natural behaviour above, tuned by Temperament, Notice Distance and Points Of Interest.
//   2. Tell it what to do from your scripts or UnityEvents: LookAt, LookAtPlayer, Examine, StopLooking, Blink,
//      Wink, Nod, React, Smile, FadeOut and FadeIn (cutscenes that animate the face themselves).
//   3. Replace the choosing altogether: call LookAtThisFrame every frame from your own attention script.
// Built from the generator preview's idle face (2026-10-27 to 2026-11-04), whose look and timing it keeps.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace QFS
{
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(500)] // after the Animator, the generator's expression frame and most gameplay scripts
    [AddComponentMenu("Archetype Generator/Character Look")]
    public partial class CharacterLook : MonoBehaviour
    {
        [Header("Who the character looks at")]
        [Tooltip("The player: their camera, or their character's head in a third-person game. Empty: the main camera.")]
        public Transform Player;
        [Tooltip("How the character looks around: how long a look is held, how often the eyes glance away and blink.")]
        public LookTemperament Temperament = LookTemperament.Friendly;
        [Tooltip("The player is noticed closer than this, in meters, when in front of the character. 0: at any distance (menus, portraits, dialogue).")]
        [Min(0f)] public float NoticeDistance = 5f;
        [Tooltip("While the player is noticed, the share of the time spent looking at them. The rest goes to the points of interest and to looking around. Within 3 m it rises, up to all the time the temperament allows at 1.5 m.")]
        [Range(0f, 1f)] public float LookAtPlayerShare = 0.6f;
        [Tooltip("Things and people looked at now and then, when in front of the character. Other characters are looked in the eyes.")]
        public List<Transform> PointsOfInterest = new List<Transform>();
        [Tooltip("With nothing else to look at, small looks around now and then; off: straight ahead.")]
        public bool LookAroundWhenIdle = true;

        [Header("Strength")]
        [Tooltip("All of it at once: 0 leaves the character as the animation and the expression have it.")]
        [Range(0f, 1f)] public float Weight = 1f;
        [Range(0f, 1f)] public float EyesWeight = 1f;
        [Tooltip("0: only the eyes move. Lower it if your own look-at or head animation should lead.")]
        [Range(0f, 1f)] public float HeadWeight = 1f;
        public bool AutoBlink = true;

        [Header("Performance")]
        [Tooltip("Farther than this from the camera, in meters, nothing runs. 0: no limit.")]
        [Min(0f)] public float MaxDistance = 40f;
        [Tooltip("Off-screen, nothing runs.")]
        public bool OnlyWhenVisible = true;
        [Tooltip("Keeps running while the game is paused (Time.timeScale 0), for menus and character screens.")]
        public bool UnscaledTime;

        [Header("Events")]
        public UnityEvent OnPlayerNoticed = new UnityEvent();
        public UnityEvent OnPlayerLost = new UnityEvent();
        public UnityEvent OnStartLookingAtPlayer = new UnityEvent();
        public UnityEvent OnStopLookingAtPlayer = new UnityEvent();

        // Called each time something new is chosen to look at; returns what can be chosen. Replaces Points Of Interest,
        // for things that come and go (other characters nearby, items on a table).
        public Func<List<Transform>> GetPointsOfInterest;
        // Your own test for "the player is noticed" (line of sight, a dialogue state, a stealth game's rules).
        // Replaces Notice Distance and the in-front test.
        public Func<Transform, bool> IsPlayerNoticed;

        [Header("Advanced: gaze limits (degrees)")]
        public float EyeYaw = 24f;
        public float EyeUp = 14f, EyeDown = 20f;
        public float HeadYaw = 32f, HeadUp = 16f, HeadDown = 14f;
        [Range(0, 1)] public float HeadShareYaw = 0.4f, HeadSharePitch = 0.35f;
        [Tooltip("How far the eyes go comfortably; past that the head takes the rest, so the eyes don't sit in their corners.")]
        public float EyeEasyYaw = 15f, EyeEasyUp = 8f, EyeEasyDown = 14f;
        [Tooltip("Eyes further down than this: blinks wait.")]
        public float NoBlinkBelow = 10f;
        [Range(0, 1)] public float NeckShare = 0.35f;
        [Tooltip("The animation's own head turns are kept up to about this many degrees (sway, nods, a talk animation's gestures); past that the look takes them out, so an idle that looks around doesn't turn the character away from what it looks at. 90 or more: all of them stay, the look adds to them.")]
        [Range(0, 90)] public float KeepAnimatedHeadTurn = 5f;
        [Header("Advanced: timing (seconds)")]
        public float EyeSmooth = 0.035f;
        public float HeadSmooth = 0.3f;
        [Tooltip("Degrees a second the eyes follow smoothly; faster targets get a jump (a saccade).")]
        public float PursuitSpeed = 40f;
        [Tooltip("Looking someone in the face (the player, or a character), the eyes move between their eyes and mouth: about this many degrees to each eye, a bit more down to the mouth. True to life is about 1 at talking distance, too small to show in a game. 0: a steady look between the eyes.")]
        [Range(0f, 5f)] public float FaceScan = 2f;
        [Tooltip("The two eyes turn in a little toward what they look at, more the closer it is (about 1 degree each at 1.6 m), so a near look reads as on you, not through you.")]
        public bool EyesConverge = true;
        [Header("Advanced: eyelids")]
        [Tooltip("Share of the opening the upper lids cover at the lowest gaze.")]
        [Range(0, 1)] public float LidFollowDown = 0.45f;
        // Looking down never leaves less gap between the lids than this, in units of the closing shape's travel (LidGap).
        // Measured 2026-11-04: a neutral face 1.48, ordinary random faces 0.86-1.24 (0.47-0.68 left after the full drop),
        // a Sleepy 92 face with narrow eye sliders 0.60, which the full drop shut. Ordinary faces keep the full drop.
        [Tooltip("Looking down never closes narrow eyes past this gap between the lids.")]
        [Range(0, 1)] public float LidGapWhenDown = 0.48f;
        [Tooltip("Blinks, winks and the wink's smile stop short of worn glasses. An exported prefab keeps the lids it was exported with, which already stop short of its glasses.")]
        public bool LidsStopAtGlasses = true;
        [Range(0f, 0.1f)] public float GlassesMargin = 0.03f; // gap kept before the glasses, as a share of the eye spacing
        [Header("Advanced: faces (0-100)")]
        public float ReactionScale = 1f;
        [Range(0, 100)] public float LikeSmile = 55f;
        [Header("Advanced: examining")]
        [Tooltip("How far the eyes jump around a thing being examined, degrees.")]
        [Range(0, 6)] public float ExamineWander = 2.5f;
        [Tooltip("Seconds between those jumps, about.")]
        public float ExamineHop = 1.6f;
        [Tooltip("The head's slow drift while examining, degrees.")]
        [Range(0, 4)] public float ExamineSway = 1.2f;
        [Header("Advanced: wink (female characters)")]
        public float WinkHeadTilt = 9f;
        public float WinkHeadNod = 4f;
        [Range(0, 100)] public float WinkSmileAmount = 55f;
        [Range(0, 1)] public float WinkMouthOpen = 0.45f;
        [Range(0.5f, 2f)] public float WinkTempo = 1f;
        [Tooltip("Turned further than this from the viewer, the eye nearer the viewer winks.")]
        [Range(0, 90)] public float WinkNearEyeAngle = 20f;
        // No longer used: women's faces close with the head's own blink wherever the face has it (2026-11-25). Kept so
        // scripts that set it still compile.
        [HideInInspector] public bool UseHeadBlink;

        // ---------------------------------------------------------------------------------------------------------------
        // What the character is doing, for your scripts.

        // A character is found and its head and eyes are bound.
        public bool IsBound => _head != null && _eyeL != null && _eyeR != null;
        // Degrees added to the head's turn (x, + to the right), nod (y, + up) and tilt (z, + toward the left shoulder)
        // each frame, eased like the rest of the head; the eyes still go where the look is. Set by the creator preview's
        // idle (IdleVariety): a glance that keeps eye contact, a tilt into a turn, a little sway.
        internal Vector3 HeadNudge;
        // Small face touches that go with the preview idle's expressive head (IdleVariety), added each frame like the
        // reactions: brows up (EX_Surprised_MClosed) and a closed smile (EX_Happy_MClosed), 0-100 like the expression
        // sliders, and softer lids (a share of the opening, 0-1, closed like the downward gaze's lids, so blinks close
        // only what is left and narrow eyes never go past the look-down gap).
        internal float TouchBrows, TouchSmile, TouchLids;
        // Winks need the eyelid shapes built for female characters.
        public bool CanWink => IsBound && _lidCopies.Count > 0 && !_eyelidBlink;
        public bool IsPlayerNoticedNow => _noticed;
        public bool IsLookingAtPlayer => _lookingAtPlayer;
        public bool IsExamining => _examineOn;
        public bool IsWinking { get { float t = WinkTime(Now); return t >= 0f && t < 3.2f; } }
        // The head bone and the middle between the eyes, for aiming at this character from elsewhere.
        public Transform HeadBone => _head;
        // Where the face points (the head's straight-ahead), for the creator preview's look-around.
        internal Vector3 HeadForward => _head != null ? _head.rotation * _eyeFwdHead : transform.forward;
        public Vector3 EyeCenter
        {
            get
            {
                if (_eyeL != null && _eyeR != null) return (_eyeL.position + _eyeR.position) * 0.5f;
                return _head != null ? _head.position : transform.position;
            }
        }
        // Where the eyes are pointed right now.
        public Vector3 GazePoint => _fixation;
        // For turning the body, which is your game's job (or Look Body Turn's): where the thing being looked at is, in
        // degrees from the body's forward (positive: to its right; the glances away don't count), and for how many
        // seconds it has been past what the head and eyes reach comfortably (Head Yaw + Eye Easy Yaw); 0 while it isn't.
        public float LookTargetYaw => _targetYaw;
        public float LookStrainTime => _strainSince < 0f ? 0f : Now - _strainSince;
        // The current look comes from your scripts (LookAt, LookAtPlayer, Examine, LookAtThisFrame), not the natural
        // choice: a conversation rather than a passer-by noticed in passing.
        public bool IsScriptedLook => _examineOn || _lookKind != LookKind.None || _drivenFrame >= Time.frameCount - 1 || SpeechGazes;

        // ---------------------------------------------------------------------------------------------------------------
        // Telling it what to do.

        // Looks at a thing or a person until StopLooking, or for that many seconds (then back to the natural choice).
        // Steady: no glances away. A character is looked in the eyes.
        public void LookAt(Transform target, float seconds = -1f) { _lookKind = LookKind.Target; _lookTarget = target; _lookUntil = Until(seconds); }
        public void LookAt(Vector3 point, float seconds = -1f) { _lookKind = LookKind.Point; _lookPoint = point; _lookUntil = Until(seconds); }
        // Looks at the player, with the natural glances away now and then.
        public void LookAtPlayer(float seconds = -1f) { _lookKind = LookKind.Player; _lookUntil = Until(seconds); }
        // Studies a thing: the eyes on it at once, the head after them; then the eyes jump to nearby points of it now
        // and then and the head only drifts. Nothing else pulls the character off it until StopExamining or StopLooking.
        public void Examine(Vector3 point, float seconds = -1f) { _examineTarget = null; _examineFollows = false; StartExamining(point, Now); _examineUntil = Until(seconds); }
        public void Examine(Transform target, float seconds = -1f) { if (target == null) return; _examineTarget = target; _examineFollows = true; StartExamining(AimPoint(target), Now); _examineUntil = Until(seconds); }
        public void StopExamining() { _examineOn = false; _examineTarget = null; _examineFollows = false; }
        // Back to the natural choice.
        public void StopLooking() { _lookKind = LookKind.None; _lookTarget = null; StopExamining(); _nextChoice = 0f; }
        // For your own attention script: call every frame (before this component's LateUpdate, execution order below 500)
        // with where the character should look. glances: the natural glances away, as while looking at someone.
        public void LookAtThisFrame(Vector3 point, bool glances = false) { _drivenFrame = Time.frameCount; _drivenPoint = point; _drivenGlances = glances; }

        public void Blink() => _blinkRequested = true;
        // A wink with a lopsided smile and a small head tilt, at the viewer (Player, or the main camera). Auto: the eye
        // away from where the head is turned, or the eye nearer the viewer when turned away from them. Female characters
        // only (CanWink); returns whether it started.
        public bool Wink(WinkEye eye = WinkEye.Auto)
        {
            if (!CanWink) return false;
            var side = eye switch
            {
                WinkEye.Right => 1,
                WinkEye.Left => -1,
                _ => AutoWinkSide(_headAngles.x > 0f ? -1 : 1)
            };
            StartWink(side);
            return true;
        }
        // A wink after looking at something: the eye away from that point winks (or the one nearer the viewer).
        public bool WinkToward(Vector3 point)
        {
            if (!CanWink) return false;
            StartWink(AutoWinkSide(Angles(_head.position, point).x > 0f ? -1 : 1));
            return true;
        }
        // A small nod: down quickly, back slowly. strength 1 is a friendly yes; 0.5 a hesitant one.
        public void Nod(float strength = 1f) { _nodStart = Now; _nodDepth = NodDepth * Mathf.Max(0f, strength); }
        // A small face for a moment (10-45 %, never a full expression): a soft smile, curious brows with a head tilt, or
        // a slight doubt. strength 1 is the usual size; seconds before it fades.
        public void React(LookReaction reaction, float strength = 1f, float seconds = 2.2f)
        {
            _mood = reaction; _reactTarget = Mathf.Max(0f, strength); _reactEnd = Now + Mathf.Max(0f, seconds);
        }
        public void EndReaction() => _reactEnd = Now;
        // A short closed smile that comes and goes.
        public void Smile(float seconds = 1.6f) { _smileLength = Mathf.Max(0.2f, seconds); _smileUntil = Now + _smileLength; }
        // Blends everything out (or in) over that many seconds, for cutscenes that animate the face and head themselves.
        public void FadeOut(float seconds = 0.5f) { _fadeTarget = 0f; _fadeSpeed = seconds > 0f ? 1f / seconds : float.MaxValue; }
        public void FadeIn(float seconds = 0.5f) { _fadeTarget = 1f; _fadeSpeed = seconds > 0f ? 1f / seconds : float.MaxValue; }
        // The character is looked for twice a second, and an outfit change is seen on its first frame. Call this after
        // changing the character if the face must follow in the same frame.
        public void Rescan() => _nextScan = 0f;
        // Call when your code turns the character's body in place, with the degrees it turned this frame (positive: to
        // the right): the head holds on what it looks at, as a person's does, instead of being carried along with the
        // body and swinging back.
        public void BodyTurned(float degrees) { _bodyTurn += degrees; _targetYaw -= degrees; }
        // Builds the face again from scratch: after changing Lids Stop At Glasses, Glasses Margin or Use Head Blink.
        public void Rebuild() { RestoreFace(); DropLidCopies(); _renderers.Clear(); _nextScan = 0f; }

        // ---------------------------------------------------------------------------------------------------------------
        // Temperaments. Friendly holds the values the generator preview was tuned with (2026-10-27 to 2026-11-04).

        struct Temper
        {
            public float HoldMin, HoldMax, PlayerHoldMin, PlayerHoldMax, PlayerShare;
            public float GlanceYaw, GlancePitchMin, GlancePitchRange, GlanceLength, GlanceLengthRange, GlanceGap, GlanceGapRange;
            public float BlinkMin, BlinkRange, Micro, IdleYaw, SmileChance;
            public float ScanMin, ScanRange, ScanMouth; // looking someone in the face: seconds on each spot, share of moves to the mouth
        }

        static Temper TemperFor(LookTemperament t)
        {
            switch (t)
            {
                case LookTemperament.Calm: return new Temper { HoldMin = 4f, HoldMax = 9f, PlayerHoldMin = 4f, PlayerHoldMax = 10f, PlayerShare = 0.8f,
                    GlanceYaw = 10f, GlancePitchMin = 3f, GlancePitchRange = 6f, GlanceLength = 1f, GlanceLengthRange = 0.8f, GlanceGap = 6f, GlanceGapRange = 5f,
                    BlinkMin = 3f, BlinkRange = 5f, Micro = 0.35f, IdleYaw = 18f, SmileChance = 0.2f,
                    ScanMin = 1f, ScanRange = 1.8f, ScanMouth = 0.15f };
                case LookTemperament.Shy: return new Temper { HoldMin = 2f, HoldMax = 5f, PlayerHoldMin = 0.8f, PlayerHoldMax = 2.2f, PlayerShare = 0.6f,
                    GlanceYaw = 12f, GlancePitchMin = 6f, GlancePitchRange = 8f, GlanceLength = 0.9f, GlanceLengthRange = 0.8f, GlanceGap = 1.5f, GlanceGapRange = 2f,
                    BlinkMin = 1.8f, BlinkRange = 3f, Micro = 0.5f, IdleYaw = 20f, SmileChance = 0.25f,
                    ScanMin = 0.4f, ScanRange = 0.8f, ScanMouth = 0.4f };
                case LookTemperament.Curious: return new Temper { HoldMin = 1.5f, HoldMax = 4f, PlayerHoldMin = 2f, PlayerHoldMax = 5f, PlayerShare = 0.9f,
                    GlanceYaw = 20f, GlancePitchMin = 0f, GlancePitchRange = 8f, GlanceLength = 0.6f, GlanceLengthRange = 0.5f, GlanceGap = 2.5f, GlanceGapRange = 3f,
                    BlinkMin = 2.5f, BlinkRange = 4f, Micro = 0.6f, IdleYaw = 35f, SmileChance = 0.3f,
                    ScanMin = 0.4f, ScanRange = 0.9f, ScanMouth = 0.2f };
                case LookTemperament.Nervous: return new Temper { HoldMin = 0.6f, HoldMax = 1.8f, PlayerHoldMin = 0.6f, PlayerHoldMax = 1.5f, PlayerShare = 0.7f,
                    GlanceYaw = 18f, GlancePitchMin = 2f, GlancePitchRange = 9f, GlanceLength = 0.35f, GlanceLengthRange = 0.3f, GlanceGap = 1f, GlanceGapRange = 1.5f,
                    BlinkMin = 1f, BlinkRange = 2.5f, Micro = 0.9f, IdleYaw = 30f, SmileChance = 0.1f,
                    ScanMin = 0.25f, ScanRange = 0.5f, ScanMouth = 0.25f };
                default: return new Temper { HoldMin = 2.5f, HoldMax = 6f, PlayerHoldMin = 3f, PlayerHoldMax = 8f, PlayerShare = 1f,
                    GlanceYaw = 14f, GlancePitchMin = 2f, GlancePitchRange = 7f, GlanceLength = 0.7f, GlanceLengthRange = 0.6f, GlanceGap = 3.5f, GlanceGapRange = 4f,
                    BlinkMin = 2f, BlinkRange = 4f, Micro = 0.5f, IdleYaw = 25f, SmileChance = 0.35f,
                    ScanMin = 0.6f, ScanRange = 1.2f, ScanMouth = 0.2f };
            }
        }

        // ---------------------------------------------------------------------------------------------------------------
        // State of the choosing.

        enum LookKind { None, Point, Target, Player }
        enum Choice { Ahead, Player, Interest }

        LookKind _lookKind; Transform _lookTarget; Vector3 _lookPoint; float _lookUntil = -1f;
        int _drivenFrame = -1; Vector3 _drivenPoint; bool _drivenGlances;
        Choice _choice; Transform _choiceTarget; Vector3 _choicePoint, _choiceDir = Vector3.forward; float _nextChoice;
        bool _noticed, _lookingAtPlayer;
        float _fade = 1f, _fadeTarget = 1f, _fadeSpeed = 2f;
        bool _wasRunning;
        readonly List<Transform> _candidates = new List<Transform>();
        // Shared with an attention script that drives this one (the generator preview), so one seed sets both.
        // Each character gets its own sequence otherwise: with one seed for all, a crowd with the same temperament
        // blinked and glanced in step.
        public System.Random Rng { get => _rng ??= new System.Random(unchecked(20261027 + UnityObjectId.Of(this) * 7919)); set => _rng = value; }
        System.Random _rng;

        float Now => UnscaledTime ? Time.unscaledTime : Time.time;
        float DeltaTime => UnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;
        float Until(float seconds) => seconds < 0f ? -1f : Now + seconds;
        float Rand => (float)Rng.NextDouble();

        void OnEnable()
        {
            _preview = false;
            float now = Now;
            _nextBlink = now + 1.5f;
            _nextGlance = now + 5f;
            _nextScan = 0f;
        }

        void OnDisable()
        {
            // The face first: dropping the lid copies forgets which shapes are ours, and an exported prefab's baked
            // lid shapes would stay half closed.
            RestoreFace();
            DropLidCopies();
            RestorePose();
            ReleaseIdleBlink();
            _captured = false;
            _headPose.Restore();
            _neckPose.Restore();
            ReleaseIdleHeadHold();
            foreach (var lookAt in _disabledLookAts) if (lookAt != null) lookAt.enabled = true;
            _disabledLookAts.Clear();
            // The lids were just dropped: forget the renderers too, so enabling again rescans and rebuilds them.
            _renderers.Clear(); _nextScan = 0f; _wasRunning = false;
        }

        /// <summary>Milliseconds per frame that newly spawned characters may spend, together, on setting up their faces for
        /// blinks and looks (a few ms each). Many characters finishing in the same frame take turns: at least one is set up
        /// every frame, the others keep their face at rest for a few more frames. Shared by every Character Look in the scene.
        /// 0 or less: no limit, every new face is set up in the frame it arrives.</summary>
        public static float FirstSetUpBudgetMs = 8f;
        static int _firstSetUpFrame = -1;
        static long _firstSetUpTicks;

        static bool FirstSetUpAllowed()
        {
            if (FirstSetUpBudgetMs <= 0f) return true;
            if (_firstSetUpFrame != Time.frameCount) { _firstSetUpFrame = Time.frameCount; _firstSetUpTicks = 0; }
            return _firstSetUpTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency < FirstSetUpBudgetMs;
        }

        partial void ObserveFaceSample();

        void LateUpdate()
        {
            FindCapture();
            if (Captured) return;
            EvaluateLookFrame(false);
        }

        internal void EvaluateCapturedFrame() => EvaluateLookFrame(!Application.isPlaying);

        internal void EvaluateCapturedEyes()
        {
            if (_capturedEyesDt < 0f) return;
            if ((Yielded & FaceRegion.Gaze) == 0) UpdateEyes(_capturedEyesDt);
            UpdateFace(Now, _capturedEyesDt);
            _capturedEyesDt = -1f;
        }

        private void EvaluateLookFrame(bool preview)
        {
            if (!BeginFrame(preview)) return;
            if (preview) FindCapture();
            float now = Now;
            ObserveFaceSample();
            if (_profileCost) _watch.Restart();
            FollowCaptureState();
            if (now >= _nextScan || RenderersChanged())
            {
                // The first set-up builds the lid copies (a few ms per character). A batch finishes dozens of characters in one
                // frame, so their first set-ups share a time budget per frame; the rest wait a frame with the face at rest.
                bool first = _renderers.Count == 0 && !_wasRunning; // a face already running (Rebuild) is not held back
                if (first && !preview && !FirstSetUpAllowed()) return;
                long start = first ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                Scan(now);
                if (first) _firstSetUpTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
            }
            if (!IsBound) return;
            // The body was put away (a body switch pools it): leave its bones alone and look for the new one next frame.
            if (_animator == null || !_animator.gameObject.activeInHierarchy) { _nextScan = 0f; return; }
            float dt = Mathf.Max(DeltaTime, 1e-4f);
            _fade = Mathf.MoveTowards(_fade, _fadeTarget, _fadeSpeed * dt);
            if (!preview) UpdateIdleHeadHold();

            RefreshDrawn();
            Transform viewer = Viewer;
            if (Weight * _fade <= 0f || (!_preview && (!InRange(viewer) || (OnlyWhenVisible && !AnyVisible()))))
            {
                // Left as the animation and the expression have it, without a half-closed blink frozen on the face, and
                // with the head and eyes back where they were (a head nothing animates would otherwise keep our turn,
                // and take it as its own pose when this runs again).
                if (_wasRunning) { RestoreFace(); RestorePose(); ReleaseIdleBlink(); _wasRunning = false; }
                _headPose.Restore();
                _neckPose.Restore();
                _strainSince = -1f;
                return;
            }
            _wasRunning = true;

            Vector3 desired = Vector3.zero;
            bool glances = false;
            Transform face = null;
            if (!preview)
            {
                UpdateNotice(now, viewer);
                desired = Intent(now, viewer, out glances, out face);
            }
            DirectSpeech(dt, ref desired, ref glances, ref face);
            if (!preview) UpdateExamine(now, viewer);
            UpdateStrain(now, _examineOn && !SpeechGazes ? _examinePoint : desired);
            UpdateGaze(now, dt, desired, glances, viewer, face);
            FaceRegion yielded = Yielded;
            if ((yielded & FaceRegion.Head) == 0) UpdateHead(now, dt); else YieldHead(dt);
            if ((yielded & FaceRegion.Gaze) != 0) YieldGaze();
            if (Captured) _capturedEyesDt = dt;
            else
            {
                UpdateEyes(dt);
                UpdateFace(now, dt);
            }
            if (_profileCost) ProfileFrame();
        }

        // The player's camera or head; the main camera when none is set.
        Transform Viewer
        {
            get
            {
                if (Player != null) return Player;
                var main = Camera.main;
                return main != null ? main.transform : null;
            }
        }

        bool InRange(Transform viewer)
        {
            if (MaxDistance <= 0f) return true;
            var main = Camera.main;
            var from = main != null ? main.transform : viewer;
            return from == null || (from.position - _head.position).sqrMagnitude < MaxDistance * MaxDistance;
        }

        bool AnyVisible()
        {
            if (_drawnLevels >= 0 && _drawnLevels != ~0)
            {
                foreach (var r in _drawn) if (r != null && r.isVisible) return true;
                return _drawn.Count == 0;
            }
            foreach (var r in _renderers) if (r != null && r.isVisible) return true;
            return _renderers.Count == 0;
        }

        // The face is written on the levels this frame draws, and a level that starts being drawn is written from the
        // weights it then reads (the current expression and blink, not a stale copy).
        void RefreshDrawn()
        {
            var levels = _manager != null && _manager.Assembly != null ? _manager.Assembly.VisibleLevels : -1;
            if (levels == _drawnLevels && _drawnVersion == _shapesVersion) return;
            _drawnLevels = levels;
            _drawnVersion = _shapesVersion;
            _drawn.Clear();
            _drawnLid = null;
            _drawnShapes.Clear();
            if (levels >= 0 || (_captured && _manager != null && _manager.Assembly != null))
            {
                float energy = -1f;
                foreach (var group in _manager.Assembly.RenderSet.Groups)
                {
                    if (group.Renderer == null) continue;
                    bool drawn = (levels & (1 << group.Plan.LevelIndex)) != 0;
                    if (drawn) _drawn.Add(group.Renderer);
                    if (_captured ? group.Plan.LevelIndex != 0 : !drawn) continue;
                    if (_shapesByRenderer.TryGetValue(group.Renderer, out var own)) _drawnShapes.AddRange(own);
                    var mesh = group.Renderer.sharedMesh;
                    if (mesh == null || !mesh.isReadable || !_measures.TryGetValue(mesh, out var measure)) continue;
                    if (measure.Energy <= energy) continue;
                    energy = measure.Energy;
                    _drawnLid = group.Renderer;
                }
            }
            else _drawnShapes.AddRange(_shapes);
        }

        bool Drawn(SkinnedMeshRenderer r) => _drawnLevels < 0 || _drawnLevels == ~0 || _drawn.Contains(r);

        // ---------- noticing the player ----------
        void UpdateNotice(float now, Transform player)
        {
            bool noticed = player != null && (IsPlayerNoticed != null ? IsPlayerNoticed(player) : NoticedByDistance(player));
            if (noticed == _noticed) return;
            _noticed = noticed;
            if (noticed)
            {
                OnPlayerNoticed.Invoke();
                // Someone arrives: a look at them right away.
                if (_choice != Choice.Player) { SetChoice(Choice.Player, player, now); }
            }
            else
            {
                OnPlayerLost.Invoke();
                if (_choice == Choice.Player) _nextChoice = now;
            }
        }

        bool NoticedByDistance(Transform player)
        {
            Vector3 to = AimPoint(player) - _head.position;
            // A little more room to stay noticed than to be noticed, so the edge doesn't flicker.
            float reach = NoticeDistance * (_noticed ? 1.15f : 1f);
            if (NoticeDistance > 0f && to.sqrMagnitude > reach * reach) return false;
            Vector3 flat = Quaternion.Inverse(Facing) * to; flat.y = 0f;
            return flat.sqrMagnitude < 1e-6f || Vector3.Angle(Vector3.forward, flat) < (_noticed ? 115f : 100f);
        }

        // ---------- what to look at, in order: examining, your LookAt, an attention script, the natural choice ----------
        // face: whose face is looked at (the player, or a character), for the eyes to move across it.
        Vector3 Intent(float now, Transform viewer, out bool glances, out Transform face)
        {
            glances = false; face = null;
            if (_lookUntil >= 0f && now > _lookUntil) { _lookKind = LookKind.None; _lookUntil = -1f; }
            if (_lookKind == LookKind.Target && _lookTarget == null) _lookKind = LookKind.None;
            bool atPlayer;
            Vector3 point;
            if (_lookKind == LookKind.Point) { point = _lookPoint; atPlayer = false; }
            else if (_lookKind == LookKind.Target) { point = AimPoint(_lookTarget); atPlayer = _lookTarget == viewer; face = atPlayer || IsFace(_lookTarget) ? _lookTarget : null; }
            else if (_lookKind == LookKind.Player && viewer != null) { point = AimPoint(viewer); atPlayer = true; glances = true; face = viewer; }
            else if (_drivenFrame == Time.frameCount) { point = _drivenPoint; atPlayer = false; glances = _drivenGlances; }
            else
            {
                point = NaturalChoice(now, viewer, out glances); atPlayer = _choice == Choice.Player;
                if (atPlayer) face = viewer;
                else if (_choice == Choice.Interest && _choiceTarget != null && IsFace(_choiceTarget)) face = _choiceTarget;
            }
            SetLookingAtPlayer(atPlayer && !_examineOn);
            return point;
        }

        void SetLookingAtPlayer(bool looking)
        {
            if (looking == _lookingAtPlayer) return;
            _lookingAtPlayer = looking;
            if (looking) OnStartLookingAtPlayer.Invoke(); else OnStopLookingAtPlayer.Invoke();
        }

        Vector3 NaturalChoice(float now, Transform viewer, out bool glances)
        {
            var temper = TemperFor(Temperament);
            bool lost = _choice == Choice.Player ? !_noticed || viewer == null
                      : _choice == Choice.Interest && (_choiceTarget == null || !_choiceTarget.gameObject.activeInHierarchy || !InFront(AimPoint(_choiceTarget), 110f));
            if (!Deterministic && (now >= _nextChoice || lost))
            {
                Choice next = Choice.Ahead; Transform target = null;
                CollectCandidates(viewer);
                // Someone standing close in front is being talked to, or about to be: the eyes stay on them more, up
                // to all the temperament allows (2026-11-05).
                float share = LookAtPlayerShare * temper.PlayerShare;
                share = Mathf.Lerp(share, Mathf.Max(share, temper.PlayerShare), Closeness(viewer));
                if (_noticed && viewer != null && Rand < share) { next = Choice.Player; target = viewer; }
                else if (_candidates.Count > 0 && (!LookAroundWhenIdle || Rand < 0.7f))
                {
                    // Something else than last time, when there's a choice.
                    int pick = Rng.Next(_candidates.Count);
                    if (_candidates.Count > 1 && _candidates[pick] == _choiceTarget) pick = (pick + 1 + Rng.Next(_candidates.Count - 1)) % _candidates.Count;
                    next = Choice.Interest; target = _candidates[pick];
                }
                bool wasPlayer = _choice == Choice.Player;
                SetChoice(next, target, now);
                if (next == Choice.Player && !wasPlayer && Rand < temper.SmileChance) Smile();
            }
            glances = _choice == Choice.Player;
            switch (_choice)
            {
                case Choice.Player: return viewer != null ? AimPoint(viewer) : _choicePoint;
                case Choice.Interest: return _choiceTarget != null ? AimPoint(_choiceTarget) : _choicePoint;
                default: return _head.position + Facing * _choiceDir * 3f; // ahead turns with the character
            }
        }

        void SetChoice(Choice choice, Transform target, float now)
        {
            var temper = TemperFor(Temperament);
            _choice = choice; _choiceTarget = target;
            bool player = choice == Choice.Player;
            _nextChoice = now + Mathf.Lerp(player ? temper.PlayerHoldMin : temper.HoldMin, player ? temper.PlayerHoldMax : temper.HoldMax, Rand)
                               * (player ? 1f : Mathf.Lerp(1f, 0.5f, Closeness(Viewer))); // with someone close, looks elsewhere are short
            if (choice == Choice.Ahead)
            {
                // Somewhere ahead at about eye height, a few meters out; a little to the side or down when looking around.
                float yaw = LookAroundWhenIdle ? (Rand * 2f - 1f) * temper.IdleYaw : 0f;
                float pitch = LookAroundWhenIdle ? -2f - Rand * 10f : -3f;
                _choiceDir = Quaternion.Euler(-pitch, yaw, 0f) * Vector3.forward;
                _choicePoint = _head.position + Facing * _choiceDir * 3f;
            }
            else _choicePoint = target != null ? AimPoint(target) : _head.position + Facing * Vector3.forward * 3f;
        }

        void CollectCandidates(Transform viewer)
        {
            _candidates.Clear();
            var list = GetPointsOfInterest != null ? GetPointsOfInterest() : PointsOfInterest;
            if (list == null) return;
            foreach (var t in list)
                if (t != null && t != viewer && t.gameObject.activeInHierarchy && !t.IsChildOf(_root) && InFront(AimPoint(t), 110f))
                    _candidates.Add(t);
        }

        bool InFront(Vector3 point, float maxAngle)
        {
            Vector3 flat = Quaternion.Inverse(Facing) * (point - _head.position); flat.y = 0f;
            return flat.sqrMagnitude < 1e-6f || Vector3.Angle(Vector3.forward, flat) < maxAngle;
        }

        // 0 from 3 m away, 1 at 1.5 m or closer; only while the player is noticed.
        float Closeness(Transform viewer) => !_noticed || viewer == null ? 0f : Mathf.InverseLerp(3f, 1.5f, Vector3.Distance(AimPoint(viewer), _head.position));

        // A face to look in: a character's (one with eyes or a head), or a camera's (the player's view).
        static bool IsFace(Transform t)
        {
            if (t.TryGetComponent(out CharacterLook other) && other.IsBound) return true;
            if (t.TryGetComponent(out Camera _)) return true;
            var animator = t.GetComponentInChildren<Animator>();
            return animator != null && animator.isHuman && animator.GetBoneTransform(HumanBodyBones.Head) != null;
        }

        // Where to look on a target: a character's eyes, a camera's lens, otherwise its position.
        static Vector3 AimPoint(Transform t)
        {
            if (t.TryGetComponent(out CharacterLook other) && other.IsBound) return other.EyeCenter;
            var animator = t.GetComponentInChildren<Animator>();
            if (animator != null && animator.isHuman)
            {
                Transform l = animator.GetBoneTransform(HumanBodyBones.LeftEye), r = animator.GetBoneTransform(HumanBodyBones.RightEye);
                if (l != null && r != null) return (l.position + r.position) * 0.5f;
                var head = animator.GetBoneTransform(HumanBodyBones.Head);
                if (head != null) return head.position;
            }
            return t.position;
        }

        // ---------- cost, for checking crowds ----------
        static bool _profileCost;
        readonly System.Diagnostics.Stopwatch _watch = new System.Diagnostics.Stopwatch();
        double _msSum, _msMax; int _msFrames;
        // Logs each character's cost per frame (average and worst) every 300 frames.
        public static void LogCost(bool on) => _profileCost = on;

        void ProfileFrame()
        {
            double ms = _watch.Elapsed.TotalMilliseconds;
            _msSum += ms; _msMax = Math.Max(_msMax, ms);
            if (++_msFrames < 300) return;
            Debug.Log($"[CharacterLook] {name}: cost per frame over 300 frames, average {_msSum / _msFrames:F3} ms, worst {_msMax:F3} ms");
            _msSum = _msMax = 0; _msFrames = 0;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { _profileCost = false; SharedLidsCache.Clear(); _firstSetUpFrame = -1; }
    }
}
