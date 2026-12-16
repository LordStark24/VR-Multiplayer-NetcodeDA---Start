using Unity.Netcode;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

[RequireComponent(typeof(NetworkObject))]
[RequireComponent(typeof(XRGrabInteractable))]
public class BazookaHandedAssembly : NetworkBehaviour
{
    [SerializeField] private Transform handedAssembly;
    [SerializeField] private Transform gripPoint;
    [SerializeField] private Transform ammoText;

    private NetworkVariable<bool> leftHanded = new(
        false,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    private XRGrabInteractable grab;
    private BoxCollider weaponCollider;

    private Vector3 originalScale;
    private Vector3 originalAmmoScale;
    private Vector3 originalColliderCenter;

    private bool ready;
    private bool hasApplied;
    private bool appliedLeft;

    public Transform GripPoint => gripPoint;

    private void Awake()
    {
        grab = GetComponent<XRGrabInteractable>();
        weaponCollider = GetComponent<BoxCollider>();

        if (handedAssembly == null ||
            handedAssembly == transform ||
            gripPoint == null ||
            !gripPoint.IsChildOf(handedAssembly))
        {
            Debug.LogError(
                "[Bazooka Mirror] Assign HandedAssembly and " +
                "its original GripPoint.", this);
            return;
        }

        if (ammoText != null &&
            !ammoText.IsChildOf(handedAssembly))
        {
            Debug.LogError(
                "[Bazooka Mirror] AmmoText must be under HandedAssembly.",
                this);
            return;
        }

        originalScale = handedAssembly.localScale;

        if (ammoText != null)
            originalAmmoScale = ammoText.localScale;

        if (weaponCollider != null)
            originalColliderCenter = weaponCollider.center;

        ready = true;
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();
        leftHanded.OnValueChanged += OnHandChanged;
        ApplyMirror(leftHanded.Value);
    }

    public override void OnNetworkDespawn()
    {
        leftHanded.OnValueChanged -= OnHandChanged;
        base.OnNetworkDespawn();
    }

    public bool SetHeldHand(bool useLeftHand)
    {
        if (!ready || !isActiveAndEnabled)
            return false;

        // Apply immediately for the grabbing player.
        ApplyMirror(useLeftHand);

        // Ownership can arrive after the initial grab.
        // The transformer calls this again while held.
        if (IsSpawned && IsOwner &&
            leftHanded.Value != useLeftHand)
        {
            leftHanded.Value = useLeftHand;
        }

        return true;
    }

    private void OnHandChanged(bool previous, bool current)
    {
        if (grab == null || !grab.isSelected)
            ApplyMirror(current);
    }

    private void LateUpdate()
    {
        // Observers and released weapons follow the shared state.
        if (IsSpawned && grab != null && !grab.isSelected)
            ApplyMirror(leftHanded.Value);
    }

    private void ApplyMirror(bool useLeftHand)
    {
        if (!ready ||
            (hasApplied && appliedLeft == useLeftHand))
            return;

        float sign = useLeftHand ? -1f : 1f;

        handedAssembly.localScale = new Vector3(
            originalScale.x * sign,
            originalScale.y,
            originalScale.z);

        if (weaponCollider != null)
        {
            weaponCollider.center = new Vector3(
                originalColliderCenter.x * sign,
                originalColliderCenter.y,
                originalColliderCenter.z);
        }

        // Cancel the text's reflection so digits remain readable.
        if (ammoText != null)
        {
            ammoText.localScale = new Vector3(
                originalAmmoScale.x * sign,
                originalAmmoScale.y,
                originalAmmoScale.z);
        }

        appliedLeft = useLeftHand;
        hasApplied = true;
    }
}