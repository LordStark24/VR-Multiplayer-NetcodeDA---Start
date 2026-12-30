using UnityEngine;

namespace QFS
{
    // Editor-only authoring helper: lets you pick any DefinitionBaseSO, spawn its PrefabTemplate
    // as a child of this object for hand editing, then bake the result back into that same
    // prefab asset. See DefinitionPrefabSetupEditor (Scripts/Editor/) for the actual workflow.
    internal class DefinitionPrefabSetup : MonoBehaviour
    {
        public DefinitionBaseSO LoadedDefinition;
        public GameObject SpawnedInstance;

#if UNITY_EDITOR
        private ThumbnailRig _playModeRig;

        // Awake (no [ExecuteAlways]) only ever runs in Play mode for an object already sitting in
        // the scene — so this fires exactly "when you hit play" with whatever was loaded beforehand,
        // and never during ordinary edit-mode Load/Save authoring. Whatever this does to the scene
        // is discarded automatically when Play mode stops (Unity's normal play-mode revert), so the
        // isolated prefab preview is back untouched the next time you press play again... er, stop.
        private void Awake()
        {
            if (LoadedDefinition == null) return;

            var itemToSwap = LoadedDefinition;

            if (SpawnedInstance != null)
            {
                RuntimeObjects.Destroy(SpawnedInstance);
                SpawnedInstance = null;
            }

            var thumbnail = ThumbnailGenerator.TryBuildFullCharacterRig(itemToSwap, Quaternion.identity);
            if (thumbnail == null)
            {
                Debug.LogWarning($"[DefinitionPrefabSetup] Entering Play mode: no compatible base screenshot " +
                    $"recipe/studio rig found for '{itemToSwap.name}' — nothing spawned.");
                return;
            }

            // Reuses TryBuildFullCharacterRig's staging-position build, then moves the result here —
            // same spot the isolated prefab preview used to occupy.
            var rig = thumbnail.Root;
            rig.transform.SetParent(transform, worldPositionStays: false);
            rig.transform.localPosition = Vector3.zero;
            rig.transform.localRotation = Quaternion.identity;
            rig.transform.localScale = Vector3.one;

            ThumbnailGenerator.PlayIdlePose(rig);

            SpawnedInstance = rig;
            _playModeRig = thumbnail;
        }

        private void OnDestroy()
        {
            _playModeRig?.Dispose();
        }
#endif
    }
}
