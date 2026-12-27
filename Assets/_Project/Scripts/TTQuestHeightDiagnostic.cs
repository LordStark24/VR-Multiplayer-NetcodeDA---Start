using System;
using System.Text;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Temporary diagnostic: attach ONLY to the persistent local VR Player root.
// It reads geometry and creates a display; it does not move the player/avatar.
[DefaultExecutionOrder(10000)]
[DisallowMultipleComponent]
public class TTQuestHeightDiagnostic : MonoBehaviour
{
    [SerializeField] private Camera headCamera;
    [SerializeField, Min(0.2f)] private float sampleInterval = 0.5f;
    [SerializeField] private bool writeSnapshotsToLog;

    private GameObject panel;
    private Text label;
    private Font font;
    private Mesh posedMesh;
    private NetworkObject avatar;
    private SkinnedMeshRenderer body;
    private float nextSample;
    private int playerLayer;

    private void Awake()
    {
        if (headCamera == null)
            headCamera = GetComponentInChildren<Camera>(true);
        playerLayer = LayerMask.NameToLayer("PlayerHitbox");
        posedMesh = new Mesh { name = "Temporary diagnostic posed mesh" };
    }

    private void OnEnable()
    {
        nextSample = 0f;
        if (panel != null) panel.SetActive(true);
    }

    private void LateUpdate()
    {
        if (headCamera == null)
        {
            headCamera = GetComponentInChildren<Camera>(true);
            if (headCamera == null) return;
        }
        if (panel == null) BuildPanel();
        if (Time.unscaledTime < nextSample) return;
        nextSample = Time.unscaledTime + sampleInterval;

        try
        {
            string snapshot = Measure();
            label.text = snapshot;
            if (writeSnapshotsToLog)
                Debug.Log("[Quest Height]\n" + snapshot, this);
        }
        catch (Exception exception)
        {
            label.text = "HEIGHT CHECK\nCould not measure:\n" + exception.Message;
        }
    }

    private string Measure()
    {
        var text = new StringBuilder();
        text.AppendLine("HEIGHT CHECK — metres; negative foot gap = below surface");
        text.AppendLine(Application.version + " | " + SceneManager.GetActiveScene().name);
        text.AppendLine("Snapshot time: " + Time.unscaledTime.ToString("F1") + " s");

        Vector3 eye = headCamera.transform.position;
        text.AppendLine("World Y: rig " + F(transform.position.y) + " | camera " + F(eye.y));
        var controller = GetComponent<CharacterController>();
        if (controller != null && controller.enabled)
            text.AppendLine("Controller bottom Y: " + F(controller.bounds.min.y));

        if (FindSurface(eye + Vector3.up * 0.05f, 10f, out RaycastHit floor))
        {
            text.AppendLine("Below head: " + ShortPath(floor.collider.transform));
            text.AppendLine("Floor collider Y: " + F(floor.point.y));
            text.AppendLine("Eye above floor: " + F(eye.y - floor.point.y));
            text.AppendLine("Rig above floor: " + F(transform.position.y - floor.point.y));
            var visibleFloor = floor.collider.GetComponent<MeshRenderer>();
            if (visibleFloor != null && visibleFloor.enabled)
                text.AppendLine("Visible bounds top Y: " + F(visibleFloor.bounds.max.y) + " (flat tile only)");
        }
        else text.AppendLine("Below head: no environment collider found.");

        FindLocalBody();
        if (body == null || body.sharedMesh == null)
        {
            text.AppendLine("Waiting for local network AvatarVisual/Dummy mesh...");
            return text.ToString();
        }

        body.BakeMesh(posedMesh, false);
        Vector3[] vertices = posedMesh.vertices;
        if (vertices.Length == 0)
        {
            text.AppendLine("Dummy mesh has no posed vertices.");
            return text.ToString();
        }

        Vector3 lowest = new Vector3(0f, float.PositiveInfinity, 0f);
        foreach (Vector3 vertex in vertices)
        {
            Vector3 point = body.transform.TransformPoint(vertex);
            if (point.y < lowest.y) lowest = point;
        }
        text.AppendLine("Lowest posed dummy vertex Y: " + F(lowest.y));
        if (FindSurface(lowest + Vector3.up, 3f, out RaycastHit footFloor))
        {
            text.AppendLine("Below mesh: " + ShortPath(footFloor.collider.transform));
            text.AppendLine("Mesh gap above collider: " + F(lowest.y - footFloor.point.y));
            var visibleFloor = footFloor.collider.GetComponent<MeshRenderer>();
            if (visibleFloor != null && visibleFloor.enabled)
                text.AppendLine("Mesh gap above visible bounds: " + F(lowest.y - visibleFloor.bounds.max.y));
        }
        else text.AppendLine("Below mesh: no environment collider found.");

        text.AppendLine("Stand upright for foot check; hands below feet affect mesh minimum.");
        return text.ToString();
    }

