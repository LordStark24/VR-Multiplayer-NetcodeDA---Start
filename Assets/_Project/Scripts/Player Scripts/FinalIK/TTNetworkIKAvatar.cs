using System;
using RootMotion.FinalIK;
using Unity.Netcode;
using UnityEngine;

// Extends the existing NetworkPlayer/NetworkTransform tracking path.
// This component never moves the local XR rig or reads another player's input.
[DefaultExecutionOrder(100)]
[DisallowMultipleComponent]
public sealed class TTNetworkIKAvatar : NetworkBehaviour
{
    [SerializeField] private VRIK avatarIK;
    [SerializeField] private Animator avatarAnimator;
    [SerializeField] private Transform trackedHead;
    [SerializeField] private Renderer[] avatarRenderers;
    [SerializeField, Min(1f)] private float stateUpdatesPerSecond = 20f;
    [SerializeField, Min(0.01f)] private float remoteCurlSpeed = 12f;
    [SerializeField, Min(0.5f)] private float teleportResetDistance = 3f;

    public struct AvatarState : INetworkSerializable, IEquatable<AvatarState>
    {
        public bool Ready;
        public float FloorY;
        public byte LeftGrip, LeftTrigger, RightGrip, RightTrigger;
        public byte LeftPose, RightPose;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Ready);
            serializer.SerializeValue(ref FloorY);
            serializer.SerializeValue(ref LeftGrip);
            serializer.SerializeValue(ref LeftTrigger);
            serializer.SerializeValue(ref RightGrip);
            serializer.SerializeValue(ref RightTrigger);
            serializer.SerializeValue(ref LeftPose);
            serializer.SerializeValue(ref RightPose);
        }

        public bool Equals(AvatarState other) =>
            Ready == other.Ready && FloorY.Equals(other.FloorY) &&
            LeftGrip == other.LeftGrip && LeftTrigger == other.LeftTrigger &&
            RightGrip == other.RightGrip && RightTrigger == other.RightTrigger &&
            LeftPose == other.LeftPose && RightPose == other.RightPose;
    }

    private NetworkVariable<AvatarState> state = new NetworkVariable<AvatarState>(
        default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

    private static readonly int[] FloatParameters = {
        Animator.StringToHash("TTHands_LeftGrip"), Animator.StringToHash("TTHands_LeftTrigger"),
        Animator.StringToHash("TTHands_RightGrip"), Animator.StringToHash("TTHands_RightTrigger")
    };
    private static readonly int LeftPoseId = Animator.StringToHash("TTHands_LeftPose");
    private static readonly int RightPoseId = Animator.StringToHash("TTHands_RightPose");

    private TTLocalHandAnimator localDriver;
    private Animator localAnimator;
    private VRRigReferences boundRig;
    private float nextPublish;
    private float nextBind;
    private float sourceWarningTime;
    private bool valid;
    private bool warned;
    private bool placed;
    private bool ownedLastFrame;
    private Vector3 previousHeadPosition;

    private void Awake()
    {
        valid = avatarIK != null && avatarAnimator != null && trackedHead != null &&
            avatarIK.references.root == avatarAnimator.transform &&
            avatarIK.solver.spine.headTarget != null &&
            avatarIK.solver.leftArm.target != null && avatarIK.solver.rightArm.target != null &&
            HasFingerParameters(avatarAnimator);

        if (avatarIK != null) avatarIK.enabled = false;
        if (avatarAnimator != null) avatarAnimator.enabled = false;
        SetRenderers(false);

        if (!valid)
            Debug.LogError("[Network IK] Missing IK, tracked head, Animator or TTHands parameters. Check the prefab references.", this);
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();
        ResetBinding();
        ownedLastFrame = IsOwner;
        if (IsOwner) state.Value = default;
    }

    public override void OnNetworkDespawn()
    {
        SetRemoteVisible(false);
        ResetBinding();
        base.OnNetworkDespawn();
    }

    private void ResetBinding()
    {
        localDriver = null;
        localAnimator = null;
        boundRig = null;
        nextBind = nextPublish = 0f;
        sourceWarningTime = Time.unscaledTime + 5f;
        warned = placed = false;
    }

    private void Update()
    {
        if (!IsSpawned || !valid) return;
        if (ownedLastFrame != IsOwner)
        {
            ResetBinding();
            ownedLastFrame = IsOwner;
        }

        if (IsOwner)
        {
            // The accepted local Dummy remains the owner's only visible body.
            SetRemoteVisible(false);
            PublishLocalState();
            return;
        }

        AvatarState received = state.Value;
        if (!received.Ready || !Finite(received.FloorY))
        {
            SetRemoteVisible(false);
            placed = false;
            return;
        }

        bool reset = !placed ||
            (trackedHead.position - previousHeadPosition).sqrMagnitude > teleportResetDistance * teleportResetDistance;
        Vector3 position = avatarAnimator.transform.position;
        position.y = received.FloorY;
        if (reset)
        {
            position.x = avatarIK.solver.spine.headTarget.position.x;
            position.z = avatarIK.solver.spine.headTarget.position.z;
        }
        avatarAnimator.transform.position = position;
        previousHeadPosition = trackedHead.position;
        placed = true;

        SetRemoteVisible(true);
        if (reset) avatarIK.solver.Reset();
        ApplyFloat(FloatParameters[0], received.LeftGrip);
        ApplyFloat(FloatParameters[1], received.LeftTrigger);
        ApplyFloat(FloatParameters[2], received.RightGrip);
        ApplyFloat(FloatParameters[3], received.RightTrigger);
        avatarAnimator.SetInteger(LeftPoseId, Mathf.Clamp((int)received.LeftPose, 0, 4));
        avatarAnimator.SetInteger(RightPoseId, Mathf.Clamp((int)received.RightPose, 0, 4));
        // VRIK's existing animated locomotion owns horizontal root movement and walking parameters.
        // Only the solved local body's vertical root coordinate is replicated here.
    }

    private void PublishLocalState()
    {
        var rig = VRRigReferences.Instance;
        bool usable = rig != null && rig == boundRig && localDriver != null &&
            localDriver.isActiveAndEnabled && localAnimator != null && localAnimator.isActiveAndEnabled;

        if (!usable && Time.unscaledTime >= nextBind)
        {
            nextBind = Time.unscaledTime + 0.5f;
            boundRig = rig;
            localDriver = null;
            localAnimator = null;
            if (rig != null)
            {
                // Resolve only inside this client's local rig; never search remote player objects.
                foreach (var candidate in rig.GetComponentsInChildren<TTLocalHandAnimator>(true))
                {
                    if (!candidate.isActiveAndEnabled) continue;
                    if (localDriver != null)
                    {
                        localDriver = null; // Ambiguous source: do not silently pick one.
                        break;
                    }
                    localDriver = candidate;
                }
                if (localDriver != null)
                    localAnimator = localDriver.GetComponent<Animator>();
            }
            usable = localDriver != null && localAnimator != null && localAnimator.isActiveAndEnabled &&
                HasFingerParameters(localAnimator);
        }

        if (!usable)
        {
            if (state.Value.Ready) state.Value = default;
            if (!warned && Time.unscaledTime >= sourceWarningTime)
            {
                warned = true;
                Debug.LogWarning("[Network IK] Waiting for exactly one active TTLocalHandAnimator with the working LocalVR_WithHands controller inside VRRigReferences' local rig. Remote body remains hidden until that source exists.", this);
            }
            return;
        }

        if (Time.unscaledTime < nextPublish) return;
        nextPublish = Time.unscaledTime + 1f / Mathf.Max(1f, stateUpdatesPerSecond);
        float floorY = localDriver.transform.position.y;
        if (!Finite(floorY)) return;
        state.Value = new AvatarState
        {
            Ready = true,
            FloorY = Mathf.Round(floorY * 1000f) / 1000f,
            LeftGrip = Encode(localAnimator.GetFloat(FloatParameters[0])),
            LeftTrigger = Encode(localAnimator.GetFloat(FloatParameters[1])),
            RightGrip = Encode(localAnimator.GetFloat(FloatParameters[2])),
            RightTrigger = Encode(localAnimator.GetFloat(FloatParameters[3])),
            LeftPose = (byte)Mathf.Clamp(localAnimator.GetInteger(LeftPoseId), 0, 4),
            RightPose = (byte)Mathf.Clamp(localAnimator.GetInteger(RightPoseId), 0, 4)
        };
    }

    private static byte Encode(float value) =>
        (byte)Mathf.RoundToInt(Mathf.Clamp01(value) * 255f);

    private void ApplyFloat(int parameter, byte value) =>
        avatarAnimator.SetFloat(parameter, Mathf.MoveTowards(avatarAnimator.GetFloat(parameter),
            value / 255f, remoteCurlSpeed * Time.deltaTime));

    private void SetRemoteVisible(bool visible)
    {
        if (avatarAnimator != null) avatarAnimator.enabled = visible;
        if (avatarIK != null) avatarIK.enabled = visible;
        SetRenderers(visible);
    }

    private void SetRenderers(bool visible)
    {
        if (avatarRenderers == null) return;
        foreach (var renderer in avatarRenderers)
            if (renderer != null) renderer.enabled = visible;
    }

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private static bool HasFingerParameters(Animator animator)
    {
        if (animator == null || animator.runtimeAnimatorController == null) return false;
        foreach (int hash in FloatParameters)
            if (!HasParameter(animator, hash, AnimatorControllerParameterType.Float)) return false;
        return HasParameter(animator, LeftPoseId, AnimatorControllerParameterType.Int) &&
            HasParameter(animator, RightPoseId, AnimatorControllerParameterType.Int);
    }

    private static bool HasParameter(Animator animator, int hash, AnimatorControllerParameterType type)
    {
        foreach (var parameter in animator.parameters)
            if (parameter.nameHash == hash && parameter.type == type) return true;
        return false;
    }
}
