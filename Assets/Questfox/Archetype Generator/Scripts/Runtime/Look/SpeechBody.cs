using UnityEngine;
using Bone = UnityEngine.HumanBodyBones;

namespace QFS
{
    // A temporary layer above the Animator. Like the speech lean, only undo
    // values that are still ours. The root and foot targets belong to the game.
    internal sealed class SpeechBody
    {
        private readonly Transform _hips, _spine;
        private readonly Leg _leftLeg, _rightLeg;
        private readonly Arm _left, _right;
        private CharacterPoseRotation _pelvis, _back;
        private Vector3 _basePosition, _writtenPosition;
        private bool _moved;

        internal SpeechBody(Animator animator)
        {
            _hips = animator.GetBoneTransform(Bone.Hips);
            _spine = animator.GetBoneTransform(Bone.Spine);
            _leftLeg = new Leg(animator, Bone.LeftUpperLeg, Bone.LeftLowerLeg, Bone.LeftFoot);
            _rightLeg = new Leg(animator, Bone.RightUpperLeg, Bone.RightLowerLeg, Bone.RightFoot);
            _left = new Arm(animator, true);
            _right = new Arm(animator, false);
        }

        internal void Restore()
        {
            if (_moved && _hips && _hips.localPosition == _writtenPosition) _hips.localPosition = _basePosition;
            _moved = false;
            _pelvis.Restore();
            _back.Restore();
            _leftLeg.Restore();
            _rightLeg.Restore();
            _left.Restore();
            _right.Restore();
        }

        internal Quaternion Move(in SpeechPose pose, Quaternion facing, float weight)
        {
            float x = pose.Sway * weight, rock = pose.Rock * weight, dip = pose.Dip * weight;
            if (!_hips || !_spine || (x == 0f && rock == 0f && dip == 0f)) return Quaternion.identity;
            _leftLeg.Plant();
            _rightLeg.Plant();
            float size = (_leftLeg.Length + _rightLeg.Length) * .5f;
            _basePosition = _hips.localPosition;
            _pelvis.Begin(_hips);
            _back.Begin(_spine);
            var up = facing * Vector3.up;
            var pelvis = facing * Quaternion.Euler(0, 7f * x, -3f * x) * Quaternion.Inverse(facing);
            var shoulders = facing * Quaternion.Euler(4f * dip, -10f * rock, 5f * rock) * Quaternion.Inverse(facing);
            _hips.rotation = pelvis * _hips.rotation;
            _spine.rotation = shoulders * Quaternion.Inverse(pelvis) * _spine.rotation;
            _hips.position += size * (facing * new Vector3(.088f * x, -.013f * x * x - .048f * dip, -.016f * dip));
            // Bend a little further if the far leg would otherwise extend past its reach.
            _hips.position -= up * Mathf.Max(_leftLeg.Drop(up), _rightLeg.Drop(up));
            _writtenPosition = _hips.localPosition;
            _moved = true;
            _pelvis.Commit();
            _back.Commit();
            _leftLeg.Solve(facing * new Vector3(-.14f, 0, 1));
            _rightLeg.Solve(facing * new Vector3(.14f, 0, 1));
            return shoulders;
        }

        internal void Gesture(in SpeechPose pose, Quaternion facing, float weight)
        {
            if (pose.LeftArm == default && pose.RightArm == default && pose.LeftHand == default && pose.RightHand == default) return;
            Vector3 across = _right.Upper.position - _left.Upper.position;
            Vector3 up = (_right.Upper.position + _left.Upper.position) * .5f - _spine.position;
            var chest = Vector3.Cross(across, up);
            var frame = chest.sqrMagnitude > 1e-8f ? Quaternion.LookRotation(chest, up) : facing;
            _left.Pose(frame, pose.LeftArm, pose.LeftHand, pose.Rock, weight);
            _right.Pose(frame, pose.RightArm, pose.RightHand, pose.Rock, weight);
        }

        private sealed class Leg
        {
            private readonly Transform _thigh, _knee, _foot;
            private CharacterPoseRotation _top, _mid, _end;
            private Vector3 _goal, _bend;
            private Quaternion _sole;
            private float _a, _b;
            internal float Length => _a + _b;

            internal Leg(Animator animator, Bone thigh, Bone knee, Bone foot)
            {
                _thigh = animator.GetBoneTransform(thigh);
                _knee = animator.GetBoneTransform(knee);
                _foot = animator.GetBoneTransform(foot);
            }

            internal void Restore()
            {
                _top.Restore();
                _mid.Restore();
                _end.Restore();
            }

            internal void Plant()
            {
                _goal = _foot.position;
                _sole = _foot.rotation;
                _a = Vector3.Distance(_thigh.position, _knee.position);
                _b = Vector3.Distance(_knee.position, _goal);
                _bend = Vector3.ProjectOnPlane(_knee.position - _thigh.position, _goal - _thigh.position);
                _top.Begin(_thigh);
                _mid.Begin(_knee);
                _end.Begin(_foot);
            }

