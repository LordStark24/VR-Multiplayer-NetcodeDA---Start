using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    // The shipped stock LOD mapping as the catalog compiler consumes it. Its content, provenance and coverage are
    // validated when we publish and distribute it; compilation only checks that the mapping is well formed.
    internal sealed class CharacterLodInputs
    {
        private const string Original = "original";
        private readonly Dictionary<string, CharacterLodPartSource> _parts = new Dictionary<string, CharacterLodPartSource>(StringComparer.Ordinal);
        internal CharacterLodLayout Layout { get; }
        internal IReadOnlyDictionary<string, CharacterLodPartSource> Parts => _parts;

        internal CharacterLodInputs(CharacterLodSourceSO source)
        {
            if (source == null) throw new InvalidOperationException("Stock LOD mapping is missing. Reimport the Archetype Generator package.");
            if (source.Format != CharacterLodSourceSO.CurrentFormat) throw new InvalidOperationException("Unsupported stock LOD mapping format: " + source.Format);
            source.Layout.Validate();
            Layout = source.Layout;
            foreach (var part in source.Parts)
            {
                string identity = Identity(part.Definition, part.RendererOccurrence, part.OriginalMesh);
                if (!_parts.TryAdd(identity, part)) throw new InvalidOperationException("Duplicate stock LOD mapping: " + identity);
                ValidateMapping(part, identity, Layout.Levels.Count);
            }
        }

        // A renderer the mapping does not cover (a project's own item, or a stock renderer given another mesh) draws its
        // original geometry at every level.
        internal CharacterLodPartSource Resolve(string identity, Mesh mesh)
        {
            if (_parts.TryGetValue(identity, out var part)) return part;
            return new CharacterLodPartSource { OriginalMesh = mesh,
                Variants = new List<CharacterLodVariantSource> { new CharacterLodVariantSource { Key = Original, Mesh = mesh, OutputDigest = "source" } },
                LevelVariants = Enumerable.Repeat(Original, Layout.Levels.Count).ToList() };
        }

        internal static string Identity(DefinitionBaseSO definition, string occurrence, Mesh mesh)
        {
            if (definition == null || mesh == null || occurrence == null) throw new InvalidOperationException("LOD source mapping has a missing definition, renderer occurrence or original mesh.");
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(mesh, out string guid, out long localId);
            return AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(definition)) + ":" + occurrence + ":" + guid + ":" + localId;
        }

        private static void ValidateMapping(CharacterLodPartSource part, string identity, int levels)
        {
            if (part.LevelVariants.Count != levels || part.LevelVariants[0] != Original)
                throw new InvalidOperationException(identity + ": incomplete visual-level mapping; first level must select original.");
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var variant in part.Variants)
                if (string.IsNullOrWhiteSpace(variant.Key) || !keys.Add(variant.Key) || variant.Mesh == null)
                    throw new InvalidOperationException(identity + ": missing geometry variant " + variant.Key + ". Reimport the Archetype Generator package.");
            foreach (string key in part.LevelVariants)
                if (!keys.Contains(key)) throw new InvalidOperationException(identity + ": visual level references missing variant " + key);
        }
    }
}
