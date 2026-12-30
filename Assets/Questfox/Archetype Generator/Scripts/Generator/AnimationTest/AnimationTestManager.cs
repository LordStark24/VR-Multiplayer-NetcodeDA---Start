/*
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace QFS
{
    internal class AnimationTestManager : MonoBehaviour
    {
        private enum PlaybackState { Stopped, Playing, Paused }

        #region Serialized Fields

        [SerializeField] private AnimationClip _idleClip;
        [SerializeField] private string _testClipsFolder = "Assets/Questfox/Archetype Generator/Animations/TestClips";
        [SerializeField] private float _crossfadeDuration = 0.2f;

        #endregion

        #region Private Fields

        private readonly List<AnimationTestClip> _clips = new();
        private PlayableGraph _graph;
        private AnimationMixerPlayable _mixer;
        private int _currentClipIndex = -1;
        private int _currentInputIndex;
        private float _crossfadeProgress = -1f;
        private PlaybackState _state = PlaybackState.Stopped;
        private bool _isHolding;
        private float _speed = 1f;
        private bool _isTPose;
        private Animator _cachedAnimator;
        private RuntimeAnimatorController _cachedController;
        private bool _cachedApplyRootMotion;

        #endregion

        #region Public Members

        public bool IsPlaying => _state == PlaybackState.Playing;
        public bool IsPaused => _state == PlaybackState.Paused;
        public bool IsTPose => _isTPose;
        public bool IsHolding => _isHolding;
        public int CurrentClipIndex => _currentClipIndex;
        public int ClipCount => _clips.Count;

        public float NormalizedProgress
        {
            get
            {
                if (!_graph.IsValid() || _currentClipIndex < 0)
                    return 0f;

                var playable = _mixer.GetInput(_currentInputIndex);
                if (!playable.IsValid())
                    return 0f;

                var duration = playable.GetDuration();
                if (duration <= 0)
                    return 0f;

                var rawTime = playable.GetTime();
                var time = rawTime % duration;
                return Mathf.Clamp01((float)(time / duration));
            }
        }

        public bool HasEnabledClips
        {
            get
            {
                foreach (var clip in _clips)
                {
                    if (clip.Enabled)
                        return true;
                }
                return false;
            }
        }

        public AnimationTestClip GetClip(int index) => index >= 0 && index < _clips.Count ? _clips[index] : null;

        #endregion

        #region Unity Members

        private void OnEnable()
        {
            GeneratorManager.OnBodyGenerated += GeneratorManager_OnBodyGenerated;
        }

        private void OnDisable()
        {
            GeneratorManager.OnBodyGenerated -= GeneratorManager_OnBodyGenerated;
        }

        private void OnDestroy()
        {
            Stop();
        }

        private void Update()
        {
            if (!_graph.IsValid() || _state != PlaybackState.Playing)
                return;

            if (_crossfadeProgress >= 0f)
                UpdateCrossfade();

            var currentPlayable = _mixer.GetInput(_currentInputIndex);
            if (!currentPlayable.IsValid())
                return;

            var time = currentPlayable.GetTime();
            var duration = currentPlayable.GetDuration();

            if (time < duration)
                return;

            if (_isHolding)
            {
                currentPlayable.SetTime(0);
                return;
            }

            var nextIndex = FindNextEnabledClip();
            if (nextIndex < 0)
            {
                _state = PlaybackState.Paused;
                _mixer.SetSpeed(0);
                return;
            }

            StartCrossfade(nextIndex);
        }

        #endregion

        #region Public Methods

        public void DiscoverClips()
        {
            _clips.Clear();

            if (_idleClip != null)
            {
                _clips.Add(new AnimationTestClip
                {
                    Clip = _idleClip,
                    Name = "Idle",
                    Enabled = true
                });
            }
            else
            {
                Debug.LogWarning("No idle clip assigned on AnimationTestManager.");
            }

#if UNITY_EDITOR
            if (!AssetDatabase.IsValidFolder(_testClipsFolder))
            {
                Debug.LogWarning($"Test clips folder not found: {_testClipsFolder}");
                return;
            }

            EnsureHumanoidImport();

            var guids = AssetDatabase.FindAssets("t:AnimationClip", new[] { _testClipsFolder });
            var discovered = new List<AnimationTestClip>();

            foreach (var guid in guids)
            {
                var assetPath = AssetDatabase.GUIDToAssetPath(guid);
                var assets = AssetDatabase.LoadAllAssetsAtPath(assetPath);

                foreach (var asset in assets)
                {
                    if (asset is not AnimationClip clip)
                        continue;
                    if (clip.name.StartsWith("__preview__", StringComparison.Ordinal))
                        continue;
                    if (clip == _idleClip)
                        continue;

                    var displayName = CleanClipName(clip.name, assetPath);
                    discovered.Add(new AnimationTestClip
                    {
                        Clip = clip,
                        Name = displayName,
                        Enabled = false
                    });
                }
            }

            discovered.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.Ordinal));
            _clips.AddRange(discovered);
#endif
        }

        public void Play()
        {
            if (_state == PlaybackState.Paused)
            {
                _state = PlaybackState.Playing;
                _mixer.SetSpeed(_speed);
                return;
            }

            if (_state != PlaybackState.Stopped)
                return;
            if (!HasEnabledClips)
                return;

            CacheAnimator();
            if (_cachedAnimator == null)
                return;

            CreateGraph();

            var firstEnabled = FindFirstEnabledClip();
            if (firstEnabled < 0)
                return;

            PlayClipImmediate(firstEnabled);
            _state = PlaybackState.Playing;
        }

        public void Pause()
        {
            if (_state != PlaybackState.Playing)
                return;

            _state = PlaybackState.Paused;
            _mixer.SetSpeed(0);
        }

        public void JumpToClip(int index)
        {
            if (index < 0 || index >= _clips.Count)
            {
                Debug.LogWarning($"JumpToClip index {index} out of range [0, {_clips.Count}).");
                return;
            }

            if (_isTPose)
                ExitTPose();

            if (_state == PlaybackState.Stopped)
            {
                CacheAnimator();
                if (_cachedAnimator == null)
                    return;

                CreateGraph();
                PlayClipImmediate(index);
                _state = PlaybackState.Playing;
                return;
            }

            if (_state == PlaybackState.Paused)
            {
                _state = PlaybackState.Playing;
                _mixer.SetSpeed(_speed);
            }

            if (_currentClipIndex == index)
            {
                var currentPlayable = _mixer.GetInput(_currentInputIndex);
                if (currentPlayable.IsValid())
                    currentPlayable.SetTime(0);
                return;
            }

            StartCrossfade(index);
        }

        public void SetHold(bool hold) => _isHolding = hold;

        public void SetSpeed(float speed)
        {
            _speed = speed;
            if (_graph.IsValid() && _state == PlaybackState.Playing)
                _mixer.SetSpeed(_speed);
        }

        public void SetClipEnabled(int index, bool enabled)
        {
            if (index < 0 || index >= _clips.Count)
                return;

            _clips[index].Enabled = enabled;

            if (!HasEnabledClips && _state == PlaybackState.Playing)
            {
                _state = PlaybackState.Paused;
                _mixer.SetSpeed(0);
            }
        }

        public void SetTPose()
        {
            CacheAnimator();
            if (_cachedAnimator == null) return;

            if (_graph.IsValid())
                _graph.Destroy();

            _cachedController = _cachedAnimator.runtimeAnimatorController;
            _cachedApplyRootMotion = _cachedAnimator.applyRootMotion;
            _cachedAnimator.runtimeAnimatorController = null;
            _cachedAnimator.applyRootMotion = false;
            _cachedAnimator.enabled = false;

            var target = GeneratorManager.Instance.ActiveTarget;
            target.position = Vector3.zero;
            target.rotation = Quaternion.identity;

            ApplyBindPose(target);

            _isTPose = true;
            _state = PlaybackState.Stopped;
            _currentClipIndex = -1;
            _crossfadeProgress = -1f;
        }

        private static void ApplyBindPose(Transform characterRoot)
        {
            var smr = characterRoot.GetComponentInChildren<SkinnedMeshRenderer>();
            if (smr == null || smr.sharedMesh == null) return;

            var bones = smr.bones;
            var bindPoses = smr.sharedMesh.bindposes;
            var count = Mathf.Min(bones.Length, bindPoses.Length);

            // Sort indices by hierarchy depth so parents are set before children
            var sorted = new int[count];
            for (var i = 0; i < count; i++) sorted[i] = i;
            System.Array.Sort(sorted, (a, b) =>
            {
                if (bones[a] == null || bones[b] == null) return 0;
                return BoneDepth(bones[a]).CompareTo(BoneDepth(bones[b]));
            });

            foreach (var i in sorted)
            {
                if (bones[i] == null) continue;
                var worldMatrix = bindPoses[i].inverse;
                bones[i].SetPositionAndRotation(
                    (Vector3)worldMatrix.GetColumn(3),
                    worldMatrix.rotation
                );
            }
        }

        private static int BoneDepth(Transform t)
        {
            var depth = 0;
            while (t.parent != null) { depth++; t = t.parent; }
            return depth;
        }

        public void ExitTPose()
        {
            if (!_isTPose) return;
            _isTPose = false;
            RestoreAnimator();
        }

        public void Stop()
        {
            if (_graph.IsValid())
                _graph.Destroy();

            if (_isTPose)
                _isTPose = false;

            RestoreAnimator();
            _state = PlaybackState.Stopped;
            _currentClipIndex = -1;
            _crossfadeProgress = -1f;
        }

        #endregion

        #region Event Handlers

        private void GeneratorManager_OnBodyGenerated(BodyDefinitionSO _)
        {
            var wasPlaying = _state != PlaybackState.Stopped;
            var previousClipIndex = _currentClipIndex;
            var previousHold = _isHolding;

            Stop();
            CacheAnimator();

            if (wasPlaying && _cachedAnimator != null)
            {
                CreateGraph();

                var targetIndex = previousClipIndex >= 0 && previousClipIndex < _clips.Count
                    ? previousClipIndex
                    : FindFirstEnabledClip();

                if (targetIndex >= 0)
                {
                    PlayClipImmediate(targetIndex);
                    _isHolding = previousHold;
                    _state = PlaybackState.Playing;
                }
            }
        }

        #endregion

        #region Private Methods

        private void CacheAnimator()
        {
            var activeTarget = GeneratorManager.Instance?.ActiveTarget;
            _cachedAnimator = activeTarget != null ? activeTarget.GetComponentInChildren<Animator>() : null;

            if (_cachedAnimator == null)
                Debug.LogWarning("No Animator found on active character.");
        }

        private void CreateGraph()
        {
            if (_graph.IsValid())
                _graph.Destroy();

            _cachedController = _cachedAnimator.runtimeAnimatorController;
            _cachedApplyRootMotion = _cachedAnimator.applyRootMotion;

            _cachedAnimator.runtimeAnimatorController = null;
            _cachedAnimator.applyRootMotion = false;

            _graph = PlayableGraph.Create("AnimationTest");
            _graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);

            var output = AnimationPlayableOutput.Create(_graph, "AnimTestOutput", _cachedAnimator);
            _mixer = AnimationMixerPlayable.Create(_graph, 2);
            output.SetSourcePlayable(_mixer);

            _graph.Play();
            _mixer.SetSpeed(_speed);
        }

        private void RestoreAnimator()
        {
            if (_cachedAnimator == null)
                return;

            _cachedAnimator.enabled = true;
            _cachedAnimator.runtimeAnimatorController = _cachedController;
            _cachedAnimator.applyRootMotion = _cachedApplyRootMotion;
            _cachedAnimator = null;
            _cachedController = null;
        }

        private void PlayClipImmediate(int clipIndex)
        {
            DisconnectAllInputs();

            var clip = _clips[clipIndex].Clip;
            var playable = AnimationClipPlayable.Create(_graph, clip);
            playable.SetDuration(clip.length);

            _currentInputIndex = 0;
            _graph.Connect(playable, 0, _mixer, 0);
            _mixer.SetInputWeight(0, 1f);
            _mixer.SetInputWeight(1, 0f);

            _currentClipIndex = clipIndex;
            _crossfadeProgress = -1f;
        }

        private void StartCrossfade(int targetIndex)
        {
            var nextInputIndex = 1 - _currentInputIndex;

            var oldPlayable = _mixer.GetInput(nextInputIndex);
            if (oldPlayable.IsValid())
            {
                _graph.Disconnect(_mixer, nextInputIndex);
                oldPlayable.Destroy();
            }

            var clip = _clips[targetIndex].Clip;
            var playable = AnimationClipPlayable.Create(_graph, clip);
            playable.SetDuration(clip.length);

            _graph.Connect(playable, 0, _mixer, nextInputIndex);
            _mixer.SetInputWeight(nextInputIndex, 0f);

            _crossfadeProgress = 0f;
            _currentClipIndex = targetIndex;
            _currentInputIndex = nextInputIndex;
        }

        private void UpdateCrossfade()
        {
            _crossfadeProgress += Time.deltaTime / Mathf.Max(_crossfadeDuration, 0.001f);

            var outgoingIndex = 1 - _currentInputIndex;

            if (_crossfadeProgress >= 1f)
            {
                _mixer.SetInputWeight(_currentInputIndex, 1f);
                _mixer.SetInputWeight(outgoingIndex, 0f);

                var oldPlayable = _mixer.GetInput(outgoingIndex);
                if (oldPlayable.IsValid())
                {
                    _graph.Disconnect(_mixer, outgoingIndex);
                    oldPlayable.Destroy();
                }

                _crossfadeProgress = -1f;
                return;
            }

            _mixer.SetInputWeight(_currentInputIndex, _crossfadeProgress);
            _mixer.SetInputWeight(outgoingIndex, 1f - _crossfadeProgress);
        }

        private void DisconnectAllInputs()
        {
            for (var i = 0; i < _mixer.GetInputCount(); i++)
            {
                var input = _mixer.GetInput(i);
                if (!input.IsValid())
                    continue;

                _graph.Disconnect(_mixer, i);
                input.Destroy();
            }
        }

        private int FindNextEnabledClip()
        {
            for (var i = 1; i <= _clips.Count; i++)
            {
                var index = (_currentClipIndex + i) % _clips.Count;
                if (_clips[index].Enabled)
                    return index;
            }
            return -1;
        }

        private int FindFirstEnabledClip()
        {
            for (var i = 0; i < _clips.Count; i++)
            {
                if (_clips[i].Enabled)
                    return i;
            }
            return -1;
        }

#if UNITY_EDITOR
        private void EnsureHumanoidImport()
        {
            var modelGuids = AssetDatabase.FindAssets("t:Model", new[] { _testClipsFolder });
            foreach (var guid in modelGuids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var importer = AssetImporter.GetAtPath(path) as ModelImporter;
                if (importer == null)
                    continue;

                var needsReimport = false;

                if (importer.animationType != ModelImporterAnimationType.Human)
                {
                    importer.animationType = ModelImporterAnimationType.Human;
                    importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                    needsReimport = true;
                }

                var clips = importer.clipAnimations.Length > 0 ? importer.clipAnimations : importer.defaultClipAnimations;
                foreach (var clip in clips)
                {
                    if (clip.lockRootRotation && clip.lockRootHeightY && clip.lockRootPositionXZ)
                        continue;

                    clip.lockRootRotation = true;
                    clip.keepOriginalOrientation = true;
                    clip.lockRootHeightY = true;
                    clip.keepOriginalPositionY = true;
                    clip.lockRootPositionXZ = true;
                    clip.keepOriginalPositionXZ = true;
                    needsReimport = true;
                }

                if (!needsReimport)
                    continue;

                importer.clipAnimations = clips;
                importer.SaveAndReimport();
            }
        }
#endif

        private static string CleanClipName(string clipName, string assetPath)
        {
            if (clipName == "Take 001" || clipName == "mixamo.com")
                return Path.GetFileNameWithoutExtension(assetPath);

            return clipName;
        }

        #endregion
    }

    internal class AnimationTestClip
    {
        public AnimationClip Clip;
        public string Name;
        public bool Enabled;
    }
}
*/