            internal float Drop(Vector3 up)
            {
                Vector3 leg = _thigh.position - _goal;
                float height = Vector3.Dot(leg, up);
                return Mathf.Max(0, height - Mathf.Sqrt(Mathf.Max(0, Length * Length - (leg - up * height).sqrMagnitude)));
            }

            internal void Solve(Vector3 forward)
            {
                Vector3 axis = _goal - _thigh.position;
                float d = Mathf.Max(axis.magnitude, .00001f);
                axis /= d;
                float along = (d * d + _a * _a - _b * _b) / (2 * d);
                var pole = _bend.sqrMagnitude > .00001f * Length * Length ? _bend : forward;
                var bend = Vector3.ProjectOnPlane(pole, axis).normalized;
                var target = axis * along + bend * Mathf.Sqrt(Mathf.Max(0, _a * _a - along * along));
                _thigh.rotation = Quaternion.FromToRotation(_knee.position - _thigh.position, target) * _thigh.rotation;
                _knee.rotation = Quaternion.FromToRotation(_foot.position - _knee.position, _goal - _knee.position) * _knee.rotation;
                _foot.rotation = _sole;
                _top.Commit();
                _mid.Commit();
                _end.Commit();
            }
        }

        private sealed class Arm
        {
            internal readonly Transform Upper;
            private readonly Transform _lower, _hand;
            private readonly int _side;
            private CharacterPoseRotation _arm, _elbow, _wrist;
            private readonly Transform[] _fingers = new Transform[12];
            private readonly CharacterPoseRotation[] _curls = new CharacterPoseRotation[12];

            internal Arm(Animator animator, bool left)
            {
                _side = left ? -1 : 1;
                Upper = animator.GetBoneTransform(left ? Bone.LeftUpperArm : Bone.RightUpperArm);
                _lower = animator.GetBoneTransform(left ? Bone.LeftLowerArm : Bone.RightLowerArm);
                _hand = animator.GetBoneTransform(left ? Bone.LeftHand : Bone.RightHand);
                var index = left ? Bone.LeftIndexProximal : Bone.RightIndexProximal;
                for (int i = 0; i < _fingers.Length; i++) _fingers[i] = animator.GetBoneTransform(index + i);
            }

            internal void Restore()
            {
                _arm.Restore();
                _elbow.Restore();
                _wrist.Restore();
                for (int i = 0; i < _curls.Length; i++) _curls[i].Restore();
            }

            internal void Pose(Quaternion frame, Vector3 arm, Vector3 hand, float rock, float weight)
            {
                float reach = arm.x + arm.y + arm.z;
                float follow = hand.x + hand.y + hand.z;
                if (reach + follow <= 0f) return;
                Vector3 mix = arm + hand;
                mix /= reach + follow;
                float Angle(float heart, float offer, float open) => mix.x * heart + mix.y * offer + mix.z * open;
                // The generated arm bones run along local Y. The elbow bends
                // towards the breastbone, the listener or out to the side.
                // As weight changes sides, let one elbow lead the other.
                float lift = _side * (2f - 5f * rock);
                var down = Quaternion.Euler(-Angle(16, 20, 15 + lift), 0, _side * Angle(16, 26, 48 + lift)) * Vector3.down;
                var aim = Quaternion.Euler(0, -_side * Angle(27, 4, -12), 0) * Vector3.forward;
                var curl = Vector3.ProjectOnPlane(aim, down).normalized;
                var normal = -_side * Vector3.Cross(curl, down);
                var upper = Quaternion.LookRotation(normal, down);
                float bend = Angle(108, 80 + lift, 58 + lift) * Mathf.Deg2Rad;
                var forearm = Quaternion.LookRotation(normal, down * Mathf.Cos(bend) + curl * Mathf.Sin(bend));
                _arm.Begin(Upper);
                _elbow.Begin(_lower);
                _wrist.Begin(_hand);
                Upper.rotation = Quaternion.Slerp(Upper.rotation, frame * upper, weight * reach);
                _lower.localRotation = Quaternion.Slerp(_lower.localRotation, Quaternion.Inverse(upper) * forearm, weight * follow);
                var wrist = Quaternion.Euler(Angle(6, -8, -11), -_side * Angle(2, 70, 50), _side * Angle(14, 6, 6));
                _hand.localRotation = Quaternion.Slerp(_hand.localRotation, wrist, weight * follow);
                _arm.Commit();
                _elbow.Commit();
                _wrist.Commit();
                for (int i = 0; i < _fingers.Length; i++)
                {
                    var joint = _fingers[i];
                    if (!joint) continue;
                    _curls[i].Begin(joint);
                    float bendFinger = Angle(14, 13, 10) + i / 3 * 2f + (i % 3 == 1 ? 4 : 0);
                    var relaxed = Quaternion.Euler(bendFinger, 0, i % 3 == 0 ? _side * (i / 3 - 1.5f) * 2f : 0);
                    joint.localRotation = Quaternion.Slerp(joint.localRotation, relaxed, weight * follow);
                    _curls[i].Commit();
                }
            }
        }
    }
}
