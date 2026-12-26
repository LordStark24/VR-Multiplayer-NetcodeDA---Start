#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Install in Assets/_Project/Scripts/Editor. No runtime component is added.
public class TTWristCalibrationWindow : EditorWindow
{
    [SerializeField] private GameObject localRigPrefab;
    [SerializeField] private GameObject networkAvatarPrefab;
    private string report;

    private struct HandResult
    {
        public Transform target;
        public Vector3 position;
        public Quaternion rotation;
    }

    [MenuItem("Tools/Triple Threat/Calibrate Avatar Wrists")]
    private static void Open()
    {
        GetWindow<TTWristCalibrationWindow>("Avatar Wrists");
    }

    private void OnGUI()
    {
        EditorGUILayout.HelpBox(
            "Uses the saved prefab poses to match wrist position and palm orientation. " +
            "Only the two IK hand targets are changed. Finger animation and head alignment are separate.",
            MessageType.Info);

        localRigPrefab = (GameObject)EditorGUILayout.ObjectField(
            "Local VR Player", localRigPrefab, typeof(GameObject), false);
        networkAvatarPrefab = (GameObject)EditorGUILayout.ObjectField(
            "Network IK Test", networkAvatarPrefab, typeof(GameObject), false);

        bool blocked = EditorApplication.isPlayingOrWillChangePlaymode ||
                       PrefabStageUtility.GetCurrentPrefabStage() != null;
        if (blocked)
            EditorGUILayout.HelpBox("Stop Play Mode and exit Prefab Mode before using this tool.", MessageType.Info);

        using (new EditorGUI.DisabledScope(blocked || localRigPrefab == null || networkAvatarPrefab == null))
        {
            if (GUILayout.Button("Preview Wrist Offsets"))
                Process(false);
            if (GUILayout.Button("Calculate and Save Both Wrist Targets"))
                Process(true);
        }

        if (!string.IsNullOrEmpty(report))
            EditorGUILayout.HelpBox(report, MessageType.None);
    }

    private void Process(bool save)
    {
        GameObject local = null;
        GameObject network = null;
        try
        {
            string localPath = PrefabPath(localRigPrefab);
            string networkPath = PrefabPath(networkAvatarPrefab);
            if (localPath == networkPath)
                throw new InvalidOperationException("Assign two different prefabs.");

            local = PrefabUtility.LoadPrefabContents(localPath);
            network = PrefabUtility.LoadPrefabContents(networkPath);

            // Validate and calculate BOTH hands before changing either target.
            HandResult left = Calculate(local.transform, network.transform, true);
            HandResult right = Calculate(local.transform, network.transform, false);
            report = Describe("Left", left) + "\n\n" + Describe("Right", right);

            if (save)
            {
                Apply(left);
                Apply(right);
                PrefabUtility.SaveAsPrefabAsset(network, networkPath, out bool success);
                if (!success)
                    throw new InvalidOperationException("Unity could not save the network prefab.");
                report = "Saved both wrist targets to " + networkPath + "\n\n" + report;
                Debug.Log("[Wrist Calibration] " + report, networkAvatarPrefab);
            }
            else
            {
                report = "Preview only; nothing saved.\n\n" + report;
            }
        }
        catch (Exception ex)
        {
            report = "Calibration stopped: " + ex.Message;
            Debug.LogError("[Wrist Calibration] " + ex.Message);
        }
        finally
        {
            if (network != null) PrefabUtility.UnloadPrefabContents(network);
            if (local != null) PrefabUtility.UnloadPrefabContents(local);
        }
    }

