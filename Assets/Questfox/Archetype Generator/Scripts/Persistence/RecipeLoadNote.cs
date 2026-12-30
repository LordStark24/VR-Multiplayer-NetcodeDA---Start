using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Translation = QFS.BlendShapeTranslationSO.Translation;

namespace QFS
{
    // A character file loads exactly as saved and is never corrected. When it holds proportions the creator's own
    // sliders and rules would not make (a value past its slider, a head size that doesn't follow the height, a pair of
    // sliders the creator keeps apart), one calm info line in the Console says so, so a buyer who sees an odd head
    // knows it comes from the file and not from the generator.
    //
    // Only loads of a saved character run this: the creator's load and Import, and a Character Spawner given a
    // character (its recipe field, SpawnCharacterFromJson, SpawnCharacter with a recipe). Archetypes and everything
    // the generator rolls itself are never checked: the generator keeps those inside its ranges, and a rolled
    // character that broke them would be a data error in a range, which the internal checks look for instead.
    internal static class RecipeLoadNote
    {
        // On for every load. The load note tests and the internal checks switch it off around their own fixtures.
        internal static bool Enabled = true;

        // How far a head may differ from the size the generator sets for that height before the note mentions it.
        internal const float HeadSizeTolerance = 0.01f;
        // Saved numbers go through text; a value this close to a slider's end (as a share of the slider's span)
        // counts as on it.
        internal const float RoundingMargin = 0.001f;

        // One line per character file per session: the same file spawned for a whole crowd is noted once. The key is
        // the line itself (the file's name plus what differs), so two files are only folded together when the note
        // would read the same. Cleared when Play Mode starts, also with domain reload off.
        private static readonly HashSet<string> Reported = new HashSet<string>(StringComparer.Ordinal);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSession()
        {
            Reported.Clear();
            _cachedFor = null;
        }

        // Tests start from a clean session.
        internal static void ResetForTests() => ResetSession();

        // Logs the note for a loaded character, once per session. Returns the line, or null when there is nothing to
        // say (or it was said already this session, or the note is off).
        internal static string Report(CharacterRecipeSO recipe, BlendShapeTranslationSO translations, string fileName, UnityEngine.Object context)
        {
            if (!Enabled || recipe == null || recipe.IsArchetype || translations == null) return null;
            string line = Describe(recipe, translations, fileName);
            if (line == null || !Reported.Add(line)) return null;
            Debug.Log(line, context);
            return line;
        }

        // The full line for this character, or null when it matches the generator's own proportions.
        internal static string Describe(CharacterRecipeSO recipe, BlendShapeTranslationSO translations, string fileName)
        {
            var differences = FindDifferences(recipe, translations);
            if (differences == null) return null;
            string name = string.IsNullOrWhiteSpace(fileName) ? "A character" : fileName.Trim();
            var line = new StringBuilder(name).Append(" loaded as saved.");
            foreach (string difference in differences) line.Append(' ').Append(difference);
            return line.Append(" No action needed if this is intended.").ToString();
        }

        // Every difference as one short sentence, or null when there is none. Allocates only when something differs.
        internal static List<string> FindDifferences(CharacterRecipeSO recipe, BlendShapeTranslationSO translations)
        {
            if (recipe == null || translations == null || recipe.IsArchetype) return null;
            var table = Table(translations);
            List<string> differences = null;

            var height = recipe.HeightData;
            if (height != null)
            {
                CheckRange(table, "Height", height.HeightValue, ref differences);
                CheckRange(table, "ShoulderSize", height.ShouldersValue, ref differences);
                CheckHead(table, height, ref differences);
            }

            // Body and face sliders. A slider with two sides (say Ear's Size: small to big) is stored as two blend
            // shapes; each is checked against its own side, and each slider is named once.
            HashSet<Translation> seen = null;
            foreach (var shape in recipe.GlobalBlendShapesData) CheckShape(table, shape, ref seen, ref differences);
            foreach (var slot in recipe.SlotData)
                foreach (var shape in slot.BlendShapeData) CheckShape(table, shape, ref seen, ref differences);
            foreach (var accessory in recipe.AccessoryData)
                foreach (var shape in accessory.BlendShapeData) CheckShape(table, shape, ref seen, ref differences);

            CheckEyes(table, recipe.EyeColor, ref differences);
            CheckPairs(recipe, ref differences);
            return differences;
        }

        private static void CheckHead(Dictionary<string, Entry> table, HeightControlData height, ref List<string> differences)
        {
            if (!table.TryGetValue("HeadSize", out var head) || height.HeightValue == null || height.HeadSizeValue == null) return;
            // The same rule HeightControlData.SetHeight applies whenever the height changes; the head bone is
            // 1 + HeadSize - Height (CharacterRigBinding).
            const float OriginalHeightMin = -0.2f, OriginalHeightMax = 0.2f;
            float bodyHeight = height.HeightValue.Min;
            float usual = Mathf.Lerp(head.Translation.LimitMin, head.Translation.LimitMax, (bodyHeight - OriginalHeightMin) / (OriginalHeightMax - OriginalHeightMin));
            float usualScale = 1f + usual - bodyHeight;
            if (usualScale <= 0f) return;
            float ratio = (1f + height.HeadSizeValue.Min - bodyHeight) / usualScale;
            if (Mathf.Abs(ratio - 1f) <= HeadSizeTolerance) return;
            // Never round a real difference to "100 %".
            int percent = Mathf.RoundToInt(ratio * 100f);
            if (percent == 100) percent = ratio > 1f ? 101 : 99;
            Add(ref differences, "Head size is " + percent.ToString(CultureInfo.InvariantCulture) + " % of the generator's usual size for this height.");
        }

