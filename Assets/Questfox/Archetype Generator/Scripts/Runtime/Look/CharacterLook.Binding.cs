using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        // ---------- finding the character ----------
        // Twice a second (spread over characters), and cheap: no scene-wide searches.
        void Scan(float now)
        {
            _nextScan = now + 0.5f + (Mathf.Abs(UnityObjectId.Of(this)) % 97) * 0.001f;
            if (_manager == null)
            {
                _manager = GetComponentInParent<GeneratorManager>();
                if (_manager == null) _manager = GetComponentInChildren<GeneratorManager>(true);
            }
            FindCapture();
            var assembly = _manager != null ? _manager.Assembly : null;
            var animator = assembly != null && assembly.Rig.IsBound ? assembly.Rig.Animator : FindAnimator();
            if (animator != _animator || _head == null) Bind(animator);
            if (_head == null)
            {
                // The body is gone: let go of its renderers, or a destroyed one would ask for a scan every frame.
                if (_renderers.Count > 0) { DropLidCopies(); _renderers.Clear(); _seenMeshes.Clear(); }
                return;
            }
            RescanShapes(assembly);
            if (!_preview) DisableOldLookAt();
        }

        Animator FindAnimator()
        {
            foreach (var a in GetComponentsInChildren<Animator>(false))
                if (a.isHuman) return a;
            var up = GetComponentInParent<Animator>();
            return up != null && up.isHuman ? up : null;
        }

        // The generator's older head look-at writes the head and neck back to the rest pose every frame (issue 18),
        // which would hide the animation's own head motion and ours.
        void DisableOldLookAt()
        {
            var under = _manager != null ? _manager.transform : _root;
            foreach (var lookAt in under.GetComponentsInChildren<CharacterLookAt>(true))
                if (lookAt.enabled) { lookAt.enabled = false; if (!_disabledLookAts.Contains(lookAt)) _disabledLookAts.Add(lookAt); }
        }

        void Bind(Animator animator)
        {
            _animator = animator;
            _head = _neck = _eyeL = _eyeR = null;
            _headPose.Restore();
            _neckPose.Restore();
            RestoreLean();
            _body?.Release();
            if (animator == null || !animator.isHuman) { BindLean(null); return; }
            _root = animator.transform;
            _female = animator.name.IndexOf("female", StringComparison.OrdinalIgnoreCase) >= 0;
            _head = animator.GetBoneTransform(HumanBodyBones.Head);
            _neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            _eyeL = animator.GetBoneTransform(HumanBodyBones.LeftEye);
            if (_eyeL == null) _eyeL = FindChild(_head, "LeftEye");
            _eyeR = animator.GetBoneTransform(HumanBodyBones.RightEye);
            if (_eyeR == null) _eyeR = FindChild(_head, "RightEye");
            if (_head == null) { BindLean(null); return; }
            if (_eyeL != null) _eyeLRest = EyeRest(_eyeL);
            if (_eyeR != null) _eyeRRest = EyeRest(_eyeR);
            // The rig's own transform doesn't face the way the character does; take the facing from the humanoid
            // body (flattened), once, and keep it relative to the rig so turning the character turns it too.
            Vector3 body = BodyForward(animator);
            if (body.sqrMagnitude < 1e-4f) { body = _root.forward; body.y = 0f; }
            if (body.sqrMagnitude < 1e-4f) body = Vector3.forward;
            _facingOffset = Quaternion.Inverse(_root.rotation) * Quaternion.LookRotation(body.normalized, Vector3.up);
            BindLean(animator);
            // Straight ahead for the head and the eyes: the body's forward as the head holds it in the rig's T-pose.
            // Until 2026-11-05 it was taken from the pose at bind, and the generator's idle turns the head up to 55
            // degrees each way while it looks around: a character bound mid-turn had its eyes aimed off for good.
            Vector3 posedFwd = Quaternion.Inverse(_head.rotation) * (Facing * Vector3.forward), posedUp = Quaternion.Inverse(_head.rotation) * (Facing * Vector3.up);
            bool tPose = TPoseHead(animator, out _eyeFwdHead, out _eyeUpHead);
            if (!tPose) { _eyeFwdHead = posedFwd; _eyeUpHead = posedUp; }
            _fixation = Vector3.zero;
            if (_logBinding) Debug.Log($"[CharacterLook] bound {animator.name} (female {_female}): head {N(_head)}, neck {N(_neck)}, eyes {N(_eyeL)} {N(_eyeR)}; "
                + (tPose ? $"straight ahead from the T-pose, {Vector3.Angle(posedFwd, _eyeFwdHead):F1} deg from the pose at bind" : "no T-pose in the Avatar: straight ahead from the pose at bind"));
        }

        // The body's forward and up in head space, as the rig's T-pose (its Avatar's skeleton) holds the head. False
        // when the Avatar's skeleton doesn't name this rig's head.
        internal static bool TPoseHead(Animator animator, out Vector3 forward, out Vector3 up)
        {
            forward = up = Vector3.zero;
            var avatar = animator.avatar;
            if (avatar == null || !avatar.isHuman) return false;
            var skeleton = avatar.humanDescription.skeleton;
            if (skeleton == null || skeleton.Length == 0) return false;
            var rest = new Dictionary<string, SkeletonBone>(skeleton.Length);
            foreach (var b in skeleton) if (!string.IsNullOrEmpty(b.name)) rest[b.name] = b;
            Transform root = animator.transform, head = animator.GetBoneTransform(HumanBodyBones.Head);
            if (head == null || !rest.ContainsKey(head.name)) return false;

            if (!Pose(HumanBodyBones.Head, out var headM)) return false;
            Vector3 right = Vector3.zero;
            if (Pose(HumanBodyBones.LeftUpperLeg, out var l) && Pose(HumanBodyBones.RightUpperLeg, out var r)) right += r.GetPosition() - l.GetPosition();
            if (Pose(HumanBodyBones.LeftUpperArm, out l) && Pose(HumanBodyBones.RightUpperArm, out r)) right += r.GetPosition() - l.GetPosition();
            Vector3 upRoot = Quaternion.Inverse(root.rotation) * Vector3.up;
            Vector3 fwdRoot = Vector3.ProjectOnPlane(Vector3.Cross(right, upRoot), upRoot);
            if (fwdRoot.sqrMagnitude < 1e-8f) return false;
            Quaternion headRot = headM.rotation;
            forward = (Quaternion.Inverse(headRot) * fwdRoot).normalized;
            up = Vector3.ProjectOnPlane(Quaternion.Inverse(headRot) * upRoot, forward).normalized;
            return true;

            bool Pose(HumanBodyBones which, out Matrix4x4 m)
            {
                m = Matrix4x4.identity;
                var bone = animator.GetBoneTransform(which);
                if (bone == null) return false;
                var chain = new List<Transform>();
                for (var t = bone; t != root; t = t.parent) { if (t == null) return false; chain.Add(t); }
                for (int i = chain.Count - 1; i >= 0; i--)
                {
                    var t = chain[i];
                    m *= rest.TryGetValue(t.name, out var b) ? Matrix4x4.TRS(b.position, b.rotation, b.scale) : Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale);
                }
                return true;
            }
        }

        // Square to the line across the hips and the shoulders, flattened. The same as Animator.bodyRotation to within
        // half a degree (measured on 15 characters, 2026-11-05), which warns when read outside the IK pass.
        internal static Vector3 BodyForward(Animator animator)
        {
            Vector3 right = Vector3.zero;
            Transform l = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg), r = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            if (l != null && r != null) right += r.position - l.position;
            l = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm); r = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            if (l != null && r != null) right += r.position - l.position;
            Vector3 forward = Vector3.Cross(right, Vector3.up); forward.y = 0f;
            return forward;
        }

    }
}
