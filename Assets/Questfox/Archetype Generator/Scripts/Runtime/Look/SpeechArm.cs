using System;
using UnityEngine;

namespace QFS
{
    // One arm's bones, how its rig holds them in the T-pose, and the poses the hand tags give it.
    internal sealed class SpeechArm
    {
        internal const int Fingers = 5, Joints = 3;

        private struct Angles
        {
            internal Quaternion Upper, Lower, Hand;
            internal float Twist;
        }

        internal readonly SpeechBodyBone[] Bones = new SpeechBodyBone[4 + Fingers * Joints]; // shoulder, upper arm, forearm, hand, thumb to little
        internal Transform Twist;
        internal readonly bool Left;
        internal float Held { get; private set; }
        internal float TwistTurn { get; private set; }
        internal Vector3 HeartWrist, HeartPalm, HeartFingers; // on the chest, in the top spine bone's space
        internal Vector3 ChestWrist, ChestPalm, ChestFingers;
        internal Vector3 HipWrist, HipPalm, HipFingers;       // on the hip, in the hips' space
        internal Vector3 BackLine, BackUp, BackPalm;
        internal Transform Chest, Hips;

        private readonly Quaternion[] _rest = new Quaternion[4 + Fingers * Joints];
        private readonly Vector3[] _curl = new Vector3[Fingers * Joints];
        private Quaternion _upperFrame, _lowerFrame, _handFrame, _twistRest;
        private float _upperLength, _lowerLength;

        internal SpeechArm(bool left) => Left = left;

        internal bool IsBound => Bones[1].Bone != null && Bones[2].Bone != null && Bones[3].Bone != null;
        private float Side => Left ? -1f : 1f;
        private Transform Upper => Bones[1].Bone;
        private Transform Lower => Bones[2].Bone;
        private Transform Hand => Bones[3].Bone;

        // pose: a bone's place and rotation in the T-pose, in the character's own frame.
        internal void Bind(Animator animator, Func<HumanBodyBones, Matrix4x4?> pose)
        {
            Array.Clear(Bones, 0, Bones.Length);
            Twist = null;
            _male = IdleHands.IsMaleRig(animator.avatar);
            var ids = new[]
            {
                Left ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder, Left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm,
                Left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm, Left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand
            };
            var places = new Vector3[Bones.Length];
            for (int i = 0; i < Bones.Length; i++)
            {
                var id = i < 4 ? ids[i] : (Left ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal) + (i - 4);
                var matrix = pose(id);
                if (matrix == null) continue;
                Bones[i].Bone = animator.GetBoneTransform(id);
                _rest[i] = matrix.Value.rotation;
                places[i] = matrix.Value.GetPosition();
            }
            if (!IsBound) return;
            for (var t = Hand.parent; t != null && t != Lower; t = t.parent)
                if (t.name.IndexOf("twist", StringComparison.OrdinalIgnoreCase) >= 0) { Twist = t; _twistRest = t.localRotation; break; }
            Vector3 along = (places[2] - places[1]).normalized, fore = (places[3] - places[2]).normalized;
            // In the T-pose the elbow folds forward and the palm faces down.
            _upperFrame = Quaternion.Inverse(Quaternion.LookRotation(along, Vector3.forward));
            _lowerFrame = Quaternion.Inverse(Quaternion.LookRotation(fore, Vector3.forward));
            Vector3 middle = Bones[Finger(2, 0)].Bone != null ? (places[Finger(2, 0)] - places[3]).normalized : fore;
            _handFrame = Quaternion.Inverse(Quaternion.LookRotation(middle, Vector3.down));
            for (int finger = 0; finger < Fingers; finger++)
                for (int joint = 0; joint < Joints; joint++)
                {
                    int bone = Finger(finger, joint), end = joint < Joints - 1 ? bone + 1 : bone, start = joint < Joints - 1 ? bone : bone - 1;
                    if (Bones[start].Bone == null || Bones[end].Bone == null) continue;
                    Vector3 way = (places[end] - places[start]).normalized;
                    _curl[bone - 4] = Vector3.Cross(way, finger == 0 ? new Vector3(0f, -.35f, -1f) : Vector3.down).normalized;
                }
        }

        private static int Finger(int finger, int joint) => 4 + finger * Joints + joint;

        internal void Begin()
        {
            if (!IsBound) return;
            if (Twist != null) Twist.localRotation = _twistRest;
            for (int i = 0; i < Bones.Length; i++) Bones[i].Begin();
        }

