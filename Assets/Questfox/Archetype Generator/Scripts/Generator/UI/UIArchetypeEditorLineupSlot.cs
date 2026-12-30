/*
using UnityEngine;

namespace QFS
{
    /// <summary>
    /// Manages a single lineup character slot inside the Archetype Editor panel.
    /// Instantiates a pre-configured LineupCharacter prefab (with Animator already set)
    /// under the shared spawn root, then applies the archetype via LineupCharacterApplicator.
    /// </summary>
    internal class UIArchetypeEditorLineupSlot
    {
        private GameObject _spawnedCharacter;
        private GameObject _lineupCharacterPrefab;
        private Transform _spawnRoot;
        private Vector3 _positionOffset;
        private int _slotIndex;
        private ArchetypeSO _lastArchetype;
        private RuntimeAnimatorController _animatorController;
        private Avatar _animatorAvatar;

        /// <summary>Reference to the live character root spawned for this slot.</summary>
        public GameObject SpawnedCharacter => _spawnedCharacter;

        /// <summary>
        /// Instantiates the lineupCharacterPrefab under spawnRoot at positionOffset,
        /// then applies the archetype if one is provided.
        /// </summary>
        public void Initialize(ArchetypeSO archetype, Transform spawnRoot, Vector3 positionOffset, int slotIndex,
            GameObject lineupCharacterPrefab, RuntimeAnimatorController animatorController, Avatar animatorAvatar)
        {
            _lineupCharacterPrefab = lineupCharacterPrefab;
            _spawnRoot = spawnRoot;
            _positionOffset = positionOffset;
            _slotIndex = slotIndex;
            _lastArchetype = archetype;
            _animatorController = animatorController;
            _animatorAvatar = animatorAvatar;

            if (archetype != null)
                ApplyArchetype(archetype);
            else
                SpawnCharacter();
        }

        /// <summary>
        /// Destroys the current character and re-spawns a fresh one, applying the archetype.
        /// </summary>
        public void Regenerate(ArchetypeSO archetype)
        {
            _lastArchetype = archetype;
            DestroyCurrentCharacter();

            if (archetype != null)
                ApplyArchetype(archetype);
            else
                SpawnCharacter();
        }

        /// <summary>
        /// Destroys the spawned character GameObject.
        /// </summary>
        public void Cleanup()
        {
            DestroyCurrentCharacter();
        }

        // -----------------------------------------------------------------------
        // Private helpers
        // -----------------------------------------------------------------------

        private void ApplyArchetype(ArchetypeSO archetype)
        {
            DestroyCurrentCharacter();

            Transform result = LineupCharacterApplicator.ApplyToSlot(archetype, _spawnRoot, _positionOffset, _slotIndex, _animatorController, _animatorAvatar);
            if (result != null)
            {
                _spawnedCharacter = result.gameObject;
            }
            else
            {
                // Fall back to bare prefab if applicator fails.
                SpawnCharacter();
            }
        }

        private void SpawnCharacter()
        {
            if (_lineupCharacterPrefab == null)
            {
                Debug.LogWarning($"[UIArchetypeEditorLineupSlot] LineupCharacter prefab is null for slot {_slotIndex}.");
                return;
            }

            _spawnedCharacter = Object.Instantiate(_lineupCharacterPrefab, _spawnRoot);
            _spawnedCharacter.name = $"LineupCharacter_{_slotIndex}";
            _spawnedCharacter.transform.localPosition = _positionOffset;
            _spawnedCharacter.transform.localRotation = Quaternion.identity;

            // Apply the animator even on bare prefab fallback.
            SetupAnimator(_spawnedCharacter);
        }

        /// <summary>
        /// Adds an Animator to the character root and assigns the controller and avatar.
        /// Called from ApplyToSlot via LineupCharacterApplicator and from SpawnCharacter fallback.
        /// </summary>
        private void SetupAnimator(GameObject characterRoot)
        {
            if (_animatorController == null) return;

            var animator = characterRoot.GetComponent<Animator>();
            if (animator == null)
                animator = characterRoot.AddComponent<Animator>();

            animator.runtimeAnimatorController = _animatorController;
            if (_animatorAvatar != null)
                animator.avatar = _animatorAvatar;
        }

        private void DestroyCurrentCharacter()
        {
            if (_spawnedCharacter != null)
            {
                Object.Destroy(_spawnedCharacter);
                _spawnedCharacter = null;
            }
        }
    }
}
*/
