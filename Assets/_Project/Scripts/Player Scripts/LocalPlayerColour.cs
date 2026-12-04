using UnityEngine;
using Unity.Netcode;

public class LocalPlayerColour : MonoBehaviour
{
    [SerializeField] private Renderer[] localAvatarRenderers;

    private NetworkPlayerColour colourSource;
    private MaterialPropertyBlock propertyBlock;

    private Color appliedColour;
    private bool colourApplied;

    private static readonly int BaseColourId =
        Shader.PropertyToID("_BaseColor");

    private static readonly int ColourId =
        Shader.PropertyToID("_Color");

    private void Awake()
    {
        propertyBlock = new MaterialPropertyBlock();
    }

    private void Update()
    {
        var network = NetworkManager.Singleton;

        var player = network != null && network.IsListening
            ? network.LocalClient?.PlayerObject
            : null;

        var source = player != null
            ? player.GetComponent<NetworkPlayerColour>()
            : null;

        if (source != colourSource)
        {
            colourSource = source;
            colourApplied = false;
        }

        if (colourSource == null || !colourSource.IsSpawned)
            return;

        Color colour = colourSource.CurrentColour;

        if (colourApplied && appliedColour == colour)
            return;

        ApplyColour(colour);

        appliedColour = colour;
        colourApplied = true;
    }

    private void ApplyColour(Color colour)
    {
        if (localAvatarRenderers == null)
            return;

        foreach (Renderer avatarRenderer in localAvatarRenderers)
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