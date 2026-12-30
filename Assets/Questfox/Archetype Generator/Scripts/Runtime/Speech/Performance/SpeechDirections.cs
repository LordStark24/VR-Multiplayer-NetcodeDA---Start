using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class SpeechDirections
    {
        private readonly List<SpeechTag> _looks = new List<SpeechTag>();
        private List<SpeechTag> _headLooks;
        private readonly List<SpeechTag> _leans = new List<SpeechTag>();

        internal float Start => Mathf.Min(_looks.Count == 0 ? float.PositiveInfinity : _looks[0].Time,
            _leans.Count == 0 ? float.PositiveInfinity : _leans[0].Time);

        internal void Add(SpeechTag tag)
        {
            if (tag.Name == "lean") _leans.Add(tag);
            else
            {
                // Split the tracks only on the first independent eye cue. A head
                // movement already underway should finish even after a seek.
                if (tag.Name == "eyesonly") _headLooks ??= new List<SpeechTag>(_looks);
                else
                {
                    _headLooks?.Add(tag);
                    // Equal-time tags can arrive in either order. The explicit eye
                    // target wins for the eyes while the head keeps its own cue.
                    if (_looks.Count > 0 && _looks[_looks.Count - 1].Name == "eyesonly" &&
                        _looks[_looks.Count - 1].Time == tag.Time) return;
                }
                _looks.Add(tag);
            }
        }

        internal static void Accents(List<SpeechAccent> accents, float strength, float weight, int? recordedSeed, ref SpeechPose pose)
        {
            int low = 0, high = accents.Count;
            while (low < high)
            {
                int mid = (low + high) / 2;
                if (accents[mid].Time <= pose.Time + (recordedSeed.HasValue ? .48f : 0f)) low = mid + 1;
                else high = mid;
            }
            float scale = strength * weight;
            for (int i = low - 1; i >= 0; i--)
            {
                float t = pose.Time - accents[i].Time;
                if (t >= 2.9f) break;
                if (recordedSeed.HasValue && accents[i].Kind == SpeechAccentKind.Smile)
                {
                    // Settle into a smile before the sound. The chin follows a little later.
                    float side = SpeechCompileSettings.Hash01(recordedSeed.Value, i) < .5f ? -1f : 1f;
                    float smile = scale * Pulse(t + .48f, .54f, 1.16f, 2.32f);
                    pose.Smile = Mathf.Max(pose.Smile, Mathf.Min(1f, smile + .38f * scale * Pulse(t + .06f, .32f, .51f, 1.05f)));
                    pose.HeadOffset.z += side * 6f * scale * Pulse(t + .13f, .42f, .65f, 1.68f);
                    pose.HeadOffset.y -= 4.5f * scale * Pulse(t + .14f, .26f, .35f, 1.14f);
                    continue;
                }
                if (recordedSeed.HasValue && accents[i].Kind == SpeechAccentKind.Brow)
                {
                    pose.Brow = Mathf.Max(pose.Brow, scale * Pulse(t + .24f, .26f, .40f, .86f));
                    pose.HeadOffset.y += scale * 2.6f * Pulse(t + .29f, .16f, .18f, .43f);
                    continue;
                }
                if (t < 0f) continue;
                switch (accents[i].Kind)
                {
                    case SpeechAccentKind.Smile: pose.Smile = Mathf.Max(pose.Smile, scale * Pulse(t, .18f, .7f, 1.4f)); break;
                    case SpeechAccentKind.Blink: pose.Blink = Mathf.Max(pose.Blink, weight * Pulse(t, .06f, .10f, .24f)); break;
                    case SpeechAccentKind.Nod: pose.Nod = Mathf.Max(pose.Nod, scale * Pulse(t, .14f, .15f, .48f)); break;
                    case SpeechAccentKind.Brow: pose.Brow = Mathf.Max(pose.Brow, scale * Pulse(t, .12f, .16f, .56f)); break;
                    case SpeechAccentKind.Curious: pose.Curious = Mathf.Max(pose.Curious, scale * Pulse(t, .35f, 2.2f, 2.9f)); break;
                    case SpeechAccentKind.Like: pose.Like = Mathf.Max(pose.Like, scale * Pulse(t, .35f, 2.2f, 2.9f)); break;
                    case SpeechAccentKind.Unsure: pose.Unsure = Mathf.Max(pose.Unsure, scale * Pulse(t, .35f, 2.2f, 2.9f)); break;
                }
            }
        }

        internal static float Pulse(float t, float attack, float hold, float end)
            => t < attack ? Mathf.SmoothStep(0f, 1f, t / attack) : Mathf.SmoothStep(1f, 0f, (t - hold) / (end - hold));

        internal static void Direct(SpeechDirections directions, CharacterSpeech actor, float strength, float weight, bool recorded, ref SpeechPose pose)
        {
            int lean = Last(directions?._leans, pose.Time);
            if (lean >= 0)
            {
                var cues = directions._leans;
                pose.Lean = Blend(cues, lean, pose.Time, .42f, actor, Vector3.zero, false);
                pose.LeanWeight = strength * weight;
            }
            int gaze = Last(directions?._looks, pose.Time);
            var camera = Camera.main;
            var lens = camera != null ? camera.transform.position : actor.transform.TransformPoint(0f, 1.6f, 2f);
            pose.HeadGaze = pose.Gaze = lens;
            pose.GazeWeight = weight;
            pose.DirectedGaze = true;
            if (gaze < 0) return;
            var look = directions._looks[gaze];
            if (!Matches(look.Argument, "camera") && !Matches(look.Argument, "lens"))
                pose.EyeOffset = Vector2.zero;
            if (recorded)
                pose.Lids += .32f * strength * weight * Pulse(pose.Time - look.Time, .07f, .08f, .24f);
            // The eyes acquire the target first. The neck turns on a longer arc, including on a seek.
            pose.Gaze = Blend(directions._looks, gaze, pose.Time, recorded ? .09f : .22f, actor, lens, true);
            bool following = look.Name == "glance" || (gaze > 0 && directions._looks[gaze - 1].Name == "glance" && pose.Time < look.Time + .22f);
            var heads = directions._headLooks;
            if (heads != null)
                pose.HeadGaze = Blend(heads, Last(heads, pose.Time), pose.Time, recorded ? .36f : .22f, actor, lens, true, true);
            else
                pose.HeadGaze = recorded || following
                    ? Blend(directions._looks, gaze, pose.Time, recorded ? .36f : .22f, actor, lens, true, true) : pose.Gaze;
        }

        private static Vector3 Blend(List<SpeechTag> cues, int index, float time, float duration, CharacterSpeech actor, Vector3 rest, bool gaze, bool head = false)
        {
            Vector3 value = Vector3.zero;
            float remaining = 1f;
            while (index >= 0 && remaining > 0f)
            {
                var cue = cues[index--];
                float travel = cue.Name == "eyesonly" ? .10f : cue.Name == "glance" ? (head ? .40f : .10f) : duration;
                float fraction = Mathf.SmoothStep(0f, 1f, (time - cue.Time) / travel);
                value += remaining * fraction * (gaze ? Aim(actor, cue, rest) : Lean(cue.Argument));
                remaining *= 1f - fraction;
                time = cue.Time;
            }
            return value + remaining * rest;
        }

        private static int Last(List<SpeechTag> cues, float time)
        {
            int low = 0, high = cues?.Count ?? 0;
            while (low < high)
            {
                int mid = (low + high) / 2;
                if (cues[mid].Time <= time) low = mid + 1;
                else high = mid;
            }
            return low - 1;
        }

        private static Vector3 Lean(string name)
        {
            if (Matches(name, "left")) return new Vector3(-.04f, -.006f, -.025f);
            if (Matches(name, "right")) return new Vector3(.04f, .003f, 0f);
            if (Matches(name, "in")) return new Vector3(.01f, .005f, .095f);
            return Vector3.zero;
        }

        private static Vector3 Aim(CharacterSpeech actor, SpeechTag tag, Vector3 lens)
        {
            string name = tag.Name == "look_away" ? "away" : tag.Argument;
            if (Matches(name, "camera") || Matches(name, "lens")) return lens;
            var root = actor.transform;
            if (Matches(name, "up")) return lens + .72f * root.right + .32f * root.up;
            if (Matches(name, "down")) return lens - .35f * root.up;
            if (Matches(name, "away") || Matches(name, "right")) return lens + .7f * root.right;
            if (Matches(name, "left")) return lens - .7f * root.right;
            foreach (var target in actor.LookTargets)
                if (target.Target != null && Matches(name, target.Name)) return target.Target.position;
            return lens;
        }

        private static bool Matches(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
