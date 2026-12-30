# Face Capture

Drive a generated character's face with the 52 ARKit face coefficients, eye gaze, head pose and 15 visemes. Everything the character was designed with stays applied: `FC_` face shaping, `BC_` body shaping and the designed lid pose.

## Enable it

1. The two stock bodies come with the ARKit head shapes: nothing to set up. A head of your own needs shapes with the ARKit names (`eyeBlinkLeft` … `tongueOut`, see below). An unsupported mouth shape leaves speech in control. Gaze can also drive eye bones, and Character Look can supply eyelid motion.
2. Add the `Character Face Capture` component to the same GameObject as the `CharacterSpawner` (or to a parent of it). Its presence and `enabled` state are the switch: the character is rebuilt once, already captured, before its first frame; disabling it restores the uncaptured character without respawning or changing its recipe.
3. Optionally assign a `Face Capture Connection` asset for a live device, a `Performer Profile` for calibration, and a `Viseme Table`.

## Content contract for your own heads

- Shapes must be named exactly like the ARKit camelCase names, with their last frame at weight 100, on the body's head mesh. In-between frames are allowed; each should be about its weight's share of the full shape.
- Any subset is valid. Provided shapes are reported by `CharacterFaceCapture.Provides`.
- Optional corrective shapes are named `<arkitShape>+<stableShape>`, for example `jawOpen+FC_Mouth_Big`; the compiler weights them by the stable shape's designed value.
- Mouth-interior or face-detail meshes (teeth, tongue, eyelashes, brows) that carry ARKit-named shapes are driven by the same weights once they exist; nothing breaks while they are absent.
- Eyeballs need no shapes: gaze rotates the eye bones.

## Sources

### Scripting

Get the component on Unity's main thread. You can fill and publish a `FaceCaptureFrame` from any thread. Keep one frame per writer and reuse it.

```csharp
var capture = character.GetComponentInParent<CharacterFaceCapture>();
var frame = new FaceCaptureFrame();
frame.Set(FaceCaptureShape.JawOpen, 0.65f);                 // 1 = the shape at 100 %
frame.Set("mouthClose", 0.2f);                              // camelCase, PascalCase, blendShape.prefix and viseme names
frame.Set(FaceCaptureViseme.Aa, 1.2f);                      // overdrive is allowed and never clamped
frame.SetEyeAngles(new Vector2(12f, -4f), new Vector2(8f, -4f)); // degrees, yaw = character's own right, pitch = up
frame.SetHeadRotation(Quaternion.Euler(0f, 25f, 0f));       // facing frame, identity = straight ahead
capture.Publish(frame);
```

For a neutral character, `jawOpen` is the independent jaw control. The creator's **Mouth Open** setting blends the open and closed variants of an emotion. It has no effect at the neutral center.

Values left out of a frame keep their last published value. To reuse a frame for a different set of channels, call `frame.Clear()` before filling it again. Non-finite values, negative weights and unknown names throw from `Set`. `Publish` copies the values and keeps no caller storage. Values marked `raw` receive the performer profile (neutral, gain, curve). Live connection values expire 0.25 s after receipt.

