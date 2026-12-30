using System;
using System.Collections.Generic;

namespace QFS
{
    // Loading many recipes on the same archetype (the restored filmstrip) would load that archetype again
    // for each recipe when it's a saved one (DefinitionResolver doesn't cache those), and clone it for each
    // recipe either way (CharacterRecipeSO.CapturedArchetype: megabytes, tens of ms each). Inside a batch
    // both happen once per archetype and are shared, as recipes cloned during a session already share theirs.
    internal sealed class RecipeLoadBatch : IDisposable
    {
        [ThreadStatic] private static RecipeLoadBatch _current;

        private readonly RecipeLoadBatch _outer;
        private readonly Dictionary<CharacterRecipeSO, CharacterRecipeSO.CapturedArchetype> _captures = new();
        private readonly Dictionary<SavedArchetypeKey, CharacterRecipeSO> _savedArchetypes = new();

        public RecipeLoadBatch()
        {
            _outer = _current;
            _current = this;
        }

        public void Dispose() => _current = _outer;

        internal static CharacterRecipeSO.CapturedArchetype CaptureFor(CharacterRecipeSO archetype)
        {
            var batch = _current;
            if (batch == null) return new CharacterRecipeSO.CapturedArchetype(archetype);
            if (!batch._captures.TryGetValue(archetype, out var captured))
                batch._captures[archetype] = captured = new CharacterRecipeSO.CapturedArchetype(archetype);
            return captured;
        }

        internal static bool TryGetSavedArchetype(string id, string name, out CharacterRecipeSO archetype)
        {
            archetype = null;
            var key = new SavedArchetypeKey(id, name);
            return _current != null && _current._savedArchetypes.TryGetValue(key, out archetype) && archetype != null;
        }

        internal static void RememberSavedArchetype(string id, string name, CharacterRecipeSO archetype)
        {
            if (_current != null && archetype != null)
            {
                var key = new SavedArchetypeKey(id, name);
                _current._savedArchetypes[key] = archetype;
            }
        }
    }
}