        internal void Commit(float weight, float carry)
        {
            if (!IsBound) return;
            for (int i = 0; i < Bones.Length; i++) Bones[i].Commit(weight, carry);
            Held *= weight;
            TwistTurn *= weight;
        }

        internal void Carry() { if (IsBound) for (int i = 0; i < Bones.Length; i++) Bones[i].Carry(); }

        internal void Restore()
        {
            Held = TwistTurn = 0f;
            for (int i = 0; i < Bones.Length; i++) Bones[i].Restore();
            if (Twist != null && IsBound) Twist.localRotation = _twistRest;
        }

        // body: the character's frame, turned with the chest. The chest and the hips are where they will be this frame.
        internal void Pose(in SpeechHand hand, in SpeechStance stance, Quaternion body, Quaternion facing)
        {
            Held = TwistTurn = 0f;
            if (!IsBound) return;
            float held = hand.Held(0f);
            _upperLength = Vector3.Distance(Upper.position, Lower.position);
            _lowerLength = Vector3.Distance(Lower.position, Hand.position);
            RaiseShoulder(hand, stance.Shoulders, body);
            // The arm the poses leave to the animation hangs by its own weight, and swings with the body.
            if (stance.Swing != 0f || stance.Elbows != 0f || body != facing)
            {
                Quaternion upright = Quaternion.Slerp(Quaternion.identity, facing * Quaternion.Inverse(body), .55f);
                upright = Quaternion.AngleAxis(stance.Swing, body * Vector3.forward) * upright;
                Upper.rotation = upright * Upper.rotation;
                if (stance.Elbows != 0f) Lower.rotation = Quaternion.AngleAxis(-stance.Elbows, body * Vector3.right) * Lower.rotation;
            }
            if (held <= 0f) return;
            PoseArm(hand, body);
            PoseFingers(hand);
            Held = hand.Held(SpeechHand.HandDelay);
        }

        // The collar bone goes up with a shrug and with an arm that is raised past the shoulder.
        private void RaiseShoulder(in SpeechHand hand, float shrug, Quaternion body)
        {
            float raise = 0f, settle = 0f;
            for (int slot = 0; slot < SpeechHand.Slots; slot++)
            {
                var cue = hand[slot];
                float height = cue.Pose == SpeechHandPose.Rest ? -1f : SpeechHandShape.Of(cue.Pose).Upper.y;
                float reach = SpeechHand.Reach(cue, 0f);
                raise = Mathf.Lerp(raise, Mathf.Clamp01((height + .65f) / 1.4f), reach);
                // Let the collar settle as the elbows come in. Keep it relaxed
                // through the return, then ease back to the ordinary low hold.
                float drop = cue.Pose == SpeechHandPose.Ask ? 8f : 0f;
                if (cue.Pose == SpeechHandPose.Ask && cue.Emphasis != 0f)
                {
                    // A small, uneven shrug. Release the shoulder before the hand.
                    float lift = cue.Emphasis > 0f ? 16f : 1.5f;
                    float t = cue.Since / cue.Duration;
                    drop -= lift * Mathf.SmoothStep(0f, 1f, t) * Mathf.SmoothStep(1f, 0f, (t - 1f) / .86f);
                }
                if (cue.Pose == SpeechHandPose.Behind && slot > 0 && hand[slot - 1].Pose == SpeechHandPose.Ask)
                    drop = 19f * Mathf.SmoothStep(1f, 0f, (cue.Since - cue.Duration) / .64f);
                settle = Mathf.Lerp(settle, drop, reach);
            }
            float degrees = 13f * shrug + 20f * raise - settle;
            var shoulder = Bones[0].Bone;
            if (shoulder != null && degrees != 0f) shoulder.rotation = Quaternion.AngleAxis(Side * degrees, body * Vector3.forward) * shoulder.rotation;
        }

