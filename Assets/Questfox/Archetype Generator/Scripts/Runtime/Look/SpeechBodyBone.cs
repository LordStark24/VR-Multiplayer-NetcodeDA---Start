using UnityEngine;

namespace QFS
{
    // A bone the body directions move: the animation's own rotation of this frame, and where the last line left it.
    internal struct SpeechBodyBone
    {
        internal Transform Bone;
        internal Quaternion Animated;
        private Quaternion _written, _carried;
        private bool _owns;

        internal void Begin()
        {
            Restore();
            if (Bone != null) Animated = Bone.localRotation;
        }

        internal void Carry() => _carried = _owns ? _written : Bone != null ? Bone.localRotation : Quaternion.identity;

        internal void Commit(float weight, float carry)
        {
            if (Bone == null) return;
            var posed = Bone.localRotation;
            if (weight < 1f) posed = Quaternion.Slerp(Animated, posed, weight);
            if (carry > 0f) posed = Quaternion.Slerp(posed, _carried, carry);
            Bone.localRotation = posed;
            _written = Bone.localRotation;
            _owns = true;
        }

        internal void Restore()
        {
            if (_owns && Bone != null && Bone.localRotation == _written) Bone.localRotation = Animated;
            _owns = false;
        }
    }
}
