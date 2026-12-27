#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using RootMotion.FinalIK;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class TTSetupExistingAvatarAnimations
{
    private const string AvatarPath = "Assets/_Project/Prefabs/Player Prefabs/VR Network Player IK Test.prefab";
    private const string AuthorController = "Assets/Plugins/RootMotion/FinalIK/Tools/VRIK Animated Locomotion.controller";
    private const string OutputFolder = "Assets/_Project/Animations/FinalIK";
    private const string BackupKey = "TT.ExistingAvatarAnimations.Backup.";
    private static string Project => Directory.GetParent(Application.dataPath).FullName;

    [MenuItem("Tools/Triple Threat/Setup Existing Avatar Animations")]
    public static void Setup()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Stop Play Mode and close Prefab Mode first.");
        GameObject prefab = null;
        string backup = null, controllerPath = null;
        bool saving = false;
        try
        {
            prefab = PrefabUtility.LoadPrefabContents(AvatarPath);
            var networkPlayer = prefab.GetComponent<NetworkPlayer>();
            if (networkPlayer == null || networkPlayer.head == null || networkPlayer.leftHand == null || networkPlayer.rightHand == null)
                throw new InvalidOperationException("The existing NetworkPlayer is missing tracked head/hand references.");
            var rigs = prefab.GetComponentsInChildren<VRIK>(true);
            if (rigs.Length != 1) throw new InvalidOperationException("Expected one VRIK on the current network avatar.");
            var ik = rigs[0];
            var animator = ik.GetComponent<Animator>();
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman || !animator.avatar.isValid)
                throw new InvalidOperationException("VRIK requires a valid Humanoid Animator on its root.");
            Animator left = FindHandAnimator(networkPlayer.leftHand);
            Animator right = FindHandAnimator(networkPlayer.rightHand);
            var author = AssetDatabase.LoadAssetAtPath<AnimatorController>(AuthorController);
            ValidateController(author);
            var networkBehaviours = prefab.GetComponentsInChildren<NetworkBehaviour>(true);
            Vector3 scale = ik.transform.localScale;
            Transform headTarget = ik.solver.spine.headTarget;
            Transform leftTarget = ik.solver.leftArm.target;
            Transform rightTarget = ik.solver.rightArm.target;

            backup = Path.Combine(Project, "AvatarAnimationBackups", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(backup);
            File.Copy(Path.Combine(Project, AvatarPath), Path.Combine(backup, "avatar.prefab"));
            File.Copy(Path.Combine(Project, AvatarPath + ".meta"), Path.Combine(backup, "avatar.prefab.meta"));
            EditorPrefs.SetString(BackupKey + Application.dataPath, backup);
            EnsureFolder(OutputFolder);
            controllerPath = AssetDatabase.GenerateUniqueAssetPath(OutputFolder + "/TT Avatar Locomotion.controller");
            if (!AssetDatabase.CopyAsset(AuthorController, controllerPath))
                throw new IOException("Could not duplicate the supplied VRIK controller.");
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
            ValidateController(controller);
            animator.runtimeAnimatorController = controller;
            animator.enabled = true;
            animator.applyRootMotion = true;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.updateMode = AnimatorUpdateMode.Normal;
            left.cullingMode = right.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            ik.solver.locomotion.mode = IKSolverVR.Locomotion.Mode.Animated;
            ik.solver.locomotion.weight = 1f;
            var fingers = ik.GetComponent<TTAvatarFingerAnimation>();
            if (fingers == null) fingers = ik.gameObject.AddComponent<TTAvatarFingerAnimation>();
            var data = new SerializedObject(fingers);
            data.FindProperty("ik").objectReferenceValue = ik;
            data.FindProperty("bodyAnimator").objectReferenceValue = animator;
            data.FindProperty("leftHandAnimator").objectReferenceValue = left;
            data.FindProperty("rightHandAnimator").objectReferenceValue = right;
            data.ApplyModifiedPropertiesWithoutUndo();
            fingers.enabled = true;
            if (ik.transform.localScale != scale || ik.solver.spine.headTarget != headTarget ||
                ik.solver.leftArm.target != leftTarget || ik.solver.rightArm.target != rightTarget ||
                !prefab.GetComponentsInChildren<NetworkBehaviour>(true).SequenceEqual(networkBehaviours))
                throw new InvalidOperationException("Unexpected scale, IK target or NetworkBehaviour change. Save cancelled.");
            saving = true;
            PrefabUtility.SaveAsPrefabAsset(prefab, AvatarPath, out bool saved);
            if (!saved) throw new IOException("Could not save the network avatar.");
            AssetDatabase.SaveAssets();
            saving = false;
            Debug.Log("[Avatar Animations] Applied to the existing network avatar: supplied VRIK idle/walk/run/strafe/turn controller and trigger/grip finger mapping. Height scripts, scale, IK targets and movement inputs were not changed. Backup: " + backup);
        }
        catch
        {
            if (prefab != null) { PrefabUtility.UnloadPrefabContents(prefab); prefab = null; }
            if (saving && backup != null)
            {
                File.Copy(Path.Combine(backup, "avatar.prefab"), Path.Combine(Project, AvatarPath), true);
                AssetDatabase.ImportAsset(AvatarPath);
            }
            if (controllerPath != null) AssetDatabase.DeleteAsset(controllerPath);
            throw;
        }
        finally { if (prefab != null) PrefabUtility.UnloadPrefabContents(prefab); }
    }
    [MenuItem("Tools/Triple Threat/Restore Last Avatar Animation Setup")]
    public static void Restore()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Stop Play Mode and close Prefab Mode first.");
        string backup = EditorPrefs.GetString(BackupKey + Application.dataPath, "");
        if (!File.Exists(Path.Combine(backup, "avatar.prefab"))) throw new IOException("No animation backup found for this project.");
        File.Copy(Path.Combine(backup, "avatar.prefab"), Path.Combine(Project, AvatarPath), true);
        AssetDatabase.ImportAsset(AvatarPath);
        Debug.Log("[Avatar Animations] Restored the previous network avatar prefab.");
    }
    private static Animator FindHandAnimator(Transform hand)
    {
        var matches = hand.GetComponentsInChildren<Animator>(true).Where(a =>
            a.parameters.Any(p => p.name == "Trigger" && p.type == AnimatorControllerParameterType.Float) &&
            a.parameters.Any(p => p.name == "Grip" && p.type == AnimatorControllerParameterType.Float)).ToArray();
        if (matches.Length != 1) throw new InvalidOperationException("Expected one existing Trigger/Grip animator below " + hand.name + ".");
        return matches[0];
    }
    private static void ValidateController(AnimatorController controller)
    {
        if (controller == null) throw new InvalidOperationException("The installed VRIK Animated Locomotion controller is missing.");
        foreach (string name in new[] { "VRIK_Turn", "VRIK_Horizontal", "VRIK_Vertical", "VRIK_IsMoving", "VRIK_Speed" })
        {
            var type = name == "VRIK_IsMoving" ? AnimatorControllerParameterType.Bool : AnimatorControllerParameterType.Float;
            if (!controller.parameters.Any(p => p.name == name && p.type == type))
                throw new InvalidOperationException("VRIK controller parameter is missing: " + name);
        }
        if (!controller.layers.Any(l => HasStop(l.stateMachine))) throw new InvalidOperationException("VRIK_Stop transition is missing.");
        if (!controller.animationClips.Any(c => c != null && c.name.IndexOf("run", StringComparison.OrdinalIgnoreCase) >= 0))
            throw new InvalidOperationException("The supplied running clip is missing from the VRIK controller.");
    }
    private static bool HasStop(AnimatorStateMachine machine) =>
        machine.states.Any(c => c.state.transitions.Any(t => t.name == "VRIK_Stop")) ||
        machine.stateMachines.Any(c => HasStop(c.stateMachine));
    private static void EnsureFolder(string path)
    {
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
        if (!AssetDatabase.IsValidFolder(path)) AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
#endif
