// The idle's hand twist (2026-11-18), on every character the generator builds while playing.
// Every character's resting hand pose (IdleTuning.HandHome) is baked into the idle clips' finger curves, so every
// character that plays them holds it, with or without this component. The forearm twist that goes with it can't be
// baked the same way: the rig's ForeArm_Twist bone (halfway down the forearm, between it and the hand) isn't a humanoid
// bone, so a humanoid clip can't turn it, and turning only the hand would twist the skin all at the wrist. So the idle
// clips carry the twist as an Animator parameter curve ("Idle Hand Twist", degrees; + turns the backs of the hands
// forward, the left hand mirrored), and this component turns each hand by it around the forearm's axis and the twist
// bone by half, after the Animator, so the skin twists in two even steps. With an Animator Controller that has no such
// parameter (your own) it does nothing; while the idle blends into one of your states the twist follows the blend.
// Export as Prefab keeps it with the generator's controller (Character Idle's prefabs) and leaves it out otherwise.
// On a preview character IdleHandMotion moves the hands a little around this pose and adds its own twist here.
// Per body: the male rig's forearm and hand sit a little differently in its bind pose, so the same clip turned the male
// palms about 7 degrees further back and bent his wrists about 3.5 degrees further out than the female's (measured
// 2026-11-18); from the front his hands kinked outward. On the male rig the twist is 1.8 degrees more, the hand bends
// 7.5 degrees toward the thigh and its fingers swing 9.7 degrees forward (tuned by eye, 2026-11-19), all in step with
// the clips' twist (so they fade with it in a blend).
// Bakes (the Unreal port's idle clips) sample the clips without a controller, so there is no parameter to read: BakeArms
// takes the clips' twist and the body directly and turns the bones with the same math as the runtime.
using System;
using UnityEngine;

