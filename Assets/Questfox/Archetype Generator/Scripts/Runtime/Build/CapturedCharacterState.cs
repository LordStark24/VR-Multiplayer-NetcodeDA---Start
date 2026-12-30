using System;

namespace QFS
{
    internal sealed class CapturedCharacterState
    {
        private readonly RecipeSnapshot _snapshot;
        public string CatalogHash { get; }

        public CapturedCharacterState(RecipeSnapshot snapshot, CharacterCatalogSO catalog)
        {
            _snapshot = snapshot.Clone();
            CatalogHash = catalog.CatalogHash;
            if (!_snapshot.Validate(out string error)) throw new InvalidOperationException(error);
            foreach (var color in _snapshot.ColorOverrides)
            {
                if (color.HasTexture && string.IsNullOrEmpty(color.TextureId)) color.TextureId = TextureId(color.Texture, catalog.TextureLibrary);
                color.Texture = null;
            }
            foreach (var color in _snapshot.SkinChannels)
            {
                if (color.TextureIds.Count == 0)
                    foreach (var texture in color.Textures) color.TextureIds.Add(texture != null ? TextureId(texture, catalog.TextureLibrary) : null);
                color.Textures.Clear();
            }
        }

        public RecipeSnapshot Copy() => _snapshot.Clone();

        private static string TextureId(UnityEngine.Texture texture, TextureLibrarySO library)
        {
            if (!library.TryFindAddress(texture, out var address)) throw new InvalidOperationException("Uncompiled request texture " + texture.name);
            foreach (var registered in library.RegisteredTextures) if (registered.Address == address) return registered.Id;
            return "qfscompiled:" + address.Page + ":" + address.Slice;
        }
    }
}