Names from data (a tracker's JSON, a config file) parse without exceptions: `frame.TrySet(name, weight)` returns `false` for an unknown name or an invalid weight and leaves the frame unchanged, and `FaceCaptureShapes.TryParseShape` / `TryParseViseme` turn a name into the enum. A tracker that delivers all 52 coefficients at once sets them in one call, in `FaceCaptureShape` order: `frame.SetArKit(weights)` takes a `ReadOnlySpan<float>` of exactly 52 values and checks all of them before it sets any.

To hand single channels back without touching the rest, release them: `capture.Release(FaceCaptureShape.JawOpen)`, `capture.Release(FaceCaptureViseme.Aa)`, `capture.Release(FaceCapturePoses.HeadRotation)` (eye angles, head rotation, head position, combinable), or `capture.Release(frame)` for every channel and pose a frame sets. Everything you did not release keeps its last published value. Releases and publications apply in the order you make them, from any thread: a publication after a release sets the channel again, a release after a publication removes it.

Call `capture.ClearSource()` **when the scripted performance is over**. Calling it immediately after `Publish` discards the pose before it can be displayed. Publishing zero holds a channel at zero; releasing it lets another source take over.

### Live Capture, iFacialMocap, Rokoko Studio

- Create a `Face Capture Connection` asset (`Assets > Create > Archetype Generator > Face Capture > Connection`), choose the kind and the PC's receive port, and assign it to the component. Characters that use the same connection share one socket.
- iFacialMocap: Face Motion v3, ARKit 52 (fixed52) mode, default PC port 49983. The receiver accepts protocol revision 6 only and ignores data of any other revision. Set the address for normal start (the receiver sends HELLO); leave it empty for manual start. The wire format carries signed percentages: values above 100 pass through as overdrive, and values below 0 are delivered as 0 because the rig has no direction opposite to a shape.
- Rokoko Studio 1.8+: in Livestreaming, activate the Unity forward (or a Custom forward with "JSON v3" or "JSON v3 (LZ4)") to UDP 14043. JSON v4 is not supported. Each actor is delivered under its name; leave the connection's actor empty to follow the first face actor.
- Unity Live Capture: the mapper integration compiles only when the package is present. To set it up, open the context menu of the Character Face Capture component and choose `Set Up Live Capture`. It adds a face actor and an ARKit face device to the scene and connects them to the character.

### Source status

`IsCapturing` only says the character is bound for capture (enabled, with capture shapes); it says nothing about a device. `capture.SourceStatus` reports the live connection for this character:

- `State`: `Disconnected` (no connection, or not in Play mode), `Connecting`, `Waiting` (the receiver is listening, but no frame for this character has arrived in the last 0.25 s), `Receiving` or `Failed` (for example the port is in use).
- `Message`: a readable explanation, `FramesReceived` (frames delivered to this character since it connected), `SecondsSinceFrame` (infinite before the first frame), `FramesRejected` (malformed packets at the shared receiver) and `IsReceiving`.

An app that streams another actor (Rokoko) leaves this character `Waiting` with zero frames. Script publications do not count as source frames.

### Clips and viseme tracks

Animation/Timeline clips that carry `blendShape.<arkitName>` curves can be converted with `Assets > Archetype Generator > Convert Face Capture Clip`. Select the clip, also inside a model file, or the model file itself. A shape with the same curve on several meshes (face and beard) is converted once; if the curves differ, keep only the face's. Clips that drive viseme names (`viseme_aa`, …) work directly. Unrelated curves, events and object references are kept. On a character, `tongueOut` opens the mouth itself and `jawOpen` gives way to it. Baked animation clips play the plain values, so a clip that raises both opens the mouth wider than the character does: lower `jawOpen` in the clip while the tongue is out.

## Emotions and Character Look

- Emotion mode `Replace` (default) holds the generator's emotions off while capture runs and resumes them when it stops.
- `Combine` keeps emotions running; while a source drives the jaw or mouth the generator uses its closed-mouth emotion variants, so the mouth never opens twice.
- Emotions set from a script follow both modes like the creator's: `CharacterSpawner.SetExpression(Vector2 position, float mouthOpen)` takes a point on the expression map (x and y from -1 to 1; the center is the neutral face, which has no emotion) and how open the emotion's own mouth is (0 its closed-mouth variant, 1 its open-mouth variant). `ApplyExpressionMap()` applies the spawner's map the same way, and both are kept in the recipe. `SetExpression(Dictionary<string, float>)` sets any blend of the map's shapes by name (`EX_Surprised`, `EX_Surprised_MClosed`, 0-100); names that are not map shapes are set as plain values. All of them are closed for speech and capture in `Combine`, held off in `Replace`, come back when the source stops, and survive rebuilds.
- `SetBlendShapeValue` writes a shape as a raw value: an `EX_` shape set that way stays exactly as written and is neither closed nor held off. Mouth Open never moves the jaw; `jawOpen` stays the independent jaw control.
- Character Look yields the regions capture drives (gaze, blink, head) and keeps the rest alive: its idle blink becomes the capture blink unless the source drives that side.

## Eyes, blink, head

- Gaze follows `eyeLook*` coefficients or explicit per-eye rotations; explicit rotations win. Default limits are Character Look's tuned `EyeYaw 24°`, `EyeUp 14°`, `EyeDown 20°`, overridable per character and per body (`Face Capture Body Defaults` assets in `Resources/QFSFaceCapture`).
- A blink starts from the designed lid pose and cancels overlapping expression motion on the blinking side. Check closure at your gaze limits and with your expressions: the result depends on the head's shapes and lid geometry.
- Head mode `Additive` (default) layers the performer's rotation over the animated head as Character Look shows it (an idle's head swing beyond Keep Animated Head Turn stays cancelled); `Replace` takes over the animated head; `Off` leaves it alone. Weight and neck/head share follow Character Look. Head position is optional and off by default.

