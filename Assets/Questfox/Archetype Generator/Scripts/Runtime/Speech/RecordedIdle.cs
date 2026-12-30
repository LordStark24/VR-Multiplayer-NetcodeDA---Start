using UnityEngine;

namespace QFS
{
    // The generator's plain idle loop on a recorded line's clock, so the same moment of the recording always shows the
    // same body. A line that starts by itself blends in from the idle the character is in; a seek moves the body at once.
    internal sealed class RecordedIdle
    {
        internal const float Blend = .5f;
        private const float MaxLead = 1.25f;
        private const float LeadRate = .05f;

        private SpeechLine _line;
        private int _jumps;
        private float _time;
        private float _lead;
        private bool _blending;

        internal void Release() => _line = null;

        internal void Follow(CharacterRigBinding rig, SpeechLine line)
        {
            var animator = IdleVariety.StockIdle(rig);
            if (animator == null)
            {
                _line = null;
                return;
            }
            bool started = line != _line;
            bool cut = line.Jumps != (started ? 0 : _jumps);
            float moved = Mathf.Abs(line.Time - _time);
            if (started && !cut) StartBlend(animator, line.Time);
            else if (started || cut)
            {
                _blending = false;
                _lead = 0f;
            }
            else if (_blending && !animator.IsInTransition(0))
            {
                // The blend ran on game time: ease the difference to the recording away instead of stepping over it. After
                // a game pause it is too long for that, so blend again.
                _blending = false;
                var state = animator.GetCurrentAnimatorStateInfo(0);
                float length = Mathf.Max(.01f, state.length);
                _lead = Mathf.Repeat(state.normalizedTime * length - _time + length * .5f, length) - length * .5f;
                if (Mathf.Abs(_lead) > MaxLead) StartBlend(animator, line.Time);
            }
            _line = line;
            _jumps = line.Jumps;
            _time = line.Time;
            if (_blending) return;
            _lead = Mathf.MoveTowards(_lead, 0f, Mathf.Max(LeadRate, Mathf.Abs(_lead) * .5f) * moved);
            animator.PlayInFixedTime(IdleVariety.IdleHash, 0, line.Time + _lead);
        }

        private void StartBlend(Animator animator, float time)
        {
            animator.CrossFadeInFixedTime(IdleVariety.IdleHash, Blend, 0, time);
            _blending = true;
            _lead = 0f;
        }
    }
}