        private static void CheckRange(Dictionary<string, Entry> table, string name, RangedFloat value, ref List<string> differences)
        {
            if (value == null || !table.TryGetValue(name, out var entry)) return;
            var translation = entry.Translation;
            CheckValue(entry.Label, value.Min, translation.LimitMin, translation.LimitMax, ref differences);
        }

        private static void CheckShape(Dictionary<string, Entry> table, BlendShapesData shape, ref HashSet<Translation> seen, ref List<string> differences)
        {
            if (shape == null || shape.BlendShapeWeight == null || string.IsNullOrEmpty(shape.BlendShapeName)) return;
            if (!table.TryGetValue(shape.BlendShapeName, out var entry) || !entry.Checked) return;
            var translation = entry.Translation;
            bool twoSided = !string.IsNullOrEmpty(translation.NegativeBlendShape);
            // Each stored blend shape against its own side of the slider.
            float sideMin = twoSided ? 0f : translation.LimitMin;
            float sideMax = entry.Negative ? translation.NegativeLimitMax : translation.LimitMax;
            var weight = shape.BlendShapeWeight;
            bool minOut = Outside(weight.Min, sideMin, sideMax), maxOut = Outside(weight.Max, sideMin, sideMax);
            if (!minOut && !maxOut) return;
            if (seen != null && seen.Contains(translation)) return;
            (seen ??= new HashSet<Translation>()).Add(translation);
            float stored = maxOut ? weight.Max : weight.Min;
            // Named as the slider reads: a two-sided slider runs from minus its negative side to plus its positive side.
            float shown = entry.Negative ? -stored : stored;
            float min = twoSided ? -translation.NegativeLimitMax : translation.LimitMin;
            // Eye's Depth is the one slider the build holds to its range (RecipeResolver.ClampEyeDepth), so say so.
            if (translation.BlendShape == RecipeResolver.EyeDepthMorph)
                Add(ref differences, entry.Label + " is " + Number(shown) + ", past its slider; it is built at the slider's end (" + Number(entry.Negative ? min : translation.LimitMax) + ").");
            else
                Add(ref differences, Sentence(entry.Label, shown, min, translation.LimitMax));
        }

        private static void CheckEyes(Dictionary<string, Entry> table, EyeColorPreset eyes, ref List<string> differences)
        {
            if (eyes == null) return;
            Eye(table, nameof(EyeColorPreset.IrisRadius), eyes.IrisRadius, ref differences);
            Eye(table, nameof(EyeColorPreset.IrisSoftness), eyes.IrisSoftness, ref differences);
            Eye(table, nameof(EyeColorPreset.IrisDepth), eyes.IrisDepth, ref differences);
            Eye(table, nameof(EyeColorPreset.IrisDetail), eyes.IrisDetail, ref differences);
            Eye(table, nameof(EyeColorPreset.IrisDetailDensity), eyes.IrisDetailDensity, ref differences);
            Eye(table, nameof(EyeColorPreset.PupilRadius), eyes.PupilRadius, ref differences);
            Eye(table, nameof(EyeColorPreset.PupilSoftness), eyes.PupilSoftness, ref differences);
            Eye(table, nameof(EyeColorPreset.SpecRadius), eyes.SpecRadius, ref differences);
            Eye(table, nameof(EyeColorPreset.SpecSoftness), eyes.SpecSoftness, ref differences);
            Eye(table, nameof(EyeColorPreset.ShadowRadius), eyes.ShadowRadius, ref differences);
            Eye(table, nameof(EyeColorPreset.ShadowOffset), eyes.ShadowOffset, ref differences);
            Eye(table, nameof(EyeColorPreset.ShadowSoftness), eyes.ShadowSoftness, ref differences);
            Eye(table, nameof(EyeColorPreset.ShadowLightness), eyes.ShadowLightness, ref differences);
        }

        private static void Eye(Dictionary<string, Entry> table, string name, RangedFloat value, ref List<string> differences)
        {
            if (value == null || !table.TryGetValue(name, out var entry)) return;
            float shown = Outside(value.Min, entry.Translation.LimitMin, entry.Translation.LimitMax) ? value.Min : value.Max;
            CheckValue(entry.Label, shown, entry.Translation.LimitMin, entry.Translation.LimitMax, ref differences);
        }

