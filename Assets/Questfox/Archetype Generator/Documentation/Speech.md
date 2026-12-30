# Speech

Make a generated character talk from a line of text, a stream of text, babble sounds, a playing sound or a recorded voice. The mouth moves through the character's face-capture shapes, so it works together with emotions, Character Look and anything else that drives the face.

**New in 1.5.0.** We keep improving the lip sync. It is most accurate in English; other languages get approximate mouth movement. If something looks off, tell us.

## Enable it

Add `Character Speech` to the GameObject with the `CharacterSpawner`. It reuses `Character Face Capture` on the same object or a parent, preserving its emotion mode. If none exists it adds one in **Combine** mode so emotions keep playing during speech. The capture component's `Weight` scales captured input only. For a neutral mouth controlled directly, use `FaceCaptureShape.JawOpen` rather than the expression slider.

`speech.Readiness` describes the face independently of the current line: `Preparing` while geometry is being built, `NoFace` without a working jaw, `Partial` for a moving jaw with incomplete lip articulation, or `Ready` for the speech mouth targets. Speech never moves the tongue: `tongueOut` only follows captured or published values, also while a line plays. `speech.HasFace` is the shortcut for `Ready`.

```csharp
var speech = character.GetComponent<CharacterSpeech>();
SpeechLine line = speech.Say("Hello there! Pop by the shop, maybe?");
line.Ended += reason => Debug.Log($"done: {reason}");
```

English text gets its sounds from a bundled pronunciation dictionary (CMUdict, BSD licence, see `Third-Party Notices.md`). Words it does not know are spelled letter by letter; other scripts get a talking rhythm without English sounds. So does a word with an accented letter, such as `café`. Digits are silent. Write numbers as words (`eighteen eighty-two`), or put accented words and numbers in a `Speech Pronunciations` asset to give them sounds.

## Recorded dialogue without code

1. Add **Recorded Dialogue** on the Character Spawner. This also adds Character Speech. Assign the recording to **Clip**, then paste the words into **Text** or assign a **Transcript** text file. The file takes precedence. Leave **Voice** empty for a dedicated AudioSource. Add a **Speech Pronunciations** asset if a name or abbreviation needs help.
2. Leave **Play On Start** enabled and press Play. For acting, enable **Face And Gaze** on the spawner and **Face Life** on Character Speech. If a capture component is already present, use **Combine** for smiles and brows.
3. In the waveform, scroll to zoom, click or drag to scrub, and Shift-drag to select a phrase. In Play Mode use **Loop Range**, **Pause** and **End Loop**. In Edit Mode use **Spawn Character** and **Prepare Face Preview** if prompted. Scrubbing previews the face silently. **Stop** releases the pose. Preparing the preview adds the missing components to the scene with Undo.
4. Drag a word label, enter a start time, or use **To Playhead**. An orange line marks a correction. The word's sounds and cues move with it; neighbouring starts stay fixed. **Reset** removes the correction. Edits follow the word through script changes; ambiguous, missing or out-of-order words and edits for another clip are reported instead of applied. Use **Keep After Play** before leaving Play Mode to bring corrections back to the saved scene. Otherwise edit in Edit Mode to keep them.

The transcript determines which sounds to make. With readable audio the engine estimates their timing from the loudness, changes in energy, expected sound lengths and possible pauses between words. It cannot recognise spoken words or fix a mismatched transcript. With no usable audio pattern it stretches the text across the clip. **Voice Timing** is optional: import marks for more precise timing, or create the asset to supply loudness for compressed or streamed audio.

During recorded playback, Face Life uses the recording clock for the generator's stock idle loop. Pausing or seeking holds or moves the body with the face. The varied idle resumes afterward. Your own Animator Controller, movement and scene targets keep their own clocks.

