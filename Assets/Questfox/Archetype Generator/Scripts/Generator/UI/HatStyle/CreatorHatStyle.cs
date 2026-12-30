using UnityEngine;

namespace QFS
{
    // The creator's own "Random hats" switch: how the character view rolls a hat style when it randomizes from the base
    // archetype; a loaded archetype rolls by its own choice, The switch is Random or Personalities (code can still set a tool to Off). Kept per viewer (PlayerPrefs) as a convenience; nothing about a character depends
    // on it once rolled.
    internal static class CreatorHatStyle
    {
        const string Key = "QFS.ArchetypeGenerator.HatStyleMode";
        private static HatStyleMode? _mode;

        public static HatStyleMode Mode
        {
            get
            {
                if (_mode.HasValue) return _mode.Value;
                int stored = (int)HatStyleMode.Personalities;
                try { stored = PlayerPrefs.GetInt(Key, stored); } catch { }
                // The creator's switch has no Off any more: a saved Off (or anything else) reads as Personalities.
                _mode = stored == (int)HatStyleMode.PureRandom ? HatStyleMode.PureRandom : HatStyleMode.Personalities;
                return _mode.Value;
            }
            set
            {
                _mode = value == HatStyleMode.PureRandom ? HatStyleMode.PureRandom : HatStyleMode.Personalities;
                try { PlayerPrefs.SetInt(Key, (int)_mode.Value); } catch { }
            }
        }

        // The archetype view's previews. The switch sits in the character view, out of sight there, so at Off it does not
        // overrule the choice made in the archetype panel: a named archetype's previews roll as that panel says. The
        // body's built-in base archetype has no such choice and follows the switch, Off included.
        public static HatStyleMode ForArchetypePreviews(CharacterRecipeSO archetype)
        {
            var mode = Mode;
            if (mode != HatStyleMode.Off || archetype == null || string.IsNullOrEmpty(archetype.Id) || DefinitionsManager.Instance == null) return mode;
            var baseArchetype = DefinitionsManager.Instance.GetFirstDefaultArchetypesForBodyType(archetype.BodyDefinitionData);
            return baseArchetype != null && baseArchetype.Id == archetype.Id ? mode : HatStyleMode.Default;
        }
    }
}
