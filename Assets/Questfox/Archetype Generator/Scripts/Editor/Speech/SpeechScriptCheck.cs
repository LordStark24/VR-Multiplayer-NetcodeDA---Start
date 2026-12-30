using System;
using System.Collections.Generic;
using System.Globalization;

namespace QFS
{
    internal static class SpeechScriptCheck
    {
        private static readonly HashSet<string> s_plain = new HashSet<string>(StringComparer.Ordinal) { "nod", "blink", "smile", "curious", "like", "unsure", "brow", "look_away" };
        private static readonly HashSet<string> s_directions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "camera", "lens", "up", "away", "left", "right", "down" };
        private static readonly HashSet<string> s_leans = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "left", "right", "in", "center" };

        internal static List<SpeechDiagnostic> Of(string script, IReadOnlyList<SpeechLookTarget> targets)
        {
            var found = new List<SpeechDiagnostic>();
            CheckTargets(targets, found);
            int open = Unclosed(script);
            if (open >= 0) found.Add(SpeechDiagnostic.Warning($"The '[' at character {open + 1} is never closed, so the rest of the line is spoken as text."));
            var tags = new List<SpeechTag>();
            SpeechTags.Parse(script, tags);
            var custom = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var tag in tags) CheckTag(tag, targets, found, custom);
            if (custom.Count > 0)
                found.Add(SpeechDiagnostic.Info($"[{string.Join("], [", custom)}] {(custom.Count == 1 ? "is" : "are")} not built in: only your own SpeechLine.TagReached handlers react to {(custom.Count == 1 ? "it" : "them")}."));
            return found;
        }

        private static void CheckTag(SpeechTag tag, IReadOnlyList<SpeechLookTarget> targets, List<SpeechDiagnostic> found, SortedSet<string> custom)
        {
            switch (tag.Name)
            {
                case "":
                    Add(found, SpeechDiagnostic.Warning("An empty [] tag does nothing. Name the tag or remove it."));
                    break;
                case "speak":
                case "dip":
                    if (tag.Argument.Length > 0) custom.Add(tag.Name);
                    break;
                case "offer":
                case "heart":
                    if (!string.Equals(tag.Argument, "left", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(tag.Argument, "right", StringComparison.OrdinalIgnoreCase)) custom.Add(tag.Name);
                    break;
                case "arms":
                    if (!string.Equals(tag.Argument, "down", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(tag.Argument, "open", StringComparison.OrdinalIgnoreCase)) custom.Add(tag.Name);
                    break;
                case "pause":
                    if (tag.Argument.Length > 0 && !(float.TryParse(tag.Argument, NumberStyles.Float, CultureInfo.InvariantCulture, out float seconds) && seconds > 0f && float.IsFinite(seconds)))
                        Add(found, SpeechDiagnostic.Warning($"[pause {tag.Argument}]: write the pause in seconds, for example [pause 0.5]."));
                    break;
                case "look":
                case "glance":
                case "eyesonly":
                    CheckLook(tag.Name, tag.Argument, targets, found);
                    break;
                case "lean":
                    if (!s_leans.Contains(tag.Argument)) Add(found, SpeechDiagnostic.Warning($"[{tag}]: lean left, right, in or center."));
                    break;
                default:
                    if (SpeechBodyTags.IsBodyTag(tag.Name))
                    {
                        string problem = SpeechBodyTags.Problem(tag);
                        if (problem != null) Add(found, SpeechDiagnostic.Warning($"[{tag}]: {problem}"));
                        break;
                    }
                    if (!s_plain.Contains(tag.Name)) custom.Add(tag.Name);
                    break;
            }
        }

        private static void CheckLook(string name, string target, IReadOnlyList<SpeechLookTarget> targets, List<SpeechDiagnostic> found)
        {
            if (target.Length == 0)
                Add(found, SpeechDiagnostic.Warning($"[{name}] needs a target: [{name} camera], [{name} up] or [{name} Name] for one of the Look Targets."));
            else if (!s_directions.Contains(target) && IndexOf(targets, target) < 0)
                Add(found, SpeechDiagnostic.Warning($"[{name} {target}]: Character Speech has no Look Target named '{target}'. Add it under Look Targets."));
        }

        private static void CheckTargets(IReadOnlyList<SpeechLookTarget> targets, List<SpeechDiagnostic> found)
        {
            for (int index = 0; index < targets.Count; index++)
            {
                string name = targets[index].Name;
                if (string.IsNullOrWhiteSpace(name))
                {
                    found.Add(SpeechDiagnostic.Warning($"Look Target {index + 1} has no name, so no [look Name] tag can reach it."));
                    continue;
                }
                if (s_directions.Contains(name)) found.Add(SpeechDiagnostic.Warning($"The Look Target '{name}' is hidden by the built-in [look {name.ToLowerInvariant()}]. Rename it."));
                else if (IndexOf(targets, name) < index) Add(found, SpeechDiagnostic.Warning($"Two Look Targets are named '{name}'. Give each its own name."));
                if (targets[index].Target == null) found.Add(SpeechDiagnostic.Info($"The Look Target '{name}' has no Transform yet: assign one in the scene (or from code) before [look {name}] plays."));
            }
        }

        private static int IndexOf(IReadOnlyList<SpeechLookTarget> targets, string name)
        {
            for (int index = 0; index < targets.Count; index++)
                if (string.Equals(targets[index].Name, name, StringComparison.OrdinalIgnoreCase)) return index;
            return -1;
        }

        private static int Unclosed(string script)
        {
            for (int open = script.IndexOf('['); open >= 0; open = script.IndexOf('[', open + 1))
            {
                int close = script.IndexOf(']', open + 1);
                if (close < 0) return open;
                open = close;
            }
            return -1;
        }

        private static void Add(List<SpeechDiagnostic> found, SpeechDiagnostic diagnostic)
        {
            if (!found.Contains(diagnostic)) found.Add(diagnostic);
        }
    }
}