From code call `dialogue.Prepare()` for the ticket, `GetWord(index)` on the ticket for a word span and `dialogue.SetWordTime(index, seconds)` to correct its start. `dialogue.Play()`, `PlayRange(start, end)`, `StopLooping()`, `Pause()`, `Resume()`, `Seek(seconds)` and `Stop()` control the recording and face together. `dialogue.Line` exposes the current speech events. `TimingSource` on the ticket or line distinguishes `Script`, `Stretched`, `Estimated`, `AlignedWords` and `AlignedPhones`. To prepare a recording independently of an AudioSource, use `SpeechOptions.Recording`.

## Lines

`Say` returns a `SpeechLine`. One line speaks at a time.

| Want | Call |
|---|---|
| Wait for the current line | `options.Arrival = SpeechArrival.Queue` (default) |
| Interrupt it | `options.Arrival = SpeechArrival.Interrupt`, `options.HardCut = true` to stop the mouth at once |
| Stop | `line.Stop()` (mouth eases back), `line.Cut()` (at once), `speech.StopTalking()` (also drops queued lines) |
| Jump | `line.Seek(seconds)` fires no events; returns `false` without moving for queued, ended, audio-driven or unavailable positions |
| Pause, resume | `line.Pause()` and `line.Resume()` work on all clocks. A playing AudioSource is paused with the line. An externally paused source stays paused. |
| Hurry | `line.Hurry(2f)` changes speed for game, unscaled and manual clocks. It returns `false` for audio-driven lines. |

`line.State`, `line.Time`, `line.Duration` and `line.CharactersSpoken` report progress. `line.Publication` reports whether speech is applying a pose (`Publishing` or `Partial`), waiting for a first pose (`NotYetShown`), waiting for geometry (`Preparing`), missing a working jaw (`NoFace`), or finished releasing the mouth (`Released`). `YieldedToOtherSource` means SALSA, an animation clip or scripting owns a supported mouth control. Speech steps aside for the whole mouth and returns at the current time. A held silence or a closed consonant is still a pose. Clocks and events run even without a face.

`line.EndReason` remains available after completion. Subscribing to `Ended` after a line has already ended immediately delivers that result, including `Unsupported` when listening cannot start. When that happens while another line's `Ended` is being delivered, the result arrives in the next frame.

Events fire once, in time order, only while the line plays forward. A seek, a jump of the audio, a cut or a stream `Discontinuity()` skips everything it passes (a slow frame does not), and nothing before the furthest point reached ever fires again. All positions are in `line.Text` (the written text, tags removed), never inside a character cluster such as an emoji, a flag or a letter with accents.

| Event | Gives |
|---|---|
| `PhraseStarted` | `SpeechPhraseSpan`: `Index`, `CharStart`/`CharLength`, `Start`/`End` time. A phrase ends at punctuation or a pause |
| `WordStarted` | `SpeechWordSpan`: the written word's `Index`, `CharStart`/`CharLength`, `Start`/`End`: all a subtitle needs to highlight it |
| `SyllableStarted` | `SpeechSyllable`: `Index`, the `Word` index, `Stress` (0-2), `Start`/`End`. Good for typewriter clicks |
| `CharactersReached` | `SpeechCharacterRange`: the `Start`/`Length` of text that has just been spoken, in order and without gaps. Drives a typewriter; `line.CharactersSpoken` gives the same total at any time |
| `BlipReached` | `SpeechBlip`: each `AddBlip` sound with its `Time`, `Duration` and `Strength` |
| `AccentReached` | `SpeechAccent`: a nod, blink, smile and so on (`Kind`, `Time`) from punctuation or tags |
| `TagReached` | `SpeechTag` with its `Position` in `line.Text` |
| `Ended` | `SpeechEnd` |

With `options.SpokenText`, words the two texts share map exactly, and the rest maps as whole groups: `"$5 each."` spoken as `"five dollars each."` highlights `$5` for both "five" and "dollars" (one `WordStarted`), and a typewriter reveals `$5` only once both are spoken. When the automatic grouping is wrong, say which written characters each spoken piece stands for with `options.Respellings = new[] { new SpeechRespelling(shownStart, shownLength, spokenStart, spokenLength) }`, in text order.

