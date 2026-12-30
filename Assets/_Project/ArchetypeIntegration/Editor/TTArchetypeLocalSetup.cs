#if UNITY_EDITOR
using System;
using System.Linq;
using QFS;
using RootMotion.FinalIK;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

public static class TTArchetypeLocalSetup
{
    [MenuItem("Tools/Triple Threat/Archetype/Prepare Duplicate Local Player")]
    private static void Prepare()
    {
        int group = -1;
        try
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play Mode first.");
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage == null) throw new InvalidOperationException("Open VR_Player_Archetype_Test in Prefab Mode first.");
            GameObject root = stage.prefabContentsRoot;
            if (root.name != "VR_Player_Archetype_Test" || root.GetComponent<XROrigin>() == null)
                throw new InvalidOperationException("This command is restricted to the duplicate LOCAL prefab VR_Player_Archetype_Test.");
            if (root.GetComponent<TTArchetypeLocalPlayer>() != null)
                throw new InvalidOperationException("Already prepared. Select the root and assign Initial Recipe; do not run setup twice.");
            var solvers = root.GetComponentsInChildren<VRIK>(true);
            if (solvers.Length != 1) throw new InvalidOperationException("Keep exactly the original Dummy VRIK in this duplicate. Remove any manually added second character from the duplicate before setup.");
            VRIK ik = solvers[0];
            var fingers = ik.GetComponent<TTLocalHandAnimator>();
            if (fingers == null || !ik.references.isFilled) throw new InvalidOperationException("The original Dummy needs its working references and hand driver.");
            var left = ik.references.leftHand.GetComponentsInChildren<XRDirectInteractor>(true);
            var right = ik.references.rightHand.GetComponentsInChildren<XRDirectInteractor>(true);
            if (left.Length != 1 || right.Length != 1 || left[0].attachTransform == null || right[0].attachTransform == null)
                throw new InvalidOperationException("Expected one Direct Interactor with explicit GripAttach on each Dummy hand.");
            Transform menu = Find(root.transform, "WristMenuAnchor"), health = Find(root.transform, "WristHealthAnchor");
            if (menu.parent != ik.references.leftHand || health.parent != ik.references.leftHand)
                throw new InvalidOperationException("This version expects both wrist anchors directly under the Dummy's left hand, as in the supplied prefab.");
            var comfort = root.GetComponent<PlayerComfortCalibration>();
            var bridge = root.GetComponent<TTLocalIKCalibration>();
            if (comfort == null || bridge == null) throw new InvalidOperationException("Keep the working calibration and its existing local IK bridge.");
            // All read-only checks finish before modifications. One Undo group restores the setup.
            Undo.IncrementCurrentGroup(); group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Prepare Archetype local player test");
            var child = new GameObject("Archetype Visual");
            Undo.RegisterCreatedObjectUndo(child, "Add runtime character host");
            Undo.SetTransformParent(child.transform, root.transform, "Parent runtime character host");
            child.transform.localPosition = Vector3.zero; child.transform.localRotation = Quaternion.identity;
            child.transform.localScale = Vector3.one;
            var spawner = Undo.AddComponent<CharacterSpawner>(child);
            // Prevent its automatic Start/editor spawning: the adapter supplies JSON and awaits completion.
            spawner.enabled = false;
            var serializedSpawner = new SerializedObject(spawner);
            SetBool(serializedSpawner, "_autoSpawnInEditMode", false);
            SetBool(serializedSpawner, "_faceAndGaze", false);
            SetBool(serializedSpawner, "_characterIdle", false);
            serializedSpawner.ApplyModifiedProperties();
            var binder = Undo.AddComponent<TTArchetypeLocalPlayer>(root);
            binder.spawner = spawner; binder.dummyIK = ik; binder.dummyFingers = fingers;
            binder.comfort = comfort; binder.oldCalibrationBridge = bridge;
            binder.leftInteractor = left[0]; binder.rightInteractor = right[0];
            binder.wristMenu = menu; binder.wristHealth = health;
            EditorUtility.SetDirty(spawner); EditorUtility.SetDirty(binder);
            EditorSceneManager.MarkSceneDirty(stage.scene); Undo.CollapseUndoOperations(group);
            Selection.activeGameObject = root;
            Debug.Log("[Archetype IK] Duplicate prepared. Assign TT_IK_Test_01's saved recipe .json to Initial Recipe on the root, then save. Existing Dummy, tracking, grips and game scripts were not edited.", root);
        }
        catch (Exception e)
        {
            if (group >= 0) Undo.RevertAllDownToGroup(group);
            Debug.LogError("[Archetype IK] " + e.Message);
        }
    }
    private static Transform Find(Transform root, string name)
    {
        var found = root.GetComponentsInChildren<Transform>(true).Where(t => t.name == name).ToArray();
        if (found.Length != 1) throw new InvalidOperationException("Expected exactly one " + name + ".");
        return found[0];
    }
    private static void SetBool(SerializedObject obj, string field, bool value)
    {
        var p = obj.FindProperty(field);
        if (p == null) throw new InvalidOperationException("Package field changed: " + field + ". No partial setup kept.");
        p.boolValue = value;
    }
}
#endif
