using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    // Resolves the texture Id strings stored in recipe/palette JSON (ColorDto.TextureIds) to an
    // actual Texture, via ArchetypeGeneratorRootSO.SkinColorTextures. Mirrors DefinitionResolver's
    // lazy-build pattern.
    internal static class TextureRegistry
    {
        private static Dictionary<string, Texture> _byId;

        public static Texture Resolve(string id)
        {
            EnsureBuilt();
            if (string.IsNullOrEmpty(id)) return null;
            return _byId.TryGetValue(id, out var texture) ? texture : null;
        }

        public static void Invalidate() => _byId = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnPlaySessionStart() => Invalidate();

        private static void EnsureBuilt()
        {
            if (_byId != null) return;
            _byId = new Dictionary<string, Texture>();

            var root = Resources.Load<ArchetypeGeneratorRootSO>("ArchetypeGeneratorRoot");
            if (root?.SkinColorTextures == null) return;

            foreach (var entry in root.SkinColorTextures)
            {
                if (entry == null || string.IsNullOrEmpty(entry.Id) || entry.Texture == null) continue;
                _byId[entry.Id] = entry.Texture;
            }
        }
    }
}