## Clocks: pause and slow motion

Each line picks what time it follows with `options.Clock`:

| Clock | Use |
|---|---|
| `GameTime` (default) | Stops at `Time.timeScale = 0`, slows with slow motion |
| `UnscaledTime` | Keeps talking in menus that freeze the game |
| `Audio` with `options.Audio` | Follows the AudioSource, including pauses, seeks and completion. `Say` never reads a clip itself. First call `SpeechTicket.AnalyzeClip(clip)` or `await SpeechTicket.AnalyzeClipAsync(clip)`, or prepare a ticket with `SpeechTicket.Prepare(text, options)` or `await SpeechTicket.PrepareAsync(text, options)` and pass it to `Say`. Begin on the main thread. Reading needs **Decompress On Load**. Alternatively use `options.VoiceTiming` with any load type. Without analysis the line stretches over the whole clip. |
| `Manual` | You call `line.Advance(seconds)` |

For cutscenes, put the line on a Timeline (see below): the Speech Track drives it from the director, including scrubbing.

## Subtitles and typewriters

The mouth can follow your typewriter instead of its own speed:

```csharp
var line = speech.Say(text, new SpeechOptions { FollowReveal = true });
line.Reveal(visibleCharacters);   // call whenever your typewriter shows more text
line.ShowFull();                  // the player skipped the typing
```

The mouth never gets ahead of the revealed text; it waits at word edges. Without a typewriter, use `line.CharactersSpoken` to drive yours from the mouth, or `options.Duration` to fit the line into a fixed time.

## Streaming text (AI and network dialogue)

```csharp
var line = speech.SayStreaming();
line.AppendText(chunk);   // any size, as it arrives
line.Close();             // no more text
```

The unfinished last word is held until it completes; when text arrives slower than speech, the mouth waits at the next word edge, never mid-word.

For a manual or game-driven stream, check `line.EarliestSeekTime` and `line.BufferedUntil` before scrubbing. Appending frees old motion, keeping about two seconds behind playback. On a stream restart, call `line.Discontinuity()` before appending the new timeline's text or marks. It clears partial words, motion and event cursors and restarts at zero on the same line. Supply word marks in time order; times are absolute within the current timeline.

For producers faster than playback, `TryAppendText(chunk)` and `TryAppend(piece)` return `false` without accepting any part of the input when the buffer is full. Send smaller pieces or wait for playback to catch up, then retry. Each line allows up to 120 seconds of lead. To keep subtitle offsets stable, it retains the transcript and event data for that line (up to 65,536 input characters and 65,536 marks, including generated sounds). For longer conversations, split at sentence boundaries into queued lines. `AppendText` and `Append` throw if the input won't fit.

A streaming TTS service that sends word timings along with its audio streams the same way: play its audio on an `AudioSource`, start the line with `SayStreaming(new SpeechOptions { Clock = SpeechClock.Audio, Audio = source })`, and append each word as it arrives:

```csharp
var piece = new SpeechEvidence(" there");         // the text since the previous word
piece.AddWord(1, 5, start: .44f, end: .78f);      // where the word is in the piece, and its time in the line
line.Append(piece);
```

The mouth gets each word's sounds from its text, placed exactly in the marked time. A line takes either text chunks or timed pieces, one after the other, never in the middle of a word.

## Tags

Put directions before the word they belong to: `[look up][curious]Hmm, [look camera][lean in]okay. [brow][smile]Wonderful! [lean center]`.