namespace QFS
{
    [DefaultExecutionOrder(32000)] // after the Animator, Idle Variety, Character Look, the generator's frame driver and IdleHandMotion
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    internal sealed class IdleHands : MonoBehaviour
    {
        internal const string TwistParameter = "Idle Hand Twist";
        static readonly int TwistId = Animator.StringToHash(TwistParameter);
        internal const float TwistShare = 0.5f;   // the twist bone's share of the hand's turn
        // The male rig's correction, degrees at the full home twist (IdleTuning.HandHome). Read every frame, so the F8
        // idle tuning panel (dev only) can tune them live; the defaults are what ships.
        internal const float DefaultMaleTwistShift = 1.8f, DefaultMaleWristIn = 7.5f, DefaultMaleWristForward = 9.7f;
        internal static float MaleTwistShift = DefaultMaleTwistShift; // + turns the backs of the hands further forward
        internal static float MaleWristIn = DefaultMaleWristIn;       // + bends the hand toward the thigh
        internal static float MaleWristForward = DefaultMaleWristForward; // + swings the fingers forward, - back

        sealed class Arm { public Transform Lower, Twist, Hand; public Quaternion TwistRest, Written; public bool HasWritten; public float Held, Turn; }

        Animator _animator;
        Avatar _avatar;
        RuntimeAnimatorController _controllerSeen;
        bool _hasTwist, _controllerChecked;
        Arm _left, _right;
        bool _male; // this rig gets the male correction
        // The body, kept by Export as Prefab (its Avatar copy is renamed): 0 = tell from the Avatar's name, 1 female, 2 male.
        [SerializeField, HideInInspector] int _body;

        internal void KeepBody(bool male) => _body = male ? 2 : 1;
        IdleHandMotion _motion;

        internal float LastTwist { get; private set; } // the clips' twist this frame (degrees), for tests

        internal static IdleHands Ensure(Animator animator)
        {
            if (animator == null || !Application.isPlaying) return null;
            if (!animator.TryGetComponent(out IdleHands hands)) hands = animator.gameObject.AddComponent<IdleHands>();
            return hands;
        }

        // A script that poses the Animator itself (Animator.Update) and renders at once, before LateUpdate: the twist
        // now. Works without the component too (the twist bone's turn at that moment is taken as its rest).
        internal static void ApplyTwistNow(Animator animator)
        {
            if (animator == null || !animator.isHuman) return;
            if (animator.TryGetComponent(out IdleHands hands)) { hands.Apply(); return; }
            if (!HasTwist(animator)) return;
            Pose(animator.transform, Find(animator, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand),
                Find(animator, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand), animator.GetFloat(TwistId), IsMaleRig(animator.avatar), 0f, 0f);
        }

        // For a bake that samples the idle clips itself (a PlayableGraph, no controller): build it once per character,
        // while the twist bones are still at their bind rest (before any sampled frame has been turned), then call Apply
        // after each sampled frame with the clips' "Idle Hand Twist" value at that time. A humanoid clip never writes the
        // twist bone, so Apply puts it back to that rest before turning it, or the turns would pile up frame after frame.
        // The hands need no such reset: the clip writes them every frame.
        internal sealed class BakeArms
        {
            readonly Transform _body;
            readonly Arm _left, _right;
            readonly bool _male;

            internal BakeArms(Animator animator, bool male)
            {
                _male = male;
                if (animator == null || !animator.isHuman) return;
                _body = animator.transform;
                _left = Find(animator, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand);
                _right = Find(animator, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand);
            }

            // twist: degrees, the clips' curve value (IdleTuning.HandHome.Twist at the full home pose).
            internal void Apply(float twist)
            {
                if (_body == null) return;
                Rest(_left); Rest(_right);
                Pose(_body, _right, _left, twist, _male, 0f, 0f);
            }
        }

        // The male body's rig (the same test as IdleHandMotion's).
        internal static bool IsMaleRig(Avatar avatar)
        {
            if (avatar == null) return false;
            string n = avatar.name;
            return n.Contains("CH_M_") || (n.Contains("Male") && !n.Contains("Female"));
        }

        // How much of the home pose's twist the clips hold this frame (1 in the idle, less while blending out of it).
        static float Home(float twist) => IdleTuning.HandHome.Twist != 0f ? Mathf.Clamp01(twist / IdleTuning.HandHome.Twist) : 0f;

        static bool HasTwist(Animator animator)
        {
            if (animator.runtimeAnimatorController == null) return false;
            foreach (var p in animator.parameters)
                if (p.nameHash == TwistId && p.type == AnimatorControllerParameterType.Float) return true;
            return false;
        }

        void OnDisable()
        {
            Rest(_left); Rest(_right);
            if (_left != null) _left.HasWritten = false;
            if (_right != null) _right.HasWritten = false;
        }

        void OnDestroy() { Rest(_left); Rest(_right); }

        void LateUpdate() => Apply();

        void Apply()
        {
            if (_animator == null && !TryGetComponent(out _animator)) return;
            if (!_animator.isActiveAndEnabled || !_animator.isHuman || _animator.avatar == null) return;
            if (_avatar != _animator.avatar) Bind();
            if (!_controllerChecked || _animator.runtimeAnimatorController != _controllerSeen)
            {
                _controllerSeen = _animator.runtimeAnimatorController; _controllerChecked = true;
                _hasTwist = HasTwist(_animator);
            }
            // The Animator writes the hands every frame it updates; one that didn't (culled, paused) still holds ours.
            if (!Fresh(_right) && !Fresh(_left)) return;
            Rest(_left); Rest(_right);
            float twist = _hasTwist ? _animator.GetFloat(TwistId) : 0f;
            LastTwist = twist;
            if (_motion == null) TryGetComponent(out _motion);
            bool moving = _motion != null && _motion.isActiveAndEnabled;
            Pose(_animator.transform, _right, _left, twist, _male, moving ? _motion.Twist(1) : 0f, moving ? _motion.Twist(0) : 0f);
            Remember(_right); Remember(_left);
        }

        // The one place the clips' twist becomes the bones' turn (LateUpdate, ApplyTwistNow and BakeArms all come here).
        // The male correction scales with how much of the home twist the clips hold; the extras are IdleHandMotion's own
        // twist per hand (0 outside the preview).
        static void Pose(Transform body, Arm right, Arm left, float twist, bool male, float extraRight, float extraLeft)
        {
            float k = male ? Home(twist) : 0f;
            float turn = twist + MaleTwistShift * k, wristIn = MaleWristIn * k, forward = MaleWristForward * k;
            var side = body.right; var front = body.forward;
            float ownRight = 1f - Take(right, out float spokenRight), ownLeft = 1f - Take(left, out float spokenLeft);
            Turn(right, (turn + extraRight) * ownRight, wristIn * ownRight, forward * ownRight, side, front);
            Turn(left, -(turn + extraLeft) * ownLeft, wristIn * ownLeft, forward * ownLeft, -side, front); // mirrored: the same anatomical turn on the other side
            if (right != null) SpeechArm.TurnTwist(right.Lower, right.Twist, right.Hand, spokenRight);
            if (left != null) SpeechArm.TurnTwist(left.Lower, left.Twist, left.Hand, spokenLeft);
        }

        static float Take(Arm arm, out float turn)
        {
            turn = 0f;
            if (arm == null) return 0f;
            float held = arm.Held;
            turn = arm.Turn;
            arm.Held = arm.Turn = 0f;
            return held;
        }

        // A spoken line's hand tags pose this arm (Character Look, earlier in the frame): the idle's twist keeps out by
        // that much, and the twist bone takes its share of the pose's own palm turn.
        internal void Yield(bool left, float held, float turn)
        {
            if (_animator == null && !TryGetComponent(out _animator)) return;
            if (_avatar != _animator.avatar) Bind();
            var arm = left ? _left : _right;
            if (arm == null) return;
            arm.Held = Mathf.Clamp01(held);
            arm.Turn = turn;
        }

        static bool Fresh(Arm arm) => arm != null && !(arm.HasWritten && arm.Hand.localRotation == arm.Written);
        static void Remember(Arm arm) { if (arm == null) return; arm.Written = arm.Hand.localRotation; arm.HasWritten = true; }

        void Bind()
        {
            Rest(_left); Rest(_right);
            _avatar = _animator.avatar;
            _male = _body == 0 ? IsMaleRig(_avatar) : _body == 2;
            _left = Find(_animator, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand);
            _right = Find(_animator, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand);
        }

        static Arm Find(Animator animator, HumanBodyBones lower, HumanBodyBones hand)
        {
            var arm = new Arm { Lower = animator.GetBoneTransform(lower), Hand = animator.GetBoneTransform(hand) };
            if (arm.Lower == null || arm.Hand == null) return null;
            // The twist bone: between the forearm and the hand in the chain.
            for (var t = arm.Hand.parent; t != null && t != arm.Lower; t = t.parent)
                if (t.name.IndexOf("twist", StringComparison.OrdinalIgnoreCase) >= 0) { arm.Twist = t; arm.TwistRest = t.localRotation; break; }
            return arm;
        }

        static void Rest(Arm arm) { if (arm != null && arm.Twist != null) arm.Twist.localRotation = arm.TwistRest; }

        // Around the forearm's long axis (elbow to wrist, as posed this frame): the hand by the whole angle, the twist
        // bone by half (the hand, its child, keeps its own full turn). Then the hand bent toward the thigh by wristIn,
        // in the plane of the forearm and the character's side (outward: the character's side this arm is on), and its
        // fingers swung forward by forward, in the plane of the forearm and the character's front.
        static void Turn(Arm arm, float degrees, float wristIn, float forward, Vector3 outward, Vector3 front)
        {
            if (arm == null || (Mathf.Abs(degrees) < 0.01f && Mathf.Abs(wristIn) < 0.01f && Mathf.Abs(forward) < 0.01f)) return;
            Vector3 axis = arm.Hand.position - arm.Lower.position;
            if (axis.sqrMagnitude < 1e-8f) return;
            axis.Normalize();
            var hand = arm.Hand.rotation;
            if (arm.Twist != null) arm.Twist.rotation = Quaternion.AngleAxis(degrees * TwistShare, axis) * arm.Twist.rotation;
            hand = Quaternion.AngleAxis(degrees, axis) * hand;
            if (Mathf.Abs(wristIn) >= 0.01f)
            {
                Vector3 side = outward - axis * Vector3.Dot(outward, axis);
                if (side.sqrMagnitude > 1e-6f) hand = Quaternion.AngleAxis(wristIn, Vector3.Cross(side.normalized, axis)) * hand;
            }
            if (Mathf.Abs(forward) >= 0.01f)
            {
                Vector3 ahead = front - axis * Vector3.Dot(front, axis);
                if (ahead.sqrMagnitude > 1e-6f) hand = Quaternion.AngleAxis(forward, Vector3.Cross(axis, ahead.normalized)) * hand;
            }
            arm.Hand.rotation = hand;
        }
    }
}
