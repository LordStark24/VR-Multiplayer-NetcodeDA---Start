#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Repairs the existing player assets. Does not create a player or a scene.
public static class TTApplyPlayerHeightRepair
{
    private const string RigPath = "Assets/_Project/Prefabs/Player Prefabs/VR Player.prefab";
    private const string Sources = "Assets/_Project/Editor/ExistingPlayerRepairSources/";
    private const string BackupKey = "TT.PlayerHeightRepair.Backup.";
    private static string Project => Directory.GetParent(Application.dataPath).FullName;
    private static string BackupPreference => BackupKey + Application.dataPath;

    [Serializable] private class Manifest { public string[] paths; }

    [MenuItem("Tools/Triple Threat/Apply Player Height Repair")]
    public static void Apply()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Stop Play Mode and close Prefab Mode before applying the repair.");
        string comfort = FindScript("PlayerComfortCalibration");
        string rootFollow = FindScript("TTAvatarRootFollow");
        string[] paths = { comfort, rootFollow, RigPath };
        foreach (string name in new[] { "PlayerComfortCalibration", "TTAvatarRootFollow" })
            if (AssetDatabase.LoadAssetAtPath<TextAsset>(Sources + name + ".cs.txt") == null)
                throw new IOException("Repair source is missing: " + name);
        GameObject rig = null;
        string backup = null;
        bool editing = false, locked = false, mutationStarted = false;
        try
        {
            rig = PrefabUtility.LoadPrefabContents(RigPath);
            var origin = rig.GetComponent<XROrigin>();
            var component = rig.GetComponents<MonoBehaviour>()
                .SingleOrDefault(c => c != null && c.GetType().Name == "PlayerComfortCalibration");
            if (origin == null || origin.Camera == null || origin.CameraFloorOffsetObject == null || component == null)
                throw new InvalidOperationException("The existing VR Player needs its XR Origin, camera and PlayerComfortCalibration references.");
            var calibrationProperty = new SerializedObject(component).FindProperty("heightCalibration");
            var calibration = calibrationProperty != null ? calibrationProperty.objectReferenceValue as Transform : null;
            if (calibration == null || calibration.parent != origin.CameraFloorOffsetObject.transform ||
                !origin.Camera.transform.IsChildOf(calibration))
                throw new InvalidOperationException("The assigned Height Calibration parent is not the expected camera/hand parent. No files changed.");
            var references = rig.GetComponent<VRRigReferences>();
            if (references == null || references.leftHand == null || references.rightHand == null ||
                !references.leftHand.IsChildOf(calibration) || !references.rightHand.IsChildOf(calibration))
                throw new InvalidOperationException("The tracked hands are not under the assigned Height Calibration parent. No files changed.");
            // The existing project requests Floor tracking. Do not reinterpret Device-origin tracking.
            var mode = new SerializedObject(origin).FindProperty("m_RequestedTrackingOriginMode");
            if (mode == null || mode.intValue != 2)
                throw new InvalidOperationException("The current XR Origin does not request Floor tracking. No files changed; inspect its configuration first.");

            backup = Path.Combine(Project, "AvatarRepairBackups", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(backup);
            foreach (string path in paths)
            {
                string destination = Path.Combine(backup, path);
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                File.Copy(Path.Combine(Project, path), destination);
                string meta = Path.Combine(Project, path + ".meta");
                if (File.Exists(meta)) File.Copy(meta, destination + ".meta");
            }
            File.WriteAllText(Path.Combine(backup, "manifest.json"), JsonUtility.ToJson(new Manifest { paths = paths }, true));
            EditorPrefs.SetString(BackupPreference, backup);
            EditorApplication.LockReloadAssemblies(); locked = true;
            AssetDatabase.StartAssetEditing(); editing = true;
            mutationStarted = true;
            // Remove only the old custom translation. Preserve input, movement, menus, target offsets and model scale.
            Vector3 p = calibration.localPosition;
            p.y = 0f;
            calibration.localPosition = p;
            PrefabUtility.SaveAsPrefabAsset(rig, RigPath, out bool saved);
            if (!saved) throw new IOException("Could not save the existing VR Player prefab.");
            File.WriteAllText(Path.Combine(Project, comfort), File.ReadAllText(Path.Combine(Project, Sources + "PlayerComfortCalibration.cs.txt")));
            File.WriteAllText(Path.Combine(Project, rootFollow), File.ReadAllText(Path.Combine(Project, Sources + "TTAvatarRootFollow.cs.txt")));
            Debug.Log("[Player Height Repair] Applied to existing scripts and VR Player prefab. Removed custom height normalization and avatar-to-camera calibration coupling. Existing movement, networking variables, model scale and IK target settings preserved. Unity will recompile. Test the current game before making further avatar changes. Backup: " + backup);
        }
        catch (Exception error)
        {
            if (rig != null) { PrefabUtility.UnloadPrefabContents(rig); rig = null; }
            if (mutationStarted && backup != null)
            {
                try { RestoreBytes(backup); }
                catch (Exception rollback) { Debug.LogError("[Player Height Repair] Restore failed: " + rollback.Message + ". Backup: " + backup); }
            }
            Debug.LogError("[Player Height Repair] " + error.Message);
            throw;
        }
        finally
        {
            if (rig != null) PrefabUtility.UnloadPrefabContents(rig);
            if (editing) AssetDatabase.StopAssetEditing();
            if (locked) EditorApplication.UnlockReloadAssemblies();
            AssetDatabase.Refresh();
        }
    }
    [MenuItem("Tools/Triple Threat/Restore Last Player Height Repair")]
    public static void Restore()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Stop Play Mode and close Prefab Mode first.");
        string backup = EditorPrefs.GetString(BackupPreference, "");
        if (string.IsNullOrEmpty(backup) || !File.Exists(Path.Combine(backup, "manifest.json")))
            throw new IOException("No repair backup is recorded for this project.");
        EditorApplication.LockReloadAssemblies();
        AssetDatabase.StartAssetEditing();
        try { RestoreBytes(backup); }
        finally
        {
            AssetDatabase.StopAssetEditing();
            EditorApplication.UnlockReloadAssemblies();
            AssetDatabase.Refresh();
        }
        Debug.Log("[Player Height Repair] Restored original script/prefab bytes from " + backup);
    }
    private static void RestoreBytes(string directory)
    {
        var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(Path.Combine(directory, "manifest.json")));
        foreach (string path in manifest.paths)
            File.Copy(Path.Combine(directory, path), Path.Combine(Project, path), true);
    }
    private static string FindScript(string name)
    {
        var paths = AssetDatabase.FindAssets(name + " t:MonoScript").Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => Path.GetFileName(p) == name + ".cs").ToArray();
        if (paths.Length != 1) throw new InvalidOperationException("Expected exactly one existing " + name + ".cs; found " + paths.Length + ". No files changed.");
        return paths[0];
    }
}
#endif
