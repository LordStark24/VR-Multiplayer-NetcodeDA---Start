// Turns a standing character's body toward what its Character Look looks at, once the head and eyes have been
// turned past their comfortable reach for a moment: someone walks around the character during a talk, and instead
// of talking over its shoulder it turns to face them, the head staying on them while the body comes round.
//
// Character Look never turns the body itself: your movement code (a NavMeshAgent, your AI, a dialogue system) owns
// it. Use this on characters nothing else turns while they stand, or read CharacterLook.LookStrainTime and
// LookTargetYaw from your own code instead (turn your agent, play a turn animation) and call BodyTurned as it turns.
using UnityEngine;

namespace QFS
{
    [AddComponentMenu("Archetype Generator/Look Body Turn")]
    public class LookBodyTurn : MonoBehaviour
    {
        [Tooltip("The Character Look to follow. Empty: the one on this object, below it or above it.")]
        public CharacterLook Look;
        [Tooltip("What turns. Empty: this object.")]
        public Transform Body;
        [Tooltip("Only for looks your scripts asked for (LookAt, LookAtPlayer, Examine): a conversation turns the body, a passer-by the character notices by itself doesn't.")]
        public bool OnlyScriptedLooks = true;
        [Tooltip("Seconds the look stays past what the head and eyes reach comfortably before the body turns.")]
        [Min(0f)] public float Delay = 0.8f;
        [Tooltip("Top turning speed, degrees a second. The turn starts and ends gently.")]
        [Min(1f)] public float TurnSpeed = 120f;
        [Tooltip("No turning while the body moves: turns while walking are your movement's job.")]
        public bool OnlyWhenStill = true;

        // The body is turning now.
        public bool IsTurning => _turning;

        bool _turning, _hasLast;
        float _vel;
        Vector3 _lastPos;

        void Reset() => Look = FindLook();

        CharacterLook FindLook()
        {
            var look = GetComponent<CharacterLook>();
            if (look == null) look = GetComponentInChildren<CharacterLook>();
            if (look == null) look = GetComponentInParent<CharacterLook>();
            return look;
        }

        void Update()
        {
            if (Look == null) { Look = FindLook(); if (Look == null) return; }
            Transform body = Body != null ? Body : transform;
            float dt = Look.UnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;
            if (dt <= 0f) return;
            bool still = !_hasLast || (body.position - _lastPos).magnitude / dt < 0.2f;
            _lastPos = body.position; _hasLast = true;

            if (!Look.isActiveAndEnabled || !Look.IsBound || (OnlyScriptedLooks && !Look.IsScriptedLook) || (OnlyWhenStill && !still))
            {
                _turning = false; _vel = 0f;
                return;
            }
            float yaw = Look.LookTargetYaw;
            if (!_turning && Look.LookStrainTime > Delay) _turning = true;
            if (!_turning) return;
            // Round until what is looked at is straight ahead; it may move meanwhile (someone still walking around).
            float step = Mathf.SmoothDampAngle(0f, yaw, ref _vel, 0.3f, TurnSpeed, dt);
            if (Mathf.Abs(yaw) < 1.5f && Mathf.Abs(_vel) < 4f) { _turning = false; _vel = 0f; return; }
            body.Rotate(0f, step, 0f, Space.World);
            Look.BodyTurned(step);
        }
    }
}
