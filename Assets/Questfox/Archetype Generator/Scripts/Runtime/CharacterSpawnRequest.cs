using UnityEngine;

namespace QFS
{
    public enum CharacterSpawnMode
    {
        Immediate = 0,
        Streaming = 1
    }

    public readonly struct CharacterSpawnRequest
    {
        public readonly CharacterRecipeSO Recipe;
        public readonly RecipeSnapshot Snapshot;
        public readonly Vector3 Position;
        public readonly Quaternion Rotation;
        public readonly CharacterPhysicsMode PhysicsMode;
        public readonly CharacterSpawnMode SpawnMode;
        // For archetype recipes: the same seed always samples the same character. Null samples a new one.
        public readonly int? Seed;
        // LOD levels built and kept, from full detail down; 0 keeps every level.
        public readonly int LodLevelCount;
        /// <summary>How the character's hat style is rolled from the built-in base archetype (an archetype of your own uses its own choice). Off: the hat as made, whatever the archetype says.</summary>
        public readonly HatStyleMode HatStyleMode;
        /// <summary>Archetype recipes: how the character's glasses style is rolled when the archetype leaves it open.</summary>
        public readonly GlassesStyleMode GlassesStyleMode;
        // Stored switched off, so a request made any way starts with both on.
        private readonly bool _hatFitOff, _glassesStyleOff;
        /// <summary>Hat fit for this character (see CharacterSpawner.HatFitEnabled). On unless WithHatFitEnabled(false).</summary>
        public bool HatFitEnabled => !_hatFitOff;
        /// <summary>The glasses style for this character (see CharacterSpawner.GlassesStyleEnabled). On unless WithGlassesStyleEnabled(false).</summary>
        public bool GlassesStyleEnabled => !_glassesStyleOff;

        public CharacterSpawnRequest(
            CharacterRecipeSO recipe,
            RecipeSnapshot snapshot,
            Vector3 position,
            Quaternion rotation,
            CharacterPhysicsMode physicsMode,
            CharacterSpawnMode spawnMode,
            int? seed = null)
        {
            Recipe = recipe;
            Snapshot = snapshot;
            Position = position;
            Rotation = rotation;
            PhysicsMode = physicsMode;
            SpawnMode = spawnMode;
            Seed = seed;
            LodLevelCount = 0;
            HatStyleMode = HatStyleMode.Default;
            GlassesStyleMode = GlassesStyleMode.Default;
            _hatFitOff = false;
            _glassesStyleOff = false;
        }

        private CharacterSpawnRequest(in CharacterSpawnRequest source, int lodLevelCount, HatStyleMode hatStyleMode, GlassesStyleMode glassesStyleMode, bool hatFitOff, bool glassesStyleOff)
            : this(source.Recipe, source.Snapshot, source.Position, source.Rotation, source.PhysicsMode, source.SpawnMode, source.Seed)
        {
            LodLevelCount = lodLevelCount;
            HatStyleMode = hatStyleMode;
            GlassesStyleMode = glassesStyleMode;
            _hatFitOff = hatFitOff;
            _glassesStyleOff = glassesStyleOff;
        }

        /// <summary>The same request with this hat style mode (Off: the hat as made).</summary>
        public CharacterSpawnRequest WithHatStyleMode(HatStyleMode hatStyleMode) => new CharacterSpawnRequest(this, LodLevelCount, hatStyleMode, GlassesStyleMode, _hatFitOff, _glassesStyleOff);

        /// <summary>The same request with this glasses style mode (Off: the glasses as made).</summary>
        public CharacterSpawnRequest WithGlassesStyleMode(GlassesStyleMode glassesStyleMode) => new CharacterSpawnRequest(this, LodLevelCount, HatStyleMode, glassesStyleMode, _hatFitOff, _glassesStyleOff);

        /// <summary>The same request with hat fit on or off for this character (off: the hat sits where version 1.3.0 put it and hair under it is not moved).</summary>
        public CharacterSpawnRequest WithHatFitEnabled(bool enabled) => new CharacterSpawnRequest(this, LodLevelCount, HatStyleMode, GlassesStyleMode, !enabled, _glassesStyleOff);

        /// <summary>The same request with the glasses style on or off for this character (off: glasses as made, no chin).</summary>
        public CharacterSpawnRequest WithGlassesStyleEnabled(bool enabled) => new CharacterSpawnRequest(this, LodLevelCount, HatStyleMode, GlassesStyleMode, _hatFitOff, !enabled);

        public CharacterSpawnRequest WithLodLevelCount(int lodLevelCount)
        {
            if (lodLevelCount < 0) throw new System.ArgumentOutOfRangeException(nameof(lodLevelCount), "0 keeps every level.");
            return new CharacterSpawnRequest(this, lodLevelCount, HatStyleMode, GlassesStyleMode, _hatFitOff, _glassesStyleOff);
        }

        public static CharacterSpawnRequest FromRecipe(CharacterRecipeSO recipe, Vector3 position, Quaternion rotation, CharacterPhysicsMode physicsMode, CharacterSpawnMode spawnMode, int? seed = null)
        {
            return new CharacterSpawnRequest(recipe, null, position, rotation, physicsMode, spawnMode, seed);
        }

        public static CharacterSpawnRequest FromSnapshot(RecipeSnapshot snapshot, Vector3 position, Quaternion rotation, CharacterPhysicsMode physicsMode, CharacterSpawnMode spawnMode)
        {
            return new CharacterSpawnRequest(null, snapshot, position, rotation, physicsMode, spawnMode);
        }
    }
}