- `[pause 0.4]` adds a pause to text. In a recording it's a timing hint; it never pauses or edits the sound.
- `[nod]`, `[blink]`, `[smile]`, `[brow]`, `[curious]`, `[like]` and `[unsure]` are short accents.
- `[look camera]` (or `[look lens]`), `[look up]`, `[look down]`, `[look left]`, `[look right]` and `[look away]` (also `[look_away]`) direct gaze. Add a **Look Targets** entry with name `Door` and its Transform to use `[look Door]`. Names ignore case. Recorded dialogue defaults to the main camera.
- `[glance Door]` moves the eyes first and lets the head follow. Use any target you can use with `[look]`. The gaze stays there until the next look or glance, or the end of the line.
- `[eyesonly Name]` moves the eyes to a nearby look target while the head keeps its previous target. A turn in progress can finish. For example, `[look Door]Hello! [eyesonly camera][pause 1]` lets a character catch the viewer’s eye. Keep the second target within the eye limits. Use `[look Name]` or `[glance Name]` to aim both again.
- `[lean in]`, `[lean left]` and `[lean right]` move the torso without moving the character's root. `[lean center]` straightens it. A look or lean holds until another direction for it or the end of the line.

### Singing and movement

Try `[tempo 108][sing][sway][hand gather]Stay [hand open]here [sing soft][eyes closed]with me.` Supply the singing in your recording. Mark the words to put the moves on the beat. A move can start just before its word. In a live stream it starts when the word arrives.

- `[sing]` rounds O and U and sustains the vowels of recorded words with word times. `[sing soft]` gives the jaw less travel. `[sing big]` gives it more. `[speak]` or `[sing off]` returns to speech. The sound, word times and any supplied phone times stay the same.
- `[eyes closed]` eases both eyes shut. `[eyes soft]` lowers the lids partway. `[eyes open]` returns to normal blinking.
- `[shake]` shakes the head once while the eyes keep their target.
- `[feel excited]` opens the eyes, raises the brows and broadens the smile. The lips still round on vowels.
- `[feel beam]` holds a smile and parts the lips during pauses. The jaw returns to speech before the next word. Try `[feel beam][pause 1]Hello.[pause 1][feel off]`.
- `[feel smile]` holds the character’s happy expression with a little excitement. Its lips part in pauses and return to the closed smile shape for speech. Use `[feel smile small]` for a smaller opening. Try `Hello![feel smile][pause 1][feel off]`. The short `[smile]` accent is unchanged.
- `[feel grin]` lifts the cheeks and holds a broad smile. `[feel surprised]` widens the eyes and raises the brows. Change the feeling or use `[feel off]` to release it. To react while listening, put a pause after the direction, as in `[look Friend][feel surprised][pause 0.8][feel grin]Really?`
- `[feel tender]`, `[feel happy]`, `[feel sad]` and `[feel bold]` hold an expression. `[feel off]` lets go.
- `[head up]` and `[head down]` move the chin. `[head left]` and `[head right]` tilt the head. `[head center]` releases it. Use a look tag to aim the eyes.

**Beat and steps**

- `[tempo 120]` sets the beats per minute from 20 to 400. The next word falls on a beat. The default is 80.
- `[sway planted]` keeps the rhythm in the upper body, with a small shift of the hips and no heel lifts. Try `[sway planted slow]` for a long note. Steps and taps still play if you add them.
- `[sway]` shifts weight from foot to foot. `[bounce]` bends the knees to the beat. Both take `small`, `big`, `slow` or `off`. `[tap]` or `[tap right]` taps the right foot. Use `[tap left]` to switch or `[tap off]` to stop.
- `[step left]`, `[step right]`, `[step forward]` and `[step back]` take one step. The other foot follows. `[step center]` returns to the start. Leave room for two steps in each direction. The root stays put.
- `[turn left]` and `[turn right]` turn the body with a step. `[turn center]` faces front again.
- `[glide left]` or `[glide right]` takes a short step sideways. The leading foot lands on the word and the other follows. Leave two beats between glides. Try `[tempo 120][glide left]One, two, [glide right]three, four.` Use `[step center]` to come home.
- Add `small` to shorten a step in any direction. Use `[turn right wide]` or `[turn left wide]` for a larger turn. Put them together to step and turn in one move, as in `[step forward small][turn left wide]`. Aim the gaze separately. Set Head Yaw high enough to reach the new target.
- `[dip]` bends the knees once. For a single weight shift, use `[sway left]` or `[sway right]` and then `[sway center]`. Use `[sway off]` to end a repeating sway.

