using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    interface IUndoParticipant
    {
        object Capture();
        void Restore(object snapshot);
        void Discard(object snapshot);
        bool SnapshotEquals(object a, object b);
    }

    sealed class RecipeParticipant : IUndoParticipant
    {
        public object Capture()
        {
            var current = RecipeManager.Instance != null ? RecipeManager.Instance.CurrentRecipe : null;
            if (current == null) return null;
            var clone = current.CloneRuntime();
            clone.name = current.name;
            return clone;
        }

        public void Restore(object snapshot)
        {
            if (snapshot is CharacterRecipeSO recipe)
                RecipeManager.Instance.RestoreSnapshot(recipe);
        }

        public void Discard(object snapshot)
        {
            if (snapshot is CharacterRecipeSO recipe)
                RuntimeObjects.Destroy(recipe);
        }

        public bool SnapshotEquals(object a, object b)
        {
            if (a is CharacterRecipeSO ra && b is CharacterRecipeSO rb)
                return JsonUtility.ToJson(ra) == JsonUtility.ToJson(rb);
            return Equals(a, b);
        }
    }

    sealed class PaletteParticipant : IUndoParticipant
    {
        public object Capture() => RuntimeColorPaletteStore.SnapshotRegistry();

        public void Restore(object snapshot)
        {
            if (snapshot is List<RuntimeColorPaletteDto> palettes)
                RuntimeColorPaletteStore.RestoreRegistry(palettes);
        }

        public void Discard(object snapshot) { }

        public bool SnapshotEquals(object a, object b)
        {
            if (a is List<RuntimeColorPaletteDto> la && b is List<RuntimeColorPaletteDto> lb)
                return PaletteEquals(la, lb);
            return Equals(a, b);
        }

        private static bool PaletteEquals(List<RuntimeColorPaletteDto> a, List<RuntimeColorPaletteDto> b)
        {
            if (a == b) return true;
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                var pa = a[i];
                var pb = b[i];
                if (pa == null || pb == null) return false;
                if (pa.Id != pb.Id) return false;
                if (pa.Name != pb.Name) return false;
                if (pa.Archetype != pb.Archetype) return false;
                if (pa.IsActive != pb.IsActive) return false;
                if (pa.UseWeights != pb.UseWeights) return false;
                if (pa.UseUsageLimits != pb.UseUsageLimits) return false;
                if (pa.IsCustomPalette != pb.IsCustomPalette) return false;
                if (pa.Category != pb.Category) return false;
                if (pa.DefinitionId != pb.DefinitionId) return false;
                if (!SameList(pa.ApplicableCategories, pb.ApplicableCategories)) return false;
                if (!SameList(pa.ApplicableDefinitionIds, pb.ApplicableDefinitionIds)) return false;
                if (!SameList(pa.ExcludeFromBodyIds, pb.ExcludeFromBodyIds)) return false;
                if (!ColorsEqual(pa.Colors, pb.Colors)) return false;
            }
            return true;
        }

        private static bool ColorsEqual(List<ColorDto> a, List<ColorDto> b)
        {
            if (a == b) return true;
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                var ca = a[i];
                var cb = b[i];
                if (ca == null || cb == null) return false;
                if (ca.R != cb.R || ca.G != cb.G || ca.B != cb.B || ca.A != cb.A) return false;
                if (ca.Smoothness != cb.Smoothness || ca.Metalic != cb.Metalic) return false;
                if (!SameList(ca.TextureIds, cb.TextureIds)) return false;
            }
            return true;
        }

        private static bool SameList<T>(List<T> a, List<T> b)
        {
            if (a == b) return true;
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (!Equals(a[i], b[i])) return false;
            return true;
        }
    }
}