        private void PoseArm(in SpeechHand hand, Quaternion body)
        {
            Quaternion trunk = Upper.parent.rotation;
            var upper = Upper.localRotation;
            var lower = Lower.localRotation;
            var wrist = Hand.localRotation;
            float twist = 0f;
            for (int slot = 0; slot < SpeechHand.Slots; slot++)
            {
                var cue = hand[slot];
                float lead = SpeechHand.Reach(cue, 0f);
                if (lead <= 0f) continue;
                float follow = SpeechHand.Reach(cue, SpeechHand.ForearmDelay), last = SpeechHand.Reach(cue, SpeechHand.HandDelay);
                var goal = cue.Pose == SpeechHandPose.Rest
                    ? new Angles { Upper = Bones[1].Bone.localRotation, Lower = Bones[2].Bone.localRotation, Hand = Bones[3].Bone.localRotation }
                    : Solve(cue, hand, body, trunk);
                // Unroll the palm while the elbow still bends on the way back.
                if (slot > 0 && cue.Pose == SpeechHandPose.Behind && hand[slot - 1].Pose == SpeechHandPose.Ask &&
                    hand[slot - 1].Emphasis != 0f)
                    last = SpeechHand.Reach(cue, hand[slot - 1].Emphasis > 0f ? .055f : .025f);
                upper = Quaternion.Slerp(upper, goal.Upper, lead);
                // Sweep around the hip on the way out and back.
                if (slot > 0 && lead < 1f &&
                    (cue.Pose == SpeechHandPose.Swing && hand[slot - 1].Pose == SpeechHandPose.Behind ||
                     cue.Pose == SpeechHandPose.Behind && hand[slot - 1].Pose == SpeechHandPose.Swing))
                {
                    float arc = Mathf.Sin(lead * Mathf.PI);
                    var around = Quaternion.AngleAxis(Side * 14f * arc, Quaternion.Inverse(trunk) * (body * Vector3.forward));
                    upper = around * upper;
                }
                // Direct interpolation between a forward gesture and a low back hold
                // cuts across the pelvis. Lead the wrist round the side with the elbow.
                if (slot > 0 && lead < 1f && (cue.Pose == SpeechHandPose.Behind || hand[slot - 1].Pose == SpeechHandPose.Behind))
                {
                    bool returning = cue.Pose == SpeechHandPose.Behind;
                    var gesture = returning ? hand[slot - 1].Pose : cue.Pose;
                    float clearance = gesture switch
                    {
                        SpeechHandPose.Stop => 25f,
                        SpeechHandPose.Fist => 34f,
                        SpeechHandPose.Press => 17f,
                        SpeechHandPose.Ask => 22f,
                        SpeechHandPose.Open => 22f,
                        SpeechHandPose.Out => 14f,
                        _ => 0f
                    };
                    if (clearance > 0f)
                    {
                        // Peak near the hip, leaving room for the delayed forearm on release.
                        float travel = cue.Since / cue.Duration;
                        float t = returning ? 1f - travel : travel;
                        float arc = Mathf.SmoothStep(0f, 1f, t / .32f) * Mathf.SmoothStep(1f, 0f, (t - .32f) / .64f);
                        upper = Quaternion.AngleAxis(Side * clearance * arc, Quaternion.Inverse(trunk) * (body * Vector3.forward)) * upper;
                    }
                }
                lower = Quaternion.Slerp(lower, goal.Lower, follow);
                wrist = Quaternion.Slerp(wrist, goal.Hand, last);
                if (slot > 0 && lead < 1f &&
                    (cue.Pose == SpeechHandPose.Chest && hand[slot - 1].Pose == SpeechHandPose.Behind ||
                     cue.Pose == SpeechHandPose.Behind && hand[slot - 1].Pose == SpeechHandPose.Chest))
                {
                    float arc = Mathf.Sin(lead * Mathf.PI);
                    var axes = Quaternion.Inverse(trunk) * body;
                    float nearHip = cue.Pose == SpeechHandPose.Chest ? 1f - lead : lead;
                    // On the return the fingers still point across the body.
                    // Unfold them down and around the hip before drawing the elbow in.
                    float sweep = cue.Pose == SpeechHandPose.Behind
                        ? Mathf.SmoothStep(0f, 1f, (lead - .46f) / .32f) * Mathf.SmoothStep(0f, 1f, (1f - lead) / .15f)
                        : 0f;
                    float outTurn = (6f + 32f * nearHip) * arc + 9f * sweep;
                    upper = Quaternion.AngleAxis(Side * outTurn, axes * Vector3.forward)
                        * Quaternion.AngleAxis(-14f * arc, axes * Vector3.right) * upper;
                    if (sweep > 0f)
                    {
                        Vector3 axis = Quaternion.Inverse(upper * lower) * (axes * Vector3.forward);
                        wrist = Quaternion.AngleAxis(Side * 21f * sweep, axis) * wrist;
                    }
                }
                twist = Mathf.Lerp(twist, goal.Twist, last);
            }
            Upper.localRotation = upper;
            Lower.localRotation = lower;
            Hand.localRotation = wrist;
            TwistTurn = twist;
        }