**Arms and hands**

- `[hand gather]` draws the right hand in and curls the fingers loosely. `[hand left gather]` uses the left. `[hands gather]` uses both. Use the same forms with `heart`, `open`, `out`, `up`, `float`, `hip`, `fist`, `point`, `stop`, `wave` or `down`. Try `[hand open]` to offer the palm and unfold the fingers. `[hands down]` releases both hands.
- `[hands chest]` rests the left hand high on the chest and the right hand over it. Allow a moment for both hands to settle. Use `[hands behind]` to sweep them back or `[hands down]` to let them go.
- `[chest sweep left]` starts on the right, turns through center to the left over two beats and settles back. `[chest sweep right]` mirrors the turn. Use `[eyesonly]` to choose points along the way.
- `[chest catch left]` or `[chest catch right]` briefly turns the head and shoulders to one side and back. Use `[eyesonly]` with a target on that side to direct the eyes.
- `[chest ask left]` or `[chest ask right]` leans in and turns toward that side for a beat, then eases back. Add the matching head and hands tags for a stronger question.
- `[head ask left]` turns and tilts the head slightly to the left with a brief brow lift. Reset with `[head center]`. Pair with `[hands ask left]` to lift that shoulder slightly and soften the other palm. Both accept `right` as well.
- `[hands ask]` draws the elbows in and keeps the palms up near the waist. Try it after `[hands open]`. Use `[hands down]` or `[hands behind]` to finish.
- `[hands press]` brings both hands low beside the hips and presses the palms down on the beat. Use `[hands down]` or `[hands behind]` to finish.
- `[hands swing]` lets the arms swing low in opposite directions to the beat. Use `[hands behind]` or `[hands down]` to finish.
- `[hands behind]` lets both arms hang low behind the hips. Put it first in a recorded line to start in the pose. Later in the line, or live, the hands move into place. Use `[hands down]` to let go.
- `[chest lift]` raises the chest and holds it. Use `[chest center]` to settle back into the sway.
- `[shrug]` lifts the shoulders and shows the palms once. `[breathe]` lifts the chest for one breath.
- For a single gesture that replaces both arms together, use `[heart left]`, `[heart right]`, `[offer left]`, `[offer right]` or `[arms open]`. Release it with `[arms down]` before using independent hand poses.

Left and right are the character's own. Use a standing character with **Face Life** and **Face And Gaze** enabled. Held directions last until changed or the line ends. `[relax]` releases the rhythmic moves, steps, hand poses, chest lift, head, eyes, feeling and singing. The tempo stays set. Single weight shifts and two-arm gestures have their own reset tags above.

Built-in gestures follow line time, including pause and scrub. Game events such as `[wave]` still need a `line.TagReached` handler and do not replay on a seek. Tags are removed from the spoken text. `options.TagOpen`/`TagClose` change the brackets; `options.ParseTags = false` turns parsing off. `SpeechTags.Parse(text, tags)` gives the clean text and tag positions.

If your dialogue data keeps tags apart from the text, pass them by position in the clean written text instead of brackets: `options.Tags = new[] { new SpeechTag("nod", 6), new SpeechTag("wave", 12, "left") }`. When `SpokenText` differs, tags in either version are performed. Put each direction in one place. A written direction inside a respelling runs at the start of the group; put it in the spoken text to time it between spoken words.

## Sounds

