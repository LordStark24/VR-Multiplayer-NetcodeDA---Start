#if UNITY_EDITOR
using System;
using System.Text;
using UnityEditor;
using UnityEngine;

// Editor-only diagnostic. Does not change the rig, avatar, or colliders.
public class TTAvatarHeightCheckWindow : EditorWindow
{
    [SerializeField] private GameObject localVRPlayer;
    [SerializeField] private SkinnedMeshRenderer dummyBodyMesh;
    private string report = "";
    private Vector2 scroll;

    [MenuItem("Tools/Triple Threat/Check Avatar Height")]
    private static void Open()
    {
        var window = GetWindow<TTAvatarHeightCheckWindow>("Avatar Height");
        window.minSize = new Vector2(430f, 300f);
    }

    private void OnGUI()
    {
        EditorGUILayout.HelpBox("During Play Mode, assign the LOCAL VR Player from the Hierarchy. " +
            "This reports collider heights below the camera and makes no changes.", MessageType.Info);
        localVRPlayer = (GameObject)EditorGUILayout.ObjectField(
            "Local VR Player", localVRPlayer, typeof(GameObject), true);
        dummyBodyMesh = (SkinnedMeshRenderer)EditorGUILayout.ObjectField(
            "Dummy Body Mesh", dummyBodyMesh, typeof(SkinnedMeshRenderer), true);

        using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || localVRPlayer == null))
        {
            if (GUILayout.Button("Measure Height"))
                Measure();
        }

        scroll = EditorGUILayout.BeginScrollView(scroll);
        EditorGUILayout.TextArea(report, GUILayout.ExpandHeight(true));
        EditorGUILayout.EndScrollView();
    }

    private void Measure()
    {
        Transform rig = localVRPlayer.transform;
        Camera camera = localVRPlayer.GetComponentInChildren<Camera>(true);
        if (camera == null)
        {
            report = "No camera found under the assigned object.";
            return;
        }

        var text = new StringBuilder();
        text.AppendLine("READ-ONLY HEIGHT CHECK");
        text.AppendLine("Rig root world Y: " + rig.position.y.ToString("F4"));
        text.AppendLine("Camera world Y: " + camera.transform.position.y.ToString("F4"));
        text.AppendLine("Camera height relative to rig: " +
            rig.InverseTransformPoint(camera.transform.position).y.ToString("F4"));
        text.AppendLine("Rig world scale: " + rig.lossyScale.ToString("F4"));

        var controller = localVRPlayer.GetComponent<CharacterController>();
        if (controller != null && controller.enabled)
            text.AppendLine("Controller bounds bottom world Y: " + controller.bounds.min.y.ToString("F4"));

        Transform offset = rig.Find("Camera Offset");
        Transform calibration = rig.Find("Camera Offset/Height Calibration");
        if (offset != null)
            text.AppendLine("Camera Offset local Y: " + offset.localPosition.y.ToString("F4"));
        if (calibration != null)
            text.AppendLine("Height Calibration local Y: " + calibration.localPosition.y.ToString("F4"));

        // Include all layers, then explicitly filter known player geometry.
        // This also finds floors incorrectly placed on Ignore Raycast.
        Vector3 start = camera.transform.position + Vector3.up * 0.05f;
        RaycastHit[] hits = Physics.RaycastAll(start, Vector3.down, 10f, ~0, QueryTriggerInteraction.Ignore);
        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        int playerLayer = LayerMask.NameToLayer("PlayerHitbox");
        int found = 0;
        text.AppendLine();
        text.AppendLine("SURFACES BELOW CAMERA (nearest first)");
        foreach (RaycastHit hit in hits)
        {
            Transform t = hit.collider.transform;
            if (t.IsChildOf(rig) || (playerLayer >= 0 && t.gameObject.layer == playerLayer))
                continue;
            // Ignore network avatar geometry even if a collider has the wrong layer.
            if (HasNetworkPlayerAncestor(t))
                continue;
            if (++found > 8) break;

            text.AppendLine(Path(t));
            text.AppendLine("  Surface world Y: " + hit.point.y.ToString("F4"));
            text.AppendLine("  Camera above surface: " +
                (camera.transform.position.y - hit.point.y).ToString("F4") + " m");
            text.AppendLine("  Rig root above surface: " +
                (rig.position.y - hit.point.y).ToString("F4") + " m");
            text.AppendLine("  Surface normal Y: " + hit.normal.y.ToString("F3"));
            MeshRenderer floorRenderer = hit.collider.GetComponent<MeshRenderer>();
            if (floorRenderer != null && floorRenderer.enabled)
            {
                text.AppendLine("  Visible mesh bounds top world Y: " +
                    floorRenderer.bounds.max.y.ToString("F4"));
                text.AppendLine("  Bounds top minus collider hit Y: " +
                    (floorRenderer.bounds.max.y - hit.point.y).ToString("F4") + " m");
            }
        }
        if (found == 0)
            text.AppendLine("No eligible collider hit. Stand over the floor and measure again.");
        text.AppendLine();
        text.AppendLine("Check the surface names: furniture can be hit before the floor.");
        text.AppendLine("Mesh bounds top represents the surface only for a flat, horizontal floor tile.");
        MeasureDummyMesh(text, rig);
        report = text.ToString();
        Debug.Log("[Avatar Height]\n" + report, localVRPlayer);
    }

    private void MeasureDummyMesh(StringBuilder text, Transform rig)
    {
        text.AppendLine();
        text.AppendLine("POSED DUMMY MESH");
        if (dummyBodyMesh == null)
        {
            text.AppendLine("Assign the spawned dummy body's Skinned Mesh Renderer, then measure again.");
            return;
        }
        if (!dummyBodyMesh.gameObject.scene.IsValid() || dummyBodyMesh.sharedMesh == null)
        {
            text.AppendLine("Assign the runtime mesh from the Hierarchy, not a prefab asset.");
            return;
        }

        Mesh baked = new Mesh();
        try
        {
            // Bake the current animated/IK pose in renderer-local coordinates.
            // false excludes Transform scale; TransformPoint applies that once.
            dummyBodyMesh.BakeMesh(baked, false);
            Vector3[] vertices = baked.vertices;
            if (vertices.Length == 0)
            {
                text.AppendLine("No posed vertices available.");
                return;
            }
            Vector3 lowest = new Vector3(0f, float.PositiveInfinity, 0f);
            foreach (Vector3 vertex in vertices)
            {
                Vector3 world = dummyBodyMesh.transform.TransformPoint(vertex);
                if (world.y < lowest.y) lowest = world;
            }

            text.AppendLine("Mesh: " + Path(dummyBodyMesh.transform));
            text.AppendLine("Lowest posed vertex world position: " + lowest.ToString("F4"));
            text.AppendLine("Lowest vertex minus rig root Y: " + (lowest.y - rig.position.y).ToString("F4") + " m");

            // Sample environment directly below that vertex, not at the head's X/Z.
            RaycastHit[] feetHits = Physics.RaycastAll(
                lowest + Vector3.up * 1f, Vector3.down, 3f, ~0, QueryTriggerInteraction.Ignore);
            Array.Sort(feetHits, (a, b) => a.distance.CompareTo(b.distance));
            int playerLayer = LayerMask.NameToLayer("PlayerHitbox");
            bool foundSurface = false;
            foreach (RaycastHit hit in feetHits)
            {
                Transform t = hit.collider.transform;
                if (t.IsChildOf(rig) ||
                    (playerLayer >= 0 && t.gameObject.layer == playerLayer) ||
                    HasNetworkPlayerAncestor(t) ||
                    t == dummyBodyMesh.transform || t.IsChildOf(dummyBodyMesh.transform))
                    continue;

                text.AppendLine("Surface beneath lowest vertex: " + Path(t));
                text.AppendLine("  Collider surface world Y: " + hit.point.y.ToString("F4"));
                text.AppendLine("  Lowest vertex minus collider surface: " +
                    (lowest.y - hit.point.y).ToString("F4") + " m");
                MeshRenderer floor = hit.collider.GetComponent<MeshRenderer>();
                if (floor != null && floor.enabled)
                    text.AppendLine("  Lowest vertex minus visible bounds top: " +
                        (lowest.y - floor.bounds.max.y).ToString("F4") + " m");
                foundSurface = true;
                break;
            }
            if (!foundSurface)
                text.AppendLine("No eligible surface found for comparison.");
            text.AppendLine("Negative differences indicate geometry below the measured surface.");
            text.AppendLine("Stand still and upright: the lowest body vertex is expected to be on a foot. " +
                "This is a single-pose mesh measurement, not a foot-bone pivot or a walking-cycle test.");
        }
        catch (Exception exception)
        {
            text.AppendLine("Could not measure posed mesh: " + exception.Message);
        }
        finally
        {
            DestroyImmediate(baked);
        }
    }

    private static bool HasNetworkPlayerAncestor(Transform t)
    {
        while (t != null)
        {
            foreach (MonoBehaviour component in t.GetComponents<MonoBehaviour>())
                if (component != null && component.GetType().Name == "NetworkPlayer")
                    return true;
            t = t.parent;
        }
        return false;
    }

    private static string Path(Transform t)
    {
        string path = t.name;
        while (t.parent != null)
        {
            t = t.parent;
            path = t.name + "/" + path;
        }
        return path;
    }
}
#endif
