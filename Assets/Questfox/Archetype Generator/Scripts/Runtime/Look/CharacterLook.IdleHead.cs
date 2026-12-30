using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        // ---------- the generator's idle: its neck and head held still while this owns the head ----------
        // The generator's idle looks around by itself: twice a loop the head whips through straight ahead, and the clip
        // bends the neck to the side and tilts the head with it. Holding the head on a target took the turn out, but the
        // side-bend and the tilt were left: the head slid about 3 cm sideways and tipped within 0.3 s, a twitch twice a
        // loop (2026-11-05). While the Animator plays the generator's idle states, its controller's Idle Head Hold layer
        // holds the neck and head on the idle's first frame (keeping a small share of the clip's own head motion), and
        // this component turns the head. The layer follows the base layer's cross-fades into and out of the idle, and
        // Weight and FadeOut, so a walk, your own states or a cutscene get the animation's head back. With Keep Animated
        // Head Turn at 90 or more it stays off: the head keeps all of the clip's own turns (the creator's preview, whose
        // idle sets this layer itself). Controllers without the layer are left alone.
        const float IdleClipHeadShare = 0.08f;      // as the creator's preview keeps (Idle Variety's Clip Head Share)
        const float LookShiftAngle = 8f;            // a gaze jump this big counts as a new look
        int _holdLayer = -1; Animator _holdAnimator; RuntimeAnimatorController _holdController; bool _holdSet;
        float _lookShiftTime = -99f;
        float _holdShare;                           // 0-1: how much of the hold is on now

        void UpdateIdleHeadHold()
        {
            var a = _animator;
            if (a != _holdAnimator || (a != null && a.runtimeAnimatorController != _holdController))
            {
                ReleaseIdleHeadHold();
                _holdAnimator = a; _holdController = a != null ? a.runtimeAnimatorController : null;
                _holdLayer = _holdController != null ? a.GetLayerIndex(IdleVariety.HeadHoldLayer) : -1;
            }
            if (_holdLayer < 0 || !a.isActiveAndEnabled) { _holdShare = 0f; return; }
            float share = KeepAnimatedHeadTurn >= 90f ? 0f : IdleVariety.IdleShare(a, true) * Mathf.Clamp01(Weight * _fade);
            _holdShare = share;
            if (!_holdSet && share <= 0f) return;   // never written: the preview's idle owns the layer
            a.SetLayerWeight(_holdLayer, (1f - IdleClipHeadShare) * share);
            _holdSet = share > 0f;
        }

        void ReleaseIdleHeadHold()
        {
            if (_holdSet && _holdAnimator != null && _holdLayer >= 0 && _holdAnimator.runtimeAnimatorController == _holdController)
                _holdAnimator.SetLayerWeight(_holdLayer, 0f);
            _holdSet = false; _holdShare = 0f;
        }

        // For Character Idle's head poses, which play only while this holds one look steadily: whether it ran this
        // frame (on screen, in range, not faded out), a glance aside, when the eyes last jumped to something new, the
        // point the head aims at, and how much of it is shown (Weight and FadeOut).
        internal bool RunningNow => _wasRunning;
        internal bool GlancingNow => Now < _glanceUntil;
        internal float SinceLookShift => Now - _lookShiftTime;
        internal Vector3 HeadAimPoint => _headAimSet ? _headAim : _fixation;
        internal float ShownWeight => Mathf.Clamp01(Weight * _fade);
    }
}
