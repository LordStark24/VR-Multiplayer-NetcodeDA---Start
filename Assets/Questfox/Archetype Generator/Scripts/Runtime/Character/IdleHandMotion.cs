// The idle's hand motion (2026-11-18): on the creator's preview characters only (the creator's own and the eight in
// the archetype view), the hands move a little around the baked resting pose, with IdleTuning's hand values:
// - Life: slow finger motion (smooth noise from three slow sine waves per channel: each finger's curl, half of it shared
//   by the four fingers, a little per joint; each finger's spread; the thumb's curl and spread).
// - Poses: now and then a hand eases into one of IdleTuning.HandPoses (Leave Home: how often; Pose Size: how far),
//   holds it a few seconds, then eases home or on to another.
// - Gestures: a finger stretch-and-release, the thumb rubbing the index's side, a light tap of the index or middle.
// Each hand of each character has its own timing, never a mirrored copy of another. During the idle's moves the hands
// leave home more often and a little looser, during rests less and slower; while the user edits (Idle Variety's
// EditFocus) no new poses or gestures start, a held pose eases home and Life gets smaller, as the head calms down. Everything eases
// in and out (no jumps). Only the finger and thumb bones move: the pose is changed through a HumanPoseHandler, then
// every other humanoid bone and the root go back exactly as the Animator left them; the twist of a pose goes to
// IdleHands, which turns the forearm after this.
// One gate: Idle Variety adds it only to the Animator of a preview character and sets Driver; with any other Driver
// state (the rig given to another character, Idle Variety off) it removes itself. Spawned characters, Character Idle,
// exported prefabs and thumbnails never have it: they hold the baked pose.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [DefaultExecutionOrder(31990)] // after the Animator and Character Look; before IdleHands, which adds this twist
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    internal sealed class IdleHandMotion : MonoBehaviour
    {
        const float ThumbOutSign = -1f; // Unity's Thumb Spread grows towards the fingers
        // Together: the four long fingers' Spread targets where they lie side by side (index, middle, ring, little),
        // measured on the hand meshes (2026-11-18).
        static readonly float[] TogetherFemale = { -0.958f, -1.13f, -1.00f, -1.167f };
        static readonly float[] TogetherMale = { -0.457f, -0.60f, -1.00f, -0.913f };
        static readonly float[] ApartDelta = { 0.5f, 0f, 0.5f, 0.5f }; // Spread change that turns each away from its neighbour
        static readonly float[] CascadeShare = { 0f, 1f / 3f, 2f / 3f, 1f };
        // Life at 100 %, muscle units: each finger's curl, spread, the thumb's curl and spread.
        const float LifeCurl = 0.15f, LifeSpread = 0.05f, LifeThumbCurl = 0.075f, LifeThumbSpread = 0.025f;
        static readonly float[] GestureLength = { 1.7f, 2.0f, 1.3f }; // stretch, thumb rub, tap (seconds)

        internal IdleVariety Driver;
        Animator _animator;

        internal static IdleHandMotion Ensure(Animator animator, IdleVariety driver)
        {
            if (animator == null || !Application.isPlaying) return null;
            if (!animator.TryGetComponent(out IdleHandMotion motion)) motion = animator.gameObject.AddComponent<IdleHandMotion>();
            motion.Driver = driver;
            return motion;
        }

        // This frame's offsets per hand (0 left, 1 right) by channel (IdleTuning.HandOffsets: 0 twist in degrees, 1 curl,
        // 2 cascade, 3 together, 4 thumb curl, 5 thumb out, 6-9 one finger's curl, in percent).
        readonly float[][] _off = { new float[10], new float[10] };
        internal float Twist(int hand) => _off[hand][0];
        internal float Offset(int hand, int channel) => _off[hand][channel];
        internal float LifeNow => _life;

        sealed class Hand
        {
            public System.Random Rng; public float Clock, Size;
            public readonly float[] WFrom = new float[5], WTo = new float[5], W = new float[5]; // how far toward each pose
            public float T0, Dur = 1f, HoldUntil = -1f, NextLeave = -1f; public int Pose = -1;
            public int Gesture = -1, GestureFinger; public float GStart, GDur, GAmp, NextGesture = -1f;
            public readonly float[] G = new float[10]; // this frame's gesture, by channel
            public float LifeTime; public Wave[] Waves; // shared, thumb curl, thumb spread, then per finger: curl, spread, 3 joints
            public int Poses, Gestures; // counts, for tests
        }
        readonly Hand[] _hands = new Hand[2];
        float _body;      // 0 resting, 1 moving, eased
        float _life;      // Life now, 0-1, eased
        internal int PoseChanges => _hands[0] == null ? 0 : _hands[0].Poses + _hands[1].Poses;
        internal int GesturesPlayed => _hands[0] == null ? 0 : _hands[0].Gestures + _hands[1].Gestures;

        struct Wave
        {
            public float W1, W2, W3, F1, F2, F3; // angular speeds (2 pi / period) and phases
            public float At(float t) => Mathf.Sin(0.5f * Mathf.PI * (Mathf.Sin(W1 * t + F1) + Mathf.Sin(W2 * t + F2) + Mathf.Sin(W3 * t + F3)) / 3f);
        }

        void Awake()
        {
            TryGetComponent(out _animator);
            int seed = unchecked(UnityObjectId.Of(this) * 7919 + Environment.TickCount);
            for (int h = 0; h < 2; h++)
            {
                var rng = new System.Random(unchecked(seed * 31 + h * 104729)); // each hand of each character its own
                var hand = new Hand { Rng = rng, Waves = new Wave[3 + 4 * 5] };
                for (int i = 0; i < hand.Waves.Length; i++)
                {
                    float W() => 2f * Mathf.PI / Mathf.Lerp(3f, 8f, (float)rng.NextDouble());
                    float F() => 2f * Mathf.PI * (float)rng.NextDouble();
                    hand.Waves[i] = new Wave { W1 = W(), W2 = W(), W3 = W(), F1 = F(), F2 = F(), F3 = F() };
                }
                hand.LifeTime = 100f * (float)rng.NextDouble();
                _hands[h] = hand;
            }
        }

        void OnDestroy() => _poseHandler?.Dispose();

        void LateUpdate()
        {
            if (Driver == null || !Driver.isActiveAndEnabled || _animator == null || Driver.PreviewAnimator != _animator)
            {
                // Not (or no longer) a preview character's hands: gone, so a rig given to another character holds the
                // baked pose.
                Array.Clear(_off[0], 0, 10); Array.Clear(_off[1], 0, 10);
                Destroy(this);
                return;
            }
            if (!_animator.isActiveAndEnabled || !_animator.isHuman || _animator.avatar == null) return;
            Step(Mathf.Min(Time.deltaTime, 0.1f)); // game time, as the idle
            Fingers();
        }

        static float Ease(float x) => x * x * (3f - 2f * x);

        void Step(float dt)
        {
            var tune = Driver.TuneForHands;
            float focus = Mathf.Clamp01(Driver.EditFocus);
            _body = Mathf.MoveTowards(_body, Driver.Resting ? 0f : 1f, dt * 0.8f);
            _life = Mathf.MoveTowards(_life, Mathf.Clamp01(tune.HandLife / 100f) * (1f - 0.6f * focus), dt * 0.5f);
            for (int h = 0; h < 2; h++) StepHand(h, dt, tune, focus);
        }

        void StepHand(int h, float dt, IdleTuning tune, float focus)
        {
            var m = _hands[h];
            m.Clock += dt;
            m.LifeTime += dt * Mathf.Max(0f, tune.HandLifeSpeed);
            float t = m.Clock, b = _body, pace = Mathf.Lerp(0.7f, 1f, b);
            float leave = Mathf.Clamp01(tune.HandLeaveHome / 100f) * (1f - focus), gest = Mathf.Clamp01(tune.HandGestures / 100f) * (1f - focus);
            m.Size = Mathf.MoveTowards(m.Size, Mathf.Clamp01(tune.HandPoseSize / 100f) * (1f - 0.6f * focus), dt * 0.8f);
            float size = m.Size;
            bool still = focus > 0.3f; // editing: no new poses or gestures, a held pose eases home
            float R() => (float)m.Rng.NextDouble();
            var poses = IdleTuning.HandPoses;
            int count = Mathf.Min(poses.Length, 5);

            // Poses: wait at home, ease to a pose, hold, ease home or on to another.
            if (t >= m.T0 + m.Dur)
            {
                bool on = leave > 0f && tune.HandPoseSize > 0f && count > 0;
                if (m.Pose < 0)
                {
                    if (!on) m.NextLeave = -1f;
                    else
                    {
                        if (m.NextLeave < 0f) m.NextLeave = t + Mathf.Lerp(0.6f, 1.4f, R()) * Mathf.Lerp(30f, 3f, leave) / Mathf.Lerp(0.5f, 1.5f, b);
                        if (t >= m.NextLeave && !still) { GoTo(m, m.Rng.Next(count), pace); m.NextLeave = -1f; }
                    }
                }
                else
                {
                    if (m.HoldUntil < 0f) m.HoldUntil = t + Mathf.Lerp(2f, 5f, R()) / pace;
                    if (t >= m.HoldUntil || !on || still)
                    {
                        int next = on && !still && count > 1 && R() < 0.35f ? (m.Pose + 1 + m.Rng.Next(count - 1)) % count : -1;
                        GoTo(m, next, pace); m.HoldUntil = -1f;
                    }
                }
            }
            float e = Ease(Mathf.Clamp01((t - m.T0) / Mathf.Max(0.01f, m.Dur)));
            for (int k = 0; k < 5; k++) m.W[k] = Mathf.Lerp(m.WFrom[k], m.WTo[k], e);

            // Gestures: one at a time, each played to its end.
            Array.Clear(m.G, 0, 10);
            if (m.Gesture < 0)
            {
                if (gest <= 0f) m.NextGesture = -1f;
                else
                {
                    if (m.NextGesture < 0f) m.NextGesture = t + Mathf.Lerp(0.6f, 1.4f, R()) * Mathf.Lerp(40f, 5f, gest) / Mathf.Lerp(0.5f, 1.3f, b);
                    if (t >= m.NextGesture && !still)
                    {
                        m.Gesture = m.Rng.Next(3); m.GestureFinger = m.Rng.Next(2); m.GStart = t;
                        m.GDur = GestureLength[m.Gesture] * Mathf.Lerp(0.85f, 1.2f, R()) / Mathf.Lerp(0.8f, 1f, b);
                        m.GAmp = Mathf.Lerp(0.7f, 1f, b); m.NextGesture = -1f; m.Gestures++;
                    }
                }
            }
            if (m.Gesture >= 0)
            {
                float u = (t - m.GStart) / m.GDur;
                if (u >= 1f) m.Gesture = -1;
                else
                {
                    float env = Mathf.Sin(Mathf.PI * u); env *= env; // 0 at both ends, and still there
                    if (m.Gesture == 0) { m.G[1] = -40f * env; m.G[2] = -10f * env; m.G[3] = -25f * env; m.G[5] = 12f * env; }   // stretch and release
                    else if (m.Gesture == 1) { float rub = Mathf.Sin(2f * Mathf.PI * 3f * u); m.G[5] = -30f * env; m.G[4] = 12f * env + 10f * env * rub; m.G[6] = 8f * env; } // thumb along the index
                    else { float tap = Mathf.Sin(2f * Mathf.PI * u); tap *= tap; m.G[6 + m.GestureFinger] = 28f * tap; }             // two light taps
                    for (int ch = 0; ch < 10; ch++) m.G[ch] *= m.GAmp;
                }
            }

            // The offsets: the poses (smaller in rests), a little looser during moves, the gesture.
            float scale = size * Mathf.Lerp(0.65f, 1f, b), loose = 0.25f * b * size;
            for (int ch = 0; ch < 10; ch++)
            {
                float o = 0f;
                for (int k = 0; k < count; k++) o += m.W[k] * poses[k][ch];
                _off[h][ch] = o * scale + (count > 0 ? loose * poses[0][ch] : 0f) + m.G[ch];
            }
        }

        // From the weights it has now to a pose (or home, -1), eased.
        static void GoTo(Hand m, int pose, float pace)
        {
            Array.Copy(m.W, m.WFrom, 5);
            Array.Clear(m.WTo, 0, 5);
            if (pose >= 0) { m.WTo[pose] = 1f; m.Poses++; }
            m.T0 = m.Clock; m.Dur = Mathf.Lerp(1.4f, 2.4f, (float)m.Rng.NextDouble()) / pace; m.Pose = pose;
        }

        // ---------------------------------------------------------------------------------------------------------
        // The finger muscles: read the pose, add this frame's offsets and Life, write it, then put every other humanoid
        // bone (and the root) back exactly as the Animator left it.
        HumanPoseHandler _poseHandler;
        HumanPose _pose;
        Avatar _avatar;
        int[][][] _stretch; int[][] _spread; int[][] _thumbCurl; int[] _thumbOut;
        float[] _together = TogetherFemale;
        Transform[] _keep; Vector3[] _keepPos; Quaternion[] _keepRot;

        void BindPose()
        {
            _poseHandler?.Dispose();
            _avatar = _animator.avatar;
            _poseHandler = new HumanPoseHandler(_avatar, _animator.transform);
            _pose = new HumanPose();
            string avatarName = _avatar.name;
            bool male = avatarName.Contains("CH_M_") || (avatarName.Contains("Male") && !avatarName.Contains("Female"));
            _together = male ? TogetherMale : TogetherFemale;
            var index = new Dictionary<string, int>();
            for (int i = 0; i < HumanTrait.MuscleCount; i++) index[HumanTrait.MuscleName[i]] = i;
            int M(string name) => index.TryGetValue(name, out int i) ? i : -1;
            string[] fingers = { "Index", "Middle", "Ring", "Little" };
            _stretch = new int[2][][]; _spread = new int[2][]; _thumbCurl = new int[2][]; _thumbOut = new int[2];
            for (int h = 0; h < 2; h++)
            {
                string side = h == 0 ? "Left" : "Right";
                _stretch[h] = new int[4][]; _spread[h] = new int[4];
                for (int f = 0; f < 4; f++)
                {
                    _stretch[h][f] = new[] { M($"{side} {fingers[f]} 1 Stretched"), M($"{side} {fingers[f]} 2 Stretched"), M($"{side} {fingers[f]} 3 Stretched") };
                    _spread[h][f] = M($"{side} {fingers[f]} Spread");
                }
                _thumbCurl[h] = new[] { M($"{side} Thumb 2 Stretched"), M($"{side} Thumb 3 Stretched") };
                _thumbOut[h] = M($"{side} Thumb Spread");
            }
            var keep = new List<Transform> { _animator.transform };
            for (int b = 0; b < (int)HumanBodyBones.LastBone; b++)
            {
                bool digit = (b >= (int)HumanBodyBones.LeftThumbProximal && b <= (int)HumanBodyBones.LeftLittleDistal)
                             || (b >= (int)HumanBodyBones.RightThumbProximal && b <= (int)HumanBodyBones.RightLittleDistal);
                var t = digit ? null : _animator.GetBoneTransform((HumanBodyBones)b);
                if (t != null) keep.Add(t);
            }
            _keep = keep.ToArray(); _keepPos = new Vector3[_keep.Length]; _keepRot = new Quaternion[_keep.Length];
        }

        void Fingers()
        {
            bool any = _life > 0f;
            for (int h = 0; h < 2 && !any; h++) for (int ch = 1; ch < 10; ch++) any |= _off[h][ch] != 0f;
            if (!any) return;
            if (_poseHandler == null || _avatar != _animator.avatar) BindPose();
            for (int i = 0; i < _keep.Length; i++) { _keepPos[i] = _keep[i].localPosition; _keepRot[i] = _keep[i].localRotation; }
            _poseHandler.GetHumanPose(ref _pose);
            for (int h = 0; h < 2; h++) ShapeHand(h);
            _poseHandler.SetHumanPose(ref _pose);
            for (int i = 0; i < _keep.Length; i++) { _keep[i].localPosition = _keepPos[i]; _keep[i].localRotation = _keepRot[i]; }
        }

        void ShapeHand(int h)
        {
            var o = _off[h];
            float curl = o[1] / 100f, cascade = o[2] / 100f, together = o[3] / 100f, thumbCurl = o[4] / 100f, thumbOut = o[5] / 100f;
            // Together also lines the four fingers up in their bend: each joint's Stretched goes towards the four fingers'
            // mean for that joint.
            if (together > 0f)
                for (int k = 0; k < 3; k++)
                {
                    float mean = 0f; int n = 0;
                    for (int f = 0; f < 4; f++) if (_stretch[h][f][k] >= 0) { mean += _pose.muscles[_stretch[h][f][k]]; n++; }
                    if (n == 0) continue;
                    mean /= n;
                    for (int f = 0; f < 4; f++) { int m = _stretch[h][f][k]; if (m >= 0) _pose.muscles[m] += together * (mean - _pose.muscles[m]); }
                }
            var w = _hands[h].Waves; float lt = _hands[h].LifeTime, life = _life;
            float shared = life > 0f ? w[0].At(lt) : 0f;
            for (int f = 0; f < 4; f++)
            {
                float bend = curl + cascade * CascadeShare[f] + o[6 + f] / 100f;
                float lifeCurl = life > 0f ? 0.5f * shared + 0.5f * w[3 + f * 5].At(lt) : 0f;
                for (int k = 0; k < 3; k++)
                {
                    float d = life > 0f ? life * LifeCurl * (0.85f * lifeCurl + 0.15f * w[5 + f * 5 + k].At(lt)) : 0f;
                    Add(_stretch[h][f][k], -bend + d);
                }
                int sm = _spread[h][f];
                if (sm < 0) continue;
                if (together != 0f)
                {
                    float idle = _pose.muscles[sm], target = _together[f];
                    float delta = together > 0f ? together * (target - idle) : -together * ApartDelta[f];
                    _pose.muscles[sm] = Mathf.Clamp(idle + delta, Mathf.Min(-1f, Mathf.Min(idle, target)), Mathf.Max(1f, Mathf.Max(idle, target)));
                }
                if (life > 0f) Add(sm, life * LifeSpread * w[4 + f * 5].At(lt));
            }
            foreach (int m in _thumbCurl[h]) Add(m, -thumbCurl + (life > 0f ? life * LifeThumbCurl * w[1].At(lt) : 0f));
            Add(_thumbOut[h], ThumbOutSign * thumbOut + (life > 0f ? life * LifeThumbSpread * w[2].At(lt) : 0f));
        }

        void Add(int muscle, float delta)
        {
            if (muscle < 0 || delta == 0f) return;
            float v = _pose.muscles[muscle];
            _pose.muscles[muscle] = Mathf.Clamp(v + delta, Mathf.Min(-1f, v), Mathf.Max(1f, v));
        }

        // ---------------------------------------------------------------------------------------------------------
        // Baking (Tools/QFS/Internal/Bake Idle Hand Pose): the same finger changes on one hand's clip values, per frame.
        // fingers: [index..little][0-2 the joints' Stretched, 3 Spread]; thumb: [Thumb 2 and 3 Stretched, Thumb Spread].
        internal static void ShapeForBake(float[][] fingers, float[] thumb, IdleTuning.HandOffsets pose, bool male)
        {
            var target = male ? TogetherMale : TogetherFemale;
            float curl = pose.Curl / 100f, cascade = pose.Cascade / 100f, together = pose.Together / 100f;
            static float Off(float v, float d) => Mathf.Clamp(v + d, Mathf.Min(-1f, v), Mathf.Max(1f, v));
            if (together > 0f)
                for (int k = 0; k < 3; k++)
                {
                    float mean = 0f; for (int f = 0; f < 4; f++) mean += fingers[f][k]; mean /= 4f;
                    for (int f = 0; f < 4; f++) fingers[f][k] += together * (mean - fingers[f][k]);
                }
            for (int f = 0; f < 4; f++)
            {
                float bend = curl + cascade * CascadeShare[f] + pose[6 + f] / 100f;
                for (int k = 0; k < 3; k++) fingers[f][k] = Off(fingers[f][k], -bend);
                if (together != 0f)
                {
                    float idle = fingers[f][3];
                    float delta = together > 0f ? together * (target[f] - idle) : -together * ApartDelta[f];
                    fingers[f][3] = Mathf.Clamp(idle + delta, Mathf.Min(-1f, Mathf.Min(idle, target[f])), Mathf.Max(1f, Mathf.Max(idle, target[f])));
                }
            }
            thumb[0] = Off(thumb[0], -pose.ThumbCurl / 100f); thumb[1] = Off(thumb[1], -pose.ThumbCurl / 100f);
            thumb[2] = Off(thumb[2], ThumbOutSign * pose.ThumbOut / 100f);
        }
    }
}