## Externally driven shapes (SALSA and similar)

Tools that write `SkinnedMeshRenderer` weights themselves keep working: face renderers carry plain canonical names (`Face`, `FacialHair`, …) and exact shape names. Declare the ARKit, viseme or authored `EX_` channels a writer owns so the generator and Character Look never write them (including during resets and renderer replacement). Explicit zero remains owned:

```csharp
capture.SetExternallyDriven(FaceCaptureShape.JawOpen, true);
```

Undeclared writes are observed and respected (an external value is never overwritten while it keeps changing), but only a declaration makes ownership explicit. On WebGL, SALSA needs AmplitudeSALSA because the platform has no microphone or spectrum APIs.

SALSA LipSync Suite v2 setup: import SALSA, run `Tools > Archetype Generator > Face Capture > Enable SALSA Integration`, then select a character spawner that has Character Face Capture (or an exported character prefab) and run `GameObject > Archetype Generator > Set Up SALSA Lip-Sync`. On a spawner, the added SALSA Face Binding declares the seven SALSA visemes as externally driven while it is enabled and configures SALSA's `AudioSource`, `QueueProcessor` and visemes on the character's face renderers whenever they change. Viseme timing you tune in the SALSA inspector is kept; assign your clip to the `AudioSource`.

## Follower items

Facial hair follows every capture shape, the derived blink and visemes automatically (`Face Capture Follow: Auto` deforms facial-hair items by kind). Set `Deform` or `None` on an item definition to override. Hair, headwear, glasses, earrings, neck accessories and tops never deform with capture shapes: they sit on the skull, ears, nose bridge or body. `Transfer Emotion Shapes` also gives an item the head's `EX_` shapes it lacks.

## LOD

Weights written on the full-detail face reach the drawn reduced level in the same frame, whoever wrote them. Code-made shapes (derived blink, follower shapes, folded correctives, visemes) exist at every level. With Character Look on, a captured blink closes the women's eyes at full detail only, the men's at the first two levels. Export's Animate Face At Every Level option extends the same guarantee to script-free prefabs.

## Recording

Record in Play mode from the Face Capture window (`Tools/Archetype Generator/Face Capture`): `Start Recording`, then `Stop Recording and Save Performance`. A recording stores calibrated, unsmoothed controls and ownership plus an evaluated reference of the final frame. The window saves a portable `FaceCapturePerformance` asset and a native reference clip. Add `FaceCapturePlayback` to another captured character, assign that asset and call `Play()`, `Pause()`, `Seek(seconds)` or `Stop()`. Paused playback keeps owning constant and zero tracks; stopping releases them. A take that ends without Loop also gives the face back, and `Play()` starts it again. Playback applies the saved policy without calibrating the controls again. Export automatically lowers an assigned portable performance to the actual exported layout and adds it to the exported character's own copy of the Animator Controller.

