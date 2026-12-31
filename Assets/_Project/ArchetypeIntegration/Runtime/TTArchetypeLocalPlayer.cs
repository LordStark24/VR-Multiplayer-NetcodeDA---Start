using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using QFS;
using RootMotion.FinalIK;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

// LOCAL test integration. Uses only the package's public API. No network writes.
// All persistent interaction objects stay outside QFS's pooled character bodies.
[DefaultExecutionOrder(-1200), DisallowMultipleComponent]
public sealed class TTArchetypeLocalPlayer : MonoBehaviour
{
    [Header("Appearance")]
    public TextAsset initialRecipe;
    public bool loadSavedAppearance;
    [Tooltip("A separate test save; never replaces your existing player settings.")]
    public string saveName = "TT_Archetype_Local_Test.json";
    [Header("Avatar size")]
    [Tooltip("On each appearance build, match the generated character's neutral head-to-foot skeleton height to the reference Dummy. Scales only Archetype Visual. Keep its saved Transform Scale at 1,1,1.")]
    public bool matchDummyHeight = true;
    public float AppliedAvatarScale { get; private set; } = 1f;
    [Header("Visual hand fit only; weapon grip frames stay fixed")]
    public Vector3 leftWristEuler;
    public Vector3 rightWristEuler;
    [Tooltip("Forward/back visual wrist adjustment around the tracked controller's local X axis. Test small positive/negative values on Quest. The weapon grip remains fixed.")]
    [Range(-60f, 60f)] public float leftWristPitchDegrees;
    [Range(-60f, 60f)] public float rightWristPitchDegrees;
    [Tooltip("Local avatar only. Collapses the head and its child bones after animation/IK; restores their authored scale before the next update. Does not hide an entire merged body renderer.")]
    public bool hideLocalHead = true;
    [Tooltip("Rotation around this character's measured wrist-to-palm axis. Positive/negative direction must be checked on Quest. GripAttach remains unchanged.")]
    [Range(-180f, 180f)] public float leftWristRollDegrees;
    [Range(-180f, 180f)] public float rightWristRollDegrees;
    [Header("Weapon grip calibration - offsets from the existing Dummy grip")]
    [Tooltip("Metres along the ORIGINAL left grip's local X/Y/Z axes. Zero preserves the captured Dummy grip. Moves the weapon attachment, not the visual hand.")]
    public Vector3 leftGripPositionOffset;
    [Tooltip("Degrees around the ORIGINAL left grip's local axes (Unity Euler rotation). Zero preserves its captured orientation.")]
    public Vector3 leftGripRotationOffset;
    [Tooltip("Metres along the ORIGINAL right grip's local X/Y/Z axes. Zero preserves the captured Dummy grip. Moves the weapon attachment, not the visual hand.")]
    public Vector3 rightGripPositionOffset;
    [Tooltip("Degrees around the ORIGINAL right grip's local axes (Unity Euler rotation). Zero preserves its captured orientation.")]
    public Vector3 rightGripRotationOffset;
    [Header("Assigned by the Editor setup command")]
    public CharacterSpawner spawner;
    public VRIK dummyIK;
    public TTLocalHandAnimator dummyFingers;
    public PlayerComfortCalibration comfort;
    public Behaviour oldCalibrationBridge;
    public XRDirectInteractor leftInteractor;
    public XRDirectInteractor rightInteractor;
    public Transform wristMenu;
    public Transform wristHealth;

    public bool IsApplying { get; private set; }
    public bool IsReady { get; private set; }
    public VRIK ActiveIK { get; private set; }
    public Animator ActiveAnimator { get; private set; }
    public event Action<string> AppearanceApplied;

    private Hand left, right;
    private Transform parking, headTarget, leftTarget, rightTarget;
    private readonly List<OriginalTransform> originals = new List<OriginalTransform>();
    private readonly List<Follow> follows = new List<Follow>();
    private RuntimeAnimatorController controller;
    private string fingerSettings;
    private bool captured, bridgeEnabled, oldIkEnabled;
    private float fallbackHeadHeight;
    private float referenceSkeletonHeight, referenceFootHeight;
    private Vector3 originalVisualHostScale;
    private Vector3 fallbackHeadOffset;
    private TTArchetypeIKLoop loop;
    private TTArchetypeLocalHeadVisibility headVisibility;
    private GameObject generatedBody;
    private string lastAppliedJson;
    private HandDescription fittedLeft, fittedRight;
    private Vector3 appliedLeftEuler, appliedRightEuler;
    private float appliedLeftRoll, appliedRightRoll, appliedLeftPitch, appliedRightPitch;
    private bool hasAppliedHandFit;
    private Vector3 appliedLeftGripPosition, appliedLeftGripRotation, appliedRightGripPosition, appliedRightGripRotation;
    private bool hasAppliedGripOffsets;

