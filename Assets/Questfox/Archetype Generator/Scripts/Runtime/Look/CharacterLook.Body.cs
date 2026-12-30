// CharacterLook: finding the character, and the gaze, the head and the eyes.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        GeneratorManager _manager;
        Animator _animator;
        Transform _root, _head, _neck, _eyeL, _eyeR;
        Quaternion _eyeLRest, _eyeRRest;
        // Each eye's rest rotation, from the first time it is seen. The generator pools bodies and reuses them, and a
        // reused body's eyes can still hold a gaze of ours, which would otherwise be taken as the rest (2026-11-04).
        readonly Dictionary<Transform, Quaternion> _eyeRests = new Dictionary<Transform, Quaternion>();
        Quaternion _facingOffset = Quaternion.identity;
        Quaternion Facing => _root.rotation * _facingOffset;
        Vector3 _eyeFwdHead, _eyeUpHead;            // straight-ahead gaze in head space, taken at bind
        bool _female;
        float _nextScan;
        readonly List<Behaviour> _disabledLookAts = new List<Behaviour>();

        // gaze
        Vector3 _fixation; float _fixationTime;
        Vector3 _glance; float _glanceUntil, _nextGlance;
        Vector2 _micro; float _nextMicro;
        Transform _scanFace; int _scanSpot; float _nextScanHop; bool _scanHopped; // 0 between the eyes, 1 and 2 the eyes, 3 the mouth
        Vector3 _headAim; bool _headAimSet;
        Vector2 _headAngles, _headVel; Vector2 _eyeAngles, _eyeVel;
        Vector2 _kept; bool _keptSet;               // the animation's own head turn that stays, speed-capped
        float _tilt, _tiltVel;
        float _nodStart = -99f, _nodDepth;
        // The head's own pose before our turn, kept for a head nothing animates: without it the turn would add up
        // frame after frame.
        CharacterPoseRotation _headPose, _neckPose;

        // examining
        bool _examineOn, _examineFollows; Transform _examineTarget; float _examineUntil = -1f;
        Vector3 _examinePoint, _examineEyes; float _nextExamineHop;

        Quaternion EyeRest(Transform eye)
        {
            if (!_eyeRests.TryGetValue(eye, out var rest))
            {
                foreach (var gone in _eyeRests.Keys.Where(k => k == null).ToList()) _eyeRests.Remove(gone);
                _eyeRests[eye] = rest = eye.localRotation;
            }
            return rest;
        }

        // ---------- head and neck: part of the turn, late ----------
        void UpdateHead(float now, float dt)
        {
            if (!Captured)
            {
                if (_neck != null) _neckPose.Begin(_neck);
                _headPose.Begin(_head);
            }
            Vector2 cancel = AnimatedHeadCancel(dt, HeadSettled);

            // Examining, the head aims at the thing's middle, not at each eye jump, and only drifts slowly around it;
            // looking someone in the face, at the face's middle.
            var aim = _headAimSet ? _headAim : _fixation;
            if (_examineOn && !SpeechGazes) aim = _examinePoint;
            var target = Angles(_head.position, aim);
            target.x = Mathf.Clamp(HeadPart(target.x, HeadShareYaw, EyeEasyYaw), -HeadYaw, HeadYaw);
            target.y = Mathf.Clamp(HeadPart(target.y, HeadSharePitch, target.y > 0f ? EyeEasyUp : EyeEasyDown), -HeadDown, HeadUp);
            target += new Vector2(HeadNudge.x, HeadNudge.y);
            float headPitchTarget = target.y;   // for the glasses style's chin (UpdateGlassesChin)
            if (_examineOn && !SpeechGazes) target += new Vector2(Mathf.PerlinNoise(now * 0.21f, 3.7f) * 2f - 1f, (Mathf.PerlinNoise(8.3f, now * 0.17f) * 2f - 1f) * 0.6f) * ExamineSway * 1.6f;
            // The body turned under the head (BodyTurned): the head keeps its direction in the world, as a person's does,
            // but never past what it aims at; while that is still out of the head's reach, the body carries it closer.
            if (_bodyTurn != 0f)
            {
                float stay = _headAngles.x - _bodyTurn;
                _headAngles.x = _bodyTurn > 0f ? Mathf.Max(stay, Mathf.Min(_headAngles.x, target.x))
                                               : Mathf.Min(stay, Mathf.Max(_headAngles.x, target.x));
                _bodyTurn = 0f;
            }
            _headAngles = Vector2.SmoothDamp(_headAngles, target, ref _headVel, HeadSmooth, Mathf.Infinity, dt);
            Vector2 angles = _headAngles;
            if (_exactWeight > 0f)
            {
                Vector3 aimPoint = _exactPoint + (_speech.HeadGaze - _speech.Gaze) * (_preview ? _speech.GazeWeight : 1f);
                Vector2 exact = HeadPartOf(Angles(_head.position, aimPoint));
                angles = Vector2.Lerp(angles, exact, _exactWeight);
                headPitchTarget = Mathf.Lerp(headPitchTarget, exact.y, _exactWeight);
                if (_exactWeight >= 1f) { _headAngles = exact; _headVel = Vector2.zero; } // when the line lets go, the head turns on from here
            }

            UpdateGlassesChin(dt, headPitchTarget, Vector3.Lerp(_fixation, _exactPoint, _exactWeight), HeadSettled);

            // Negative roll tips the head toward the character's right shoulder.
            float tiltTarget = _react * ReactionTilt(_mood) + HeadNudge.z;
            _tilt = Mathf.SmoothDamp(_tilt, tiltTarget, ref _tiltVel, 0.3f, Mathf.Infinity, dt);

            // A small nod: down quickly, back slowly.
            float t = now - _nodStart;
            var nod = NodDepth * _speech.Nod;
            if (t >= 0f && t <= 0.75f)
                nod += (t < 0.2f ? Ease(t / 0.2f) : 1f - Ease((t - 0.2f) / 0.55f)) * _nodDepth;

            // The wink's head move is keyed, not smoothed: the lid and the smile are timed to its peak, and smoothing
            // would put the head 0.3 s behind them.
            float wt = WinkTime(now), roll = 0f, nodDown = 0f, yaw = 0f;
            if (wt >= 0f && wt < WinkRoll.keys[WinkRoll.length - 1].time)
            {
                roll = -_winkSide * WinkHeadTilt * WinkRoll.Evaluate(wt);   // toward the winking eye's shoulder
                nodDown = WinkHeadNod * WinkNod.Evaluate(wt);
                yaw = -_winkSide * 3f * WinkYaw.Evaluate(wt);               // a little away, so the winking eye faces the viewer
            }
            angles += new Vector2(_speech.HeadOffset.x, _speech.HeadOffset.y);
            roll += _speech.HeadOffset.z;
            Quaternion look = Quaternion.AngleAxis(angles.x + yaw - cancel.x, Vector3.up) * Quaternion.AngleAxis(-(angles.y - cancel.y - nod - nodDown), Vector3.right)
                              * Quaternion.AngleAxis(_tilt + roll + SpeechTilt, Vector3.forward);
            // In world space, on top of the animated pose; the neck takes its share first, the head the rest.
            Quaternion world = Facing * look * Quaternion.Inverse(Facing);
            float w = Weight * _fade * HeadWeight;
            if (w < 1f) world = Quaternion.Slerp(Quaternion.identity, world, w);
            world *= HeadCounter();
            // The glasses style's chin (UpdateGlassesChin), under the turn so it tips the way the face points; none at 0.
            bool chin = _chin != 0f && w > 0f;
            Quaternion chinWorld = chin ? Facing * Quaternion.AngleAxis(_chin * w, Vector3.right) * Quaternion.Inverse(Facing) : Quaternion.identity;
            if (Captured)
            {
                _capture.SetIdleHead(chin ? world * chinWorld : world, NeckShare);
                return;
            }
            if (_neck != null)
            {
                _neck.rotation = chin ? Quaternion.Slerp(Quaternion.identity, world, NeckShare) * Quaternion.Slerp(Quaternion.identity, chinWorld, ChinNeckShare) * _neck.rotation
                                      : Quaternion.Slerp(Quaternion.identity, world, NeckShare) * _neck.rotation;
                _neckPose.Commit();
                _head.rotation = chin ? Quaternion.Slerp(Quaternion.identity, world, 1f - NeckShare) * Quaternion.Slerp(Quaternion.identity, chinWorld, 1f - ChinNeckShare) * _head.rotation
                                      : Quaternion.Slerp(Quaternion.identity, world, 1f - NeckShare) * _head.rotation;
            }
            else _head.rotation = chin ? world * chinWorld * _head.rotation : world * _head.rotation;
            _headPose.Commit();
        }

        // The animation's own head turn this frame. Up to Keep Animated Head Turn it stays (sway, nods, a talk
        // animation's gestures); past it, it is taken back out, so an idle that looks around doesn't turn the
        // character away from what it looks at (the generator's idle swings the head up to 55 degrees each way).
        Vector2 AnimatedHeadCancel(float dt, bool snap)
        {
            if (KeepAnimatedHeadTurn >= 90f)
            {
                _keptSet = false;
                return Vector2.zero;
            }
            Vector2 animated = Angles(_head.position, _head.position + Quaternion.Inverse(_body?.Moves == true ? _leanTurn * _body.Turn : _leanTurn) * _head.rotation * _eyeFwdHead);
            // What stays may move at most 25 degrees a second. The idle turns the head fastest as it passes straight
            // ahead, and the few degrees kept there went by at its full speed: a 10 degree snap in 0.1 s, every
            // loop (2026-11-05). Slower moves, nearly all of them, stay exactly as animated.
            // While the idle's neck and head are held (UpdateIdleHeadHold), the sideways turn left comes from its
            // upper body's whip, and the few degrees kept of it slid across at the cap twice a loop: none is kept.
            float keepYaw = KeepAnimatedHeadTurn * (1f - _holdShare);
            Vector2 kept = animated - new Vector2(Overshoot(animated.x, keepYaw), Overshoot(animated.y, KeepAnimatedHeadTurn * 2f));
            if (snap || !_keptSet || dt <= 0f || dt > 0.1f) _kept = kept;
            else _kept = Vector2.MoveTowards(_kept, kept, 25f * dt);
            _keptSet = true;
            return animated - _kept;
        }

        // For the creator preview's expressive head (IdleVariety), read before this runs each frame: the body's facing,
        // a point's yaw and pitch from the head in that frame, the head's direction as animated this frame, and the part
        // of a look this component's head takes by itself (the rest is the eyes').
        internal Quaternion FacingRotation => Facing;
        internal Vector2 AnglesFromHead(Vector3 point) => Angles(_head.position, point);
        internal Vector2 HeadAnglesNow => Angles(_head.position, _head.position + _head.rotation * _eyeFwdHead);
        internal Vector2 HeadPartOf(Vector2 look) =>
            new Vector2(Mathf.Clamp(HeadPart(look.x, HeadShareYaw, EyeEasyYaw), -HeadYaw, HeadYaw),
                        Mathf.Clamp(HeadPart(look.y, HeadSharePitch, look.y > 0f ? EyeEasyUp : EyeEasyDown), -HeadDown, HeadUp));

        // How far an angle goes past a soft limit: about 0 inside it, the excess outside.
        static float Overshoot(float angle, float keep) => keep <= 0f ? angle : angle - keep * (float)Math.Tanh(angle / keep);

        // Head and neck back to their own pose where they still hold our turn (an animated bone was already rewritten),
        // and the eyes to rest.
        void RestorePose()
        {
            RestoreLean();
            _body?.Release();
            _headPose.Restore();
            _neckPose.Restore();
            if ((Yielded & FaceRegion.Gaze) != 0) return;
            if (_eyeL != null) _eyeL.localRotation = EyeRest(_eyeL);
            if (_eyeR != null) _eyeR.localRotation = EyeRest(_eyeR);
        }

        // A bone still holding what we wrote last frame wasn't animated since: start again from its own pose.

        // The head's part of a turn: its share, or all of it past what the eyes do comfortably, whichever is more.
        static float HeadPart(float angle, float share, float easy) => Mathf.Sign(angle) * Mathf.Max(Mathf.Abs(angle) * share, Mathf.Abs(angle) - easy);

        static float ReactionTilt(LookReaction reaction) => reaction switch
        {
            LookReaction.Curious => 4f,
            LookReaction.Unsure => -2.5f,
            _ => 1.5f
        };

        // ---------- eyes: the rest of the turn, fast ----------
        void UpdateEyes(float dt)
        {
            Vector3 eyeCenter = (_eyeL.position + _eyeR.position) * 0.5f;
            Quaternion basis = Quaternion.LookRotation(_eyeFwdHead, _eyeUpHead);
            _eyeAngles = Vector2.SmoothDamp(_eyeAngles, Toward(_fixation, _micro), ref _eyeVel, EyeSmooth, Mathf.Infinity, dt);
            Vector2 eyes = _eyeAngles; Vector3 fixation = _fixation;
            if (_exactWeight > 0f)
            {
                eyes = Vector2.Lerp(eyes, Toward(_exactPoint, _speech.EyeOffset), _exactWeight);
                fixation = Vector3.Lerp(fixation, _exactPoint, _exactWeight);
            }
            float w = Weight * _fade * EyesWeight;
            // The upper lids ride on the eyes: from 3 degrees below straight ahead they come down with the gaze.
            _droop = LidFollowDown * Ease(Mathf.InverseLerp(3f, EyeDown, -eyes.y * w));

            // Both eyes meet on the point: each turns in by half the angle between them, seen from there (about 1 degree
            // at 1.6 m). Parallel eyes read as looking through a near face rather than at it (2026-11-05).
            float verge = EyesConverge ? Mathf.Min(Mathf.Atan2((_eyeR.position - _eyeL.position).magnitude * 0.5f, Mathf.Max((fixation - eyeCenter).magnitude, 0.15f)) * Mathf.Rad2Deg, 6f) : 0f;
            if (Captured)
            {
                _capture.SetIdleGaze(new Vector2((eyes.x + verge) * w, eyes.y * w),
                    new Vector2((eyes.x - verge) * w, eyes.y * w));
                return;
            }
            _eyeL.localRotation = EyeTurn(basis, eyes.x + verge, eyes.y, w) * _eyeLRest; // the left eye turns right, toward the middle
            _eyeR.localRotation = EyeTurn(basis, eyes.x - verge, eyes.y, w) * _eyeRRest;

            Vector2 Toward(Vector3 point, Vector2 offset)
            {
                Vector3 inBasis = Quaternion.Inverse(basis) * (Quaternion.Inverse(_head.rotation) * (point - eyeCenter));
                var target = new Vector2(SideAngle(inBasis),
                                         Mathf.Atan2(inBasis.y, new Vector2(inBasis.x, inBasis.z).magnitude) * Mathf.Rad2Deg) + offset;
                return new Vector2(Mathf.Clamp(target.x, -EyeYaw, EyeYaw), Mathf.Clamp(target.y, -EyeDown, EyeUp));
            }
        }

        static Quaternion EyeTurn(Quaternion basis, float yaw, float pitch, float w) =>
            basis * Quaternion.AngleAxis(yaw * w, Vector3.up) * Quaternion.AngleAxis(-pitch * w, Vector3.right) * Quaternion.Inverse(basis);

        int AutoWinkSide(int facingSide)
        {
            // Facing the viewer: the eye on the side away from the turn stays toward them. Turned away from the viewer,
            // that rule would pick the hidden eye: the nearer eye winks instead.
            var viewer = Viewer;
            if (viewer == null) return facingSide;
            float viewAngle = Mathf.Abs(Angles(_head.position, viewer.position).x);
            if (viewAngle <= WinkNearEyeAngle) return facingSide;
            Vector3 cam = viewer.position;
            return (_eyeR.position - cam).sqrMagnitude < (_eyeL.position - cam).sqrMagnitude ? 1 : -1;
        }

        // ---------- helpers ----------
        static bool _logBinding;
        // Logs what each character binds to and builds (bones, face channels, lid shapes), for setting up.
        public static void LogSetup(bool on) => _logBinding = on;
        static float Ease(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }
        static string N(UnityEngine.Object o) => o != null ? o.name : "none";

        static Transform FindChild(Transform t, string name)
        {
            if (t == null) return null;
            foreach (var c in t.GetComponentsInChildren<Transform>(true)) if (c.name == name || c.name.EndsWith(name)) return c;
            return null;
        }
    }
}