        private Vector3 Way(Quaternion body, Vector3 direction) => body * new Vector3(direction.x * Side, direction.y, direction.z);

        private Angles Solve(in SpeechHandCue cue, in SpeechHand hand, Quaternion body, Quaternion trunk)
        {
            var pose = cue.Pose;
            var shape = SpeechHandShape.Of(pose);
            Vector3 u = Way(body, shape.Upper), v = Way(body, shape.Fore), fingers = Way(body, shape.Fingers), palm = Way(body, shape.Palm);
            bool touches = pose == SpeechHandPose.Heart && Chest != null && HeartPalm != Vector3.zero || pose == SpeechHandPose.Hip && Hips != null && HipPalm != Vector3.zero;
            if (pose == SpeechHandPose.Behind && Hips != null && BackPalm != Vector3.zero)
            {
                // Let the arm hang nearly to its full length. The wrist can
                // slide up or down as its shoulder sways, with a soft elbow.
                Vector3 up = Hips.rotation * BackUp;
                Vector3 offset = Vector3.ProjectOnPlane(Hips.TransformPoint(BackLine) - Upper.position, up);
                float span = (_upperLength + _lowerLength) * (.964f + .008f * hand.Drift + .004f * hand.Bob);
                float drop = Mathf.Sqrt(Mathf.Max(0f, span * span - offset.sqrMagnitude));
                Vector3 target = Upper.position + offset - drop * up;
                Reach(target, Way(body, new Vector3(.62f, 0f, -.88f)), out u, out v);
                fingers = Vector3.Lerp(v, -up, .52f);
                palm = Hips.rotation * BackPalm;
            }
            else if (pose == SpeechHandPose.Press)
            {
                // Both wrists travel mostly down. Size the reach from the arm itself,
                // leaving a bend at the elbow even at the bottom of the beat.
                float push = hand.Press;
                float span = _upperLength + _lowerLength;
                Vector3 offset = new Vector3(.335f + .022f * push, -.73f - .118f * push, .29f - .025f * push);
                Reach(Upper.position + Way(body, offset) * span, Way(body, new Vector3(.32f, -.12f, -1f)), out u, out v);
                fingers = Way(body, new Vector3(.74f, -.12f + .11f * push, .67f));
            }
            else if (pose == SpeechHandPose.Swing)
            {
                float sweep = Side * hand.Swing;
                Vector3 axis = body * Vector3.right;
                // As the elbow folds, the hand comes forward and inward.
                // Keep the wrist loose and let the other arm drift back.
                float fold = Mathf.SmoothStep(0f, 1f, (sweep + .3f) / 1.3f);
                Vector3 ahead = body * Vector3.forward;
                u = Quaternion.AngleAxis(-Side * 10f * fold, ahead) * Quaternion.AngleAxis(-13f * sweep, axis) * u;
                v = Quaternion.AngleAxis(-Side * 30f * fold, ahead) * Quaternion.AngleAxis(-23f * sweep, axis) * v;
                fingers = Quaternion.AngleAxis(-Side * 26f * fold, ahead) * Quaternion.AngleAxis(-18f * sweep, axis) * fingers;
            }
            else if (pose == SpeechHandPose.Chest && Chest != null && ChestPalm != Vector3.zero)
            {
                fingers = Chest.rotation * ChestFingers;
                palm = Chest.rotation * ChestPalm;
                Reach(Chest.TransformPoint(ChestWrist), Way(body, new Vector3(.29f, -1f, .14f)), out u, out v);
            }
            else if (touches)
            {
                bool heart = pose == SpeechHandPose.Heart;
                var on = heart ? Chest : Hips;
                Vector3 goal = on.TransformPoint(heart ? HeartWrist : HipWrist);
                fingers = on.rotation * (heart ? HeartFingers : HipFingers);
                palm = on.rotation * (heart ? HeartPalm : HipPalm);
                Reach(goal, Way(body, heart ? new Vector3(.75f, -.75f, -.05f) : new Vector3(.75f, -.05f, -.7f)), out u, out v);
            }
            else
            {
                if (pose == SpeechHandPose.Ask && cue.Emphasis != 0f)
                {
                    // Leave the supporting hand lower and turn it partly inwards.
                    bool lead = cue.Emphasis > 0f;
                    v = Way(body, lead ? new Vector3(.35f, -.16f, .92f) : new Vector3(.4f, -.40f, .84f));
                    fingers = Way(body, lead ? new Vector3(.55f, .015f, .83f) : new Vector3(.44f, -.23f, .87f));
                    palm = Quaternion.AngleAxis(Side * (lead ? 6f : 34f), fingers.normalized) * palm;
                }
                // Breath, beat and a slow drift keep a held arm alive.
                float lift = 1.8f * hand.Bob + .9f * hand.Drift;
                Vector3 across = body * Vector3.right, ahead = body * Vector3.forward;
                var alive = Quaternion.AngleAxis(-lift, across) * Quaternion.AngleAxis(Side * (1.1f * hand.Bob - .8f * hand.Drift), ahead);
                u = alive * u;
                alive = Quaternion.AngleAxis(-1.6f * lift, across) * alive;
                if (pose == SpeechHandPose.Wave) alive = Quaternion.AngleAxis(-Side * 15f * hand.Wave, ahead) * alive;
                v = alive * v;
                alive = Quaternion.AngleAxis(-1.4f * hand.Bob, across) * alive;
                fingers = alive * fingers;
                palm = alive * palm;
            }
            Vector3 hinge = Vector3.Cross(u, v);
            if (hinge.sqrMagnitude < 1e-4f) hinge = Vector3.Cross(u, body * Vector3.forward);
            var upperTurn = Quaternion.LookRotation(u, Vector3.Cross(hinge, u)) * _upperFrame;
            var lowerTurn = Quaternion.LookRotation(v, Vector3.Cross(hinge, v)) * _lowerFrame;
            var handTurn = Quaternion.LookRotation(fingers, palm) * _handFrame;
            Quaternion upper = upperTurn * _rest[1], lower = lowerTurn * _rest[2], wrist = handTurn * _rest[3];
            Quaternion between = Twist != null ? Quaternion.Inverse(Lower.rotation) * Hand.parent.rotation : Quaternion.identity;
            // The palm's turn around the forearm, shared with the twist bone so the skin turns in two steps.
            Quaternion relative = handTurn * Quaternion.Inverse(lowerTurn);
            Vector3 imaginary = new Vector3(relative.x, relative.y, relative.z);
            float twist = Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(Vector3.Dot(imaginary, v.normalized), relative.w) * Mathf.Rad2Deg);
            return new Angles
            {
                Upper = Quaternion.Inverse(trunk) * upper, Lower = Quaternion.Inverse(upper) * lower,
                Hand = Quaternion.Inverse(lower * between) * wrist, Twist = twist
            };
        }

