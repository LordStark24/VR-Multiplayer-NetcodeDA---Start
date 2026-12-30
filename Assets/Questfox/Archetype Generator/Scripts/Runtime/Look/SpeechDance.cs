using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    // Plays the body directions of a line on the character's skeleton, on top of whatever the animation did this frame:
    // hips, spine, legs, arms and fingers. The feet stay where the animation has them unless a direction moves them.
    // It keeps no motion of its own, so the same moment of a line always gives the same pose.
    internal sealed class SpeechDance
    {
        private const float CarrySeconds = .55f;

        private sealed class Leg
        {
            internal readonly SpeechBodyBone[] Bones = new SpeechBodyBone[4]; // thigh, shin, foot, toes
            internal Transform Thigh => Bones[0].Bone;
            internal Transform Shin => Bones[1].Bone;
            internal Transform Foot => Bones[2].Bone;
            internal Transform Toes => Bones[3].Bone;
            internal Vector3 Ankle, Ball, Knee, Goal, ThighFront, ShinFront;
            internal Vector3 Plant;
            internal Vector3 ThighAxis, ShinAxis; // where the kneecap points, in the bones' own frames
            internal Quaternion Sole, ToeTurn, Step, Tilt;
            internal float Length;
            internal bool IsBound => Thigh != null && Shin != null && Foot != null;
        }

        private readonly Leg[] _legs;
        internal SpeechDance() => _legs = new[] { _leftLeg, _rightLeg };

        private readonly SpeechBodyBone[] _spine = new SpeechBodyBone[4]; // hips, spine, chest, upper chest
        private readonly Quaternion[] _spineTurn = new Quaternion[4];
        private readonly Leg _leftLeg = new Leg(), _rightLeg = new Leg();
        private readonly SpeechArm _left = new SpeechArm(true), _right = new SpeechArm(false);
        private Animator _animator;
        private Transform _top;
        private IdleHands _hands;
        private Vector3 _hipsAnimated, _hipsWritten, _hipsCarried;
        private bool _ownsHips, _posed, _measured;
        private SpeechBodyCues _cues;
        private float _carry;

        // How far the top of the spine is turned from the animation, for the head on top of it.
        internal Quaternion Turn { get; private set; } = Quaternion.identity;
        internal bool Moves { get; private set; }

        internal void Bind(Animator animator, Quaternion facingOffset)
        {
            Release();
            _animator = null;
            _measured = false;
            if (animator == null || !animator.isHuman) return;
            var rest = RestPose(animator, facingOffset);
            if (rest == null) return;
            var ids = new[] { HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest };
            _top = null;
            for (int i = 0; i < ids.Length; i++)
            {
                _spine[i] = new SpeechBodyBone { Bone = animator.GetBoneTransform(ids[i]) };
                if (_spine[i].Bone != null) _top = _spine[i].Bone;
            }
            Bind(_leftLeg, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes);
            Bind(_rightLeg, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes);
            if (_spine[0].Bone == null || !_leftLeg.IsBound || !_rightLeg.IsBound) return;
            _left.Bind(animator, rest);
            _right.Bind(animator, rest);
            _left.Chest = _right.Chest = _top;
            _left.Hips = _right.Hips = _spine[0].Bone;
            _animator = animator;

            void Bind(Leg leg, HumanBodyBones a, HumanBodyBones b, HumanBodyBones c, HumanBodyBones d)
            {
                var parts = new[] { a, b, c, d };
                for (int i = 0; i < parts.Length; i++) leg.Bones[i] = new SpeechBodyBone { Bone = animator.GetBoneTransform(parts[i]) };
                if (leg.Foot != null) leg.Plant = animator.transform.InverseTransformPoint(leg.Foot.position);
                leg.ThighAxis = Front(a);
                leg.ShinAxis = Front(b);

                Vector3 Front(HumanBodyBones id) => rest(id) is Matrix4x4 pose ? pose.inverse.MultiplyVector(Vector3.forward).normalized : Vector3.forward;
            }
        }

        // Each human bone as the rig's Avatar holds it in the T-pose, in the character's own frame (z ahead).
        private static Func<HumanBodyBones, Matrix4x4?> RestPose(Animator animator, Quaternion facingOffset)
        {
            var skeleton = animator.avatar != null ? animator.avatar.humanDescription.skeleton : null;
            if (skeleton == null || skeleton.Length == 0) return null;
            var named = new Dictionary<string, SkeletonBone>(skeleton.Length);
            foreach (var bone in skeleton) if (!string.IsNullOrEmpty(bone.name)) named[bone.name] = bone;
            var turn = Matrix4x4.Rotate(Quaternion.Inverse(facingOffset));
            Matrix4x4 Of(Transform t)
            {
                if (t == null || t == animator.transform) return turn;
                var local = named.TryGetValue(t.name, out var b) ? Matrix4x4.TRS(b.position, b.rotation, b.scale) : Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale);
                return Of(t.parent) * local;
            }
            return id =>
            {
                var bone = animator.GetBoneTransform(id);
                return bone != null && named.ContainsKey(bone.name) ? Of(bone) : (Matrix4x4?)null;
            };
        }

        // The clothes or the body changed: the hand finds the chest and the hip again when it next goes there.
        internal void Reshape() => _measured = false;

        internal void Apply(SpeechBodyCues cues, float time, Quaternion facing, float weight, float dt, bool preview, IReadOnlyList<SkinnedMeshRenderer> renderers)
        {
            if (_animator == null) { Moves = false; return; }
            if (cues != _cues)
            {
                // The next line, or none, takes over from where this one left the body.
                if (_posed && !preview) { Carry(); _carry = 1f; }
                _cues = cues;
            }
            RestoreBones();
            if (preview) _carry = 0f;
            else if (_carry > 0f) _carry = Mathf.Max(0f, _carry - dt / CarrySeconds);
            if (cues == null && _carry <= 0f || weight <= 0f) { _posed = Moves = false; return; }

            Begin();
            var before = _top.rotation;
            float carry = _carry * _carry * (3f - 2f * _carry);
            var stance = cues != null ? cues.Stance(time) : new SpeechStance();
            var left = cues != null ? cues.Hand(time, true) : new SpeechHand();
            var right = cues != null ? cues.Hand(time, false) : new SpeechHand();
            if (!_measured && (left.Held(0f) > 0f || right.Held(0f) > 0f)) Measure(facing, renderers);
            PoseTrunk(stance, facing, out var body);
            PoseLeg(_leftLeg, stance.LeftFoot, facing, stance.Glide);
            PoseLeg(_rightLeg, stance.RightFoot, facing, stance.Glide);
            _left.Pose(left, stance, body, facing);
            _right.Pose(right, stance, body, facing);
            Commit(weight, carry);
            Turn = _top.rotation * Quaternion.Inverse(before);
            Moves = _posed = true;
        }

        private void Begin()
        {
            var hips = _spine[0].Bone;
            _hipsAnimated = hips.localPosition;
            for (int i = 0; i < _spine.Length; i++) _spine[i].Begin();
            foreach (var leg in _legs) for (int i = 0; i < leg.Bones.Length; i++) leg.Bones[i].Begin();
            if (_hands == null) _animator.TryGetComponent(out _hands);
            _left.Begin();
            _right.Begin();
        }

        private void Commit(float weight, float carry)
        {
            var hips = _spine[0].Bone;
            var place = hips.localPosition;
            if (weight < 1f) place = Vector3.Lerp(_hipsAnimated, place, weight);
            if (carry > 0f) place = Vector3.Lerp(place, _hipsCarried, carry);
            hips.localPosition = place;
            _hipsWritten = hips.localPosition;
            _ownsHips = true;
            for (int i = 0; i < _spine.Length; i++) _spine[i].Commit(weight, carry);
            foreach (var leg in _legs) for (int i = 0; i < leg.Bones.Length; i++) leg.Bones[i].Commit(weight, carry);
            _left.Commit(weight, carry);
            _right.Commit(weight, carry);
            // The idle's own hand twist runs later in the frame; it leaves the arms that are held here alone.
            if (_hands != null && _hands.isActiveAndEnabled)
            {
                _hands.Yield(true, _left.Held, _left.TwistTurn);
                _hands.Yield(false, _right.Held, _right.TwistTurn);
            }
            else
            {
                _left.TurnTwist();
                _right.TurnTwist();
            }
        }

        private void Carry()
        {
            _hipsCarried = _ownsHips ? _hipsWritten : _spine[0].Bone.localPosition;
            for (int i = 0; i < _spine.Length; i++) _spine[i].Carry();
            foreach (var leg in _legs) for (int i = 0; i < leg.Bones.Length; i++) leg.Bones[i].Carry();
            _left.Carry();
            _right.Carry();
        }

        internal void Release()
        {
            RestoreBones();
            _cues = null;
            _carry = 0f;
            _posed = Moves = false;
        }

        private void RestoreBones()
        {
            Turn = Quaternion.identity;
            if (_ownsHips && _spine[0].Bone != null && _spine[0].Bone.localPosition == _hipsWritten) _spine[0].Bone.localPosition = _hipsAnimated;
            _ownsHips = false;
            for (int i = 0; i < _spine.Length; i++) _spine[i].Restore();
            foreach (var leg in _legs) for (int i = 0; i < leg.Bones.Length; i++) leg.Bones[i].Restore();
            if (!_posed) return;
            _left.Restore();
            _right.Restore();
        }

        // ---------- hips, spine and legs ----------
        private void PoseTrunk(in SpeechStance stance, Quaternion facing, out Quaternion body)
        {
            var hips = _spine[0].Bone;
            float plant = Mathf.Max(stance.Glide, stance.Plant);
            foreach (var leg in _legs)
            {
                leg.Ankle = leg.Foot.position;
                leg.Sole = leg.Foot.rotation;
                leg.Knee = leg.Shin.position;
                leg.ThighFront = leg.Thigh.rotation * leg.ThighAxis;
                leg.ShinFront = leg.Shin.rotation * leg.ShinAxis;
                leg.Ball = leg.Toes != null ? leg.Toes.position : leg.Ankle + facing * new Vector3(0f, -.05f, .1f);
                leg.ToeTurn = leg.Toes != null ? leg.Toes.rotation : Quaternion.identity;
                if (plant > 0f)
                {
                    // Cancel small horizontal drift in a standing idle without
                    // taking over a different stance or the character root.
                    Vector3 correction = Vector3.ProjectOnPlane(_animator.transform.TransformPoint(leg.Plant) - leg.Ankle, Vector3.up);
                    float pin = plant * (1f - Mathf.SmoothStep(0f, 1f, (correction.magnitude - .025f) / .04f));
                    leg.Ankle += correction * pin;
                    leg.Ball += correction * pin;
                }
                leg.Length = Vector3.Distance(leg.Thigh.position, leg.Knee) + Vector3.Distance(leg.Knee, leg.Ankle);
            }
            float scale = _leftLeg.Length / SpeechStance.Leg;
            int parts = 0;
            for (int i = 1; i < _spine.Length; i++) if (_spine[i].Bone != null) parts++;
            for (int i = 0; i < _spine.Length; i++) if (_spine[i].Bone != null) _spineTurn[i] = _spine[i].Bone.rotation;
            if (plant > 0f)
            {
                // Start between the feet, even if the idle already has
                // the hips over one leg.
                Vector3 across = facing * Vector3.right;
                Vector3 middle = (_leftLeg.Ankle + _rightLeg.Ankle) * .5f;
                float center = Mathf.Max(stance.Glide, .55f * stance.Plant);
                hips.position += across * (center * Vector3.Dot(middle - hips.position, across));
                hips.position -= Vector3.up * (.006f * scale * stance.Glide);
            }
            hips.position += facing * (stance.Hips * scale);
            hips.rotation = World(stance.HipsTurn, facing) * _spineTurn[0];
            int part = 0;
            for (int i = 1; i < _spine.Length; i++)
            {
                if (_spine[i].Bone == null) continue;
                Vector3 share = Vector3.Lerp(stance.HipsTurn, stance.Torso, ++part / (float)parts);
                _spine[i].Bone.rotation = World(share, facing) * _spineTurn[i];
            }
            body = World(stance.Torso, facing) * facing;
            Step(_leftLeg, stance.LeftFoot, facing, scale);
            Step(_rightLeg, stance.RightFoot, facing, scale);
            // Never past a leg's reach: the hips come down into a wide step instead.
            for (int pass = 0; pass < 2; pass++)
                foreach (var leg in _legs)
                {
                    Vector3 d = leg.Thigh.position - leg.Goal;
                    float limit = leg.Length * .996f, flat = d.x * d.x + d.z * d.z;
                    float over = d.y - Mathf.Sqrt(Mathf.Max(0f, limit * limit - flat));
                    if (over > 0f) hips.position -= Vector3.up * over;
                }
        }

        private static Quaternion World(Vector3 degrees, Quaternion facing)
            => facing * Quaternion.Euler(0f, degrees.y, 0f) * Quaternion.Euler(degrees.x, 0f, degrees.z) * Quaternion.Inverse(facing);

        // Where the ankle goes: turned and lifted around the ball of the foot, or tipped back on the heel for a tap.
        private static void Step(Leg leg, in SpeechFoot foot, Quaternion facing, float scale)
        {
            leg.Step = Quaternion.AngleAxis(foot.Yaw, Vector3.up);
            Vector3 toe = leg.Ball - leg.Ankle;
            toe.y = 0f;
            if (toe.sqrMagnitude < 1e-6f) toe = facing * Vector3.forward;
            Vector3 across = Vector3.Cross(Vector3.up, toe.normalized);
            leg.Tilt = Quaternion.AngleAxis(foot.Heel, across);
            Vector3 ankle = leg.Ball + leg.Tilt * (leg.Ankle - leg.Ball);
            if (foot.Toe != 0f)
            {
                var back = Quaternion.AngleAxis(-foot.Toe, across);
                Vector3 heel = leg.Ankle - toe.normalized * (.035f * scale) + Vector3.up * (leg.Ball.y - leg.Ankle.y);
                ankle = heel + back * (ankle - heel);
                leg.Tilt = back * leg.Tilt;
            }
            leg.Goal = leg.Ankle + leg.Step * (ankle - leg.Ankle) + facing * (foot.Offset * scale);
        }

        private static void PoseLeg(Leg leg, in SpeechFoot foot, Quaternion facing, float glide)
        {
            Vector3 hip = leg.Thigh.position, way = leg.Goal - hip;
            Vector3 knee = leg.Shin.position;
            float a = Vector3.Distance(hip, knee), b = Vector3.Distance(knee, leg.Foot.position);
            Vector3 middle = Vector3.ProjectOnPlane(leg.Knee - leg.Ankle, (hip - leg.Ankle).normalized);
            float d = Mathf.Clamp(way.magnitude, Mathf.Abs(a - b) + .001f, (a + b) * .9995f);
            way.Normalize();
            float along = (d * d + a * a - b * b) / (2f * d), height = Mathf.Sqrt(Mathf.Max(0f, a * a - along * along));
            // The further it bends beyond the idle, the more the knee goes where the kneecap points.
            var turn = Quaternion.AngleAxis(foot.Yaw, Vector3.up);
            Vector3 pole = turn * (middle + leg.ThighFront * (.03f + 2f * Mathf.Max(0f, height - middle.magnitude)));
            if (glide > 0f)
            {
                Vector3 front = Vector3.ProjectOnPlane(leg.Ball - leg.Ankle, Vector3.up);
                if (front.sqrMagnitude > 1e-6f)
                    pole = Vector3.Lerp(pole.normalized, turn * Vector3.Lerp(facing * Vector3.forward, front.normalized, .62f), glide);
            }
            Vector3 bend = Vector3.ProjectOnPlane(pole, way).normalized;
            Vector3 goal = hip + way * along + bend * height;
            Turn(leg.Thigh, knee - hip, leg.Thigh.rotation * leg.ThighAxis, goal - hip, turn * leg.ThighFront);
            Turn(leg.Shin, leg.Foot.position - leg.Shin.position, leg.Shin.rotation * leg.ShinAxis, leg.Goal - leg.Shin.position, turn * leg.ShinFront);
            leg.Foot.rotation = leg.Step * leg.Tilt * leg.Sole;
            if (leg.Toes != null) leg.Toes.rotation = leg.Step * (foot.Toe != 0f ? leg.Tilt : Quaternion.identity) * leg.ToeTurn;

            static void Turn(Transform bone, Vector3 from, Vector3 fromUp, Vector3 to, Vector3 toUp)
                => bone.rotation = Quaternion.LookRotation(to, toUp) * Quaternion.Inverse(Quaternion.LookRotation(from, fromUp)) * bone.rotation;
        }

        // ---------- where the hands touch ----------
        // Reads the drawn character once: how far out the clothed chest and hips are, for a hand to lie on them.
        private void Measure(Quaternion facing, IReadOnlyList<SkinnedMeshRenderer> renderers)
        {
            _measured = true;
            var hips = _spine[0].Bone;
            var points = Trunk(renderers);
            float width = Vector3.Distance(_left.Bones[1].Bone.position, _right.Bones[1].Bone.position);
            Vector3 shoulders = (_left.Bones[1].Bone.position + _right.Bones[1].Bone.position) * .5f;
            Quaternion inverse = Quaternion.Inverse(facing);
            float unit = _leftLeg.Thigh != null ? (Vector3.Distance(_leftLeg.Thigh.position, _leftLeg.Shin.position) + Vector3.Distance(_leftLeg.Shin.position, _leftLeg.Foot.position)) / SpeechStance.Leg : 1f;
            var chest = new List<Vector3>(points.Count);
            foreach (var p in points) chest.Add(inverse * (p - shoulders));

            // Each hand hangs separately behind its own hip. Work in the pelvis
            // frame so that a turn carries the hands as well as the feet.
            Vector3 center = inverse * (hips.position - shoulders);
            Quaternion local = Quaternion.Inverse(hips.rotation) * facing;
            foreach (var arm in new[] { _left, _right })
            {
                if (!arm.IsBound) continue;
                float side = arm.Left ? -1f : 1f;
                float thick = .020f * unit;
                var back = center + new Vector3(side * .081f, 0f, -.134f) * unit;
                arm.BackLine = hips.InverseTransformPoint(shoulders + facing * back);
                arm.BackUp = local * Vector3.up;
                arm.BackPalm = local * new Vector3(-side, 0f, -.68f).normalized;
                // The heel of the hand by the breastbone on its own side, the fingers up toward the other collar bone.
                Vector3 wrist = new Vector3(side * .075f, -.125f, 0f) * unit, tips = new Vector3(-side * .075f, -.050f, 0f) * unit;
                float Front(Vector2 at, float radius)
                {
                    float best = float.NegativeInfinity;
                    foreach (var p in chest) if ((new Vector2(p.x, p.y) - at).sqrMagnitude < radius * radius && p.z > best) best = p.z;
                    return best > -.5f ? best : .11f * unit;
                }
                float near = Front(wrist, .032f * unit), palmAt = Front(Vector3.Lerp(wrist, tips, .45f), .032f * unit), far = Front(tips, .03f * unit);
                wrist.z = near;
                tips.z = far;
                float lift = Mathf.Max(0f, palmAt - Mathf.Lerp(near, far, .45f));
                Vector3 way = (tips - wrist).normalized, face = -Vector3.Cross(way, new Vector3(0f, 1f, 0f)) * side;
                face = Vector3.ProjectOnPlane(new Vector3(0f, 0f, -1f), way).normalized;
                wrist += -face * (thick + lift) + new Vector3(0f, 0f, .006f * unit);
                arm.HeartWrist = _top.InverseTransformPoint(shoulders + facing * wrist);
                arm.HeartFingers = Quaternion.Inverse(_top.rotation) * (facing * way);
                arm.HeartPalm = Quaternion.Inverse(_top.rotation) * (facing * face);

                // Overlap two hands high on the chest. Sample the garment along
                // the palm and knuckles, then leave room for the lower hand.
                Vector3 heel = new Vector3(side * .094f, arm.Left ? -.110f : -.085f, 0f) * unit;
                Vector3 aim = new Vector3(-side * .065f, arm.Left ? -.033f : -.008f, 0f) * unit;
                heel.z = Front(heel, .025f * unit);
                aim.z = Front(aim, .025f * unit);
                float mid = Front((heel + aim) * .5f, .025f * unit);
                float clearance = Mathf.Max(0f, mid - (heel.z + aim.z) * .5f);
                Vector3 along = (aim - heel).normalized;
                Vector3 inward = Vector3.ProjectOnPlane(Vector3.back, along).normalized;
                heel -= inward * (clearance + (arm.Left ? .021f : .059f) * unit);
                arm.ChestWrist = _top.InverseTransformPoint(shoulders + facing * heel);
                arm.ChestFingers = Quaternion.Inverse(_top.rotation) * (facing * along);
                arm.ChestPalm = Quaternion.Inverse(_top.rotation) * (facing * inward);

                // The hand on the hip bone, a little above the joint.
                Vector3 joint = inverse * ((arm.Left ? _leftLeg : _rightLeg).Thigh.position - shoulders);
                float height = joint.y + .10f * unit, widest = 0f;
                foreach (var p in chest)
                    if (Mathf.Abs(p.y - height) < .035f * unit && Mathf.Abs(p.z - joint.z) < .06f * unit && p.x * side > widest) widest = p.x * side;
                if (widest <= 0f) widest = Mathf.Abs(joint.x) + .08f * unit;
                widest = Mathf.Min(widest, Mathf.Max(width * .75f, Mathf.Abs(joint.x) + .14f * unit));
                Vector3 hold = new Vector3(side * (widest + thick * .8f), height, joint.z - .045f * unit);
                arm.HipWrist = hips.InverseTransformPoint(shoulders + facing * hold);
                Vector3 forward = new Vector3(-side * .30f, -.42f, .86f).normalized;
                arm.HipFingers = Quaternion.Inverse(hips.rotation) * (facing * forward);
                arm.HipPalm = Quaternion.Inverse(hips.rotation) * (facing * Vector3.ProjectOnPlane(new Vector3(-side, 0f, 0f), forward).normalized);
            }
        }

        // The drawn vertices of the trunk, clothes included, without the arms, the head and the hair.
        private List<Vector3> Trunk(IReadOnlyList<SkinnedMeshRenderer> renderers)
        {
            var points = new List<Vector3>();
            var skip = new HashSet<Transform>();
            foreach (var root in new[] { _left.Bones[0].Bone, _right.Bones[0].Bone, _left.Bones[1].Bone, _right.Bones[1].Bone, _animator.GetBoneTransform(HumanBodyBones.Neck),
                         _animator.GetBoneTransform(HumanBodyBones.Head), _leftLeg.Shin, _rightLeg.Shin })
                if (root != null) skip.UnionWith(root.GetComponentsInChildren<Transform>(true));
            var baked = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            var vertices = new List<Vector3>();
            foreach (var renderer in renderers)
            {
                if (renderer == null || renderer.sharedMesh == null || !renderer.sharedMesh.isReadable) continue;
                var bones = renderer.bones;
                var trunk = new bool[bones.Length];
                bool any = false;
                for (int i = 0; i < bones.Length; i++) any |= trunk[i] = bones[i] != null && !skip.Contains(bones[i]);
                if (!any) continue;
                renderer.BakeMesh(baked, true);
                baked.GetVertices(vertices);
                var counts = renderer.sharedMesh.GetBonesPerVertex();
                var weights = renderer.sharedMesh.GetAllBoneWeights();
                var world = renderer.transform.localToWorldMatrix;
                int at = 0;
                for (int v = 0; v < counts.Length; v++)
                {
                    // The heaviest bone comes first.
                    if (counts[v] > 0 && weights[at].boneIndex < trunk.Length && trunk[weights[at].boneIndex]) points.Add(world.MultiplyPoint3x4(vertices[v]));
                    at += counts[v];
                }
            }
            if (Application.isPlaying) UnityEngine.Object.Destroy(baked);
            else UnityEngine.Object.DestroyImmediate(baked);
            return points;
        }
    }
}
