#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using RootMotion.FinalIK;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Place in Assets/_Project/Scripts/Editor. Runs only when explicitly selected.
public static class TTFixAvatarHeight
{
    private const string RigPath = "Assets/_Project/Prefabs/Player Prefabs/VR Player.prefab";
    private const string AvatarPath = "Assets/_Project/Prefabs/Player Prefabs/VR Network Player IK Test.prefab";

    // Original eye-to-head-bone translation from this project's calibrated dummy.
    // This is a bone-pivot offset, not an additional player-height adjustment.
    private static readonly Vector3 OriginalHeadOffset = new Vector3(0f, -0.13196671f, -0.1378473f);

    [MenuItem("Tools/Triple Threat/Fix Avatar Height")]
    private static void Fix()
    {
        GameObject rig = null;
        GameObject avatar = null;
        try
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null)
                throw new InvalidOperationException("Stop Play Mode and close Prefab Mode first.");

            rig = PrefabUtility.LoadPrefabContents(RigPath);
            avatar = PrefabUtility.LoadPrefabContents(AvatarPath);
            var origin = rig.GetComponent<Unity.XR.CoreUtils.XROrigin>();
            if (origin == null || origin.Camera == null || origin.CameraFloorOffsetObject == null)
                throw new InvalidOperationException("The VR Player needs a valid XR Origin, camera and Camera Offset reference.");
            CheckUnitScale(rig.transform);
            Transform calibration = rig.transform.Find("Camera Offset/Height Calibration");
            Transform leftTracked = Unique(rig.transform, "Left Hand");
            Transform rightTracked = Unique(rig.transform, "Right Hand");
            if (calibration == null || !origin.Camera.transform.IsChildOf(calibration) ||
                !leftTracked.IsChildOf(calibration) || !rightTracked.IsChildOf(calibration))
                throw new InvalidOperationException("Camera and both tracked hands must share the Height Calibration parent.");
            CheckUnitScale(calibration);
            CheckUnitScale(origin.CameraFloorOffsetObject.transform);
            if (Quaternion.Angle(calibration.localRotation, Quaternion.identity) > 0.1f ||
                Quaternion.Angle(origin.CameraFloorOffsetObject.transform.localRotation, Quaternion.identity) > 0.1f)
                throw new InvalidOperationException("The tracking offset parents are rotated. No prefab changes made.");

            var comfort = rig.GetComponent<PlayerComfortCalibration>();
            if (comfort == null || !comfort.enabled)
                throw new InvalidOperationException("The existing PlayerComfortCalibration component is missing or disabled.");
            var comfortData = new SerializedObject(comfort);
            SerializedProperty heightProperty = comfortData.FindProperty("targetEyeHeight");
            if (heightProperty == null) throw new InvalidOperationException("Cannot read the configured target eye height.");
            float eyeHeight = heightProperty.floatValue;
            if (!Finite(eyeHeight) || eyeHeight < 1.2f || eyeHeight > 2.1f)
                throw new InvalidOperationException("Configured eye height is outside the supported range.");

            Transform visual = avatar.transform.Find("AvatarVisual");
            var ik = visual != null ? visual.GetComponent<VRIK>() : null;
            var animator = visual != null ? visual.GetComponent<Animator>() : null;
            if (ik == null || animator == null || !animator.enabled || animator.runtimeAnimatorController == null)
                throw new InvalidOperationException("AvatarVisual needs VRIK and its enabled locomotion Animator.");
            if (ik.references.root != visual || ik.references.head == null ||
                ik.references.leftFoot == null || ik.references.rightFoot == null)
                throw new InvalidOperationException("VRIK root/head/foot references are incomplete or unexpected.");
            CheckUnitScale(avatar.transform);
            CheckUniformScale(visual);
            if (Quaternion.Angle(visual.localRotation, Quaternion.identity) > 0.1f)
                throw new InvalidOperationException("AvatarVisual must have an upright neutral root rotation.");
            Transform trackedHead = Unique(avatar.transform, "Head", true);
            Transform target = Unique(trackedHead, "IKHeadTarget");
            if (target.parent != trackedHead || target.IsChildOf(visual))
                throw new InvalidOperationException("IKHeadTarget must be a direct child of the tracked network Head, outside AvatarVisual.");
            CheckUnitScale(trackedHead);
            if (ik.solver.locomotion.mode != IKSolverVR.Locomotion.Mode.Animated)
                throw new InvalidOperationException("This correction expects the existing Animated locomotion setup.");

            // No animation evaluation or runtime IK: measure the saved neutral skeleton.
            float originalScale = visual.localScale.y;
            Vector3 naturalHead = Quaternion.Inverse(visual.rotation) *
                (ik.references.head.position - visual.position);
            float desiredHeadHeight = eyeHeight + OriginalHeadOffset.y;
            float factor = desiredHeadHeight / naturalHead.y;
            if (!Finite(factor) || naturalHead.y < 0.5f || factor < 0.5f || factor > 1.5f)
                throw new InvalidOperationException("Neutral head measurement is invalid or requires an excessive scale change. No changes saved.");
            Quaternion neutralHeadRotation = Quaternion.Inverse(visual.rotation) * ik.references.head.rotation;
            float newScale = originalScale * factor;
            if (!Finite(newScale) || newScale <= 0f)
                throw new InvalidOperationException("Invalid calculated avatar scale.");