        // The upper arm and forearm directions that put the wrist on a point, the elbow toward pole.
        private void Reach(Vector3 goal, Vector3 pole, out Vector3 upper, out Vector3 fore)
        {
            Vector3 from = Upper.position, way = goal - from;
            float a = _upperLength, b = _lowerLength, d = Mathf.Clamp(way.magnitude, Mathf.Abs(a - b) * 1.05f + .001f, (a + b) * .995f);
            way.Normalize();
            float along = (d * d + a * a - b * b) / (2f * d);
            Vector3 out_ = Vector3.ProjectOnPlane(pole, way).normalized;
            Vector3 elbow = from + way * along + out_ * Mathf.Sqrt(Mathf.Max(0f, a * a - along * along));
            upper = (elbow - from).normalized;
            fore = (from + way * d - elbow).normalized;
        }

        // A reach gathers the fingers, then opens from index to little. A hand
        // on the chest settles instead. Keep deliberate signals like a point exact.
        internal static IdleTuning.HandOffsets Expression(in SpeechHandCue cue, float beat, float drift)
        {
            float t = Mathf.Clamp01((cue.Since - .07f) / cue.Duration);
            float gather = Mathf.Sin(Mathf.PI * t);
            gather *= gather;
            float pulse = Mathf.Clamp(beat, -1f, 1f) + .55f * drift;
            switch (cue.Pose)
            {
                case SpeechHandPose.Gather:
                    return new IdleTuning.HandOffsets(0, 27 + 6 * pulse, 24, 45, 18 + 5 * pulse, -12, -9, 2, 4, 0);
                case SpeechHandPose.Chest:
                case SpeechHandPose.Heart:
                case SpeechHandPose.Hip:
                    return new IdleTuning.HandOffsets(0, 12 * gather, 6 * gather, 42, 8 * gather, -4, -4, -1, 0, 3);
                case SpeechHandPose.Ask when cue.Emphasis < 0f:
                    return new IdleTuning.HandOffsets(0, 15 + 10 * gather, 18, 38, 12, -6, -6, 1, 2, 0);
                case SpeechHandPose.Ask:
                case SpeechHandPose.Open:
                case SpeechHandPose.Out:
                case SpeechHandPose.Up:
                case SpeechHandPose.Float:
                case SpeechHandPose.Shrug:
                    float fold = 35 * gather - 6 * pulse;
                    return new IdleTuning.HandOffsets(0, fold, 10 + 11 * gather - 4 * pulse,
                        32 + 28 * gather - 12 * pulse, 7 + .55f * fold, 12 - 23 * gather + 5 * pulse,
                        -3, 1, 3, 2);
                default: return default;
            }
        }

