using System.Collections;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

[RequireComponent(typeof(WeaponPickup))]
[RequireComponent(typeof(XRSimpleInteractable))]
public class WeaponPickupGrab : MonoBehaviour
{
    [SerializeField] private Collider pickupCollider;

    private WeaponPickup pickup;
    private XRSimpleInteractable displayInteractable;
    private XRBaseInteractor requestingHand;

    private bool handingOff;

    private void Awake()
    {
        pickup = GetComponent<WeaponPickup>();

        displayInteractable =
            GetComponent<XRSimpleInteractable>();
    }

    private void OnEnable()
    {
        displayInteractable.selectEntered.AddListener(
            OnDisplaySelected);

        pickup.LocalWeaponSpawned += OnWeaponSpawned;
    }

    private void OnDisable()
    {
        displayInteractable.selectEntered.RemoveListener(
            OnDisplaySelected);

        pickup.LocalWeaponSpawned -= OnWeaponSpawned;

        requestingHand = null;
    }

    private void Update()
    {
        bool available = pickup.IsAvailable && !handingOff;

        if (displayInteractable.enabled != available)
            displayInteractable.enabled = available;

        if (pickupCollider != null &&
            pickupCollider.enabled != available)
        {
            pickupCollider.enabled = available;
        }
    }

    private void OnDisplaySelected(SelectEnterEventArgs args)
    {
        if (!pickup.IsAvailable)
            return;

        var hand = args.interactorObject as XRBaseInteractor;

        if (hand == null)
            return;

        requestingHand = hand;

        pickup.RequestPickup();
    }

    private void OnWeaponSpawned(GameObject weaponObject)
    {
        XRBaseInteractor hand = requestingHand;
        requestingHand = null;

        // Inspector test collection has no requesting hand.
        if (hand == null)
            return;

        handingOff = true;

        var manager = hand.interactionManager;

        // Explicitly release the stationary pickup display.
        if (manager != null)
        {
            for (int i = hand.interactablesSelected.Count - 1;
                 i >= 0; i--)
            {
                var selected = hand.interactablesSelected[i];

                if (ReferenceEquals(selected, displayInteractable))
                {
                    manager.SelectExit(
                        (IXRSelectInteractor)hand,
                        selected);
                }
            }
        }

        displayInteractable.enabled = false;

        if (pickupCollider != null)
            pickupCollider.enabled = false;

        StartCoroutine(GrabSpawnedWeapon(weaponObject, hand));
    }

    private IEnumerator GrabSpawnedWeapon(
        GameObject weaponObject,
        XRBaseInteractor hand)
    {
        // Let the display release and new weapon registration finish.
        yield return null;

        if (weaponObject != null &&
            hand != null &&
            hand.isActiveAndEnabled)
        {
            var weaponGrab =
                weaponObject.GetComponent<XRGrabInteractable>();

            var manager = hand.interactionManager;

            if (weaponGrab != null &&
                weaponGrab.isActiveAndEnabled &&
                !weaponGrab.isSelected &&
                manager != null)
            {
                if (!hand.hasSelection)
                {
                    manager.SelectEnter(
                        (IXRSelectInteractor)hand,
                        (IXRSelectInteractable)weaponGrab);

                    if (!weaponGrab.isSelected)
                    {
                        Debug.LogWarning(
                            "[Weapon Pickup] Weapon spawned, but XR " +
                            "selection into the requesting hand failed.",
                            weaponObject);
                    }
                }
                else
                {
                    Debug.LogWarning(
                        "[Weapon Pickup] Requesting hand is still " +
                        "selecting another interactable.",
                        this);
                }
            }
        }

        handingOff = false;
    }
}