            // Apply RootMotion's head-target/head-bone height-ratio calibration.
            // Only AvatarVisual scales; tracked camera/controllers and network root do not.
            visual.localScale = Vector3.one * newScale;
            target.localPosition = OriginalHeadOffset;
            target.localRotation = neutralHeadRotation;
            ik.solver.spine.headTarget = target;
            ik.solver.IKPositionWeight = 1f;
            ik.solver.spine.positionWeight = 1f;
            ik.solver.spine.rotationWeight = 1f;
            ik.solver.plantFeet = true;
            ik.solver.scale = visual.lossyScale.y;

            // The animated module follows the HEAD-BONE target horizontally.
            // Account for that bone's neutral X/Z relative to the avatar root.
            Vector3 fittedHead = Quaternion.Inverse(visual.rotation) *
                (ik.references.head.position - visual.position);
            ik.solver.locomotion.standOffset = new Vector2(
                -fittedHead.x / ik.solver.scale, -fittedHead.z / ik.solver.scale);
            ik.solver.locomotion.rootLerpSpeedWhileStopping = 10f; // Package default.

            float remaining = fittedHead.y - desiredHeadHeight;
            if (Mathf.Abs(remaining) > 0.001f)
                throw new InvalidOperationException("Height-fit verification failed. No changes saved.");

            // Back up the exact current prefab bytes before writing anything.
            string project = Directory.GetParent(Application.dataPath).FullName;
            string backups = Path.Combine(project, "Library", "TTAvatarHeightBackups");
            Directory.CreateDirectory(backups);
            string backup = Path.Combine(backups, "VR-Network-Player-IK-Test-" +
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N") + ".prefab");
            File.Copy(Path.Combine(project, AvatarPath), backup, false);
            PrefabUtility.SaveAsPrefabAsset(avatar, AvatarPath, out bool success);
            if (!success) throw new InvalidOperationException("Unity could not save the avatar prefab. Backup: " + backup);

            var report = new StringBuilder();
            report.AppendLine("Avatar height calibration saved.");
            report.AppendLine("Configured eye height: " + eyeHeight.ToString("F4") + " m");
            report.AppendLine("Neutral head-bone height before: " + naturalHead.y.ToString("F4") + " m");
            report.AppendLine("Fitted head-bone height: " + fittedHead.y.ToString("F4") + " m");
            report.AppendLine("AvatarVisual scale: " + originalScale.ToString("F5") + " -> " + newScale.ToString("F5"));
            report.AppendLine("Head target restored; head and solver weights restored to 1; Plant Feet enabled.");
            report.AppendLine("Hand target offsets preserved. XR rig, camera, controllers and floor unchanged.");
            report.AppendLine("Backup: " + backup);
            report.AppendLine("Run Play Mode, look straight ahead, hold still, then use Tools > Triple Threat > Recalibrate Player Height (Play Mode). Check the stance on Quest too.");
            Debug.Log("[Avatar Height Fix]\n" + report);
            EditorUtility.DisplayDialog("Avatar Height Calibration", report.ToString(), "OK");
        }
        catch (Exception error)
        {
            Debug.LogError("[Avatar Height Fix] " + error.Message);
            EditorUtility.DisplayDialog("Avatar Height Calibration", error.Message, "OK");
        }
        finally
        {
            if (avatar != null) PrefabUtility.UnloadPrefabContents(avatar);
            if (rig != null) PrefabUtility.UnloadPrefabContents(rig);
        }
    }

    [MenuItem("Tools/Triple Threat/Recalibrate Player Height (Play Mode)")]
    private static void RecalibrateLive()
    {
        var rig = VRRigReferences.Instance;
        var comfort = rig != null && rig.head != null
            ? rig.head.GetComponentInParent<PlayerComfortCalibration>() : null;
        if (!EditorApplication.isPlaying || comfort == null || !comfort.isActiveAndEnabled)
        {
            Debug.LogError("[Avatar Height Fix] Wait for the local VR Player in Play Mode.");
            return;
        }
        comfort.RecalibrateHeight();
        Debug.Log("[Avatar Height Fix] Height recalibration requested. Look straight ahead and hold still until the [Comfort] calibration message appears.");
    }

    [MenuItem("Tools/Triple Threat/Recalibrate Player Height (Play Mode)", true)]
    private static bool CanRecalibrateLive() => EditorApplication.isPlaying && !EditorApplication.isPaused;

    private static Transform Unique(Transform root, string name, bool direct = false)
    {
        Transform match = null;
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t.name != name || (direct && t.parent != root)) continue;
            if (match != null) throw new InvalidOperationException("Ambiguous object: " + name);
            match = t;
        }
        if (match == null) throw new InvalidOperationException("Missing object: " + name);
        return match;
    }

    private static void CheckUnitScale(Transform t)
    {
        if ((t.lossyScale - Vector3.one).sqrMagnitude > 0.00001f)
            throw new InvalidOperationException("Expected world scale 1 at " + t.name + ". No changes saved.");
    }
    private static void CheckUniformScale(Transform t)
    {
        Vector3 s = t.lossyScale;
        if (!Finite(s.x) || !Finite(s.y) || !Finite(s.z) || s.x <= 0f || s.y <= 0f || s.z <= 0f ||
            Mathf.Abs(s.x - s.y) > 0.001f || Mathf.Abs(s.y - s.z) > 0.001f)
            throw new InvalidOperationException("Expected a positive uniform scale at " + t.name);
    }
    private static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);
}
#endif
