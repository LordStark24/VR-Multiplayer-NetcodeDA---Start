using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        const float NodDepth = 4.5f;
        const float LeanHeadCounter = 0.7f;
        static readonly HumanBodyBones[] LeanBoneIds = { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest };

        SpeechPose _speechPending, _speech;
        SpeechBody _speechBody;
        SpeechDance _body;
        int _bodyShapes = -1;
        bool _preview;
        readonly Transform[] _leanBones = new Transform[LeanBoneIds.Length];
        readonly CharacterPoseRotation[] _leanPoses = new CharacterPoseRotation[LeanBoneIds.Length];
        Quaternion _leanTurn = Quaternion.identity;
        Vector3 _exactPoint; float _exactWeight;
        float _taken; // 0-1: how far a recording that started by itself has taken the head over

        internal void SetSpeechPose(in SpeechPose pose) => _speechPending = pose;

        internal void ReleaseSpeechPreview()
        {
            if (!_wasRunning) return;
            RestoreFace();
            RestorePose();
            ReleaseIdleBlink();
            _wasRunning = false;
        }

        bool Deterministic => _preview || (_speech.Active && _speech.Directed);
        bool HeadSettled => Deterministic && _taken >= 1f;
        bool SpeechGazes => _speech.Active && _speech.DirectedGaze;
        float SpeechTilt => _speech.Curious * ReactionTilt(LookReaction.Curious) + _speech.Like * ReactionTilt(LookReaction.Like)
                            + _speech.Unsure * ReactionTilt(LookReaction.Unsure);

        bool BeginFrame(bool preview)
        {
            _capturedEyesDt = -1f;
            _speech = _speechPending;
            _speechPending = default;
            _preview = preview;
            if (!preview || _speech.Active) return true;
            ReleaseSpeechPreview();
            return false;
        }

        void DirectSpeech(float dt, ref Vector3 desired, ref bool glances, ref Transform face)
        {
            UpdateLean();
            // The head turns to a recording's own pose over the time the body blends into its idle. A seek shows it at once.
            if (!Deterministic) _taken = 0f;
            else if (_preview || !_speech.TakesOver) _taken = 1f;
            else _taken = Mathf.Min(Mathf.MoveTowards(_taken, 1f, dt / RecordedIdle.Blend), _speech.GazeWeight);
            if (Deterministic) { glances = false; face = null; }
            if (SpeechGazes) desired = _speech.Gaze;
            if (_preview)
            {
                Vector3 ahead = EyeCenter + Facing * Vector3.forward * 3f;
                _exactPoint = SpeechGazes ? Vector3.Lerp(ahead, _speech.Gaze, _speech.GazeWeight) : ahead;
                desired = _exactPoint;
                _exactWeight = 1f;
            }
            else
            {
                _exactPoint = _speech.Gaze;
                _exactWeight = SpeechGazes && _speech.Directed ? Mathf.Clamp01(_speech.GazeWeight) * Mathf.SmoothStep(0f, 1f, _taken) : 0f;
            }
        }

        void AddSpeechFace()
        {
            if (!_speech.Active) return;
            AddReaction(LookReaction.Curious, _speech.Curious * ReactionScale);
            if (_speech.Mood.Surprise > 0f)
            {
                const string surprised = "EX_Surprised_MClosed";
                _offset.TryGetValue(surprised, out float value);
                _offset[surprised] = Mathf.Max(value, 100f * _speech.Mood.Surprise);
            }
            AddReaction(LookReaction.Like, _speech.Like * ReactionScale);
            AddReaction(LookReaction.Unsure, _speech.Unsure * ReactionScale);
            _offset.TryGetValue("EX_Happy_MClosed", out float smile);
            _offset["EX_Happy_MClosed"] = Mathf.Max(smile, 100f * Mathf.Clamp01(_speech.Smile));
            // Mix the creator's matching pairs of expressions. The open part replaces
            // the same share of the closed expression, leaving the jaw channels free.
            float happy = _speech.Mood.HappyFace;
            if (happy > 0f)
            {
                float parted = _speech.Mood.Parted;
                float closed = happy - parted;
                _offset["EX_Happy_MClosed"] = Mathf.Max(_offset["EX_Happy_MClosed"] * (1f - happy), 75f * closed);
                Add("EX_Happy", 75f * parted);
                Add("EX_Excited_MClosed", 25f * closed);
                Add("EX_Excited", 25f * parted);
            }
        }

        float SpeechBlink(float own) => 1f - (1f - own) * (1f - Mathf.Clamp01(_speech.Blink));

        void BindLean(Animator animator)
        {
            RestoreLean();
            _speechBody = null;
            _body = null;
            bool human = animator != null && animator.isHuman;
            for (int i = 0; i < _leanBones.Length; i++) _leanBones[i] = human ? animator.GetBoneTransform(LeanBoneIds[i]) : null;
        }

        // The head stays level on a body that moves; the lean takes some of it along.
        Quaternion HeadCounter()
        {
            Quaternion lean = Quaternion.Slerp(Quaternion.identity, Quaternion.Inverse(_leanTurn), LeanHeadCounter);
            return _body?.Moves == true ? lean * _leanTurn * Quaternion.Inverse(_leanTurn * _body.Turn) : lean;
        }

        void UpdateLean()
        {
            RestoreLean();
            // Restore in reverse order. A fixed gesture can sit on top of a step or bounce.
            if (_speech.Body != null && _speech.Body.MovesSkeleton && _body == null)
            {
                _body = new SpeechDance();
                _body.Bind(_animator, _facingOffset);
            }
            if (_body != null)
            {
                if (_bodyShapes != _shapesVersion) { _bodyShapes = _shapesVersion; _body.Reshape(); }
                var dance = _speech.Active && _speech.Body?.MovesSkeleton == true ? _speech.Body : null;
                _body.Apply(dance, _speech.Time, Facing, Weight * _fade, Mathf.Min(DeltaTime, .1f), _preview, _renderers);
            }
            bool body = _speech.Sway != 0f || _speech.Rock != 0f || _speech.Dip != 0f ||
                        _speech.LeftArm != default || _speech.RightArm != default ||
                        _speech.LeftHand != default || _speech.RightHand != default;
            if (body && _animator && _animator.isHuman)
            {
                _speechBody ??= new SpeechBody(_animator);
                _leanTurn = _speechBody.Move(_speech, Facing, Weight * _fade);
            }
            ApplyLean();
            if (body) _speechBody?.Gesture(_speech, Facing, Weight * _fade);
        }

        void ApplyLean()
        {
            float weight = Mathf.Clamp01(_speech.LeanWeight) * Weight * _fade;
            if (weight <= 0f || _speech.Lean == Vector3.zero) return;
            Vector3 goal = _head.position + Facing * (_speech.Lean * weight);
            int left = 0;
            foreach (var bone in _leanBones) if (bone != null) left++;
            for (int i = 0; i < _leanBones.Length; i++)
            {
                var bone = _leanBones[i];
                if (bone == null) continue;
                Quaternion turn = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(_head.position - bone.position, goal - bone.position), 1f / left--);
                _leanPoses[i].Begin(bone);
                bone.rotation = turn * bone.rotation;
                _leanPoses[i].Commit();
                _leanTurn = turn * _leanTurn;
            }
        }

        void RestoreLean()
        {
            for (int i = 0; i < _leanPoses.Length; i++) _leanPoses[i].Restore();
            _speechBody?.Restore();
            _leanTurn = Quaternion.identity;
        }
    }
}