- **Babble** (Animalese-style games): `speech.Babble(seconds)` talks for that long with a repeatable rhythm per character `Seed`.
- **Your own blip sounds**: build a `SpeechEvidence(text)`, call `AddBlip(time)` for each sound your game plays, then `speech.Say(evidence)`. The mouth peaks on every blip at its time. Add `AddWord(charStart, charLength, start, end)` for each word to keep `CharactersSpoken` and `WordStarted` in step with a subtitle, and `AddTag("blip", time, letter)` to get `TagReached` exactly when your game should play each sound.
- **Any playing sound** (TTS without timings): `speech.Listen(audioSource)`. The jaw follows loudness; lips cannot be read from loudness, so there are no lip closures. Listen to a GameObject with a single AudioSource. Not available on WebGL.
- **Sound you already have as samples** (microphone, network voice chat): `var line = speech.Listen();` and call `line.PushAudio(samples, channels)` whenever new samples arrive. Works on every platform.
- **Recorded voice with word timings** (TTS word marks, an aligner): `new SpeechEvidence(script)` with `AddWord(charStart, charLength, start, end)` for each word, then `speech.Say(evidence, options)` on the `Audio` clock. Each word gets the sounds of its text inside its marked time.
- **Timed consonants**: `AddPhone` and aligned phone marks give the lips a 20 ms margin on either side of the sound. Opposing contacts normally split at the midpoint. If a frame falls in both windows, playback prioritises a contact it has not shown yet. A frame cannot show two incompatible poses, and a long stall can skip a contact entirely. Text predictions and babble use the style's ordinary minimum hold.
- **Recorded voice with baked timings**: select the clips and use **Assets > Create > Archetype Generator > Speech Voice Timing**, then pass the asset as `options.VoiceTiming`. It stores the clip's loudness, so the pause fit needs no read in the player. For word timing, type the line's script in the asset and either **Import Marks File** (a Praat TextGrid, such as the Montreal Forced Aligner writes, or an Audacity label track / `start, end, word` lines) or **Align With MFA**, which runs a Montreal Forced Aligner you install yourself (it is not part of the package). From code: `SpeechVoiceTimingBake.Create`, `ImportMarks`, `AlignWithMfa`, or `SetMarks(timing, evidence, source)` with your own `SpeechEvidence`. Marks are used only for lines whose spoken text equals the script and only for the analysed clip; other lines get the pause fit. Each marked word keeps its exact time; ARPAbet phones from the file are used as given, otherwise the sounds inside a word are estimated. Reimporting a recording refreshes its timing assets. Marks for the previous sound remain inactive; align the new recording before relying on word timing. The editor needs readable audio for analysis (Decompress On Load or a PCM/float WAV source). A player can use the prepared asset with any load type.
- **Your own phoneme timings** (TTS viseme or phoneme marks): `AddPhone("AA1", start, end)`, `AddPause`, `AddWord`, `AddTag(name, time)`. Evidence with phones or blips is used as given.

## Pronunciation

- `options.SpokenText` speaks different text from the subtitle (`"Dr. Moreau"` spoken as `"Doctor Moreau"`).
- A `Speech Pronunciations` asset (Create > Archetype Generator > Speech Pronunciations) adds or overrides words with ARPAbet sounds, for example `Mirefall` = `M IH1 R F AO2 L`. Assign it on the component or per line. An entry with an unknown sound is skipped and named in the Console.

## Talking styles

A `Speech Style` asset (Create > Archetype Generator > Speech Style) sets how a character talks. A new asset starts as Natural. The presets Natural, Soft, Cartoon, Anime and Mumble are made in code with `SpeechStyle.Create(preset)`; the Inspector has no preset list. `style.Blend(a, b, t)` sets a style to a mix of two, for example as a character's mood changes while it talks.

| Setting | Effect | Applies |
|---|---|---|
| Jaw Amount, Lip Amount, Articulation | How wide and how precise | every frame |
| Step Rate, Jaw Levels | Anime-style held mouth shapes | every frame |
| Max Jaw | Caps the opening | every frame |
| Rate, Speed Limit, Closure Hold, Labiodental Amount, Variety | Timing and detail | next line |

