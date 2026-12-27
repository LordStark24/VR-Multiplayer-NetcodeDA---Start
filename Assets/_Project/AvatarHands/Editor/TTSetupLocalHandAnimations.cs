using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;

public sealed class TTSetupLocalHandAnimations : EditorWindow
{
    private Animator target;
    private InputActionAsset inputs;
    private float open = 0.5f, closed = -0.85f, thumbOpen = 0.25f, thumbClosed = -0.5f;
    private const string LayerPrefix = "TT Hands ";

    [MenuItem("Tools/Triple Threat/Set Up Local Hand Animations")]
    private static void ShowSetup()
    {
        var window = GetWindow<TTSetupLocalHandAnimations>("Local Hand Animations");
        window.minSize = new Vector2(440, 360);
        window.UseSelection();
    }

    private void UseSelection()
    {
        if (Selection.activeGameObject == null) return;
        target = Selection.activeGameObject.GetComponent<Animator>();
        if (target == null) target = Selection.activeGameObject.GetComponentInParent<Animator>();
        if (target != null) inputs = FindRigInputs(target);
    }

    private static bool HasActions(InputActionAsset asset) => asset != null &&
        TTLocalHandAnimator.ActionPaths.All(path => asset.FindAction(path, false) != null);

    // Inspect references on ancestors, including Input Action Manager's serialized
    // action-asset list, without depending on a version-specific XRI namespace.
    private static InputActionAsset FindRigInputs(Animator animator)
    {
        var matches = new HashSet<InputActionAsset>();
        foreach (MonoBehaviour component in animator.GetComponentsInParent<MonoBehaviour>(true))
        {
            if (component == null || component is TTLocalHandAnimator) continue;
            var serialized = new SerializedObject(component);
            var iterator = serialized.GetIterator();
            while (iterator.NextVisible(true))
                if (iterator.propertyType == SerializedPropertyType.ObjectReference &&
                    iterator.objectReferenceValue is InputActionAsset candidate && HasActions(candidate))
                    matches.Add(candidate);
        }
        return matches.Count == 1 ? matches.First() : null;
    }

    private void OnGUI()
    {
        EditorGUILayout.HelpBox("Select the LOCAL Dummy. This copies its walking controller and adds finger-only Animator layers. Height, VRIK targets, XR locomotion and interactors are left unchanged.", MessageType.Info);
        target = (Animator)EditorGUILayout.ObjectField("Local Dummy Animator", target, typeof(Animator), true);
        if (GUILayout.Button("Use Selected Dummy")) UseSelection();
        inputs = (InputActionAsset)EditorGUILayout.ObjectField("Rig Input Actions", inputs, typeof(InputActionAsset), false);
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Starting pose values (editable generated clips)", EditorStyles.boldLabel);
        open = EditorGUILayout.Slider("Fingers open", open, -1, 1);
        closed = EditorGUILayout.Slider("Fingers closed", closed, -1, 1);
        thumbOpen = EditorGUILayout.Slider("Thumb open", thumbOpen, -1, 1);
        thumbClosed = EditorGUILayout.Slider("Thumb closed", thumbClosed, -1, 1);
        EditorGUILayout.Space();
        string error = Validate();
        if (error != null) EditorGUILayout.HelpBox(error, MessageType.Warning);
        using (new EditorGUI.DisabledScope(error != null))
            if (GUILayout.Button("Create and Assign Local Hand Animations", GUILayout.Height(32)))
            {
                try { Build(); }
                catch (Exception ex) { Debug.LogException(ex); EditorUtility.DisplayDialog("Local Hand Setup", ex.Message, "OK"); }
            }
        EditorGUILayout.HelpBox("Automatic: grip curls thumb/middle/ring/little; trigger curls index. Also creates Open, Fist, Point and Thumbs-Up states per hand. Optional gesture buttons are assigned explicitly afterward. Object grabbing is not added by this tool.", MessageType.None);
    }