    private sealed class Hand
    {
        public Transform bone, tracking, grip;
        public XRDirectInteractor interactor;
        public Quaternion targetRotation, anatomy;
        public Vector3 gripPosition;
        public Quaternion gripRotation;
        public bool enabled;
    }
    private sealed class Follow
    {
        public Transform item, bone;
        public Vector3 position;
        public Quaternion rotation;
        public Vector3 worldScale;
        public bool rotationOnlyOffset;
        public Vector3 originalOffset;
    }
    private sealed class OriginalTransform
    {
        public Transform item, parent;
        public Vector3 position, scale;
        public Quaternion rotation;
        public void Restore()
        {
            if (item == null || parent == null) return;
            item.SetParent(parent, false);
            item.localPosition = position; item.localRotation = rotation; item.localScale = scale;
        }
    }

    private void Awake()
    {
        try
        {
            ValidateSetup();
            originalVisualHostScale = spawner.transform.localScale;
            MeasureSkeleton(dummyIK.references.head, dummyIK.references.leftFoot, dummyIK.references.rightFoot,
                out referenceSkeletonHeight, out referenceFootHeight);
            controller = dummyFingers.GetComponent<Animator>().runtimeAnimatorController;
            fingerSettings = JsonUtility.ToJson(dummyFingers);
            left = CaptureHand(dummyIK.references.leftHand, dummyIK.solver.leftArm.target, leftInteractor,
                dummyIK.solver.leftArm.wristToPalmAxis, dummyIK.solver.leftArm.palmToThumbAxis);
            right = CaptureHand(dummyIK.references.rightHand, dummyIK.solver.rightArm.target, rightInteractor,
                dummyIK.solver.rightArm.wristToPalmAxis, dummyIK.solver.rightArm.palmToThumbAxis);
            Remember(left.grip); Remember(right.grip);
            Remember(leftInteractor.transform); Remember(rightInteractor.transform);
            Remember(wristMenu); Remember(wristHealth);
            CaptureWristUI(wristMenu); CaptureWristUI(wristHealth);
            fallbackHeadHeight = transform.InverseTransformPoint(dummyIK.references.head.position).y;
            fallbackHeadOffset = dummyIK.solver.spine.headTarget.localPosition;
            oldIkEnabled = dummyIK.enabled;
            bridgeEnabled = oldCalibrationBridge != null && oldCalibrationBridge.enabled;
            captured = true;
            // Suppress the old geometry submission; the new body supplies its own geometry.
            if (oldCalibrationBridge != null) oldCalibrationBridge.enabled = false;
            spawner.enabled = false; // This adapter owns spawning, including asynchronous completion.
            spawner.FaceAndGaze = false;
            spawner.UseCharacterIdle = false;
            spawner.PhysicsMode = CharacterPhysicsMode.Disabled;
            spawner.ControllerSetting = controller;
            parking = Child(transform, "Archetype Persistent Attachments");
            headTarget = Child(dummyIK.solver.spine.headTarget.parent, "Archetype Head Target");
            leftTarget = Child(left.tracking, "Archetype Left Hand Target");
            rightTarget = Child(right.tracking, "Archetype Right Hand Target");
            loop = gameObject.AddComponent<TTArchetypeIKLoop>();
            loop.Owner = this;
            headVisibility = gameObject.AddComponent<TTArchetypeLocalHeadVisibility>();
            headVisibility.Owner = this;
        }
        catch (Exception e)
        {
            if (captured) RecoverDummy(e.Message);
            else Debug.LogError("[Archetype IK] Setup stopped: " + e.Message, this);
            enabled = false;
        }
    }

    // This class runs before package Update, Animator evaluation and VRIK. Never
    // let a hidden render pose become the next frame's animation/calibration pose.
    private void Update()
    {
        if (headVisibility != null) headVisibility.RestoreForAnimation();
    }

