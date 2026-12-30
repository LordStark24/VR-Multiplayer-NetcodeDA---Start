// Idle Variety for buyers' characters (Character Idle, 2026-11-13): the same body idle and expressive head, for a
// character the Character Spawner made or an exported prefab. Character Idle adds this as a hidden component next to
// itself and sets the owner; everything here runs only then (the creator's preview never comes here).
// Differences from the preview:
//   - It drives from LateUpdate (after the Animator has taken this frame's cross-fades from your scripts), so it never
//     overrides a cross-fade your code just asked for.
//   - It steps aside by itself: the Animator leaving the idle states (your walk or sit), your own Animator parameters
//     changing (so your transitions from "Idle" can fire), the character moving (a NavMesh agent, a CharacterController,
//     root motion, a script; read from where the rig is). Moving or a parameter change while it plays: it cross-fades
//     back to the plain "Idle" at the frame it is on. It comes back once the plain "Idle" plays alone and the character
//     has stood still for 0.6 s, entering on the same frame of the clip. A script that keeps sending the Animator back
//     to "Idle" (three times within 15 s) makes it give up on that character, with one warning.
//   - A controller without the idle states: one warning per controller, then nothing.
//   - Feet held by moving the rig, never the character's root object, and only while it plays and stands still; the
//     hold eases out over 0.25 s when it steps aside, so the rig is back on its own place when a walk starts.
//   - No look-around of its own: Character Look chooses where to look. The head poses play only while Character Look
//     holds one look by itself (not scripted, not examining, winking or glancing, the eyes settled for 0.8 s) and the
//     character is on screen at LOD 0 or 1; they fade with Character Look's Weight and FadeOut. The neck and head hold
//     (the twitch fix) is Character Look's.
//   - The shipping tuning, the owner's Liveliness, Head Expression and Mood, and a random sequence of its own.
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed partial class IdleVariety
    {
        CharacterIdle _owner; int _salt;
        static CharacterIdle s_pendingOwner;
        static readonly HashSet<int> s_warnedControllers = new HashSet<int>();
        static bool s_warnedForced;

        internal static readonly int IdleHash = Animator.StringToHash("Idle");
        static readonly int[] PieceHashes =
        {
            Animator.StringToHash(StateA), Animator.StringToHash(StateB), Animator.StringToHash(StateAMirrored),
            Animator.StringToHash(StateBMirrored), Animator.StringToHash(StateShift), Animator.StringToHash(StateShiftMirrored),
        };

        // The generator's idle states: the varied idle's pieces, and with withPlain the plain "Idle" loop.
        internal static bool IsIdleState(int hash, bool withPlain)
        {
            if (withPlain && hash == IdleHash) return true;
            foreach (int h in PieceHashes) if (h == hash) return true;
            return false;
        }

        // The Animator, while its base layer plays the generator's idle and nothing else; otherwise null.
        internal static Animator StockIdle(CharacterRigBinding rig)
        {
            var animator = rig.Animator;
            if (animator == null || !animator.isActiveAndEnabled || !animator.isInitialized || animator.runtimeAnimatorController == null
                || CharacterRendererAnimation.HasCustomController(rig)) return null;
            if (!IsIdleState(animator.GetCurrentAnimatorStateInfo(0).shortNameHash, true)) return null;
            return animator.IsInTransition(0) && !IsIdleState(animator.GetNextAnimatorStateInfo(0).shortNameHash, true) ? null : animator;
        }

        // How much of the base layer plays the idle states now (0-1, following its cross-fades).
        internal static float IdleShare(Animator a, bool withPlain)
        {
            if (a == null || a.runtimeAnimatorController == null || !a.isInitialized) return 0f;
            float c = IsIdleState(a.GetCurrentAnimatorStateInfo(0).shortNameHash, withPlain) ? 1f : 0f;
            if (!a.IsInTransition(0)) return c;
            float n = IsIdleState(a.GetNextAnimatorStateInfo(0).shortNameHash, withPlain) ? 1f : 0f;
            return c == n ? c : Mathf.Lerp(c, n, a.GetAnimatorTransitionInfo(0).normalizedTime);
        }

        // The hidden engine for a Character Idle (an existing one: a copy made with Instantiate brings its own).
        internal static IdleVariety ForCharacter(CharacterIdle owner, IdleVariety existing)
        {
            if (existing == null)
            {
                s_pendingOwner = owner;
                try { existing = owner.gameObject.AddComponent<IdleVariety>(); }
                finally { s_pendingOwner = null; }
            }
            existing._owner = owner;
            existing.hideFlags = HideFlags.HideInInspector | HideFlags.DontSave;
            existing._salt = unchecked(UnityObjectId.Of(owner) * 7919 + 0x2545f491);
            existing.LegSwitch = existing._seenLegSwitch = IdleTuning.Shipping.WeightShift ? LegSwitchMode.WeightShift : LegSwitchMode.Off;
            return existing;
        }

        // ---------- state ----------
        Animator _found; float _nextFind, _nextAnimatorFind, _nextLookFind;
        bool _driving, _following, _fresh, _givenUp, _moving, _rigPosSet, _lookTouched, _nearCached;
        float _stillSince = -99f, _speed, _paramChangedAt = -99f, _share, _pinW;
        Vector3 _lastRigPos;
        // The foot hold's shift, kept in the rig parent's space: the character's root may turn while it is held (a
        // teleport with a new facing, a script turning the body), and a world-space shift taken back after a turn left
        // the difference in the rig for good (2026-11-13: the coast-town player's body 34 cm behind its capsule after
        // eight station visits, also while walking).
        Vector3 _lastShiftLocal;
        Vector3 ShiftWorld(Transform rig) => rig != null && rig.parent != null ? rig.parent.TransformVector(_lastShiftLocal) : Vector3.zero;
        readonly List<float> _kicks = new List<float>();
        struct Param { public int Hash; public AnimatorControllerParameterType Type; public float Value; }
        Param[] _params = new Param[0];
        Renderer[] _nearRenderers = new Renderer[0];
        string _status = "Starting.";
        // Dev tools (the Head Motion Lab): this character's own copy of the head pose settings instead of the shipping
        // ones. Null in the package.
        internal IdleTuning HeadTuningOverride;
        internal string CharacterStatus => _status;

        // Every frame, after the Animator and before Character Look.
        void CharacterFrame()
        {
            float dt = Time.deltaTime, now = Time.time;
            var animator = FindCharacterAnimator();
            if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null)
            {
                if (_animator != null) ReleaseCharacter();
                _status = animator == null ? "Waiting for the character." : "No Animator Controller: assign the generator's Animator Controller (or a copy of it).";
                return;
            }
            if (animator != _animator || animator.runtimeAnimatorController != _controller) BindCharacter(animator);
            if (!Ready) return;
            var assembly = _manager != null ? _manager.Assembly : null;
            if (assembly?.AttachedCapture?.Speech?.DirectsRecordedIdle == true && !CharacterRendererAnimation.HasCustomController(assembly.Rig))
            {
                // The speech plays the plain idle on the recording's clock (RecordedIdle blends into it). The feet stay
                // where they are held.
                _driving = false; _following = true;
                if (dt > 0f) UpdateMoving(dt, now);
                _calmW = Mathf.MoveTowards(Mathf.Max(0f, _calmW), 0f, dt / RecordedIdle.Blend);
                // The calm layer and the head poses leave with the varied idle's share.
                _share = IdleShare(_animator, false);
                _animator.SetLayerWeight(_calmLayer, _calmW * _share);
                PinFeet(dt);
                if (_share <= 0f)
                {
                    if (_lookTouched && _look != null) { _look.HeadNudge = Vector3.zero; _expression.Clear(_look); }
                    _lookTouched = false;
                }
                else if (dt > 0f) HeadPoses(dt, now);
                _status = "Following the recording.";
                return;
            }
            if (dt <= 0f) return; // paused (Time.timeScale 0): everything holds as it is

            OverrideEnergy = _owner.Liveliness.HasValue;
            if (OverrideEnergy) Energy = _owner.Liveliness.Value;
            UpdateMoving(dt, now);
            bool paramsChanged = ParamsChanged();
            if (paramsChanged) _paramChangedAt = now;
            DriveOrStepAside(now, paramsChanged);
            if (_driving || _moving || _givenUp || IdleShare(_animator, true) < 0.99f) _following = false; // after a recording: taken over
            if (_driving) Step(dt);
            _share = IdleShare(_animator, false);
            _animator.SetLayerWeight(_calmLayer, Mathf.Max(0f, _calmW) * _share);
            PinFeet(dt);
            HeadPoses(dt, now);
        }

        Animator FindCharacterAnimator()
        {
            if (_manager == null && Time.unscaledTime >= _nextFind)
            {
                _nextFind = Time.unscaledTime + 1f;
                _manager = _owner.GetComponentInParent<GeneratorManager>();
                if (_manager == null) _manager = _owner.GetComponentInChildren<GeneratorManager>(true);
            }
            if (_manager != null)
            {
                var assembly = _manager.Assembly;
                return assembly != null && assembly.Rig.IsBound ? assembly.Rig.Animator : null;
            }
            // An exported prefab: the humanoid Animator below (or above) it.
            if (_found != null) return _found;
            if (Time.unscaledTime < _nextAnimatorFind) return null;
            _nextAnimatorFind = Time.unscaledTime + 1f;
            foreach (var a in _owner.GetComponentsInChildren<Animator>(false)) if (a.isHuman) return _found = a;
            var up = _owner.GetComponentInParent<Animator>();
            return up != null && up.isHuman ? _found = up : null;
        }

        void BindCharacter(Animator animator)
        {
            UnshiftCharacter();
            _animator = animator; _controller = animator.runtimeAnimatorController;
            _calmLayer = animator.GetLayerIndex(CalmLayer); _headLayer = animator.GetLayerIndex(HeadHoldLayer);
            IdleHands.Ensure(animator); // the hand twist (no hand motion on these characters)
            _tempoId = Animator.StringToHash(TempoParameter); _shiftSpeedId = Animator.StringToHash(ShiftSpeedParameter);
            _clipLength = 0f; _shiftLength = -1f; _hasShiftSpeed = false;
            _driving = false; _fresh = true; _pinW = 0f; _nearCached = false; _rigPosSet = false; _moving = false; _calmW = -1f;
            bool hasTempo = false;
            var mine = new List<Param>();
            foreach (var p in animator.parameters)
            {
                if (p.nameHash == _shiftSpeedId) _hasShiftSpeed = true;
                if (p.nameHash == _tempoId) hasTempo = true;
                if (p.nameHash == _tempoId || p.nameHash == _shiftSpeedId) continue;
                mine.Add(new Param { Hash = p.nameHash, Type = p.type, Value = ParamValue(p.nameHash, p.type) });
            }
            _params = mine.ToArray();
            foreach (var c in _controller.animationClips)
            {
                if (c != null && c.name == "Idle") _clipLength = c.length;
                if (c != null && c.name == ShiftClip) _shiftLength = c.length - ShiftTail;
            }
            if (!Ready || _clipLength <= 0f || !hasTempo)
            {
                _calmLayer = -1;
                _status = $"Its Animator Controller '{_controller.name}' has none of the generator's idle states: nothing to do.";
                if (s_warnedControllers.Add(UnityObjectId.Of(_controller)))
                    Debug.LogWarning($"[Character Idle] '{_owner.name}' uses the Animator Controller '{_controller.name}', which doesn't have the generator's idle states, "
                        + "so Character Idle leaves its animation alone (other characters with this controller won't warn again). For the lively idle, use the "
                        + "generator's Animator Controller, or a copy of it with your own states added; or turn Character Idle off.", _owner);
                return;
            }
            if (!_hasShiftSpeed) _shiftLength = -1f;
            int seed = SeedOverride != 0 ? SeedOverride : CharacterSeed();
            if (_rng == null || seed != _seed) Reseed(seed);
            _status = "Waiting for the plain Idle state.";
        }

        float ParamValue(int hash, AnimatorControllerParameterType type) =>
            type == AnimatorControllerParameterType.Float ? _animator.GetFloat(hash)
            : type == AnimatorControllerParameterType.Int ? _animator.GetInteger(hash)
            : _animator.GetBool(hash) ? 1f : 0f;

        // One of your own parameters changed since last frame (triggers included).
        bool ParamsChanged()
        {
            bool changed = false;
            for (int i = 0; i < _params.Length; i++)
            {
                float v = ParamValue(_params[i].Hash, _params[i].Type);
                if (Mathf.Abs(v - _params[i].Value) > 1e-4f) { changed = true; _params[i].Value = v; }
            }
            return changed;
        }

        // Moving: where the rig is in the world (our own foot hold taken out) changes faster than 12 cm a second;
        // standing again below 5 cm a second. A jump of half a metre in one frame is a teleport, not a walk.
        void UpdateMoving(float dt, float now)
        {
            if (_shifted != null) _lastShift = ShiftWorld(_shifted);
            Vector3 p = _animator.transform.position - _lastShift;
            if (!_rigPosSet) { _lastRigPos = p; _rigPosSet = true; }
            Vector3 d = p - _lastRigPos; d.y = 0f; _lastRigPos = p;
            float v = d.magnitude > 0.5f ? 0f : d.magnitude / dt;
            _speed = Mathf.Lerp(_speed, v, 1f - Mathf.Exp(-dt / 0.08f));
            if (_speed > 0.12f) _moving = true;
            else if (_moving && _speed < 0.05f) { _moving = false; _stillSince = now; }
        }

        void DriveOrStepAside(float now, bool paramsChanged)
        {
            var cur = _animator.GetCurrentAnimatorStateInfo(0);
            bool trans = _animator.IsInTransition(0);
            int next = trans ? _animator.GetNextAnimatorStateInfo(0).shortNameHash : 0;
            if (_driving)
            {
                bool taken = trans ? !IsIdleState(next, false) : !IsIdleState(cur.shortNameHash, false);
                if (taken)
                {
                    // Your code (or a transition of yours) took the base layer.
                    _driving = false; _resting = _shifting = _shiftPending = false;
                    if ((trans ? next : cur.shortNameHash) == IdleHash && !_moving && !paramsChanged) Kicked(now);
                    if (!_givenUp) _status = "Stepped aside: the Animator plays another state.";
                }
                else if (_moving) StepAside("Stepped aside: the character moves.");
                else if (paramsChanged) StepAside("Stepped aside: your Animator parameters changed.");
                return;
            }
            if (_givenUp) return;
            // One of the varied idle's own pieces, and nobody drives it: the Animator was switched off while it played
            // (then nothing can be handed back, see ReleaseCharacter) and is on again. Back to the plain idle first.
            if (!trans && IsIdleState(cur.shortNameHash, false)) { StepAside("Waiting for the plain Idle state."); return; }
            if (cur.shortNameHash != IdleHash || trans) { if (!_moving) _status = "Waiting: the Animator plays another state."; return; }
            if (_moving) { _status = "Waiting: the character moves."; return; }
            if (now - _stillSince < 0.6f || now - _paramChangedAt < 1f) return;
            if (_fresh && cur.normalizedTime * cur.length < 0.25f) StartFresh(); else EnterMatching(cur);
            _fresh = false; _driving = true;
            _status = "Playing the lively idle.";
        }

        // A script sends the Animator back to "Idle" right after this took it: three times in 15 s, it gives up here.
        void Kicked(float now)
        {
            _kicks.Add(now);
            for (int i = _kicks.Count - 1; i >= 0; i--) if (now - _kicks[i] > 15f) _kicks.RemoveAt(i);
            if (_kicks.Count < 3) return;
            _givenUp = true;
            _status = "Stepped aside for good: a script keeps playing the Idle state.";
            if (!s_warnedForced)
            {
                s_warnedForced = true;
                Debug.LogWarning($"[Character Idle] '{_owner.name}': a script keeps sending the Animator back to the Idle state, so Character Idle steps aside on this "
                    + "character for good (other characters doing the same won't warn again). Let your script leave the Idle state alone while the character stands, or turn Character Idle off.", _owner);
            }
        }

        // The frame of Idle.anim the base layer shows now (the idle states play it frame for frame).
        float CurrentFrame()
        {
            var info = _animator.GetCurrentAnimatorStateInfo(0);
            if (info.shortNameHash == PieceHashes[4] || info.shortNameHash == PieceHashes[5]) return SettleFirst; // a weight shift lands there
            return Mathf.Repeat(info.normalizedTime, 1f) * _clipLength * Fps;
        }

        // Back to the plain idle loop, on the same frame.
        void StepAside(string status)
        {
            _animator.CrossFadeInFixedTime("Idle", _mirrored ? 0.5f : 0.25f, 0, CurrentFrame() / Fps);
            _driving = false; _resting = _shifting = _shiftPending = false;
            _status = status;
        }

        // A character that has just appeared: as the preview starts (a rest somewhere in the calm stretch, on the seed's leg).
        void StartFresh()
        {
            _mirrored = _p.RightLeg; _mirrorBlend = _mirrorTarget = _mirrored ? 1f : 0f;
            _shifting = _shiftPending = false; _holdSwapped = true; _calmW = -1f;
            PlayHold();
            _piece = -1; _resting = false; _movesLeft = 0;
            if (_energy < 0f) _energy = OverrideEnergy ? Energy : _p.Energy;
            _tempoNow = RestsOn ? Mathf.Max(0.01f, Tune.RestPlaybackSpeed) : Mathf.Lerp(CalmTempo, LivelyTempo, _energy) * Mathf.Max(0.05f, Tune.MoveSpeed);
            _tempoVel = 0f; _animator.SetFloat(_tempoId, _tempoNow);
            _spot = 0; _holdInPiece = false; _holdPlanned = -1;
            if (RestsOn) StartRest(Mathf.Lerp(SettleFirst, SettleLast - 12f, (float)_rng.NextDouble()), 0f, Mathf.Lerp(0.2f, 0.8f, (float)_rng.NextDouble()));
            else StartPiece(Pick(), 0f);
        }

        // Back from the plain idle (after a walk, a cut, your own state): the piece that holds the plain idle's frame,
        // from that frame, on the plain idle's leg, so the cross-fade joins the same pose.
        void EnterMatching(AnimatorStateInfo plain)
        {
            float frames = _clipLength * Fps;
            float f = Mathf.Repeat(plain.normalizedTime, 1f) * frames;
            int p = Pieces.Length - 1;
            for (int i = 0; i < Pieces.Length; i++) if (f >= Pieces[i].x && f < Pieces[i].y) p = i;
            float into = f >= Pieces[p].x ? f - Pieces[p].x : f + frames - Pieces[p].x;
            _mirrored = false; _mirrorBlend = _mirrorTarget = 0f;
            _shifting = _shiftPending = false; _holdSwapped = true; _calmW = 0f;
            PlayHold();
            _piece = p; _resting = false; _movesLeft = ExtraMoves();
            if (_energy < 0f) _energy = OverrideEnergy ? Energy : _p.Energy;
            _tempoNow = Mathf.Lerp(CalmTempo, LivelyTempo, _energy) * Mathf.Max(0.05f, Tune.MoveSpeed);
            _tempoVel = 0f; _animator.SetFloat(_tempoId, _tempoNow);
            _twin = !_twin; _fade = 0.35f;
            FadeBase(_twin ? StateB : StateA, _fade, f / Fps);
            _clock = into / Fps;
            // The plain loop and the varied idle's clip place the body a few cm apart (measured 5.7 cm after a walk):
            // the feet are held from the first frame of the blend, so it doesn't slide them.
            _pinSet = false; _pinW = 1f;
        }

        // The feet held on their spot, as in the preview, but by moving the rig only (never the character's root
        // object), only while the idle plays and the character stands, and eased in and out.
        void PinFeet(float dt)
        {
            var l = _animator.GetBoneTransform(HumanBodyBones.LeftFoot); var r = _animator.GetBoneTransform(HumanBodyBones.RightFoot);
            if (l == null || r == null) return;
            var t = _animator.transform; var space = t.parent;
            if (_shifted != t) { UnshiftCharacter(); _shifted = t; }
            _lastShift = ShiftWorld(t);
            bool allowed = space != null && !_owner.transform.IsChildOf(t);
            // Held while the idle plays (the plain loop counts, for the blend into the varied idle) and she stands.
            bool want = allowed && (_driving || _following) && !_moving && IdleShare(_animator, true) > 0.99f;
            _pinW = allowed ? Mathf.MoveTowards(_pinW, want ? 1f : 0f, dt * 4f) : 0f;
            Vector3 raw = (l.position + r.position) * 0.5f - _lastShift;
            if (_pinW <= 0f)
            {
                if (_lastShiftLocal != Vector3.zero) { t.localPosition -= _lastShiftLocal; _lastShiftLocal = Vector3.zero; _lastShift = Vector3.zero; }
                _pinSet = false;
                return;
            }
            if (!_pinSet) { _pinLocal = space.InverseTransformPoint(raw + _lastShift); _pinSet = true; }
            Vector3 target = space.TransformPoint(_pinLocal) - raw;
            target -= Vector3.Project(target, space.up);
            if (target.magnitude > PinLimit) { _pinLocal = space.InverseTransformPoint(raw + _lastShift); target = _lastShift; } // something else moved her
            Vector3 shift = target * _pinW;
            Vector3 shiftLocal = space.InverseTransformVector(shift);
            t.localPosition += shiftLocal - _lastShiftLocal; _lastShiftLocal = shiftLocal; _lastShift = shift;
        }

        // A rig put away (a body switch pools it, and the pool restores it) is left alone.
        void UnshiftCharacter()
        {
            if (_shifted != null && _shifted.gameObject.activeInHierarchy) _shifted.localPosition -= _lastShiftLocal;
            _shifted = null; _lastShift = Vector3.zero; _lastShiftLocal = Vector3.zero; _pinSet = false; _pinW = 0f;
        }

        // The expressive head, through Character Look, while it holds one look by itself.
        void HeadPoses(float dt, float now)
        {
            if (_look == null && Time.unscaledTime >= _nextLookFind)
            {
                _nextLookFind = Time.unscaledTime + 1f;
                _look = _animator.GetComponentInParent<CharacterLook>();
                if (_look == null) _look = _owner.GetComponentInChildren<CharacterLook>();
            }
            var look = _look;
            if (look == null || !look.isActiveAndEnabled || !look.IsBound)
            {
                if (_lookTouched && look != null) { look.HeadNudge = Vector3.zero; _expression.Clear(look); }
                _lookTouched = false;
                return;
            }
            _lookTouched = true;
            bool near = LodNear();
            Vector3 aim = look.HeadAimPoint;
            bool hold = look.RunningNow && _driving && !_moving && _share > 0.99f && near && aim != Vector3.zero
                        && !look.IsScriptedLook && !look.IsExamining && !look.IsWinking && !look.GlancingNow && look.SinceLookShift > 0.8f;
            float keep = look.ShownWeight * _share;
            _expression.Tuning = HeadTuningOverride ?? IdleTuning.Shipping;
            _expression.AmountOverride = _owner.HeadExpression;
            _expression.MoodOverride = _owner.Mood ?? float.NaN;
            float strength = 1f - _animator.GetLayerWeight(StoppedLayer);
            if (aim == Vector3.zero) aim = look.EyeCenter + look.HeadForward;
            Vector3 expression = _expression.Step(_animator, look, aim, hold, strength, Mathf.Max(0f, _energy), now, dt, keep);
            // The head tilts a little with the hips' sway, as in the preview.
            float sway = near && look.RunningNow ? Mathf.Clamp(SwayOffset() * 100f * 0.25f, -SwayTilt, SwayTilt) : 0f;
            _sway = Mathf.SmoothDamp(_sway, sway, ref _swayVel, 0.5f, Mathf.Infinity, dt);
            look.HeadNudge = expression + new Vector3(0f, 0f, _sway * keep);
        }

        // Near the camera: LOD 0 or 1 drawn (a spawned character's levels, or an exported prefab's LOD Group).
        bool LodNear()
        {
            var assembly = _manager != null ? _manager.Assembly : null;
            if (assembly != null) return (assembly.VisibleLodSlots & 3) != 0;
            if (!_nearCached)
            {
                _nearCached = true;
                var list = new List<Renderer>();
                var group = _animator.GetComponentInParent<LODGroup>();
                if (group != null)
                {
                    var lods = group.GetLODs();
                    for (int i = 0; i < lods.Length && i < 2; i++) foreach (var r in lods[i].renderers) if (r != null) list.Add(r);
                }
                _nearRenderers = list.ToArray();
            }
            if (_nearRenderers.Length == 0) return true;
            foreach (var r in _nearRenderers) if (r != null && r.isVisible) return true;
            return false;
        }

        // Off: back to the plain idle loop on the same frame, the rig on its own place, the head to Character Look.
        void ReleaseCharacter()
        {
            if (Ready && _animator.isActiveAndEnabled)
            {
                if (_driving) _animator.CrossFadeInFixedTime("Idle", 0.4f, 0, CurrentFrame() / Fps);
                _animator.SetLayerWeight(_calmLayer, 0f);
                _animator.SetFloat(_tempoId, 1f);
                if (_hasShiftSpeed) _animator.SetFloat(_shiftSpeedId, 1f);
            }
            if (_look != null && _lookTouched) { _look.HeadNudge = Vector3.zero; _expression.Clear(_look); }
            _lookTouched = false;
            UnshiftCharacter();
            _animator = null; _controller = null; _piece = -1; _resting = _shifting = _shiftPending = false;
            _driving = false; _moving = false; _rigPosSet = false; _tempoNow = float.NaN;
            _status = "Off: the plain idle loop.";
        }

        // A seed for an exported prefab (no recipe): its body and its name, so copies of one prefab idle alike in
        // character (their random sequences still differ).
        int PrefabSeed()
        {
            unchecked
            {
                uint h = 2166136261;
                string a = _animator != null && _animator.avatar != null ? _animator.avatar.name : "";
                foreach (char c in a) h = (h ^ c) * 16777619;
                foreach (char c in _owner.name.Replace("(Clone)", "").Trim()) h = (h ^ c) * 16777619;
                int seed = (int)h;
                return seed == 0 ? 1 : seed;
            }
        }

        // For Export as Prefab: the rig the foot hold has moved, and by how much (world), so the saved copy sits on
        // the rig's own place.
        internal bool TryGetRigShift(out Transform rig, out Vector3 world)
        {
            rig = _shifted; world = ShiftWorld(_shifted);
            return rig != null && world != Vector3.zero;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetCharacterStatics() { s_warnedControllers.Clear(); s_warnedForced = false; s_pendingOwner = null; }
    }
}