    private string Validate()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return "Exit Play Mode before setup.";
        if (target == null || EditorUtility.IsPersistent(target)) return "Select the local Dummy instance in the scene.";
        if (target.avatar == null || !target.avatar.isValid || !target.avatar.isHuman) return "The Dummy needs its valid Humanoid Avatar.";
        if (!(target.runtimeAnimatorController is AnimatorController)) return "The Dummy needs its working Animator Controller assigned.";
        if (!HasActions(inputs)) return "Assign the SAME XRI input asset enabled by this rig; all four Select/Activate Value actions must exist.";
        if (target.GetBoneTransform(HumanBodyBones.LeftIndexProximal) == null ||
            target.GetBoneTransform(HumanBodyBones.RightIndexProximal) == null) return "Both index fingers must be mapped in the Humanoid Avatar.";
        return null;
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int slash = path.LastIndexOf('/');
        string parent = path.Substring(0, slash);
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, path.Substring(slash + 1));
    }

    private void Build()
    {
        string error = Validate();
        if (error != null) throw new InvalidOperationException(error);
        var original = (AnimatorController)target.runtimeAnimatorController;
        string sourcePath = AssetDatabase.GetAssetPath(original);
        if (string.IsNullOrEmpty(sourcePath)) throw new InvalidOperationException("Save the walking controller as an asset first.");
        string parent = "Assets/_Project/Animations";
        EnsureFolder(parent);
        string folder = AssetDatabase.GenerateUniqueAssetPath(parent + "/LocalHandAnimations");
        EnsureFolder(folder);
        string controllerPath = folder + "/LocalVR_WithHands.controller";
        if (!AssetDatabase.CopyAsset(sourcePath, controllerPath)) throw new InvalidOperationException("Could not copy the walking controller.");
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);

        // A rerun replaces only our own layers/parameters in the NEW controller copy.
        controller.layers = controller.layers.Where(l => !l.name.StartsWith(LayerPrefix, StringComparison.Ordinal)).ToArray();
        controller.parameters = controller.parameters.Where(p => !p.name.StartsWith(TTLocalHandAnimator.Prefix, StringComparison.Ordinal)).ToArray();
        foreach (string side in new[] { "Left", "Right" })
        {
            controller.AddParameter(TTLocalHandAnimator.Prefix + side + "Grip", AnimatorControllerParameterType.Float);
            controller.AddParameter(TTLocalHandAnimator.Prefix + side + "Trigger", AnimatorControllerParameterType.Float);
            controller.AddParameter(TTLocalHandAnimator.Prefix + side + "Pose", AnimatorControllerParameterType.Int);
            AddHand(controller, folder, side);
        }
        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Set up local hand Animator");
        Undo.RecordObject(target, "Assign hand Animator controller");
        target.runtimeAnimatorController = controller;
        // Existing Apply Root Motion, Avatar, update/culling settings are preserved.
        var driver = target.GetComponent<TTLocalHandAnimator>();
        bool newDriver = driver == null;
        if (newDriver) driver = Undo.AddComponent<TTLocalHandAnimator>(target.gameObject);
        Undo.RecordObject(driver, "Configure local hand input");
        RuntimeAnimatorController previous = !newDriver && driver.PreviousController != null ? driver.PreviousController : original;
        driver.Configure(inputs, previous);
        driver.enabled = true;

        // One system owns finger animation. Keep optional reference objects intact.
        foreach (MonoBehaviour component in target.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (component == null) continue;
            string type = component.GetType().FullName;
            if (type == "RootMotion.FinalIK.HandPoser" || type == "TTLocalHumanoidFingerInput")
            {
                Undo.RecordObject(component, "Disable unused finger writer");
                component.enabled = false;
                PrefabUtility.RecordPrefabInstancePropertyModifications(component);
            }
        }
        PrefabUtility.RecordPrefabInstancePropertyModifications(target);
        PrefabUtility.RecordPrefabInstancePropertyModifications(driver);
        EditorUtility.SetDirty(driver);
        EditorSceneManager.MarkSceneDirty(target.gameObject.scene);
        Undo.CollapseUndoOperations(group);
        Selection.activeGameObject = target.gameObject;
        EditorGUIUtility.PingObject(controller);
        EditorUtility.DisplayDialog("Local Hand Animations Ready", "Assigned the copied controller with left/right finger layers and local input. Save your scene, then test grip/trigger. Use Left Pose/Right Pose on TT Local Hand Animator to preview Open, Fist, Point and ThumbsUp. Extra gesture-button references remain unassigned until you choose their controls.", "OK");
    }

    private void AddHand(AnimatorController controller, string folder, string side)
    {
        var mask = new AvatarMask { name = side + " Fingers Only" };
        for (int i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
            mask.SetHumanoidBodyPartActive((AvatarMaskBodyPart)i, false);
        mask.SetHumanoidBodyPartActive(side == "Left" ? AvatarMaskBodyPart.LeftFingers : AvatarMaskBodyPart.RightFingers, true);
        AssetDatabase.CreateAsset(mask, folder + "/" + side + "Fingers.mask");
        var sm = new AnimatorStateMachine { name = LayerPrefix + side };
        AssetDatabase.AddObjectToAsset(sm, controller);

        AnimationClip relaxed = CreateClip(folder, side, "Open", false, false, false);
        AnimationClip point = CreateClip(folder, side, "Point", true, false, false);
        AnimationClip trigger = CreateClip(folder, side, "Trigger", false, true, false);
        AnimationClip fist = CreateClip(folder, side, "Fist", true, true, false);
        AnimationClip thumbs = CreateClip(folder, side, "ThumbsUp", true, true, true);
        var tree = new BlendTree {
            name = side + " Grip And Trigger", blendType = BlendTreeType.FreeformCartesian2D,
            blendParameter = TTLocalHandAnimator.Prefix + side + "Grip",
            blendParameterY = TTLocalHandAnimator.Prefix + side + "Trigger", useAutomaticThresholds = false
        };
        AssetDatabase.AddObjectToAsset(tree, controller);
        tree.children = new[] {
            new ChildMotion { motion = relaxed, position = new Vector2(0,0), timeScale = 1 },
            new ChildMotion { motion = point, position = new Vector2(1,0), timeScale = 1 },
            new ChildMotion { motion = trigger, position = new Vector2(0,1), timeScale = 1 },
            new ChildMotion { motion = fist, position = new Vector2(1,1), timeScale = 1 }
        };
        Motion[] motions = { tree, relaxed, fist, point, thumbs };
        string[] names = { "Automatic", "Open", "Fist", "Point", "ThumbsUp" };
        for (int i = 0; i < motions.Length; i++)
        {
            AnimatorState state = sm.AddState(names[i], new Vector3(250, i * 65, 0));
            state.motion = motions[i];
            state.writeDefaultValues = false;
            if (i == 0) sm.defaultState = state;
            AnimatorStateTransition transition = sm.AddAnyStateTransition(state);
            transition.hasExitTime = false;
            transition.hasFixedDuration = true;
            transition.duration = 0.08f;
            transition.canTransitionToSelf = false;
            transition.AddCondition(AnimatorConditionMode.Equals, i, TTLocalHandAnimator.Prefix + side + "Pose");
        }
        controller.AddLayer(new AnimatorControllerLayer {
            name = LayerPrefix + side, defaultWeight = 1, avatarMask = mask,
            blendingMode = AnimatorLayerBlendingMode.Override, syncedLayerIndex = -1,
            stateMachine = sm, iKPass = false
        });
    }

    private AnimationClip CreateClip(string folder, string side, string poseName, bool grip, bool trigger, bool thumbsUp)
    {
        var clip = new AnimationClip { name = side + "_" + poseName, frameRate = 30 };
        foreach (string finger in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
        {
            bool curl = finger == "Index" ? trigger : grip;
            float value = finger == "Thumb" ? (thumbsUp ? 0.9f : (curl ? thumbClosed : thumbOpen)) : (curl ? closed : open);
            for (int joint = 1; joint <= 3; joint++)
                AnimationUtility.SetEditorCurve(clip,
                    EditorCurveBinding.FloatCurve("", typeof(Animator), side + "Hand." + finger + "." + joint + " Stretched"),
                    AnimationCurve.Constant(0, 1, value));
            AnimationUtility.SetEditorCurve(clip,
                EditorCurveBinding.FloatCurve("", typeof(Animator), side + "Hand." + finger + ".Spread"),
                AnimationCurve.Constant(0, 1, thumbsUp && finger == "Thumb" ? 0.5f : 0));
        }
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        AssetDatabase.CreateAsset(clip, folder + "/" + clip.name + ".anim");
        return clip;
    }

    [MenuItem("Tools/Triple Threat/Restore Previous Walking Controller")]
    private static void Restore()
    {
        var selected = Selection.activeGameObject;
        var driver = selected != null ? selected.GetComponent<TTLocalHandAnimator>() : null;
        if (driver == null || driver.PreviousController == null)
        {
            EditorUtility.DisplayDialog("Restore Walking Controller", "Select the local Dummy with TT Local Hand Animator.", "OK");
            return;
        }
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var animator = driver.GetComponent<Animator>();
        Undo.RecordObject(animator, "Restore walking controller");
        Undo.RecordObject(driver, "Disable local hand input");
        animator.runtimeAnimatorController = driver.PreviousController;
        driver.enabled = false;
        PrefabUtility.RecordPrefabInstancePropertyModifications(animator);
        PrefabUtility.RecordPrefabInstancePropertyModifications(driver);
        EditorSceneManager.MarkSceneDirty(animator.gameObject.scene);
    }
}
