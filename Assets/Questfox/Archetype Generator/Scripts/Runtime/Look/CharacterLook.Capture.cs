using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        private CharacterFaceCapture _capture;
        private bool _captured;
        private float _capturedEyesDt = -1f;

        private bool Captured => _capture != null && _capture.IsCapturing;

        private FaceRegion Yielded => Captured ? _capture.DrivenRegions : 0;

        private bool SuppressReactions => Captured && _capture.ReplacesEmotions;

        private void FindCapture()
        {
            if (_capture != null) return;
            if (_manager != null) _capture = _manager.Assembly?.AttachedCapture;
            if (_capture == null) _capture = GetComponentInParent<CharacterFaceCapture>();
        }

        private void FollowCaptureState()
        {
            bool captured = Captured;
            if (captured == _captured) return;
            RestoreFace();
            DropLidCopies();
            _renderers.Clear();
            _seenMeshes.Clear();
            _nextScan = 0f;
            _captured = captured;
        }

        private void YieldHead(float dt)
        {
            _headPose.Restore();
            _neckPose.Restore();
            _headAngles = Vector2.zero;
            _headVel = Vector2.zero;
            Vector2 cancel = AnimatedHeadCancel(dt, HeadSettled);
            Quaternion correction = Quaternion.AngleAxis(-cancel.x, Vector3.up) * Quaternion.AngleAxis(cancel.y, Vector3.right);
            Quaternion world = Facing * correction * Quaternion.Inverse(Facing);
            float weight = Weight * _fade * HeadWeight;
            _capture.SetIdleHead(Quaternion.Slerp(Quaternion.identity, world, weight), NeckShare);
        }

        private void YieldGaze()
        {
            _droop = 0f;
            _eyeAngles = Vector2.zero;
            _eyeVel = Vector2.zero;
        }

        private void IdleBlink(float closed, float winkLid)
        {
            float right = 1f - (1f - closed) * (1f - winkLid * (_winkSide > 0 ? 1f : 0.2f));
            float left = 1f - (1f - closed) * (1f - winkLid * (_winkSide > 0 ? 0.2f : 1f));
            _capture.SetIdleBlink(left, right);
        }

        private void ReleaseIdleBlink()
        {
            if (_capture != null) _capture.SetIdleBlink(0f, 0f);
        }

        // With the head's own blink (women), the lids stay ours while a capture drives the face: the capture's blink
        // shapes are a plain close, and ours have the halfway shape that keeps the lid on the eyeball, a corrective per
        // eye customization, the lower lid's tuck and the press behind glasses.
        internal bool DrivesCapturedLids => _captured && _headBlink && _lidCopies.Count > 0;

        // How far the capture has each eye closed this frame, 0-1: its own blink, or ours handed to it (IdleBlink)
        // where it has none, with its drop for a downward look.
        internal void ApplyCapturedLids(float left, float right)
        {
            if (!DrivesCapturedLids) return;
            // As a share of what the expression leaves open, as without a capture; a capture that replaces the
            // expressions leaves all of it.
            float open = SuppressReactions ? 1f : Mathf.Clamp(1f - _exprClosure, 0f, 1.3f);
            right = Mathf.Clamp01(right) * open; left = Mathf.Clamp01(left) * open;
            float both = Mathf.Min(right, left);
            ApplyCopyShapes(both, right - both, left - both, Halfway(right), Halfway(left), 0f, 0f, Shut(right), Shut(left), 0f, 0f);
        }
    }
}