Lip closures on p, b and m are held at least `Closure Hold` (1/24 s) so a closure that is at least one frame long shows at 24 fps and above; very fast speech at low frame rates can merge or lose closures that sit closer together than a frame. On f and v the lower lip is brought to the upper teeth; this pose is checked on the stock female head, other heads may need their own.

## Face life

While talking, sentence ends nod, questions look curious and some pauses blink through Character Look: about half of those that last 0.2 seconds or longer. `Face Life` toggles it and `Face Life Strength` scales it.

Put `[smile]` just before the word you want to emphasise, as in `"[smile]Wonderful."`. It raises the closed-mouth smile while the jaw and lips keep speaking, then fades out. Enable **Face And Gaze** on the spawner. If you added your own Face Capture component, set **Emotion Mode** to **Combine**; **Replace** suppresses expressions, including smiles.

## Timeline and baking

- With the Timeline package installed, add a **Speech Track**, bind the character and add **Speech Clips** with text. Scrubbing shows the mouth at that time; word starts (numbered), word fixes and tags are marked on the clip. A playing Speech Clip interrupts any line the character is saying. In Edit Mode the face needs Character Face Capture on the character: if it is missing, the clip's inspector shows a **Prepare Face Preview** button.
- A clip without its own `Style` or `Pronunciations` uses the bound character's. The clip's length follows its line.
- **Word fixes**: in the clip's inspector, tick a word under **Word Fixes** and set `Shift` (seconds the word starts later, negative for earlier) and `Amount` (how far the mouth opens, 1 is unchanged). Fixes are undoable. From script: `SetWordFix(word, shift, amount)`, `ClearWordFix(word)`; `WordFixes` lists the fixes by word index for the current text.
- A fix is tied to its word, not to a number: when you edit the text it follows that word. If the word is removed, repeats so its place is unclear, or two fixes land on one word, the fix is kept but not applied, the clip shows an error and the inspector lists it under the warning with a **Remove** button (`Orphans` from script). Restoring the text brings the fix back.
- Edits to the text, fixes or style while previewing are prepared in the background and appear within a couple of frames; while you type fast only the latest edit is prepared. In Play mode a changed clip is prepared before it is shown.
- **Bake to Animation Clip...** in a Speech Clip's inspector bakes that line on the character bound to its track. The component's inspector bakes any line. Assign **Voice Timing** in either inspector to use recorded timings for preview and baking. You can also use `options.VoiceTiming` without an AudioSource on any clock. This supplies timing only: play the recording separately (for example on a Timeline Audio Track starting at the same time). Baked clips are for prefabs exported without our runtime (`SpeechBake.ToClip` in editor code); they do not follow later edits.

## Demo

`Demo/Face and Speech/Face and Speech Demo.unity` shows every way to make a character talk, from its own public API only: text and tags, typewriters, streaming text and streamed word timings, a recorded voice (script, word marks, listening), microphone, babble and blip schedules, scrubbing and Timeline, scripted and live face capture, recorded takes and a talking crowd. Open it, press Play and pick a tab. The **Speaker 1** and **Speaker 2** buttons under the tabs switch the character together with its recorded voice, script and word marks.

## Plugging into a dialogue system

There is no adapter to install: call `Say` where your dialogue system shows a line, `Reveal` from its typewriter, and `line.Stop()` when it advances. A typical bridge is under 50 lines.

## Cost

For a frequently repeated line, prepare one `SpeechTicket` and pass it to `Say` on each character. Playback position, reveal and events belong to each line separately. Matching short plain-text lines also share compiled motion automatically, up to 64 recent entries or one minute of motion. Edited pronunciation dictionaries, timing corrections and recorded voices should use explicit tickets.

Measure the whole frame on your target device: changing a mouth also updates the face, facial hair and rendered meshes. A fast text preparation time cannot predict how many simultaneous talking characters will fit your frame budget.