Recording also works from your own code in Play mode, for example to capture a take in a build:

```csharp
if (capture.CanStartRecording) capture.StartRecording(includeHead: true);
```

After the performance has played, finish the take and assign it to a `FaceCapturePlayback` component:

```csharp
if (capture.CanFinishRecording)
{
    playback.Performance = capture.FinishRecording();
    playback.Play();
}
```

`CanStartRecording` is true in Play mode once the character is bound (`IsCapturing`) and not already recording; `StartRecording` throws otherwise. `CanFinishRecording` becomes true once a playable control or pose has been recorded. Finishing earlier throws and leaves the recording running. The take uses the character's current settings. `CancelRecording` discards a recording; destroying the component cancels it. The returned asset lives in memory: destroy it when you no longer need it, or save it with `AssetDatabase.CreateAsset` in the editor.

## Profiles and saved settings

- `Performer Profile`: neutral per coefficient, gain, optional curve, smoothing, gaze neutral, head neutral, head position neutral, calibration date. Raw values only; logical values are used as given.
- `Face Capture Body Defaults`: gaze limits and viseme table per body, shipped in `Resources/QFSFaceCapture` and editable. Visemes never move the tongue: a `tongueOut` weight in a viseme table has no effect, and `tongueOut` only follows captured or published values.
- Screams and yawns open the mouth too wide? Lower **Mouth Opening Limit** on the character's Character Face Capture component (0.5 to 1, default 1 = off). It calms very wide mouths without changing normal talking: at 0.8, everything up to half open stays as captured and the widest mouth stops at 80%. Below 0.75 it starts to calm smaller openings too. Closed lips stay closed, lip sync from Character Speech does not change, and a saved performance keeps the limit it was recorded with.
- Character settings live on `CharacterFaceCapture` and are saved with the scene, spawner or prefab. `CharacterExportOptions` on the spawner holds the export defaults.

## Export

Export as Prefab bakes the character's designed baseline into plain blendshapes named exactly like the ARKit outputs plus `viseme_*`, so ARKit-name-based tools can drive it without Archetype scripts. Capture weights start at zero. Use Unity blendshape weight `100` for a full blink on the exported renderer, equivalent to `1` on a `FaceCaptureFrame`. `Animate Face At Every Level` lists the full-detail face renderers in every LOD level so tools added after export keep animating at distance; it costs full-detail face geometry at distance. It is off on Spawners added from the menu, from the Character Spawner prefab or by the Archetype Paint Tool, and on Spawners saved before 1.5.0. It is on when you add the component with Add Component or from a script. Turn it on in the Face Capture window or under **Export Options** on the Spawner. The jaw opening and the smile (`jawOpen`, `mouthClose`, `mouthSmileLeft`, `mouthSmileRight`) also have a second shape named `QFS.Capture.` plus the output; clips made with Convert Face Capture Clip set both, but a tool that only sets the plain names shows a simpler open mouth and smile, so give the second shape the same value for the full one.

## Migration notes

- Only buyer shapes named exactly like an ARKit name change behaviour: they become capture outputs instead of baked stable shapes.
- Reduced LOD levels of every character, captured or not, now receive the full-detail level's live blendshape weights each frame, and Character Look writes only the level that is drawn. Weights written directly on a reduced-level renderer are replaced; write the full-detail renderer instead.
- With `legacyClampBlendShapeWeights` on, enabling capture warns: the project clamps every weight to 0..100 and overdrive is impossible.

## Cost

Only captured characters allocate capture state. Per captured head the compiled capture payload holds one sparse frame set per variant (shared by every character with the same content); folded output frames are per distinct designed face. Measure your own scenes: heads dominate (about 2.3-2.8 k vertices each).

Frame cost depends on source geometry, followers, interaction channels, LOD and the number of distinct designed faces. Profile frame time and mesh memory in your own scenes, separately for crowds that share one face and crowds of distinct faces.
