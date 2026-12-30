using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [Serializable]
    public sealed class CompiledColorPreset
    {
        public Color Color = Color.white;
        public float Metallic;
        public float Smoothness;
        public string TextureGuid;
        public string TextureName;
        public bool IsDefaultWhite;

        public bool HasTexture => !string.IsNullOrEmpty(TextureGuid);
    }

    [Serializable]
    public sealed class CompiledTintSlot
    {
        public string AnchorRendererName;
        public string MaterialName;
        public bool BaseUsed;
        public bool RUsed;
        public bool GUsed;
        public bool BUsed;
        public CompiledColorPreset Base;
        public CompiledColorPreset R;
        public CompiledColorPreset G;
        public CompiledColorPreset B;
    }

    [Serializable]
    public sealed class CatalogBodyEntry
    {
        public string DefinitionId;
        public int BodyOrdinal;
        public string SkinDetailProfileAddress;
        public SkinDetailAgeMorph[] SkinAgeMorphs = Array.Empty<SkinDetailAgeMorph>();
        [NonSerialized] private ResourceRequest _skinDetailRequest;
        [NonSerialized] private SkinDetailProfileSO _skinDetailProfile;
        [NonSerialized] private readonly object _skinDetailGate = new object();

        internal SkinDetailProfileSO SkinDetailProfile
        {
            get { lock (_skinDetailGate) return _skinDetailProfile; }
        }

        internal bool TryAcquireSkinDetailProfile()
        {
            lock (_skinDetailGate)
            {
                if (_skinDetailProfile != null) return true;
                if (string.IsNullOrEmpty(SkinDetailProfileAddress))
                    throw new InvalidOperationException("Body '" + DefinitionId + "' has no authored skin detail profile");
                if (_skinDetailRequest == null) _skinDetailRequest = Resources.LoadAsync<SkinDetailProfileSO>(SkinDetailProfileAddress);
                if (!_skinDetailRequest.isDone) return false;
                _skinDetailProfile = _skinDetailRequest.asset as SkinDetailProfileSO;
                _skinDetailRequest = null;
                if (_skinDetailProfile == null)
                    throw new InvalidOperationException("Missing skin detail profile resource '" + SkinDetailProfileAddress + "' for body '" + DefinitionId + "'");
                return true;
            }
        }

        internal SkinDetailProfileSO AcquireSkinDetailProfile()
        {
            lock (_skinDetailGate)
            {
                if (_skinDetailProfile != null) return _skinDetailProfile;
                if (string.IsNullOrEmpty(SkinDetailProfileAddress))
                    throw new InvalidOperationException("Body '" + DefinitionId + "' has no authored skin detail profile");
                _skinDetailProfile = Resources.Load<SkinDetailProfileSO>(SkinDetailProfileAddress);
                _skinDetailRequest = null;
                if (_skinDetailProfile == null)
                    throw new InvalidOperationException("Missing skin detail profile resource '" + SkinDetailProfileAddress + "' for body '" + DefinitionId + "'");
                return _skinDetailProfile;
            }
        }

        internal void InvalidateSkinDetailProfile()
        {
            lock (_skinDetailGate)
            {
                _skinDetailProfile = null;
                _skinDetailRequest = null;
            }
        }
    }

    [Serializable]
    public sealed class CatalogStableChannel
    {
        public int MorphIndex;
        public string Name;
    }

    [Serializable]
    public sealed class CatalogPartEntry
    {
        public string DefinitionId;
        public string PartGuid;
        public int DefinitionIndex = -1;
        public int PartIndex = -1;
        public int RendererIndex;
        public string SourceRendererName;
        public int Category;
        public int PartAssetIndex;
        /// <summary>Resolve/plan-time metadata mirrored from the part asset so RecipeResolver,
        /// CharacterDrawPlanner and BuildKey never trigger a first-touch Resources.Load of heavy
        /// CompiledPartSO assets inside streamed spawn quanta; the assets load later through
        /// bounded acquisition steps.</summary>
        public int PhysicsDefinitionIndex = -1;
        public bool CarriesForeignComponents;
        public List<PartMaterialOccurrence> Materials = new List<PartMaterialOccurrence>();
        public bool ProtectedByAnimation;
        public bool ExpressionBearing;
        public bool UniformRecordOnly;
        public bool UseSourceBounds;
        public bool CastShadows = true;
        public bool ReceiveShadows = true;
        public bool UpdateWhenOffscreen;
        public int RecordUvSet = 1;
        public int BodySkinUvCode;
        public int ShadowCastingMode = 1;
        public int LightProbeUsage;
        public int ReflectionProbeUsage;
        public int SkinQuality;
        public List<CatalogStableChannel> StableChannels = new List<CatalogStableChannel>();
        public List<string> MorphNames = new List<string>();
        [SerializeField] internal bool CaptureBearing;
        [SerializeField] internal int FaceRole;
        [SerializeField] internal string CaptureAddress;
        [SerializeField] internal List<string> CaptureBodies = new List<string>();
        [SerializeField] internal List<CatalogStableChannel> CaptureFactors = new List<CatalogStableChannel>();
        [SerializeField] internal List<string> OrdinaryVariantKeys = new List<string>();
        [SerializeField] internal int[] LevelVariants = Array.Empty<int>();
        [SerializeField] internal int[] CaptureLevelVariants = Array.Empty<int>();

        internal int VariantForLevel(int level, bool capture) =>
            capture && CaptureLevelVariants.Length != 0 ? CaptureLevelVariants[level] : LevelVariants[level];
    }

    [Serializable]
    public sealed class CatalogDefinitionEntry
    {
        public string DefinitionId;
        public string SourceGuid;
        public string UnitKey;
        public List<string> ReferenceAnchorNames = new List<string>();
        public string ReferenceTintMaterialName;
        public bool IgnoreHatAdaptations;
        public string TopLevelHairId;
        public int Category;
        public int Slot;
        public bool HasSupportPool;
        public string AccessoryType;
        public List<int> PartIndices = new List<int>();
        public List<CompiledTintSlot> TintSlots = new List<CompiledTintSlot>();
        public List<string> IncompatibleWith = new List<string>();
        /// <summary>Authored ExcludeFromBody body ids: the definition cannot be worn on these
        /// bodies. Baked into the catalog so the buyer-side resolver enforces the authored rule
        /// without the source definition assets.</summary>
        public List<string> BodyExclusions = new List<string>();
        public List<string> SlotsToCut = new List<string>();
        /// <summary>Adapt shape keys this item switches on in the items worn with it (names and values, same order).</summary>
        public List<string> AdaptMorphNames = new List<string>();
        public List<float> AdaptMorphValues = new List<float>();
        public int PhysicsDefinitionIndex = -1;
        public int ForeignShellPrefabIndex = -1;
        public string DisplayAnchorName;
        public List<PhysicsColliderDefinition> PhysicsColliders = new List<PhysicsColliderDefinition>();
    }

    [Serializable]
    public sealed class CatalogMorphEntry
    {
        public string Name;
        public int NameHash;
        public int ChannelClass;
        public int ExpressionSlot = -1;
    }

    internal sealed class CharacterCatalogSO : ScriptableObject
    {
        public const int CurrentSchemaVersion = 21;
        public CharacterLodLayout LodLayout = new CharacterLodLayout();
        public int SchemaVersion = 1;
        public CharacterPipelineKind PipelineKind;

        public string CatalogHash;
        public string BindingHash;
        public string GlobalKey;
        public string LinkKey;
        public List<string> SourceDependencyPaths = new List<string>();
        public Shader OptimizedApparelShader;
        public Shader DirectSkinShader;
        public Shader ThumbnailSilhouetteShader;
        public BlendShapeTranslationSO BlendShapeTranslations;
        public string SourceRootGuid;

        public List<CatalogBodyEntry> Bodies = new List<CatalogBodyEntry>();
        [SerializeField] private List<string> _bodyAddresses = new List<string>();
        [NonSerialized] private CompiledAssetList<CompiledBody> _bodies;
        public CompiledAssetList<CompiledBody> BodyAssets => _bodies ??= new CompiledAssetList<CompiledBody>(_bodyAddresses);

        public List<CatalogDefinitionEntry> Definitions = new List<CatalogDefinitionEntry>();

        public List<CatalogPartEntry> Parts = new List<CatalogPartEntry>();
        [SerializeField] private List<string> _partAddresses = new List<string>();
        [NonSerialized] private CompiledAssetList<CompiledPartSO> _parts;
        public CompiledAssetList<CompiledPartSO> PartAssets => _parts ??= new CompiledAssetList<CompiledPartSO>(_partAddresses, BindPart);
        [NonSerialized] private Dictionary<string, int> _morphIndexByName;

        public List<MaterialDescriptor> Materials = new List<MaterialDescriptor>();
        public List<PhysicsDefinition> PhysicsDefinitions = new List<PhysicsDefinition>();
        public List<CatalogMorphEntry> Morphs = new List<CatalogMorphEntry>();

        public TextureLibrarySO TextureLibrary;
        public CompiledRecipeRules RecipeRules;

        public void InvalidateLoadedAssets()
        {
            _bodies = null;
            _parts = null;
            _morphIndexByName = null;
            foreach (var body in Bodies) body.InvalidateSkinDetailProfile();
        }

        private void BindPart(int index, CompiledPartSO part)
        {
            var entry = Parts[index];
            part.PartIndex = entry.PartIndex;
            part.PhysicsDefinitionIndex = entry.PhysicsDefinitionIndex;
            part.Materials = entry.Materials;
            if (_morphIndexByName == null)
            {
                _morphIndexByName = new Dictionary<string, int>(Morphs.Count, StringComparer.Ordinal);
                for (int morph = 0; morph < Morphs.Count; morph++) _morphIndexByName[Morphs[morph].Name] = morph;
            }
            foreach (var variant in part.Variants)
            {
                foreach (var channel in variant.Channels)
                    channel.MorphIndex = channel.IsCapture ? -1 : _morphIndexByName[channel.Name];
                foreach (var output in variant.CaptureOutputs)
                    foreach (var term in output.Terms)
                    {
                        term.FirstMorphIndex = string.IsNullOrEmpty(term.FirstMorph) ? -1 : _morphIndexByName[term.FirstMorph];
                        term.SecondMorphIndex = string.IsNullOrEmpty(term.SecondMorph) ? -1 : _morphIndexByName[term.SecondMorph];
                    }
            }
        }

        public int FindDefinitionIndex(string definitionId)
        {
            for (int i = 0; i < Definitions.Count; i++)
                if (string.Equals(Definitions[i].DefinitionId, definitionId, StringComparison.Ordinal))
                    return i;
            return -1;
        }

        public bool TryGetDefinition(string definitionId, out CatalogDefinitionEntry entry)
        {
            int index = FindDefinitionIndex(definitionId);
            if (index < 0)
            {
                entry = null;
                return false;
            }
            entry = Definitions[index];
            return true;
        }

        public int FindBodyIndex(string definitionId)
        {
            for (int i = 0; i < Bodies.Count; i++)
                if (string.Equals(Bodies[i].DefinitionId, definitionId, StringComparison.Ordinal))
                    return i;
            return -1;
        }

        private Dictionary<string, bool> _captureFactorCache;

        public bool IsCaptureFactor(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            _captureFactorCache ??= new Dictionary<string, bool>(StringComparer.Ordinal);
            if (_captureFactorCache.TryGetValue(name, out bool known)) return known;
            int index = FindMorphIndex(name);
            bool capture = index >= 0 && index < Morphs.Count && Morphs[index].ChannelClass == (int)MorphChannelClass.FaceCapture;
            _captureFactorCache[name] = capture;
            return capture;
        }

        public int FindMorphIndex(string name)
        {
            for (int i = 0; i < Morphs.Count; i++)
                if (string.Equals(Morphs[i].Name, name, StringComparison.Ordinal))
                    return i;
            return -1;
        }

        public PartId PartIdOf(int definitionIndex, int rendererIndex)
        {
            var definition = Definitions[definitionIndex];
            for (int i = 0; i < definition.PartIndices.Count; i++)
            {
                int partIndex = definition.PartIndices[i];
                if (Parts[partIndex].RendererIndex == rendererIndex)
                    return new PartId(partIndex);
            }
            return PartId.Invalid;
        }
    }

    internal enum FaceRole
    {
        None = 0,
        Head = 1,
        Eyes = 2,
        FacialHair = 3,
        Teeth = 4,
        Tongue = 5,
        Eyelashes = 6,
        Eyebrows = 7,
        FaceDetail = 8
    }
}
