using UnityEngine;
using Unity.Netcode;

[RequireComponent(typeof(NetworkObject))]
public class NetworkPlayerColour : NetworkBehaviour
{
    // Remembers this client's colour across scene/session changes.
    // Resets when the application closes.
    private static int rememberedColourSlot = -1;

    // -2 = waiting for the owner to initialize.
    // -1 = no previous colour.
    private NetworkVariable<int> preferredColourSlot = new(
        -2,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    public int PreferredColourSlot => preferredColourSlot.Value;

    [Header("Avatar Renderers")]
    [SerializeField] private Renderer[] avatarRenderers;

    private NetworkVariable<Color> playerColour = new(
        Color.white,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    public Color CurrentColour => playerColour.Value;

    private PlayerColourManager colourManager;
    private MaterialPropertyBlock propertyBlock;
    private float nextManagerSearch;

    private static readonly int BaseColourId =
        Shader.PropertyToID("_BaseColor");

    private static readonly int ColourId =
        Shader.PropertyToID("_Color");

    private void Awake()
    {
        propertyBlock = new MaterialPropertyBlock();
    }

    public override void OnNetworkSpawn()
    {
        playerColour.OnValueChanged += OnColourChanged;

        if (IsOwner)
            preferredColourSlot.Value = rememberedColourSlot;

        ApplyColour(playerColour.Value);
    }

    public override void OnNetworkDespawn()
    {
        playerColour.OnValueChanged -= OnColourChanged;
        colourManager = null;
    }

    private void Update()
    {
        if (!IsSpawned || !IsOwner)
            return;

        if (colourManager == null || !colourManager.IsSpawned)
        {
            if (Time.unscaledTime < nextManagerSearch)
                return;

            nextManagerSearch = Time.unscaledTime + 0.5f;

            colourManager =
                Object.FindFirstObjectByType<PlayerColourManager>();
        }

        if (colourManager == null || !colourManager.IsSpawned)
            return;

        if (colourManager.TryGetColour(
        NetworkObjectId, out Color assignedColour))
        {
            int slot = colourManager.GetAssignedSlot(NetworkObjectId);

            if (slot >= 0)
                rememberedColourSlot = slot;

            if (playerColour.Value != assignedColour)
                playerColour.Value = assignedColour;
        }
    }

    private void OnColourChanged(Color previous, Color current)
    {
        ApplyColour(current);
    }

    private void ApplyColour(Color colour)
    {
        if (avatarRenderers == null)
            return;

        foreach (Renderer avatarRenderer in avatarRenderers)
        {
            if (avatarRenderer == null)
                continue;

            Material[] materials = avatarRenderer.sharedMaterials;

            for (int i = 0; i < materials.Length; i++)
            {
                Material material = materials[i];

                if (material == null)
                    continue;

                propertyBlock.Clear();
                avatarRenderer.GetPropertyBlock(propertyBlock, i);

                if (material.HasProperty(BaseColourId))
                    propertyBlock.SetColor(BaseColourId, colour);

                if (material.HasProperty(ColourId))
                    propertyBlock.SetColor(ColourId, colour);

                avatarRenderer.SetPropertyBlock(propertyBlock, i);
            }
        }
    }
}