    private void FindLocalBody()
    {
        NetworkManager manager = NetworkManager.Singleton;
        NetworkObject current = manager != null && manager.IsListening
            ? manager.LocalClient?.PlayerObject : null;
        if (current != avatar)
        {
            avatar = current;
            body = null;
        }
        if (body != null || avatar == null) return;
        Transform visual = avatar.transform.Find("AvatarVisual");
        if (visual == null) return;
        Transform dummy = visual.Find("Dummy");
        if (dummy != null) body = dummy.GetComponent<SkinnedMeshRenderer>();
    }

    private bool FindSurface(Vector3 start, float distance, out RaycastHit result)
    {
        RaycastHit[] hits = Physics.RaycastAll(start, Vector3.down, distance, ~0, QueryTriggerInteraction.Ignore);
        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        foreach (RaycastHit hit in hits)
        {
            Transform t = hit.collider.transform;
            if (t.IsChildOf(transform) ||
                (playerLayer >= 0 && t.gameObject.layer == playerLayer) ||
                t.GetComponentInParent<NetworkObject>() != null)
                continue;
            result = hit;
            return true;
        }
        result = default;
        return false;
    }

    private void BuildPanel()
    {
        panel = new GameObject("Temporary Quest Height Diagnostic", typeof(RectTransform), typeof(Canvas));
        panel.layer = LayerMask.NameToLayer("UI");
        panel.transform.SetParent(headCamera.transform, false);
        panel.transform.localPosition = new Vector3(0f, 0.12f, Mathf.Max(0.85f, headCamera.nearClipPlane + 0.2f));
        panel.transform.localRotation = Quaternion.identity;
        panel.transform.localScale = Vector3.one * 0.001f;
        var canvas = panel.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = headCamera;
        canvas.overrideSorting = true;
        canvas.sortingOrder = 10000;
        panel.GetComponent<RectTransform>().sizeDelta = new Vector2(760f, 440f);

        GameObject background = new GameObject("Background", typeof(RectTransform), typeof(Image));
        background.layer = panel.layer;
        var backRect = background.GetComponent<RectTransform>();
        backRect.SetParent(panel.transform, false);
        backRect.anchorMin = Vector2.zero;
        backRect.anchorMax = Vector2.one;
        backRect.offsetMin = backRect.offsetMax = Vector2.zero;
        var image = background.GetComponent<Image>();
        image.color = new Color(0f, 0f, 0f, 0.75f);
        image.raycastTarget = false;

        GameObject content = new GameObject("Readings", typeof(RectTransform), typeof(Text));
        content.layer = panel.layer;
        var rect = content.GetComponent<RectTransform>();
        rect.SetParent(panel.transform, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(14f, 12f);
        rect.offsetMax = new Vector2(-14f, -12f);
        label = content.GetComponent<Text>();
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        label.font = font;
        label.fontSize = 20;
        label.color = Color.white;
        label.alignment = TextAnchor.UpperLeft;
        label.horizontalOverflow = HorizontalWrapMode.Wrap;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        label.raycastTarget = false;
    }

    private static string F(float value) => value.ToString("F4");

    private static string ShortPath(Transform t)
    {
        return t.parent != null ? t.parent.name + "/" + t.name : t.name;
    }

    private void OnDisable()
    {
        if (panel != null) panel.SetActive(false);
    }

    private void OnDestroy()
    {
        if (panel != null) Destroy(panel);
        if (posedMesh != null) Destroy(posedMesh);
    }
}