        // Slider pairs the creator keeps apart (MaxSum in the translations): today Eye Shape with Upper Lid Raise,
        // which may not both be low. Read from the data, so a rule added there is checked here too.
        private static void CheckPairs(CharacterRecipeSO recipe, ref List<string> differences)
        {
            foreach (var pair in _pairs)
            {
                var first = Find(recipe, pair.First);
                var second = Find(recipe, pair.Second);
                if (first?.BlendShapeWeight == null || second?.BlendShapeWeight == null) continue;
                float sum = first.BlendShapeWeight.Max + second.BlendShapeWeight.Max;
                // These sliders run 0 to 100, so the rounding margin is a tenth of a point.
                const float Margin = RoundingMargin * 100f;
                bool apart = pair.Floor ? sum < pair.Sum - Margin : sum > pair.Sum + Margin;
                if (apart) Add(ref differences, pair.FirstLabel + " and " + pair.SecondLabel + " are set to a combination the creator's sliders don't make together.");
            }
        }

        // CharacterRecipeSO.GetBlendShape without building a list on every load.
        private static BlendShapesData Find(CharacterRecipeSO recipe, string name)
        {
            foreach (var shape in recipe.GlobalBlendShapesData) if (shape != null && shape.BlendShapeName == name) return shape;
            foreach (var slot in recipe.SlotData)
                foreach (var shape in slot.BlendShapeData) if (shape != null && shape.BlendShapeName == name) return shape;
            return null;
        }

        private static void CheckValue(string label, float value, float min, float max, ref List<string> differences)
        {
            if (Outside(value, min, max)) Add(ref differences, Sentence(label, value, min, max));
        }

        private static bool Outside(float value, float min, float max)
        {
            float margin = Mathf.Max(1e-5f, (max - min) * RoundingMargin);
            return value < min - margin || value > max + margin;
        }

        private static string Sentence(string label, float value, float min, float max) =>
            label + " is " + Number(value) + ", outside its slider (" + Number(min) + " to " + Number(max) + ").";

        private static string Number(float value) => ((double)value).ToString("0.###", CultureInfo.InvariantCulture);

        private static void Add(ref List<string> differences, string sentence) => (differences ??= new List<string>()).Add(sentence);

        // ---------- the translations, looked up by name ----------

        private sealed class Entry
        {
            public Translation Translation;
            public string Label;
            public bool Negative;
            // Expressions are left out: they follow the expression point, not a saved slider.
            public bool Checked;
        }

        private sealed class Pair
        {
            public string First, Second, FirstLabel, SecondLabel;
            public float Sum;
            // True: the two may not add up to less than Sum (both low); false: not to more (both high).
            public bool Floor;
        }

        private static BlendShapeTranslationSO _cachedFor;
        private static Dictionary<string, Entry> _table;
        private static List<Pair> _pairs = new List<Pair>();

        // Built once per translations asset (and again each Play Mode start), so a load costs dictionary lookups only.
        private static Dictionary<string, Entry> Table(BlendShapeTranslationSO translations)
        {
            if (_table != null && ReferenceEquals(_cachedFor, translations)) return _table;
            var table = new Dictionary<string, Entry>(StringComparer.Ordinal);
            foreach (var block in translations.BlendShapeTranslations)
            {
                if (block == null) continue;
                bool isChecked = block.Category != BlendShapeTranslationSO.Categories.Expressions;
                foreach (var translation in block.Translations)
                {
                    if (translation == null || string.IsNullOrEmpty(translation.BlendShape)) continue;
                    string label = string.IsNullOrWhiteSpace(translation.UIName) ? SplitWords(translation.BlendShape) : translation.UIName.Trim();
                    if (!table.ContainsKey(translation.BlendShape))
                        table.Add(translation.BlendShape, new Entry { Translation = translation, Label = label, Checked = isChecked });
                    if (!string.IsNullOrEmpty(translation.NegativeBlendShape) && !table.ContainsKey(translation.NegativeBlendShape))
                        table.Add(translation.NegativeBlendShape, new Entry { Translation = translation, Label = label, Negative = true, Checked = isChecked });
                }
            }
            var pairs = new List<Pair>();
            foreach (var entry in table.Values)
            {
                var owner = entry.Translation;
                if (entry.Negative || owner.MaxSum < 0f || owner.MaxSumWith == null) continue;
                foreach (var partner in owner.MaxSumWith)
                    if (partner != null && !string.IsNullOrEmpty(partner.BlendShapeName) && table.TryGetValue(partner.BlendShapeName, out var other))
                        pairs.Add(new Pair { First = owner.BlendShape, Second = partner.BlendShapeName, FirstLabel = entry.Label, SecondLabel = other.Label, Sum = owner.MaxSum, Floor = partner.Invert });
            }
            _cachedFor = translations;
            _table = table;
            _pairs = pairs;
            return table;
        }

        // "IrisDetailDensity" -> "Iris Detail Density", for the eye values the translations leave unnamed.
        private static string SplitWords(string name)
        {
            var words = new StringBuilder(name.Length + 4);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (c == '_') { words.Append(' '); continue; }
                if (i > 0 && char.IsUpper(c) && !char.IsUpper(name[i - 1]) && name[i - 1] != '_') words.Append(' ');
                words.Append(c);
            }
            return words.ToString();
        }
    }
}
