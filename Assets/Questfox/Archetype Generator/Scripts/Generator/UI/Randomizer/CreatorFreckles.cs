using UnityEngine;

namespace QFS
{
    // The creator's freckle chance for Randomize: how often a randomized character gets freckles when the archetype it
    // is rolled from has no Freckle chance of its own. Kept per viewer (PlayerPrefs) as a convenience, like the hat
    // style switch; nothing about a character depends on it once rolled. Runtime characters use their archetype's
    // chance, else SkinDetailSettings.DefaultFreckleChance.
    internal static class CreatorFreckles
    {
        const string Key = "QFS.ArchetypeGenerator.FreckleChance";
        // The steps a click moves through.
        internal static readonly float[] Steps = { 0f, .1f, .25f, .5f, .75f, 1f };
        private static float? _chance;

        public static float Chance
        {
            get
            {
                if (_chance.HasValue) return _chance.Value;
                float stored = SkinDetailSettings.DefaultFreckleChance;
                try { stored = PlayerPrefs.GetFloat(Key, stored); } catch { }
                _chance = Mathf.Clamp01(float.IsNaN(stored) ? SkinDetailSettings.DefaultFreckleChance : stored);
                return _chance.Value;
            }
            set
            {
                _chance = Mathf.Clamp01(value);
                try { PlayerPrefs.SetFloat(Key, _chance.Value); } catch { }
            }
        }

        // The next step up (wrapping to 0 after 100 %), or down.
        internal static float Step(float chance, int direction)
        {
            int nearest = 0;
            for (int i = 1; i < Steps.Length; i++) if (Mathf.Abs(Steps[i] - chance) < Mathf.Abs(Steps[nearest] - chance)) nearest = i;
            return Steps[(nearest + direction + Steps.Length) % Steps.Length];
        }

        internal static string Label(float chance) => Mathf.RoundToInt(chance * 100f) + " %";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _chance = null;
    }
}