    private async void Start()
    {
        if (!captured) return;
        try
        {
            string json = initialRecipe != null ? initialRecipe.text : null;
            if (loadSavedAppearance && File.Exists(SavePath())) json = File.ReadAllText(SavePath());
            if (string.IsNullOrWhiteSpace(json))
                throw new InvalidOperationException("Assign the saved CHARACTER recipe JSON to Initial Recipe on the local player root.");
            await ApplyRecipeAsync(json);
        }
        catch (Exception e) { RecoverDummy(e.Message); }
    }

    public string GetAppliedRecipeJson() => lastAppliedJson;

    // Use this entry point for Apply in a later VR customization menu.
    // Reject overlapping builds and appearance changes while either hand holds an object.
    public async Task<bool> ApplyRecipeAsync(string json)
    {
        if (!Application.isPlaying || !captured || IsApplying || !isActiveAndEnabled) return false;
        if (leftInteractor.hasSelection || rightInteractor.hasSelection)
        {
            Debug.LogWarning("[Archetype IK] Release held objects before changing appearance.", this);
            return false;
        }
        if (string.IsNullOrWhiteSpace(json)) return false;
        IsApplying = true;
        try
        {
            StopSolving();
            IsReady = false;
            leftInteractor.enabled = rightInteractor.enabled = false;
            ParkPersistentObjects();
            dummyIK.enabled = false;
            if (oldCalibrationBridge != null) oldCalibrationBridge.enabled = false;
            spawner.gameObject.SetActive(true);
            // First implementation deliberately uses a clean build on Apply. This avoids
            // measuring a previously crouched/solved skeleton as the new neutral pose.
            // Persistent gameplay objects were parked BEFORE QFS releases its old body.
            spawner.DeleteCharacter();
            // Return to the authored host scale BEFORE QFS builds another neutral character.
            // Otherwise repeated Apply operations would compound the previous size correction.
            spawner.transform.localScale = originalVisualHostScale;
            AppliedAvatarScale = 1f;
            spawner.ControllerSetting = controller;
            GameObject result = await spawner.SpawnCharacterFromJsonAsync(json);
            if (this == null || !isActiveAndEnabled) return false;
            if (result == null) throw new InvalidOperationException("The package rejected the recipe. See the preceding package error.");
            BindGeneratedCharacter();
            lastAppliedJson = spawner.GetRecipeJson();
            if (string.IsNullOrEmpty(lastAppliedJson)) throw new InvalidOperationException("The package did not return a completed appearance recipe.");
            Debug.Log("[Archetype IK] Local character bound. Tracking, grips and wrist UI retained. Test with Build And Run to Quest.", this);
        }
        catch (Exception e)
        {
            if (this != null) RecoverDummy(e.Message);
            return false;
        }
        finally { if (this != null) IsApplying = false; }
        // A subscriber cannot invalidate a successfully completed binding.
        try { AppearanceApplied?.Invoke(lastAppliedJson); }
        catch (Exception e) { Debug.LogException(e, this); }
        return true;
    }

    public void SaveAppearance()
    {
        if (!IsReady || IsApplying || string.IsNullOrEmpty(lastAppliedJson)) return;
        try
        {
            File.WriteAllText(SavePath(), lastAppliedJson);
            Debug.Log("[Archetype IK] Test appearance saved locally.", this);
        }
        catch (Exception e) { Debug.LogError("[Archetype IK] Save failed: " + e.Message, this); }
    }

    [ContextMenu("Apply Initial Recipe (Play Mode)")]
    private async void ApplyInitialRecipe()
    {
        if (initialRecipe != null) await ApplyRecipeAsync(initialRecipe.text);
    }
    [ContextMenu("Save Appearance (Play Mode)")]
    private void SaveFromMenu() => SaveAppearance();

