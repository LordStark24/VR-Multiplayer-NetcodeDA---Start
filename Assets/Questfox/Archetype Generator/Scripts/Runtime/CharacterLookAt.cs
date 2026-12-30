using UnityEngine;

namespace QFS
{
    // The older head look-at. Strength 0 writes nothing, so the Animator's own head and neck motion plays; above 0
    // the look is added on top of the pose the Animator wrote this frame. When nothing animates the head (no curves
    // for it, the Animator off), the bones still hold what this wrote last frame, so the look starts again from the
    // pose it started from before and never adds up.
    internal class CharacterLookAt : MonoBehaviour
    {
        [Range(0f, 1f)] public float Strength = 0.5f;
        public Vector3 LookTarget;

        private GeneratorManager _manager;
        private Transform _head;
        private Transform _neck;
        private Quaternion _headBase, _neckBase, _headWritten, _neckWritten;
        private bool _written;
        private CharacterRigBinding _boundRig;

        public void Bind(CharacterRigBinding rig)
        {
            if (_boundRig == rig) return;
            _boundRig = rig;
            _head = rig.FindBone(rig.Body.HeadIndex);
            _neck = rig.FindBone(rig.Body.NeckIndex);
            _written = false;
        }

        private void LateUpdate()
        {
            if (_manager == null)
            {
                _manager = GetComponentInParent<GeneratorManager>();
                if (_manager == null)
                    return;
            }

            var rig = _manager.Assembly != null ? _manager.Assembly.Rig : null;
            if (rig == null || !rig.IsBound)
                return;

            if (_boundRig != rig)
            {
                Bind(rig);
            }
            if (_head == null || _neck == null) return;

            if (Strength <= 0f)
            {
                Release();
                return;
            }

            TakeBase();
            Vector3 targetDirection = LookTarget - _head.position;
            if (targetDirection.sqrMagnitude < 0.0001f)
            {
                Release();
                return;
            }

            Quaternion targetRotation = Quaternion.LookRotation(targetDirection.normalized, transform.up);
            Quaternion localToNeck = Quaternion.Inverse(_neck.rotation) * targetRotation;
            localToNeck.ToAngleAxis(out float angle, out Vector3 axis);
            angle = Mathf.Clamp(angle - 360f * Mathf.Floor((angle + 180f) / 360f), -75f, 75f);
            Quaternion clamped = Quaternion.AngleAxis(angle, axis);

            float neckShare = Strength * 0.4f;
            float headShare = Strength * 0.6f;
            _neck.localRotation = _neckWritten = _neckBase * Quaternion.Slerp(Quaternion.identity, clamped, neckShare);
            _head.localRotation = _headWritten = _headBase * Quaternion.Slerp(Quaternion.identity, clamped, headShare);
            _written = true;
        }

        private void OnDisable() => Release();

        // This frame's pose before the look: what the Animator wrote, or, where the bone still holds last frame's
        // look, the pose that look started from.
        private void TakeBase()
        {
            if (!_written || _neck.localRotation != _neckWritten) _neckBase = _neck.localRotation;
            if (!_written || _head.localRotation != _headWritten) _headBase = _head.localRotation;
            _neck.localRotation = _neckBase;
            _head.localRotation = _headBase;
        }

        // Takes the look off the bones it still holds; bones the Animator has written since are left alone.
        private void Release()
        {
            if (!_written) return;
            _written = false;
            if (_neck != null && _neck.localRotation == _neckWritten) _neck.localRotation = _neckBase;
            if (_head != null && _head.localRotation == _headWritten) _head.localRotation = _headBase;
        }
    }
}
