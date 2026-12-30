using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        // ---------- examining ----------
        void StartExamining(Vector3 point, float now)
        {
            if (!IsBound) { _examineOn = true; _examinePoint = _examineEyes = point; return; }
            // Held in the world, so moving the camera doesn't drag the gaze along with the screen.
            if (_fixation != Vector3.zero && Vector3.Angle(point - _head.position, _fixation - _head.position) > 18f
                && now - _blinkStart > 1f && AutoBlink && Rand < 0.5f) _nextBlink = now; // a big jump, often with a blink
            _examineOn = true; _examinePoint = _examineEyes = point;
            _nextExamineHop = now + ExamineHop * (0.8f + 0.6f * Rand);
            // Noticing it: the brows go up a little, with the curious head tilt.
            if (WinkFace(now) <= 0f) React(LookReaction.Curious, 0.6f, 1.1f);
        }

        void UpdateExamine(float now, Transform viewer)
        {
            if (!_examineOn) return;
            if ((_examineUntil >= 0f && now > _examineUntil) || (_examineFollows && _examineTarget == null))
            { StopExamining(); return; }
            if (_examineTarget != null)
            {
                Vector3 moved = AimPoint(_examineTarget) - _examinePoint;
                _examinePoint += moved; _examineEyes += moved;
            }
            if (now < _nextExamineHop || Deterministic) return;
            // Studying it: now and then the eyes jump to a nearby point of it, about every third time back to its middle.
            _examineEyes = _examinePoint;
            if (Rand > 0.35f)
            {
                var r = new Vector2(Rand * 2f - 1f, Rand * 2f - 1f).normalized * (0.5f + 0.5f * Rand) * ExamineWander;
                Vector3 dir = _examinePoint - _head.position;
                Vector3 up = viewer != null ? viewer.up : Facing * Vector3.up, right = viewer != null ? viewer.right : Facing * Vector3.right;
                _examineEyes = _head.position + Quaternion.AngleAxis(r.x, up) * Quaternion.AngleAxis(-r.y, right) * dir;
            }
            _nextExamineHop = now + ExamineHop * (0.6f + 0.8f * Rand);
        }

        // ---------- how far the body would have to turn (LookTargetYaw, LookStrainTime) ----------
        float _targetYaw, _strainSince = -1f, _bodyTurn;
        void UpdateStrain(float now, Vector3 point)
        {
            Vector3 flat = Quaternion.Inverse(Facing) * (point - _head.position); flat.y = 0f;
            _targetYaw = flat.sqrMagnitude < 1e-6f ? 0f : Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
            if (Mathf.Abs(_targetYaw) <= HeadYaw + EyeEasyYaw) _strainSince = -1f;
            else if (_strainSince < 0f) _strainSince = now;
        }

        // ---------- the gaze: where the eyes are pointed ----------
        void UpdateGaze(float now, float dt, Vector3 desired, bool glances, Transform viewer, Transform faceOf)
        {
            var temper = TemperFor(Temperament);
            Vector3 viewerPos = viewer != null ? AimPoint(viewer) : _head.position + Facing * Vector3.forward * 2f;
            bool examining = _examineOn && !SpeechGazes;
            if (examining) { desired = _examineEyes; faceOf = null; }

            // A face: the eyes move between its eyes and its mouth, the head stays on its middle.
            _headAimSet = false;
            if (faceOf != null && FaceScan > 0f) { _headAim = desired; _headAimSet = true; desired = ScanFace(faceOf, desired, now, temper); }
            else _scanFace = null;

            // An occasional glance aside while looking at someone; half as often while looking them in the face
            // (characters looked away too often otherwise).
            if (!examining && glances)
            {
                if (now >= _nextGlance && now >= _glanceUntil)
                {
                    float yaw = (Rand * 2f - 1f) * temper.GlanceYaw, pitch = -temper.GlancePitchMin - Rand * temper.GlancePitchRange;
                    // Never into the corner of the eyes: with the eyes already off to one side (the head turned away from
                    // what they hold), the glance goes the other way, and one down stops at the eyes' easy reach
                    // (2026-11-12, the creator preview's expressive head held the eyes 10 degrees aside, and a glance
                    // on top pushed them to their 24 degree limit).
                    if (Mathf.Abs(_eyeAngles.x + yaw) > EyeEasyYaw && Mathf.Abs(_eyeAngles.x - yaw) < Mathf.Abs(_eyeAngles.x + yaw)) yaw = -yaw;
                    pitch = Mathf.Max(pitch, -Mathf.Max(temper.GlancePitchMin, EyeEasyDown + _eyeAngles.y));
                    _glance = _head.position + Quaternion.AngleAxis(yaw, Facing * Vector3.up) * Quaternion.AngleAxis(-pitch, Facing * Vector3.right) * (desired - _head.position);
                    _glanceUntil = now + temper.GlanceLength + Rand * temper.GlanceLengthRange;
                    _nextGlance = _glanceUntil + (temper.GlanceGap + Rand * temper.GlanceGapRange) * (faceOf != null ? 2f : 1f);
                }
                if (now < _glanceUntil) { desired = _glance; _headAimSet = false; }
            }
            else _nextGlance = Mathf.Max(_nextGlance, now + 3f);

            // The wink is for the viewer: the eyes come to them first and stay.
            float face = WinkFace(now);
            if (face > 0f) { desired = Vector3.Lerp(desired, viewerPos, face); _headAimSet = false; }

            // A target moving slowly is followed smoothly (pursuit); one that got away fast or far gets a jump (a
            // saccade) and a fixation held at least 0.12 s. Following a moving target only in small jumps read as a low
            // frame rate once the face filled the view. A move across a face is always a jump.
            Vector3 fromHead = desired - _head.position, fixDir = _fixation - _head.position;
            float off = Vector3.Angle(fromHead, fixDir);
            bool hop = _scanHopped && now - _fixationTime > 0.1f;
            if ((examining && face <= 0f) || Deterministic) { _fixation = desired; _fixationTime = now; } // examining, every move is a jump, never a glide
            else if (_fixation == Vector3.zero || hop || (off > 5f && now - _fixationTime > 0.12f))
            {
                if (off > LookShiftAngle) _lookShiftTime = now; // a new look (Character Idle's head poses wait for it to settle)
                if (off > 18f && now - _blinkStart > 1f && face <= 0f && AutoBlink && !Deterministic && Rand < 0.5f) _nextBlink = now; // gaze-evoked blink
                _fixation = desired; _fixationTime = now; _scanHopped = false;
            }
            else _fixation = _head.position + Vector3.RotateTowards(fixDir, fromHead, PursuitSpeed * Mathf.Deg2Rad * dt, 100f);
            if (Deterministic) _micro = Vector2.zero;
            else if (now >= _nextMicro)
            {
                _micro = new Vector2(Rand * 2f - 1f, Rand * 2f - 1f) * temper.Micro;
                _nextMicro = now + 0.5f + Rand * 1.1f;
            }
        }

        // ---------- looking someone in the face ----------
        // The eyes rest on one of the other's eyes, then the other one, now and then on the mouth or between the eyes,
        // as people do in a conversation (2026-11-05). The spots are spread a little wider than a real face up to
        // 2.5 m (Face Scan), or the moves would be too small to show; past that the spread shrinks with distance.
        Vector3 ScanFace(Transform face, Vector3 center, float now, Temper temper)
        {
            if (face != _scanFace) { _scanFace = face; _scanSpot = Rand < 0.5f ? 1 : 2; _nextScanHop = now + ScanDwell(temper); }
            else if (now >= _nextScanHop)
            {
                _scanSpot = NextScanSpot(temper);
                _nextScanHop = now + ScanDwell(temper) * (_scanSpot == 3 ? 0.7f : 1f);
                _scanHopped = true;
            }
            Vector3 to = center - EyeCenter;
            float d = to.magnitude;
            Vector3 right = Vector3.Cross(Vector3.up, to);
            if (_scanSpot == 0 || d < 0.1f || right.sqrMagnitude < 1e-6f) return center;
            right.Normalize();
            Vector3 up = Vector3.Cross(to, right).normalized;
            float spread = FaceScan * Mathf.Min(1f, 2.5f / d);
            if (_scanSpot == 3) return center - up * (d * Mathf.Tan(Mathf.Max(Mathf.Atan2(0.07f, d) * Mathf.Rad2Deg, spread * 1.6f) * Mathf.Deg2Rad));
            float side = Mathf.Max(Mathf.Atan2(0.032f, d) * Mathf.Rad2Deg, spread);
            return center + right * ((_scanSpot == 1 ? 1f : -1f) * d * Mathf.Tan(side * Mathf.Deg2Rad));
        }

        float ScanDwell(Temper t) => t.ScanMin + Rand * t.ScanRange;

        // From an eye: mostly the other eye, sometimes the mouth or between the eyes; from there, back to an eye.
        int NextScanSpot(Temper t)
        {
            if (_scanSpot != 1 && _scanSpot != 2) return Rand < 0.5f ? 1 : 2;
            float r = Rand;
            if (r < t.ScanMouth) return 3;
            return r < t.ScanMouth + 0.12f ? 0 : 3 - _scanSpot;
        }

        // Sideways angle out of the straight-ahead vertical plane. Against the full distance, not only the forward part:
        // for a point steeply below the forward part is tiny and the angle swung to the limit for small moves; for
        // points ahead it is the same within a few percent (2026-11-04).
        static float SideAngle(Vector3 d) => Mathf.Asin(Mathf.Clamp(d.x / Mathf.Max(d.magnitude, 1e-6f), -1f, 1f)) * Mathf.Rad2Deg;

        // Yaw and pitch of a world point seen from a bone, relative to the character's forward.
        Vector2 Angles(Vector3 from, Vector3 point)
        {
            Vector3 local = Quaternion.Inverse(Facing) * (point - from);
            float yaw = SideAngle(local);
            float pitch = Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude) * Mathf.Rad2Deg;
            return new Vector2(yaw, pitch);
        }

    }
}
