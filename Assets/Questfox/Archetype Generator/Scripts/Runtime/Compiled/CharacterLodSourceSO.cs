using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [Serializable]
    internal sealed class CharacterLodLevel
    {
        public string Key;
        public float TransitionHeight;
        public float FadeWidth;
    }

    [Serializable]
    internal sealed class CharacterLodLayout
    {
        public string Revision;
        public List<CharacterLodLevel> Levels = new List<CharacterLodLevel>();

        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(Revision) || Levels.Count < 1 || Levels.Count > 8)
                throw new InvalidOperationException("LOD layout needs a revision and one to eight levels.");
            var keys = new HashSet<string>(StringComparer.Ordinal);
            float previous = 1f;
            foreach (var level in Levels)
            {
                if (string.IsNullOrWhiteSpace(level.Key) || !keys.Add(level.Key)
                    || Array.Exists(level.Key.ToCharArray(), c => !char.IsLetterOrDigit(c) && c != '_' && c != '-'))
                    throw new InvalidOperationException("LOD level keys must be unique path-safe identifiers: " + level.Key);
                if (!float.IsFinite(level.TransitionHeight) || level.TransitionHeight < 0 || level.TransitionHeight >= previous
                    || !float.IsFinite(level.FadeWidth) || level.FadeWidth < 0 || level.FadeWidth > 1)
                    throw new InvalidOperationException("Invalid LOD thresholds or fade width: " + level.Key);
                previous = level.TransitionHeight;
            }
            if (Levels[0].Key != "full" || Levels[Levels.Count - 1].TransitionHeight != 0)
                throw new InvalidOperationException("LOD layout must start with 'full' and end at zero screen height.");
        }
    }

    [Serializable]
    internal sealed class CharacterLodVariantSource
    {
        public string Key;
        public Mesh Mesh;
        public string OutputDigest;
        public string GeneratorVersion;
        public string Settings;
        public string QualityApproval;
    }

    [Serializable]
    internal sealed class CharacterLodPartSource
    {
        public DefinitionBaseSO Definition;
        public string RendererOccurrence;
        public Mesh OriginalMesh;
        public string SourceDigest;
        public string SourceFileDigest;
        public string GeometryImportSettings;
        public List<CharacterLodVariantSource> Variants = new List<CharacterLodVariantSource>();
        public List<string> LevelVariants = new List<string>();
    }

    [PreferBinarySerialization]
    internal sealed class CharacterLodSourceSO : ScriptableObject
    {
        public const int CurrentFormat = 1;
        public int Format = CurrentFormat;
        public CharacterLodLayout Layout = new CharacterLodLayout();
        public List<CharacterLodPartSource> Parts = new List<CharacterLodPartSource>();
    }
}
