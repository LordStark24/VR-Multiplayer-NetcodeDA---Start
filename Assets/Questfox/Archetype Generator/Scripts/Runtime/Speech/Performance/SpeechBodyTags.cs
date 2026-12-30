using System;
using System.Globalization;

namespace QFS
{
    // The words the body tags understand. One place for playback and for the inspector's script check.
    internal static class SpeechBodyTags
    {
        private static readonly char[] Separators = { ' ', ',', '\t' };
        private static readonly string[] Rhythm = { "small", "big", "slow", "off" };
        private static readonly string[] Sways = { "small", "big", "slow", "planted", "off" };
        private static readonly string[] Places = { "left", "right", "forward", "back", "center" };
        private static readonly string[] Sides = { "left", "right" };
        private static readonly string[] Turns = { "left", "right", "center" };
        private static readonly string[] Taps = { "left", "right", "off" };
        private static readonly string[] Heads = { "up", "down", "left", "right", "center" };
        private static readonly string[] Chest = { "lift", "center" };
        private static readonly string[] Eyes = { "closed", "soft", "open" };
        private static readonly string[] Feelings = { "happy", "excited", "tender", "sad", "bold", "grin", "beam", "smile", "surprised", "off" };
        private static readonly string[] Sings = { "soft", "big", "off" };
        private static readonly string[] Poses = { "heart", "open", "out", "up", "float", "hip", "fist", "point", "gather", "stop", "wave", "down" };

        internal static bool Has(string argument, string word)
        {
            int at = 0;
            while ((at = argument.IndexOf(word, at, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                int end = at + word.Length;
                if ((at == 0 || Array.IndexOf(Separators, argument[at - 1]) >= 0) && (end == argument.Length || Array.IndexOf(Separators, argument[end]) >= 0)) return true;
                at = end;
            }
            return false;
        }

        internal static bool FixedSway(SpeechTag tag) => tag.Name == "sway" && Array.Exists(Turns, w => string.Equals(w, tag.Argument, StringComparison.OrdinalIgnoreCase));

        internal static bool Accepts(SpeechTag tag)
        {
            if (tag.Name == "speak") return tag.Argument.Length == 0;
            if (FixedSway(tag) || !IsBodyTag(tag.Name)) return false;
            if (Words(tag.Name) == null && tag.Name != "tempo") return tag.Argument.Length == 0;
            return Problem(tag) == null;
        }

        internal static bool IsBodyTag(string name) => Words(name) != null || name == "tempo" || name == "shake" || name == "shrug" || name == "breathe" || name == "relax";

        internal static bool TryTempo(string argument, out float bpm)
            => float.TryParse(argument, NumberStyles.Float, CultureInfo.InvariantCulture, out bpm) && bpm >= 20f && bpm <= 400f;

        internal static bool TryHand(string argument, out SpeechHandPose pose)
        {
            pose = SpeechHandPose.Rest;
            if (Has(argument, "heart")) pose = SpeechHandPose.Heart;
            else if (Has(argument, "open")) pose = SpeechHandPose.Open;
            else if (Has(argument, "out")) pose = SpeechHandPose.Out;
            else if (Has(argument, "up")) pose = SpeechHandPose.Up;
            else if (Has(argument, "float")) pose = SpeechHandPose.Float;
            else if (Has(argument, "hip")) pose = SpeechHandPose.Hip;
            else if (Has(argument, "gather")) pose = SpeechHandPose.Gather;
            else if (Has(argument, "fist")) pose = SpeechHandPose.Fist;
            else if (Has(argument, "point")) pose = SpeechHandPose.Point;
            else if (Has(argument, "stop")) pose = SpeechHandPose.Stop;
            else if (Has(argument, "wave")) pose = SpeechHandPose.Wave;
            else return Has(argument, "down");
            return true;
        }

        // What is wrong with a body tag's words, or null.
        internal static string Problem(SpeechTag tag)
        {
            if (tag.Name == "tempo") return TryTempo(tag.Argument, out _) ? null : "write the beats per minute, for example [tempo 120].";
            if (FixedSway(tag)) return null;
            if (tag.Name == "glide" && !Array.Exists(Sides, w => string.Equals(w, tag.Argument, StringComparison.OrdinalIgnoreCase)))
                return "use left or right.";
            if (tag.Name == "chest" && (string.Equals(tag.Argument, "sweep left", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(tag.Argument, "sweep right", StringComparison.OrdinalIgnoreCase))) return null;
            if (tag.Name == "chest" && (string.Equals(tag.Argument, "catch left", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(tag.Argument, "catch right", StringComparison.OrdinalIgnoreCase))) return null;
            if ((tag.Name == "hands" || tag.Name == "head" || tag.Name == "chest") &&
                (string.Equals(tag.Argument, "ask left", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(tag.Argument, "ask right", StringComparison.OrdinalIgnoreCase))) return null;
            if (tag.Name == "hands" && (string.Equals(tag.Argument, "behind", StringComparison.OrdinalIgnoreCase)
                || string.Equals(tag.Argument, "chest", StringComparison.OrdinalIgnoreCase)
                || string.Equals(tag.Argument, "ask", StringComparison.OrdinalIgnoreCase)
                || string.Equals(tag.Argument, "press", StringComparison.OrdinalIgnoreCase)
                || string.Equals(tag.Argument, "swing", StringComparison.OrdinalIgnoreCase))) return null;
            var words = Words(tag.Name);
            if (words == null) return null;
            var given = tag.Argument.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
            if (tag.Name == "feel" && Has(tag.Argument, "smile"))
                return given.Length == 1 || (given.Length == 2 && Has(tag.Argument, "small"))
                    ? null : "use [feel smile] or [feel smile small].";
            if (tag.Name == "turn" && Has(tag.Argument, "wide"))
                return given.Length == 2 && (Has(tag.Argument, "left") || Has(tag.Argument, "right"))
                    ? null : "use [turn left wide] or [turn right wide].";
            if (tag.Name == "step" && Has(tag.Argument, "small"))
                return given.Length == 2 && Array.Exists(Places, w => w != "center" && Has(tag.Argument, w))
                    ? null : "use small with left, right, forward or back.";
            bool optional = tag.Name == "sway" || tag.Name == "bounce" || tag.Name == "tap" || tag.Name == "sing";
            bool hand = tag.Name == "hand" || tag.Name == "hands";
            if (given.Length == 0 && optional) return null;
            bool known = given.Length > 0 && (!hand || TryHand(tag.Argument, out _));
            foreach (string word in given)
                known &= Array.Exists(words, w => string.Equals(w, word, StringComparison.OrdinalIgnoreCase))
                    || tag.Name == "hand" && (string.Equals(word, "left", StringComparison.OrdinalIgnoreCase) || string.Equals(word, "right", StringComparison.OrdinalIgnoreCase));
            if (known) return null;
            return "use " + string.Join(", ", words, 0, words.Length - 1) + " or " + words[words.Length - 1] + (tag.Name == "hand" ? ", and left for the left hand." : ".");
        }

        private static string[] Words(string name)
        {
            switch (name)
            {
                case "sway": return Sways;
                case "bounce": return Rhythm;
                case "tap": return Taps;
                case "glide": return Sides;
                case "step": return Places;
                case "turn": return Turns;
                case "chest": return Chest;
                case "head": return Heads;
                case "eyes": return Eyes;
                case "feel": return Feelings;
                case "sing": return Sings;
                case "hand": case "hands": return Poses;
                default: return null;
            }
        }
    }
}
