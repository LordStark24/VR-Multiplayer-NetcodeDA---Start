#if UNITY_EDITOR
using System;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Editor tool. Captures the evaluated live bones, not a saved/rest prefab pose.
public class TTWristCalibrationWindow : EditorWindow
{
    private const string AvatarPath = "Assets/_Project/Prefabs/Player Prefabs/VR Network Player IK Test.prefab";
    [Serializable]
    private struct HandCapture
    {
        public Vector3 position;
        public Quaternion rotation;
        public float roll;
    }
    [SerializeField] private HandCapture leftCapture, rightCapture;
    [SerializeField] private bool hasCapture;
    [SerializeField] private string capturedAssetGuid;
    [SerializeField] private string report;
    private Vector2 scroll;

    [MenuItem("Tools/Triple Threat/Calibrate Avatar Wrists")]
    private static void Open()
    {
        GetWindow<TTWristCalibrationWindow>("Live Auto Hand Alignment");
    }

    private void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);
        EditorGUILayout.HelpBox(
            "1. Run Play Mode unpaused, wait for your local avatar, and hold the hands still.\n" +
            "2. Click Automatically Align Live Hand Roll. Both hands are measured and adjusted.\n" +
            "3. Stop Play Mode and click Save Captured Alignment to Prefab.\n\n" +
            "Reads the actual live wrist and knuckle bones. No manual rotation values or prefab assignments.",
            MessageType.Info);

        using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || EditorApplication.isPaused))
        {
            if (GUILayout.Button("Automatically Align Live Hand Roll")) CaptureLive();
        }
        bool blocked = EditorApplication.isPlayingOrWillChangePlaymode ||
                       PrefabStageUtility.GetCurrentPrefabStage() != null || !hasCapture;
        using (new EditorGUI.DisabledScope(blocked))
        {
            if (GUILayout.Button("Save Captured Alignment to Prefab")) SaveCapture();
        }
        if (!string.IsNullOrEmpty(report)) EditorGUILayout.HelpBox(report, MessageType.None);
        EditorGUILayout.EndScrollView();
    }

    private void CaptureLive()
    {
        try
        {
            var rig = VRRigReferences.Instance;
            if (rig == null || rig.leftHand == null || rig.rightHand == null)
                throw new InvalidOperationException("The local VR rig's hand references are not ready.");
            NetworkManager manager = NetworkManager.Singleton;
            NetworkObject player = manager != null && manager.IsListening ? manager.LocalClient?.PlayerObject : null;
            if (player == null) throw new InvalidOperationException("Wait for your local network avatar to spawn.");
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AvatarPath);
            if (prefab == null) throw new InvalidOperationException("Cannot find the Network IK Test prefab.");
            var source = PrefabUtility.GetCorrespondingObjectFromSource(player.gameObject);
            if (source != null && source != prefab)
                throw new InvalidOperationException("Your local network avatar is not the selected IK Test prefab.");

            Transform leftParent = FindUnique(player.transform, "Left Hand");
            Transform rightParent = FindUnique(player.transform, "Right Hand");
            Transform leftTarget = FindUnique(leftParent, "IKLeftHandTarget");
            Transform rightTarget = FindUnique(rightParent, "IKRightHandTarget");
            if (leftTarget.parent != leftParent || rightTarget.parent != rightParent)
                throw new InvalidOperationException("IK hand targets must be direct children of the network hands.");

            // Validate both fits before applying either. Preserve existing calibrated positions.
            HandCapture left = FitRoll(rig.leftHand, leftParent, leftTarget, player.transform, true);
            HandCapture right = FitRoll(rig.rightHand, rightParent, rightTarget, player.transform, false);
            leftTarget.localRotation = left.rotation;
            rightTarget.localRotation = right.rotation;
            leftCapture = left;
            rightCapture = right;
            capturedAssetGuid = AssetDatabase.AssetPathToGUID(AvatarPath);
            hasCapture = true;
            report = "Applied LIVE bone-based roll. Wrist positions preserved.\n\n" +
                     Describe("Left", left) + "\n\n" + Describe("Right", right) +
                     "\n\nLet Play Mode render the next frame to see the result.\n" +
                     "Stop Play Mode, then Save Captured Alignment to Prefab.\n" +
                     "Only wrist roll is fitted; finger bending and bone lengths remain unchanged.";
            Debug.Log("[Live Hand Alignment] " + report, player);
            EditorApplication.QueuePlayerLoopUpdate();
            SceneView.RepaintAll();
            Repaint();
        }
        catch (Exception exception)
        {
            // Do not leave an older capture eligible to save after a failed fit.
            hasCapture = false;
            report = "Alignment stopped: " + exception.Message;
            Debug.LogError("[Live Hand Alignment] " + exception.Message);
        }
    }

    private static HandCapture FitRoll(Transform trackedSource, Transform networkHand,
        Transform target, Transform avatar, bool left)
    {
        string letter = left ? "l" : "r";
        string upper = left ? "L" : "R";
        Transform sourceWrist = FindUnique(trackedSource, "hands:b_" + letter + "_hand");
        Transform dummyWrist = FindUnique(avatar, "Bip002 " + upper + " Hand");
        Transform[] sourceBases = {
            FindUnique(sourceWrist, "hands:b_" + letter + "_index1"),
            FindUnique(sourceWrist, "hands:b_" + letter + "_middle1"),
            FindUnique(sourceWrist, "hands:b_" + letter + "_ring1"),
            FindUnique(sourceWrist, "hands:b_" + letter + "_pinky1")
        };
        Transform[] dummyBases = {
            FindUnique(dummyWrist, "BipDummy " + upper + " Finger1"),
            FindUnique(dummyWrist, "BipDummy " + upper + " Finger2"),
            FindUnique(dummyWrist, "BipDummy " + upper + " Finger3"),
            FindUnique(dummyWrist, "BipDummy " + upper + " Finger4")
        };
        ValidateScale(trackedSource);
        ValidateScale(sourceWrist);
        ValidateScale(networkHand);
        ValidateScale(dummyWrist);
        if ((trackedSource.lossyScale - networkHand.lossyScale).sqrMagnitude > 0.0001f)
            throw new InvalidOperationException("Local and network tracked-hand scales differ.");

        Vector3 dummyCenter = Vector3.zero;
        foreach (Transform finger in dummyBases) dummyCenter += finger.position;
        dummyCenter /= dummyBases.Length;
        Vector3 axis = dummyCenter - dummyWrist.position;
        if (axis.sqrMagnitude < 1e-8f) throw new InvalidOperationException("Cannot determine the live wrist-to-fingers axis.");
        axis.Normalize();

        // Put source landmarks in NETWORK tracking coordinates first. This removes
        // differences caused by local vs network tracking update timing.
        Vector3 sourceOrigin = networkHand.TransformPoint(trackedSource.InverseTransformPoint(sourceWrist.position));
        float sine = 0f, cosine = 0f;
        for (int i = 0; i < sourceBases.Length; i++)
        {
            Vector3 sourcePoint = networkHand.TransformPoint(trackedSource.InverseTransformPoint(sourceBases[i].position));
            Vector3 desired = Vector3.ProjectOnPlane(sourcePoint - sourceOrigin, axis);
            Vector3 current = Vector3.ProjectOnPlane(dummyBases[i].position - dummyWrist.position, axis);
            sine += Vector3.Dot(axis, Vector3.Cross(current, desired));
            cosine += Vector3.Dot(current, desired);
        }
        if (sine * sine + cosine * cosine < 1e-12f)
            throw new InvalidOperationException("The live knuckle positions cannot determine a reliable wrist roll.");
        float degrees = Mathf.Atan2(sine, cosine) * Mathf.Rad2Deg;
        Quaternion delta = Quaternion.AngleAxis(degrees, axis);
        // Pre-multiply in world coordinates, then convert back to target-parent space.
        Quaternion localRotation = Quaternion.Inverse(target.parent.rotation) * delta * target.rotation;
        if (!Finite(localRotation.x) || !Finite(localRotation.y) || !Finite(localRotation.z) || !Finite(localRotation.w))
            throw new InvalidOperationException("Calculated hand rotation is invalid.");
        return new HandCapture { position = target.localPosition, rotation = localRotation, roll = degrees };
    }

    private void SaveCapture()
    {
        GameObject avatar = null;
        try
        {
            if (!hasCapture || capturedAssetGuid != AssetDatabase.AssetPathToGUID(AvatarPath))
                throw new InvalidOperationException("Capture a live alignment for the current prefab first.");
            avatar = PrefabUtility.LoadPrefabContents(AvatarPath);
            Transform leftParent = FindUnique(avatar.transform, "Left Hand");
            Transform rightParent = FindUnique(avatar.transform, "Right Hand");
            Transform left = FindUnique(leftParent, "IKLeftHandTarget");
            Transform right = FindUnique(rightParent, "IKRightHandTarget");
            if (left.parent != leftParent || right.parent != rightParent)
                throw new InvalidOperationException("IK hand target parents changed. No offsets saved.");
            left.localPosition = leftCapture.position;
            left.localRotation = leftCapture.rotation;
            right.localPosition = rightCapture.position;
            right.localRotation = rightCapture.rotation;
            PrefabUtility.SaveAsPrefabAsset(avatar, AvatarPath, out bool success);
            if (!success) throw new InvalidOperationException("Unity could not save the prefab.");
            report = "Saved the captured LIVE alignment to VR Network Player IK Test.\n\n" +
                     Describe("Left", leftCapture) + "\n\n" + Describe("Right", rightCapture);
            Debug.Log("[Live Hand Alignment] " + report);
        }
        catch (Exception exception)
        {
            report = "Save stopped: " + exception.Message;
            Debug.LogError("[Live Hand Alignment] " + exception.Message);
        }
        finally
        {
            if (avatar != null) PrefabUtility.UnloadPrefabContents(avatar);
        }
    }

    private static Transform FindUnique(Transform root, string name)
    {
        Transform result = null;
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t.name != name) continue;
            if (result != null) throw new InvalidOperationException("Duplicate object name: " + name);
            result = t;
        }
        if (result == null) throw new InvalidOperationException("Missing " + name + " under " + root.name);
        return result;
    }

    private static void ValidateScale(Transform t)
    {
        Vector3 s = t.lossyScale;
        if (s.x <= 0f || s.y <= 0f || s.z <= 0f ||
            Mathf.Abs(s.x - s.y) > 0.002f || Mathf.Abs(s.y - s.z) > 0.002f)
            throw new InvalidOperationException("Requires positive uniform scale at " + t.name);
    }
    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static string Describe(string side, HandCapture result)
    {
        return side + " live twist: " + result.roll.ToString("F3") + " degrees\n" +
               "Target position: " + result.position.ToString("F5") + "\n" +
               "Target rotation: " + result.rotation.eulerAngles.ToString("F3");
    }
}
#endif
