// Character Idle: the generator's lively idle for your own characters (2026-11-13). The body work is the creator
// preview's idle engine (Idle Variety), run with the shipping settings; this component holds the three settings a
// buyer sees and keeps the engine next to itself.
using UnityEngine;

namespace QFS
{
    /// <summary>
    /// The generator's lively idle for your characters. Instead of the same idle loop over and over, the character
    /// rests, sways and settles in an order of its own; while it holds a look at something, its head drifts slowly
    /// between small poses with a feeling (a curious tilt, a shy chin-down, a confident chin-up, a playful turn) and
    /// its eyes stay on what it looks at. Each character idles its own way, and no two move in step.
    /// </summary>
    /// <remarks>
    /// The Character Spawner adds it in Play mode (its Character Idle switch turns that off); add it yourself to set it
    /// up before Play, or put it on an exported prefab's root. It needs the generator's Animator Controller, or a copy
    /// of it with your own states added; with another controller it logs one warning and does nothing.
    /// It steps aside by itself: when your Animator plays another state (walk, sit, a cutscene), when your own Animator
    /// parameters change, and while the character moves (a NavMesh agent, a CharacterController, root motion, a script
    /// moving it). It comes back once the character stands still in the "Idle" state again. It never moves the
    /// character's root object.
    /// Where the character looks stays Character Look's job. The head poses play only while Character Look holds a look
    /// by itself (not during LookAt, LookAtPlayer, Examine or a wink), the character is near the camera and on screen;
    /// FadeOut fades them with the rest of the head.
    /// Off (enabled = false): the plain idle loop. Character Look still keeps the idle's own head turns out of the way
    /// while it looks at something, so the head holds steady either way.
    /// </remarks>
    [DisallowMultipleComponent]
    [AddComponentMenu("Archetype Generator/Character Idle")]
    public sealed class CharacterIdle : MonoBehaviour
    {
        internal static readonly float DefaultHeadExpression = IdleTuning.Shipping.HeadExpression;

        [Tooltip("How much the character moves while it stands: from the character (each character has its own, from its body and face), or set it yourself from calm to lively.")]
        [SerializeField] bool _livelinessFromCharacter = true;
        [Tooltip("0: calm, settles and rests long. 1: lively, sways more and looks around more often.")]
        [SerializeField, Range(0f, 1f)] float _liveliness = 0.5f;
        [Tooltip("How big the head poses are while the character holds a look: 0 none, 1 subtle, 2 as in the generator.")]
        [SerializeField, Range(0f, 2f)] float _headExpression = DefaultHeadExpression;
        [Tooltip("Which head poses the character leans to: from the character (calm characters lean curious and soft, lively ones playful and confident), or set it yourself from shy to playful.")]
        [SerializeField] bool _moodFromCharacter = true;
        [Tooltip("0: shy, soft chin-down poses. 0.5: a mix. 1: playful and confident, chin up and three-quarter turns.")]
        [SerializeField, Range(0f, 1f)] float _mood = 0.5f;
        // With the glasses style: the chin-down the character's glasses gave it at Export as Prefab, for a
        // Character Look added to the prefab (it has no generator to ask). Written by the export only; 0 otherwise.
        [SerializeField, HideInInspector] float _glassesChin;
        internal float GlassesChin { get => _glassesChin; set => _glassesChin = value; }

        /// <summary>How much the character moves while it stands, 0 (calm) to 1 (lively). null: from the character.</summary>
        public float? Liveliness
        {
            get => _livelinessFromCharacter ? (float?)null : _liveliness;
            set { _livelinessFromCharacter = !value.HasValue; if (value.HasValue) _liveliness = Mathf.Clamp01(value.Value); }
        }

        /// <summary>Size of the head poses while the character holds a look: 0 none, 1 subtle, 2 as in the generator.</summary>
        public float HeadExpression { get => _headExpression; set => _headExpression = Mathf.Clamp(value, 0f, 2f); }

        /// <summary>Which head poses the character leans to, 0 (shy) to 1 (playful). null: from the character.</summary>
        public float? Mood
        {
            get => _moodFromCharacter ? (float?)null : _mood;
            set { _moodFromCharacter = !value.HasValue; if (value.HasValue) _mood = Mathf.Clamp01(value.Value); }
        }

        IdleVariety _engine;
        static bool s_warnedPreview;

        // What it is doing, for the Inspector in Play mode.
        internal string Status => !isActiveAndEnabled ? "Off: the plain idle loop." : _engine != null ? _engine.CharacterStatus : "Not running.";

        void OnEnable()
        {
            if (!Application.isPlaying) return;
            var manager = GetComponentInParent<GeneratorManager>();
            if (manager == null) manager = GetComponentInChildren<GeneratorManager>(true);
            if (manager != null && manager.Camera != null)
            {
                if (!s_warnedPreview) { s_warnedPreview = true; Debug.LogWarning("[Character Idle] The generator's own preview character has its own idle; Character Idle is for characters in your scenes. It does nothing here.", this); }
                return;
            }
            if (_engine == null) TryGetComponent(out _engine); // a copy made with Instantiate brings its own
            _engine = IdleVariety.ForCharacter(this, _engine);
            _engine.enabled = true;
        }

        void OnDisable() { if (_engine != null) _engine.enabled = false; }

        void OnDestroy() { if (_engine != null) Destroy(_engine); }

        void OnValidate() { _headExpression = Mathf.Clamp(_headExpression, 0f, 2f); }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_warnedPreview = false;
    }
}