        // Reuse the idle's muscle offsets and male/female finger spacing. Start
        // from the hand shape every sample so a pause or seek cannot add curl.
        private bool _male;
        private readonly float[][] _fingers = { new float[4], new float[4], new float[4], new float[4] };
        private readonly float[] _thumb = new float[3];

        private void PoseFingers(in SpeechHand hand)
        {
            for (int slot = 0; slot < SpeechHand.Slots; slot++)
            {
                var cue = hand[slot];
                if (cue.Duration <= 0f) continue;
                var shape = SpeechHandShape.Of(cue.Pose);
                for (int f = 0; f < 4; f++)
                {
                    float curl = -shape.Curl(f) / 80f;
                    _fingers[f][0] = .8f * curl;
                    _fingers[f][1] = 1.15f * curl;
                    _fingers[f][2] = .7f * curl;
                    _fingers[f][3] = 0f;
                }
                _thumb[0] = _thumb[1] = _thumb[2] = 0f;
                IdleHandMotion.ShapeForBake(_fingers, _thumb, Expression(cue, hand.Bob, hand.Drift), _male);
                for (int finger = 0; finger < Fingers; finger++)
                {
                    float delay = SpeechHand.FingerDelay + .035f * Mathf.Max(0, finger - 1);
                    float reach = SpeechHand.Reach(cue, delay);
                    if (reach <= 0f) continue;
                    for (int joint = 0; joint < Joints; joint++)
                    {
                        int bone = Finger(finger, joint);
                        var part = Bones[bone].Bone;
                        if (part == null) break;
                        Quaternion target = Bones[bone].Animated;
                        if (cue.Pose != SpeechHandPose.Rest)
                        {
                            float curl = finger > 0 ? -80f * _fingers[finger - 1][joint]
                                : joint == 0 ? .5f * shape.Thumb : shape.Thumb - 38f * _thumb[joint - 1];
                            var turn = Quaternion.AngleAxis(curl, _curl[bone - 4]);
                            if (joint == 0)
                            {
                                float fan = finger == 0 ? 32f * _thumb[2]
                                    : shape.Spread * (finger - 2.4f) * (1f + .8f * _fingers[finger - 1][3]);
                                turn = Quaternion.AngleAxis(Side * fan, Vector3.up) * turn;
                            }
                            var parentRest = joint == 0 ? _rest[3] : _rest[bone - 1];
                            target = Quaternion.Inverse(parentRest) * turn * _rest[bone];
                        }
                        part.localRotation = Quaternion.Slerp(part.localRotation, target, reach);
                    }
                }
            }
        }

        // Half the palm's turn on the twist bone; the hand itself stays as it is.
        internal static void TurnTwist(Transform lower, Transform twist, Transform hand, float degrees)
        {
            if (twist == null || Mathf.Abs(degrees) < .01f) return;
            Vector3 axis = hand.position - lower.position;
            if (axis.sqrMagnitude < 1e-8f) return;
            var own = hand.rotation;
            twist.rotation = Quaternion.AngleAxis(degrees * IdleHands.TwistShare, axis.normalized) * twist.rotation;
            hand.rotation = own;
        }

        internal void TurnTwist() => TurnTwist(Lower, Twist, Hand, TwistTurn);
    }
}
