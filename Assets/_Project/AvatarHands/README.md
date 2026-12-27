# Local hand Animator setup

This installs an editor setup window and a small local Animator input bridge.
It does not include third-party animation clips or Final IK source.

## Install and run

1. Exit Play Mode. Import `TripleThreat_LocalHandAnimator.unitypackage` using Assets > Import Package > Custom Package.
2. Let Unity compile. If compilation fails, do not run setup; report the first Console error.
3. Select the existing scene Dummy, whose walking controller already works.
4. Open Tools > Triple Threat > Set Up Local Hand Animations.
5. The window locates the selected Dummy and searches its ancestors for the existing XRI input asset. If Rig Input Actions is blank, assign the exact asset already listed on XR Origin's Input Action Manager. Do not create another input asset.
6. Click Create and Assign Local Hand Animations. Save the scene.

## What setup changes

- Copies the assigned Animator Controller to a new project-owned folder beneath Assets/_Project/Animations/LocalHandAnimations. A repeated run uses a new folder.
- Preserves existing walking states and adds two override layers, each masked to one hand's fingers only.
- Creates Humanoid muscle animation clips for Open, Point, Trigger-only, Fist and ThumbsUp. These are editable starting poses, not custom-fitted weapon grips.
- Creates a 2D grip/trigger blend tree for each hand plus explicit Open/Fist/Point/ThumbsUp states.
- Adds TTLocalHandAnimator and connects it to the existing input asset.
- Disables HandPoser components under this Dummy and the earlier TTLocalHumanoidFingerInput if present, so they do not compete with Animator finger layers. Reference hand objects are left intact.
- Leaves VRIK settings and targets, avatar scale, camera height, locomotion providers, root-motion option, collision settings, and XR interactors unchanged.
- Saves assets and marks the scene dirty. Save the scene yourself. It does not apply prefab overrides to source prefab assets.

## Existing input mapping

| Animator control | Existing XRI input |
| --- | --- |
| Left grip | XRI Left Interaction/Select Value |
| Left index curl | XRI Left Interaction/Activate Value |
| Right grip | XRI Right Interaction/Select Value |
| Right index curl | XRI Right Interaction/Activate Value |

Grip curls the thumb, middle, ring and little fingers; trigger curls the index finger. Grip without trigger produces a pointing pose; grip plus trigger produces a fist. Releasing opens the fingers.

In the simulator, select a controller and use its existing G/T grip/trigger controls. This package does not change simulator bindings.

## Explicit gestures and buttons

On TT Local Hand Animator, Left Pose and Right Pose can be changed during Play Mode to preview gestures. Return each to Automatic for ordinary input.

Optional Left Buttons and Right Buttons fields accept InputActionReferences for hold-to-gesture ThumbsUp, Point and Fist. Use actions enabled by the existing Input Action Manager. No physical gesture buttons are guessed or rebound by setup. Explicit Pose overrides take priority; otherwise optional held buttons use ThumbsUp > Point > Fist priority, then automatic curling.

For UI buttons or other UnityEvents, connect these public methods with an integer argument:

- SetLeftPose(int) / SetRightPose(int)
- 0 Automatic; 1 Open; 2 Fist; 3 Point; 4 ThumbsUp
- ReleaseLeftPose() / ReleaseRightPose() return the corresponding hand to Automatic.

This is the integration point for deliberate gestures. Button selection still needs to be made with the user so existing jump/run/menu/weapon controls are not silently reused.

## Test and limits

Check that input curls each hand's fingers independently and that walking still animates. Preview Point and ThumbsUp. The generated muscle values may need visual tuning for this Dummy; edit the generated clips or regenerate from the setup window with different open/closed values.

Only source/API checks and package-integrity checks were possible in the assistant workspace. Unity compilation, Animator evaluation, pose appearance and Quest input require testing in the user's Unity project. Do not treat the package as runtime-verified.

Object grabbing, weapon-specific attachment poses, two-hand constraints, running/jumping animation additions, and networking are separate remaining tasks. No grabbing or firing behaviour is added by this package.

## Return to the previous controller

Outside Play Mode select Dummy and use Tools > Triple Threat > Restore Previous Walking Controller, then save. This restores the saved original controller reference and disables TTLocalHandAnimator. It leaves generated assets for inspection. The original controller asset was never modified. HandPosers remain disabled; their earlier Weight 0 state can be restored manually if returning to that unfinished workflow.
