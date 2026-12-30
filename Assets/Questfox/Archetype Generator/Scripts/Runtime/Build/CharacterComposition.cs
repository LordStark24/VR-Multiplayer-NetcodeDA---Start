using System;
using System.Collections.Generic;

namespace QFS
{
    internal sealed class CharacterComposition
    {
        readonly string _catalogHash;
        readonly int _physicsMode;
        readonly bool _clothingPhysics;
        readonly List<ComposedGroup> _groups = new List<ComposedGroup>();
        readonly List<ComposedPart> _parts = new List<ComposedPart>();
        readonly bool _rigged;
        readonly int _body;
        readonly float _height, _headSize, _shoulders, _fatness;
        internal readonly int LevelCount;

        CharacterComposition(ResolvedCharacter resolved, CharacterCatalogSO catalog, TextureLibrarySO library, int levelCount, bool separateParts, out DrawPlan plan)
        {
            _catalogHash = resolved.CatalogHash;
            _physicsMode = (int)resolved.PhysicsMode;
            _clothingPhysics = resolved.ClothingPhysicsEnabled;
            plan = CharacterDrawPlanner.Plan(resolved, catalog, library, separateParts);
            foreach (var group in plan.Groups) _groups.Add(new ComposedGroup(group.LevelKey, CharacterBuildService.KeyFor(group, resolved, catalog)));
            foreach (var part in resolved.Parts) _parts.Add(new ComposedPart(part));
            _rigged = resolved.PhysicsDefinitionIndices.Count > 0;
            if (_rigged)
            {
                _body = resolved.BodyIndex;
                _height = resolved.Height;
                _headSize = resolved.HeadSize;
                _shoulders = resolved.Shoulders;
                _fatness = resolved.TryFindMorph("BC_Fatness", out var fatness) ? fatness.Value : 0f;
            }
            LevelCount = levelCount;
        }

        internal static CharacterComposition Of(ResolvedCharacter resolved, CharacterCatalogSO catalog, TextureLibrarySO library, int levelCount, bool separateParts, out DrawPlan plan)
            => new CharacterComposition(resolved, catalog, library, levelCount, separateParts, out plan);

        internal static CharacterComposition Of(ResolvedCharacter resolved, CharacterCatalogSO catalog, TextureLibrarySO library, int levelCount, bool separateParts)
            => new CharacterComposition(resolved, catalog, library, levelCount, separateParts, out _);

        internal bool Same(CharacterComposition other)
        {
            if (other == null || LevelCount != other.LevelCount || _physicsMode != other._physicsMode || _clothingPhysics != other._clothingPhysics
                || _rigged != other._rigged || _groups.Count != other._groups.Count || _parts.Count != other._parts.Count
                || !string.Equals(_catalogHash, other._catalogHash, StringComparison.Ordinal))
                return false;
            if (_rigged && (_body != other._body || !SameBits(_height, other._height) || !SameBits(_headSize, other._headSize)
                || !SameBits(_shoulders, other._shoulders) || !SameBits(_fatness, other._fatness)))
                return false;
            for (int i = 0; i < _parts.Count; i++)
                if (!_parts[i].Same(other._parts[i])) return false;
            for (int i = 0; i < _groups.Count; i++)
                if (!_groups[i].Same(other._groups[i])) return false;
            return true;
        }

        static bool SameBits(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);
    }
}
