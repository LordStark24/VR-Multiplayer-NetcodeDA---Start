using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS.MagicaPreBuild
{
    internal class MagicaPreBuildCatalogSO : ScriptableObject
    {
        [Serializable]
        public sealed class PreBuildEntry
        {
            public string SignatureHash;
            public string SignatureCanonical;
            public string OwningPartGuid;
            public string BodyDefinitionId;
            public List<string> InputDefinitionIds = new List<string>();
            public string InputKey;
            public int MorphVariance;
            public string SharedDataPath;
            public string TemplatePath;
            public GameObject Template;
            public UnityEngine.Object SharedData;
            public MagicaCloth2.MagicaCloth PreparedCloth;
            public string PreparedClothPath;

            internal int BodyIndexIn(CharacterCatalogSO catalog) => catalog.FindBodyIndex(BodyDefinitionId);
            internal int PhysicsIndexIn(CharacterCatalogSO catalog) => catalog.PhysicsDefinitions.FindIndex(definition => definition.OwningPartGuid == OwningPartGuid);
        }

        public List<PreBuildEntry> Entries = new List<PreBuildEntry>();
        [Serializable]
        public sealed class RuntimeEntry
        {
            public string OwningPartGuid;
            public string SourceKey;
            public GameObject Template;
            public MagicaCloth2.MagicaCloth PreparedCloth;
        }
        public List<RuntimeEntry> RuntimeTemplates = new List<RuntimeEntry>();
        // 10: cloth hair's geometry key holds its baked shape values (GeometryBuild.BakedUnderCloth), so pre-built hair
        // cloth made under 9 would never match again.
        public const int CurrentSchemaVersion = 12;
        public int SchemaVersion = CurrentSchemaVersion;

        internal MagicaCloth2.MagicaCloth RuntimeTemplateFor(CharacterCatalogSO catalog, PhysicsDefinition definition)
        {
            string key = SourceKeyOf(catalog, definition);
            foreach (var entry in RuntimeTemplates)
                if (entry.OwningPartGuid == definition.OwningPartGuid && entry.SourceKey == key) return entry.PreparedCloth;
            return null;
        }

        internal PreBuildEntry FindExact(string bodyDefinitionId, string owningPartGuid, MagicaInputSignature signature)
        {
            string hash = signature.ToString();
            foreach (var entry in Entries)
                if (entry.BodyDefinitionId == bodyDefinitionId && entry.OwningPartGuid == owningPartGuid
                    && entry.SignatureHash == hash && entry.SignatureCanonical == signature.Canonical) return entry;
            return null;
        }

        internal static string SourceKeyOf(CharacterCatalogSO catalog, PhysicsDefinition definition) =>
            catalog.GlobalKey + "|" + catalog.Definitions[definition.DefinitionIndex].UnitKey;
    }
}