    private static HandResult Calculate(Transform local, Transform network, bool left)
    {
        string side = left ? "Left" : "Right";
        string letter = left ? "l" : "r";
        string upper = left ? "L" : "R";
        Transform controller = FindUnique(local, side + " Hand");
        Transform sourceWrist = FindUnique(controller, "hands:b_" + letter + "_hand");
        Transform sourceIndex = FindUnique(sourceWrist, "hands:b_" + letter + "_index1");
        Transform sourcePinky = FindUnique(sourceWrist, "hands:b_" + letter + "_pinky1");

        Transform networkHand = FindUnique(network, side + " Hand");
        Transform target = FindUnique(networkHand, "IK" + side + "HandTarget");
        if (target.parent != networkHand)
            throw new InvalidOperationException(target.name + " must be directly under " + networkHand.name + ".");

        Transform dummyWrist = FindUnique(network, "Bip002 " + upper + " Hand");
        Transform dummyIndex = FindUnique(dummyWrist, "BipDummy " + upper + " Finger1");
        Transform dummyPinky = FindUnique(dummyWrist, "BipDummy " + upper + " Finger4");

        ValidateScale(controller);
        ValidateScale(sourceWrist);
        ValidateScale(networkHand);
        ValidateScale(dummyWrist);
        if ((controller.lossyScale - networkHand.lossyScale).sqrMagnitude > 0.0001f)
            throw new InvalidOperationException("Local and network " + side + " Hand scales must match.");

        // Build equivalent anatomical frames, independent of imported bone axes.
        Quaternion sourcePalm = PalmFrame(sourceWrist, sourceIndex, sourcePinky);
        Quaternion dummyPalm = PalmFrame(dummyWrist, dummyIndex, dummyPinky);
        Quaternion dummyBoneInPalm = Quaternion.Inverse(dummyPalm) * dummyWrist.rotation;

        // Express the desired dummy wrist in the tracked controller's coordinates.
        return new HandResult
        {
            target = target,
            position = controller.InverseTransformPoint(sourceWrist.position),
            rotation = Quaternion.Inverse(controller.rotation) * sourcePalm * dummyBoneInPalm
        };
    }

    private static Quaternion PalmFrame(Transform wrist, Transform index, Transform pinky)
    {
        Vector3 forward = (index.position + pinky.position) * 0.5f - wrist.position;
        Vector3 across = index.position - pinky.position;
        Vector3 normal = Vector3.Cross(forward, across);
        if (forward.sqrMagnitude < 0.00000001f || normal.sqrMagnitude < 0.0000000001f)
            throw new InvalidOperationException("Cannot determine palm orientation for " + wrist.name + ".");
        return Quaternion.LookRotation(forward.normalized, normal.normalized);
    }

    private static void ValidateScale(Transform t)
    {
        Vector3 s = t.lossyScale;
        if (s.x <= 0f || s.y <= 0f || s.z <= 0f ||
            Mathf.Abs(s.x - s.y) > 0.002f || Mathf.Abs(s.y - s.z) > 0.002f)
            throw new InvalidOperationException("Requires positive uniform scale at " + t.name + ".");
    }

    private static Transform FindUnique(Transform root, string name)
    {
        Transform match = null;
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t.name != name) continue;
            if (match != null)
                throw new InvalidOperationException("More than one object named " + name + " under " + root.name + ".");
            match = t;
        }
        if (match == null)
            throw new InvalidOperationException("Missing " + name + " under " + root.name + ". No offsets saved.");
        return match;
    }

    private static string PrefabPath(GameObject asset)
    {
        string path = AssetDatabase.GetAssetPath(asset);
        if (!path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) ||
            AssetDatabase.LoadAssetAtPath<GameObject>(path) != asset)
            throw new InvalidOperationException("Assign prefab root assets from the Project panel.");
        return path;
    }

    private static void Apply(HandResult hand)
    {
        hand.target.localPosition = hand.position;
        hand.target.localRotation = hand.rotation;
    }

    private static string Describe(string side, HandResult hand)
    {
        return side + " target\nPosition: " + hand.position.ToString("F5") +
               "\nRotation: " + hand.rotation.eulerAngles.ToString("F3");
    }
}
#endif
