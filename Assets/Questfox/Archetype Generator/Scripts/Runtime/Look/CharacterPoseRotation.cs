using UnityEngine;

namespace QFS
{
    internal struct CharacterPoseRotation
    {
        private Transform _bone;
        private Quaternion _base;
        private Quaternion _written;
        private bool _owns;

        internal void Begin(Transform bone)
        {
            Restore();
            _bone = bone;
            _base = bone.localRotation;
        }

        internal void Commit()
        {
            _written = _bone.localRotation;
            _owns = true;
        }

        internal void Restore()
        {
            // A small turn by another writer is still a new pose. Quaternion ==
            // accepts nearby values and can erase a frame of slow head movement.
            if (_owns && _bone != null && _bone.localRotation.Equals(_written)) _bone.localRotation = _base;
            _owns = false;
        }
    }
}