    private string SavePath()
    {
        if (string.IsNullOrEmpty(saveName) || Path.GetFileName(saveName) != saveName || !saveName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Save Name must be a plain .json filename.");
        return Path.Combine(Application.persistentDataPath, saveName);
    }

    private void ValidateSetup()
    {
        if (spawner == null || dummyIK == null || dummyFingers == null || comfort == null ||
            leftInteractor == null || rightInteractor == null || wristMenu == null || wristHealth == null)
            throw new InvalidOperationException("Run the Editor setup command on the duplicate local player.");
        if (!dummyIK.references.isFilled || dummyIK.solver.spine.headTarget == null ||
            dummyIK.solver.leftArm.target == null || dummyIK.solver.rightArm.target == null)
            throw new InvalidOperationException("The working Dummy references and tracking targets must remain assigned.");
        if (!dummyIK.transform.IsChildOf(transform) || !spawner.transform.IsChildOf(transform) ||
            spawner.transform.IsChildOf(dummyIK.transform) || comfort.gameObject != gameObject)
            throw new InvalidOperationException("Keep the Spawner under the local root, outside the Dummy.");
        var a = dummyFingers.GetComponent<Animator>();
        if (a == null || !a.isHuman || a.runtimeAnimatorController == null)
            throw new InvalidOperationException("The working Dummy needs its Humanoid Animator and hand-animation controller.");
        RequireUnit(transform); RequireUnit(dummyIK.solver.spine.headTarget.parent);
        RequireUnit(spawner.transform);
        RequireUnit(dummyIK.references.leftHand); RequireUnit(dummyIK.references.rightHand);
    }

    private static Hand CaptureHand(Transform bone, Transform target, XRDirectInteractor interactor, Vector3 palm, Vector3 thumb)
    {
        Transform grip = interactor.attachTransform;
        if (grip == null || grip == interactor.transform || target.parent == null)
            throw new InvalidOperationException("Each Direct Interactor needs its existing explicit GripAttach child.");
        RequireUnit(target.parent);
        Vector3 position; Quaternion rotation;
        if (grip.IsChildOf(bone))
        {
            position = target.localPosition + target.localRotation * bone.InverseTransformPoint(grip.position);
            rotation = target.localRotation * Quaternion.Inverse(bone.rotation) * grip.rotation;
        }
        else if (grip.IsChildOf(target.parent))
        {
            position = target.parent.InverseTransformPoint(grip.position);
            rotation = Quaternion.Inverse(target.parent.rotation) * grip.rotation;
        }
        else throw new InvalidOperationException("GripAttach must be under the Dummy hand or its tracked hand parent.");
        return new Hand
        {
            bone = bone,
            tracking = target.parent,
            grip = grip,
            interactor = interactor,
            targetRotation = target.localRotation,
            anatomy = Anatomy(palm, thumb),
            gripPosition = position,
            gripRotation = rotation,
            enabled = interactor.enabled
        };
    }

    private void Remember(Transform t)
    {
        originals.Add(new OriginalTransform
        {
            item = t,
            parent = t.parent,
            position = t.localPosition,
            rotation = t.localRotation,
            scale = t.localScale
        });
    }
    private void CaptureWristUI(Transform item)
    {
        if (!item.IsChildOf(left.bone)) throw new InvalidOperationException(item.name + " must be attached to the Dummy's left hand for this setup.");
        // Store a rotation-relative displacement in metres, independent of imported bone scale.
        Vector3 offset = Quaternion.Inverse(left.bone.rotation) * (item.position - left.bone.position);
        follows.Add(new Follow
        {
            item = item,
            bone = left.bone,
            position = offset,
            originalOffset = offset,
            rotationOnlyOffset = true,
            rotation = Quaternion.Inverse(left.bone.rotation) * item.rotation,
            worldScale = item.lossyScale
        });
    }

    private void ParkPersistentObjects()
    {
        // Preserve the captured Dummy grip as a baseline; calibration never mutates it.
        hasAppliedGripOffsets = false;
        RefreshGripOffsets();
        leftInteractor.transform.SetParent(parking, true);
        rightInteractor.transform.SetParent(parking, true);
        foreach (var f in follows) f.item.SetParent(parking, true);
    }
    private static void PlaceGrip(Hand h, Vector3 positionOffset, Vector3 rotationOffset)
    {
        if (h.grip.parent != h.tracking) h.grip.SetParent(h.tracking, false);
        // Offset axes use the original grip frame; rotating the grip does not swing
        // its position offset around the controller. This keeps calibration independent.
        h.grip.localPosition = h.gripPosition + h.gripRotation * positionOffset;
        h.grip.localRotation = h.gripRotation * Quaternion.Euler(rotationOffset);
        h.grip.localScale = Vector3.one;
    }

    private void RefreshGripOffsets()
    {
        if (hasAppliedGripOffsets && appliedLeftGripPosition == leftGripPositionOffset &&
            appliedLeftGripRotation == leftGripRotationOffset &&
            appliedRightGripPosition == rightGripPositionOffset &&
            appliedRightGripRotation == rightGripRotationOffset) return;
        PlaceGrip(left, leftGripPositionOffset, leftGripRotationOffset);
        PlaceGrip(right, rightGripPositionOffset, rightGripRotationOffset);
        appliedLeftGripPosition = leftGripPositionOffset; appliedLeftGripRotation = leftGripRotationOffset;
        appliedRightGripPosition = rightGripPositionOffset; appliedRightGripRotation = rightGripRotationOffset;
        hasAppliedGripOffsets = true;
    }

    private void BindGeneratedCharacter()
    {
        var candidates = spawner.GetComponentsInChildren<Animator>(false);
        Animator a = null;
        foreach (var candidate in candidates)
        {
            if (!candidate.isHuman) continue;
            if (a != null) throw new InvalidOperationException("More than one active Humanoid Animator exists under the Spawner.");
            a = candidate;
        }
        if (a == null) throw new InvalidOperationException("No active Humanoid character was produced.");
        generatedBody = a.gameObject;
        VRIK ik = a.GetComponent<VRIK>();
        if (ik != null) ik.enabled = false;
        else { ik = a.gameObject.AddComponent<VRIK>(); ik.enabled = false; }
        // These are package cosmetic writers, not input or gameplay components.
        foreach (var behaviour in spawner.GetComponentsInChildren<MonoBehaviour>(true))
            if (behaviour != null && (behaviour.GetType().FullName == "QFS.IdleHands" ||
                behaviour.GetType().FullName == "QFS.CharacterIdle" || behaviour.GetType().FullName == "QFS.CharacterLook"))
                behaviour.enabled = false;
        a.runtimeAnimatorController = controller;
        a.updateMode = AnimatorUpdateMode.Normal;
        a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        a.applyRootMotion = dummyFingers.GetComponent<Animator>().applyRootMotion;
        // Match physical skeleton size before measuring eyes/palms or initializing IK.
        MatchReferenceSize(a);
        // Capture anatomical offsets from the build's rest pose, before playing the shared walking controller.
        var l = DescribeHand(a, true);
        var r = DescribeHand(a, false);
        Transform head = a.GetBoneTransform(HumanBodyBones.Head);
        Transform eyeL = a.GetBoneTransform(HumanBodyBones.LeftEye), eyeR = a.GetBoneTransform(HumanBodyBones.RightEye);
        if (head == null || eyeL == null || eyeR == null)
            throw new InvalidOperationException("The character needs mapped head and eye bones for measured eye alignment.");
        Vector3 eyes = (eyeL.position + eyeR.position) * 0.5f;
        headTarget.localPosition = Quaternion.Inverse(a.transform.rotation) * (head.position - eyes);
        headTarget.localRotation = Quaternion.Inverse(a.transform.rotation) * head.rotation;
        float headHeight = transform.InverseTransformPoint(head.position).y;
        fittedLeft = l; fittedRight = r;
        hasAppliedHandFit = false;
        RefreshHandFit();
        // UI coordinates are mapped from the original wrist's anatomical frame, not copied as raw Euler angles.
        foreach (var f in follows)
        {
            f.bone = l.bone;
            // Original values were captured once; repeated builds must not compound their rotation.
            OriginalTransform original = originals.Find(o => o.item == f.item);
            // Their original local poses are directly under the old hand in the supplied prefab.
            Quaternion map = l.anatomy * Quaternion.Inverse(left.anatomy);
            f.position = map * f.originalOffset;
            f.rotation = map * original.rotation;
        }
        // Configure the existing finger-driver type while inactive so OnEnable sees valid settings.
        bool active = a.gameObject.activeSelf;
        a.gameObject.SetActive(false);
        var fingers = a.GetComponent<TTLocalHandAnimator>();
        if (fingers == null) fingers = a.gameObject.AddComponent<TTLocalHandAnimator>();
        JsonUtility.FromJsonOverwrite(fingerSettings, fingers);
        fingers.enabled = true;
        a.gameObject.SetActive(active);
        Vector3 rootPosition = a.transform.position; Quaternion rootRotation = a.transform.rotation;
        a.Rebind(); a.Update(0);
        a.transform.SetPositionAndRotation(rootPosition, rootRotation);
        if (!VRIK.References.AutoDetectReferences(a.transform, out var references) || !references.isFilled)
            throw new InvalidOperationException("VRIK could not map all required Humanoid bones.");
        ik.references = references;
        ik.solver = new IKSolverVR();
        CopySolverSettings(dummyIK.solver, ik.solver);
        ik.solver.spine.headTarget = headTarget;
        ik.solver.leftArm.target = leftTarget; ik.solver.rightArm.target = rightTarget;
        ik.solver.SetToReferences(references);
        ik.solver.leftArm.wristToPalmAxis = l.anatomy * Vector3.forward;
        ik.solver.leftArm.palmToThumbAxis = l.anatomy * Vector3.right;
        ik.solver.rightArm.wristToPalmAxis = r.anatomy * Vector3.forward;
        ik.solver.rightArm.palmToThumbAxis = r.anatomy * Vector3.right;
        // This component stays disabled; the separate loop owns FixTransforms/Update exactly once.
        ik.solver.Initiate(a.transform);
        if (!ik.solver.initiated) throw new InvalidOperationException("VRIK solver initialization failed.");
        ActiveIK = ik; ActiveAnimator = a;
        headVisibility.Bind(a);
        comfort.ConfigureAvatarHeight(headHeight, headTarget.localPosition);
        dummyIK.gameObject.SetActive(false);
        IsReady = true;
        // Interactors are enabled after the first solved pose, never at stale build coordinates.
    }

    private void MeasureSkeleton(Transform head, Transform leftFoot, Transform rightFoot,
        out float height, out float footHeight)
    {
        if (head == null || leftFoot == null || rightFoot == null)
            throw new InvalidOperationException("Size matching requires mapped Head, Left Foot and Right Foot bones.");
        footHeight = (transform.InverseTransformPoint(leftFoot.position).y +
            transform.InverseTransformPoint(rightFoot.position).y) * 0.5f;
        height = transform.InverseTransformPoint(head.position).y - footHeight;
        if (float.IsNaN(height) || float.IsInfinity(height) || height <= 0.1f)
            throw new InvalidOperationException("Cannot measure a valid neutral head-to-foot skeleton height.");
    }

    private void MatchReferenceSize(Animator a)
    {
        if (!a.transform.IsChildOf(spawner.transform) || a.transform == spawner.transform)
            throw new InvalidOperationException("The generated Animator must be a child of Archetype Visual.");
        Transform head = a.GetBoneTransform(HumanBodyBones.Head);
        Transform footL = a.GetBoneTransform(HumanBodyBones.LeftFoot);
        Transform footR = a.GetBoneTransform(HumanBodyBones.RightFoot);
        MeasureSkeleton(head, footL, footR, out float beforeHeight, out float beforeFootHeight);
        if (!matchDummyHeight) return;
        float factor = referenceSkeletonHeight / beforeHeight;
        if (float.IsNaN(factor) || float.IsInfinity(factor) || factor <= 0f)
            throw new InvalidOperationException("Cannot calculate a valid avatar size correction.");
        // This host contains generated visual content only. It never contains tracked devices,
        // GripAttach objects or the persistent wrist menu/health attachments.
        spawner.transform.localScale = originalVisualHostScale * factor;
        MeasureSkeleton(head, footL, footR, out float afterHeight, out float afterFootHeight);
        // Preserve the reference neutral foot plane as well as its head-to-foot span.
        a.transform.position += transform.TransformVector(Vector3.up * (referenceFootHeight - afterFootHeight));
        MeasureSkeleton(head, footL, footR, out afterHeight, out afterFootHeight);
        if (Mathf.Abs(afterHeight - referenceSkeletonHeight) > 0.001f ||
            Mathf.Abs(afterFootHeight - referenceFootHeight) > 0.001f)
            throw new InvalidOperationException("Avatar size matching did not reach the reference skeleton dimensions.");
        AppliedAvatarScale = factor;
        Debug.Log($"[Archetype Size] Dummy head-to-foot: {referenceSkeletonHeight:F3} m | " +
            $"Generated before: {beforeHeight:F3} m | Matched: {afterHeight:F3} m | " +
            $"Visual scale multiplier: {factor:F4}", this);
    }

    private struct HandDescription { public Transform bone; public Vector3 position; public Quaternion anatomy; }
    private static HandDescription DescribeHand(Animator a, bool isLeft)
    {
        Transform hand = a.GetBoneTransform(isLeft ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
        HumanBodyBones[] ids = isLeft ? new[] { HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftMiddleProximal,
            HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftLittleProximal } : new[] { HumanBodyBones.RightIndexProximal,
            HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightRingProximal, HumanBodyBones.RightLittleProximal };
        if (hand == null) throw new InvalidOperationException("Missing hand bone.");
        Vector3 knuckles = Vector3.zero;
        foreach (var id in ids)
        {
            var b = a.GetBoneTransform(id);
            if (b == null) throw new InvalidOperationException("Missing finger bone: " + id);
            knuckles += hand.InverseTransformPoint(b.position) * 0.25f;
        }
        var thumb = a.GetBoneTransform(isLeft ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal);
        if (thumb == null) throw new InvalidOperationException("Missing thumb bone.");
        return new HandDescription
        {
            bone = hand,
            position = knuckles * 0.5f,
            anatomy = Anatomy(knuckles, hand.InverseTransformPoint(thumb.position) - knuckles * 0.5f)
        };
    }
    private static Quaternion Anatomy(Vector3 fingers, Vector3 thumb)
    {
        Vector3 z = fingers.normalized;
        Vector3 x = Vector3.ProjectOnPlane(thumb, z).normalized;
        if (z.sqrMagnitude < 0.9f || x.sqrMagnitude < 0.9f)
            throw new InvalidOperationException("Cannot determine this hand's anatomical directions.");
        return Quaternion.LookRotation(z, Vector3.Cross(z, x));
    }
    private void FitHand(Hand old, Transform bone, Vector3 palm, Quaternion anatomy, Transform target, Vector3 euler, float rollDegrees, float pitchDegrees)
    {
        // Euler compatibility is retained for existing settings. The new roll
        // explicitly uses the wrist's actual longitudinal axis, not an assumed X/Y/Z.
        Quaternion roll = Quaternion.AngleAxis(rollDegrees, anatomy * Vector3.forward);
        // Pre-multiply in the tracked controller frame, so pitch does not depend on
        // this avatar's imported wrist axes or left/right bone mirroring.
        Quaternion pitch = Quaternion.AngleAxis(-pitchDegrees, Vector3.right);
        Quaternion rotation = pitch * old.targetRotation * old.anatomy * Quaternion.Inverse(anatomy) * Quaternion.Euler(euler) * roll;
        target.localRotation = rotation;
        Vector3 scaledPalm = Quaternion.Inverse(bone.rotation) * bone.TransformVector(palm);
        target.localPosition = old.gripPosition - rotation * scaledPalm;
        // The collider follows the solved visual palm; its explicitly assigned attach follows tracking independently.
        var existing = directFollows.Find(f => f.item == old.interactor.transform);
        if (existing == null) { existing = new Follow { item = old.interactor.transform, worldScale = old.interactor.transform.lossyScale }; directFollows.Add(existing); }
        existing.bone = bone; existing.position = palm;
        existing.rotation = Quaternion.Inverse(rotation) * old.gripRotation;
    }
    private readonly List<Follow> directFollows = new List<Follow>();

    private static void CopySolverSettings(IKSolverVR source, IKSolverVR target)
    {
        target.IKPositionWeight = source.IKPositionWeight; target.LOD = source.LOD; target.plantFeet = source.plantFeet;
        target.spine.headClampWeight = source.spine.headClampWeight;
        target.spine.minHeadHeight = source.spine.minHeadHeight;
        target.spine.bodyPosStiffness = source.spine.bodyPosStiffness;
        target.spine.bodyRotStiffness = source.spine.bodyRotStiffness;
        target.spine.neckStiffness = source.spine.neckStiffness;
        target.spine.rotateChestByHands = source.spine.rotateChestByHands;
        target.spine.moveBodyBackWhenCrouching = source.spine.moveBodyBackWhenCrouching;
        target.spine.maxRootAngle = source.spine.maxRootAngle;
        target.spine.rootHeadingOffset = source.spine.rootHeadingOffset;
        target.locomotion.mode = source.locomotion.mode; target.locomotion.weight = source.locomotion.weight;
        target.locomotion.moveThreshold = source.locomotion.moveThreshold;
        target.locomotion.minAnimationSpeed = source.locomotion.minAnimationSpeed;
        target.locomotion.maxAnimationSpeed = source.locomotion.maxAnimationSpeed;
        target.locomotion.animationSmoothTime = source.locomotion.animationSmoothTime;
        target.locomotion.standOffset = source.locomotion.standOffset;
        target.locomotion.rootLerpSpeedWhileMoving = source.locomotion.rootLerpSpeedWhileMoving;
        target.locomotion.rootLerpSpeedWhileStopping = source.locomotion.rootLerpSpeedWhileStopping;
        target.locomotion.rootLerpSpeedWhileTurning = source.locomotion.rootLerpSpeedWhileTurning;
        target.locomotion.maxRootOffset = source.locomotion.maxRootOffset;
        target.locomotion.maxRootAngleMoving = source.locomotion.maxRootAngleMoving;
        target.locomotion.maxRootAngleStanding = source.locomotion.maxRootAngleStanding;
        target.locomotion.stepLengthMlp = source.locomotion.stepLengthMlp;
    }

    private void RefreshHandFit()
    {
        if (hasAppliedHandFit && appliedLeftEuler == leftWristEuler && appliedRightEuler == rightWristEuler &&
            appliedLeftRoll == leftWristRollDegrees && appliedRightRoll == rightWristRollDegrees &&
            appliedLeftPitch == leftWristPitchDegrees && appliedRightPitch == rightWristPitchDegrees) return;
        FitHand(left, fittedLeft.bone, fittedLeft.position, fittedLeft.anatomy, leftTarget, leftWristEuler, leftWristRollDegrees, leftWristPitchDegrees);
        FitHand(right, fittedRight.bone, fittedRight.position, fittedRight.anatomy, rightTarget, rightWristEuler, rightWristRollDegrees, rightWristPitchDegrees);
        appliedLeftEuler = leftWristEuler; appliedRightEuler = rightWristEuler;
        appliedLeftRoll = leftWristRollDegrees; appliedRightRoll = rightWristRollDegrees;
        appliedLeftPitch = leftWristPitchDegrees; appliedRightPitch = rightWristPitchDegrees;
        hasAppliedHandFit = true;
    }

    internal void FixFrame()
    {
        if (IsReady && !IsApplying && ActiveIK != null && ActiveIK.solver.initiated)
        {
            ActiveIK.solver.FixTransforms();
            RefreshGripOffsets();
            RefreshHandFit();
        }
    }
    internal void SolveFrame()
    {
        if (!IsReady || IsApplying || ActiveIK == null || !ActiveIK.solver.initiated) return;
        ActiveIK.solver.Update();
        foreach (var f in directFollows) FollowBone(f);
        foreach (var f in follows) FollowBone(f);
        leftInteractor.enabled = left.enabled; rightInteractor.enabled = right.enabled;
    }
    private static void FollowBone(Follow f)
    {
        // UI offsets are physical distances; anatomical palm points remain bone-local.
        Vector3 position = f.rotationOnlyOffset
            ? f.bone.position + f.bone.rotation * f.position
            : f.bone.TransformPoint(f.position);
        f.item.SetPositionAndRotation(position, f.bone.rotation * f.rotation);
        // Persistent attachment parent has unit scale, so item keeps its pre-integration world dimensions.
        f.item.localScale = f.worldScale;
    }
    private void StopSolving()
    {
        if (headVisibility != null) headVisibility.ClearTarget();
        if (ActiveIK != null) ActiveIK.enabled = false;
        ActiveIK = null; ActiveAnimator = null;
    }
    private void RecoverDummy(string reason)
    {
        StopSolving(); IsReady = false;
        if (generatedBody != null) generatedBody.SetActive(false);
        spawner.gameObject.SetActive(false);
        spawner.transform.localScale = originalVisualHostScale;
        AppliedAvatarScale = 1f;
        dummyIK.gameObject.SetActive(true); dummyIK.enabled = oldIkEnabled;
        foreach (var o in originals) o.Restore();
        hasAppliedGripOffsets = false;
        leftInteractor.enabled = left.enabled; rightInteractor.enabled = right.enabled;
        if (oldCalibrationBridge != null) oldCalibrationBridge.enabled = bridgeEnabled;
        dummyIK.solver.Reset();
        comfort.ConfigureAvatarHeight(fallbackHeadHeight, fallbackHeadOffset);
        Debug.LogError("[Archetype IK] Restored the Dummy: " + reason, this);
    }
    private static Transform Child(Transform parent, string name)
    {
        var t = new GameObject(name).transform; t.SetParent(parent, false); return t;
    }
    private static void RequireUnit(Transform t)
    {
        if (t == null || (t.lossyScale - Vector3.one).sqrMagnitude > 0.0001f)
            throw new InvalidOperationException("The working tracking/hand hierarchy must have unit world scale.");
    }
}
