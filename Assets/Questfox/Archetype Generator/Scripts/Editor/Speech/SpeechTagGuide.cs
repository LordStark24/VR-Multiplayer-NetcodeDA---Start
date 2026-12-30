using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal static class SpeechTagGuide
    {
        private const float TagWidth = 150f;

        internal static void Draw(IReadOnlyList<SpeechLookTarget> targets)
        {
            EditorGUILayout.LabelField("Write a tag where it should happen: \"Over there [look Door] is the way out. [nod]\". Punctuation already adds pauses, nods and blinks.",
                EditorStyles.wordWrappedMiniLabel);
            Row("[pause]  [pause 0.5]", "Pause for 0.3 s or the given seconds. A recording keeps its own pauses.");
            Row("[nod]  [blink]  [smile]", "Nod, blink or smile through a word.");
            Row("[brow]", "Raise the brows.");
            Row("[curious]  [like]  [unsure]", "React: curious, pleased or unsure.");
            Row("[look camera]", "Look into the camera ([look lens] too).");
            Row("[look away]  [look up]", "Look away; also down, left, right. [look_away] works too.");
            Row("[look Name]", "Turn to a named Look Target.");
            Row("[glance Name]", "Move the eyes first. The head follows. Use any look target.");
            Row("[eyesonly Name]", "Move only the eyes to a nearby look target. Use [look Name] to aim both again.");
            Row("[lean in]  [lean left]", "Lean in, left or right; [lean center] straightens up.");
            Row("[sing]  [sing soft]", "Sustain vowels with word times. Soft limits jaw travel. Use [sing big] for more.");
            Row("[speak]  [sing off]", "Return to speech. Audio stays the same.");
            Row("[eyes closed]", "Hold shut. [eyes soft] lowers the lids partway. [eyes open] releases.");
            Row("[head up]  [head left]", "Lift or lower the chin with up or down. Tilt left or right. Use center to reset.");
            Row("[shake]", "Shake the head once.");
            Row("[feel grin]", "Hold a broad smile. [feel surprised] widens the eyes and lifts the brows.");
            Row("[feel excited]", "Open the eyes and lift the smile while speaking. Use [feel off] to release.");
            Row("[feel beam]", "Smile with parted lips during pauses. Words keep their mouth shapes.");
            Row("[feel smile]", "Hold a smile using the character’s own happy expression. Use [feel smile small] for a smaller opening between words.");
            Row("[feel tender]", "Hold happy, tender, sad or bold. Use off to release.");
            Row("[tempo 120]", "20 to 400 beats per minute. The next word falls on a beat.");
            Row("[sway planted]", "Sway with quiet hips and no heel lifts. Add slow for a long note.");
            Row("[sway]  [bounce]", "Shift weight or bend knees to the beat. Try small, big, slow or off.");
            Row("[tap]", "Tap the right foot. Also left, right or off.");
            Row("[step left]  [turn left]", "Left, right or center. Steps also take forward and back.");
            Row("[step forward small]", "Shorten a step in any direction.");
            Row("[turn left wide]", "Turn farther left or right. Use a look or glance to aim the head.");
            Row("[hand gather]", "Curl the fingers loosely. [hand open] unfolds them, palm up.");
            Row("[hand left open]", "Use hand for the right, hand left for the left, hands for both.");
            Row("[glide left]  [glide right]", "Take a small side step and bring the other foot along. Allow two beats.");
            Row("[hands chest]", "Rest both hands on the chest, right over left. Release with [hands down].");
            Row("[chest sweep left]  [chest sweep right]", "Start opposite the named side and sweep toward it in time with the beat.");
            Row("[chest catch left]  [chest catch right]", "Turn the head and chest briefly to one side, then come back to center.");
            Row("[chest ask left]  [chest ask right]", "Lean forward and turn toward one side on a word. The feet stay put.");
            Row("[head ask left]  [hands ask left]", "Turn and tilt with a brow lift. Lead the low palms with one shoulder. Use left or right.");
            Row("[hands ask]", "Draw the elbows in and hold both palms up low. Try it after [hands open].");
            Row("[hands press]", "Press both palms down beside the hips on the beat. Release with [hands down].");
            Row("[hands swing]", "Swing both arms low to the beat. End with [hands down] or [hands behind].");
            Row("[hands behind]", "Let both arms hang low behind the hips. Put it first to start there. [hands down] releases them.");
            Row("[chest lift]", "Raise the chest and hold. [chest center] settles it again.");
            Row("[hands out]", "Try heart, open, gather, out, up, float, hip, fist, point, stop, wave or down.");
            Row("[shrug]  [breathe]", "Lift the shoulders and show the palms, or take a breath.");
            Row("[relax]", "Release the dance, hand poses, chest lift, head, eyes, feeling and singing.");
            EditorGUILayout.LabelField("Single moves", EditorStyles.miniBoldLabel);
            Row("[sway left]  [sway right]", "Shift weight to that side. Alternate on the beat or use [sway center] to settle.");
            Row("[dip]", "Bend the knees once and rise.");
            Row("[heart left]  [heart right]", "Bring that hand toward the chest.");
            Row("[offer left]  [offer right]", "Reach out with that hand.");
            Row("[arms open]  [arms down]", "Spread both arms or return to the animation.");
            EditorGUILayout.LabelField("Use the character's left and right. Each arm cue replaces the last. Combine with sways, looks and leans.", EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.LabelField(Names(targets), EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.LabelField("Other tag names are not built in: they only reach your own SpeechLine.TagReached handlers.", EditorStyles.wordWrappedMiniLabel);
        }

        private static void Row(string tag, string meaning)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.SelectableLabel(tag, EditorStyles.miniBoldLabel, GUILayout.Width(TagWidth), GUILayout.Height(EditorGUIUtility.singleLineHeight));
                EditorGUILayout.LabelField(meaning, EditorStyles.wordWrappedMiniLabel);
            }
        }

        private static string Names(IReadOnlyList<SpeechLookTarget> targets)
        {
            if (targets.Count == 0) return "No Look Targets yet: add them on Character Speech to use [look Name].";
            var names = new StringBuilder("Look Targets:");
            foreach (var target in targets) names.Append(" [look ").Append(target.Name).Append(']');
            return names.ToString();
        }
    }
}
