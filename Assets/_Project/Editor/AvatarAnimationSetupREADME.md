# Existing avatar: trigger, grip and running animations

Import this package, stop Play Mode, close Prefab Mode, then choose **Tools → Triple Threat → Setup Existing Avatar Animations**. No prefab assignments are required. Test the current game scene afterwards.

The setup edits the existing `VR Network Player IK Test.prefab`. It copies the installed RootMotion `VRIK Animated Locomotion` controller to `Assets/_Project/Animations/FinalIK`, assigns it to the existing Humanoid Animator, enables Animated locomotion, and wires the dummy's fingers to the existing networked hand Animator parameters.

| Behaviour | Mapping |
| --- | --- |
| Index curl | Existing left/right `Trigger` floats |
| Thumb, middle, ring and little finger curl | Existing left/right `Grip` floats |
| Idle and turn on spot | VRIK's supplied idle/turn state |
| Walking, forward/backward and strafing | VRIK Horizontal/Vertical/IsMoving parameters and supplied directional blend tree |
| Forward running | Supplied `Run` clip; VRIK selects it from actual movement velocity |

Your existing run input/toggle and configured movement speeds are preserved. The animation setup does not bind a new run button. Grip hold/toggle grabbing, weapon pickup and trigger firing logic remain unchanged; the finger component changes visual poses only. It reads the existing hand Animator values on both local and remote avatars, reusing the existing NetworkAnimator replication rather than adding a NetworkBehaviour or NetworkVariables.

Finger posing uses Humanoid finger muscles before the VRIK solve so different bone orientations do not require copying local rotations from the separate XR hand model. The body Animator handles locomotion; VRIK continues following the existing head and hand targets. The component preserves body-root position and rotation when applying finger muscles. No custom OnAnimatorMove overrides are introduced; root motion follows the supplied VRIK animated locomotion setup.

Height scripts, tracking parents, avatar scale, solver scale, head/hand target offsets, movement providers, weapons and menus are not edited. Body and source hand Animators use Always Animate so local hidden hand renderers do not stop finger updates. The installer verifies the required controller parameters, `VRIK_Stop` transition, running clip, Humanoid Avatar, hand Animator parameters and unchanged NetworkBehaviour list before saving.

The supplied controller has a forward run clip. Dedicated running-strafe clips, weapon-specific hand poses, takeoff/landing clips and additional combat animations are not authored by this package. Existing jump movement is unchanged.

The current avatar prefab and its metadata are backed up outside Assets under `AvatarAnimationBackups/<unique id>/`. Use **Tools → Triple Threat → Restore Last Avatar Animation Setup** to restore the pre-animation prefab without undoing the earlier height repair.

Source syntax and configuration checks were performed in the assistant workspace. Unity compilation, actual prefab modification, Play Mode, remote-player synchronization and Quest execution were not run here. After applying, check trigger and grip on both hands, walk versus run, stops/turns, and feet. Confirm remote finger posing with a second player. If the stance regresses, restore only this animation setup and retain the height repair.

Documentation: https://www.root-motion.com/finalikdox/html/page16.html
