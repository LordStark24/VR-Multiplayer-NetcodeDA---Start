using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace QFS
{
    // Dev tool: click the button (found via GetComponent on this same GameObject) to pick an
    // AnimationClip from disk through a native file dialog — either a plain .anim asset or a .fbx
    // (or other model file) with one or more animation takes embedded in it — then play it on every
    // character currently generated in the referenced CharacterCreator. Drives each character's
    // Animator directly through a PlayableGraph rather than requiring the clip to be a state in
    // whatever AnimatorController it's using, so literally any clip can be dropped on. Depends on
    // UnityEditor's file panel and AssetDatabase, so it has no purpose outside the Editor — it
    // deletes itself on Start in a build.
    internal class AnimationFileLoaderButton : MonoBehaviour
    {
        [SerializeField] private CharacterCreator _characterCreator;

        private Button _button;
        private readonly List<PlayableGraph> _activeGraphs = new();
        private readonly List<(AnimationClipPlayable playable, double length)> _loopingPlayables = new();

        private void Start()
        {
#if UNITY_EDITOR
            _button = GetComponent<Button>();
            if (_button != null)
                _button.onClick.AddListener(OnButtonClicked);
#else
            Destroy(this);
#endif
        }

        private void OnDestroy()
        {
            if (_button != null)
                _button.onClick.RemoveListener(OnButtonClicked);

            foreach (var graph in _activeGraphs)
                if (graph.IsValid())
                    graph.Destroy();
            _activeGraphs.Clear();
            _loopingPlayables.Clear();
        }

        // AnimationClipPlayable has no built-in loop flag — graph.Play() advances its local time at
        // normal (1x, GameTime-scaled) speed every frame same as any Playable, but once that time
        // passes the clip's length it just holds on the last frame forever. Wrapping it back into
        // range each frame is what actually makes it loop.
        private void Update()
        {
            for (int i = 0; i < _loopingPlayables.Count; i++)
            {
                var (playable, length) = _loopingPlayables[i];
                if (!playable.IsValid() || length <= 0d) continue;

                double time = playable.GetTime();
                if (time >= length)
                    playable.SetTime(time % length);
            }
        }

        private void OnButtonClicked()
        {
#if UNITY_EDITOR
            var path = EditorUtility.OpenFilePanelWithFilters("Select Animation File", Application.dataPath,
                new[] { "Animation Files", "anim,fbx", "All Files", "*" });
            if (string.IsNullOrEmpty(path)) return;

            var clip = LoadClip(path);
            if (clip == null)
            {
                Debug.LogWarning($"[AnimationFileLoaderButton] Could not load an AnimationClip from '{path}'.");
                return;
            }

            if (_characterCreator == null)
            {
                Debug.LogWarning("[AnimationFileLoaderButton] No CharacterCreator assigned.");
                return;
            }

            foreach (var character in _characterCreator.GeneratedCharacters)
            {
                if (character == null || character.Animator == null) continue;
                PlayClip(character.Animator, clip);
            }
#endif
        }

#if UNITY_EDITOR
        // EditorUtility.OpenFilePanel returns an absolute OS path — AssetDatabase only resolves
        // project-relative ("Assets/...") ones, so this only succeeds for files inside this
        // project's Assets folder.
        private static AnimationClip LoadClip(string absolutePath)
        {
            var dataPath = Application.dataPath.Replace('\\', '/');
            var normalized = absolutePath.Replace('\\', '/');

            if (!normalized.StartsWith(dataPath))
            {
                Debug.LogWarning("[AnimationFileLoaderButton] The selected file must be inside this project's Assets folder.");
                return null;
            }

            var relativePath = "Assets" + normalized.Substring(dataPath.Length);

            // A plain .anim file IS the AnimationClip asset at that path directly. An .fbx (or any
            // other model format) instead holds it as one of several sub-assets alongside the
            // mesh/rig/materials, invisible to LoadAssetAtPath<T> (which only ever resolves a path's
            // single *main* asset) — those need LoadAllAssetsAtPath instead. The first non-preview
            // clip found wins if the file contains more than one take.
            var direct = AssetDatabase.LoadAssetAtPath<AnimationClip>(relativePath);
            if (direct != null) return direct;

            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(relativePath))
            {
                if (asset is AnimationClip clip && !clip.name.StartsWith("__preview__"))
                    return clip;
            }

            return null;
        }
#endif

        private void PlayClip(Animator animator, AnimationClip clip)
        {
            var graph = PlayableGraph.Create($"AnimationFileLoaderButton_{animator.name}");
            graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime); // normal (1x) speed, driven by Time.deltaTime

            var output = AnimationPlayableOutput.Create(graph, "Output", animator);
            var playable = AnimationClipPlayable.Create(graph, clip);
            playable.SetSpeed(1d);
            output.SetSourcePlayable(playable);

            graph.Play();
            _activeGraphs.Add(graph);
            _loopingPlayables.Add((playable, clip.length));
        }
    }
}
