using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class CharacterContent
    {
        public const string CatalogResourcePath = "QFSCompiled/CharacterCatalog";

        private static CharacterCatalogSO _catalogCache;

        public static CharacterCatalogSO LoadCatalog()
        {
            var cached = _catalogCache;
            if (cached != null) return cached.TextureLibrary != null ? cached : null;
            var catalog = Resources.Load<CharacterCatalogSO>(CatalogResourcePath);
            if (catalog == null || catalog.TextureLibrary == null) return null;
            _catalogCache = catalog;
            return catalog;
        }

        public CharacterCatalogSO Catalog { get; private set; }
        public TextureLibrarySO Library => Catalog != null ? Catalog.TextureLibrary : null;
        public CompiledRecipeRules Rules => Catalog != null ? Catalog.RecipeRules : null;
        public string CatalogHash => Catalog != null ? Catalog.CatalogHash : string.Empty;

        private readonly Dictionary<(int Part, int Variant), CapturePayloadView> _captures = new Dictionary<(int, int), CapturePayloadView>();
        private readonly Dictionary<(int Part, int Variant), MeshSourceView> _views = new Dictionary<(int, int), MeshSourceView>();
        private bool _loaded;
        internal GeometryBasisStore GeometryBases { get; } = new GeometryBasisStore();
        internal HatScalpContact.AuthoredCache ScalpContact { get; } = new HatScalpContact.AuthoredCache();
        internal AdaptedShapeStore AdaptedShapes { get; } = new AdaptedShapeStore();
        private HatFinishStencil _finishStencil;
        private bool _finishStencilLoaded;
        internal HatFinishStencil FinishStencil
        {
            get
            {
                if (!_finishStencilLoaded) { _finishStencil = HatFinishStencil.Load(); _finishStencilLoaded = true; }
                return _finishStencil;
            }
        }
        private HatMeridians _meridians;
        internal HatMeridians Meridians => _meridians ??= new HatMeridians();
        // Hat map jobs (HatPrep) read their own set of these tables and of the finish stencil's.
        private HatMeridians _jobMeridians;
        internal HatMeridians JobMeridians => _jobMeridians ??= new HatMeridians();
        private HatFinishStencil _jobFinishStencil;
        internal HatFinishStencil JobFinishStencil => _jobFinishStencil ??= FinishStencil?.ForJobs();
        private readonly Dictionary<string, RecipeSamplingProgram> _sampling = new Dictionary<string, RecipeSamplingProgram>(StringComparer.Ordinal);
        public RecipeSamplingProgram SamplingProgram(string bodyId)
        {
            if (!_sampling.TryGetValue(bodyId, out var program))
            {
                program = new RecipeSamplingProgram(Rules.SamplingBodies.Find(body => body.BodyId == bodyId));
                _sampling.Add(bodyId, program);
            }
            return program;
        }
        private ulong _viewUse;
        public int LiveViewLeaseCount { get; private set; }

        public bool TryLoad(out string error)
        {
            error = null;
            if (CharacterRenderPipeline.Kind == CharacterPipelineKind.Unsupported)
            {
                error = "Archetype Generator requires an active Universal or High Definition render pipeline.";
                return false;
            }
            if (Catalog != null && Catalog.PipelineKind != CharacterRenderPipeline.Kind)
            {
                error = "Compiled character content belongs to a different render pipeline; leave Play and allow automatic compilation to finish.";
                return false;
            }
            if (_loaded && Catalog != null)
                return true;
            Catalog = Resources.Load<CharacterCatalogSO>(CatalogResourcePath);
            if (Catalog == null)
            {
                error = "compiled character catalog missing at Resources/" + CatalogResourcePath + " — run Tools/Archetype Generator/Compile Character Catalog";
                return false;
            }
            if (Catalog.TextureLibrary == null)
            {
                error = "compiled catalog has no texture library";
                return false;
            }
            if (Catalog.SchemaVersion != CharacterCatalogSO.CurrentSchemaVersion)
            {
                error = "compiled character content schema is stale; the automatic catalog reimport must finish before spawning";
                return false;
            }
            if (Catalog.PipelineKind != CharacterRenderPipeline.Kind)
            {
                error = "Compiled character content belongs to a different render pipeline; allow automatic compilation before spawning.";
                return false;
            }
            _loaded = true;
            return true;
        }

        public void Unload()
        {
            HatPrep.CompleteAll();
            ResetViews();
            _finishStencil?.Dispose();
            _finishStencil = null;
            _finishStencilLoaded = false;
            _meridians?.Dispose();
            _meridians = null;
            _jobMeridians?.Dispose();
            _jobMeridians = null;
            _jobFinishStencil?.Dispose();
            _jobFinishStencil = null;
            Catalog = null;
            _loaded = false;
            _sampling.Clear();
        }

        public void ResetViews()
        {
            if (LiveViewLeaseCount != 0) throw new InvalidOperationException("Source reset requested while native readers are leased");
            foreach (var captured in _captures.Values) captured.Dispose();
            _captures.Clear();
            GeometryBases.Dispose();
            AdaptedShapes.Dispose();
            ScalpContact.Clear();
            foreach (var pair in _views)
                pair.Value.Dispose();
            _views.Clear();
        }

        public MeshSourceView AcquireView(int partIndex, int variantIndex)
        {
            var key = (partIndex, variantIndex);
            LiveViewLeaseCount++;
            if (_views.TryGetValue(key, out MeshSourceView view))
            {
                view.ReferenceCount++;
                view.LastUse = ++_viewUse;
                return view;
            }
            try { view = MeshSourceView.BeginRead(Catalog.PartAssets[partIndex].Variants[variantIndex]); }
            catch { LiveViewLeaseCount--; throw; }
            view.ReferenceCount = 1;
            view.LastUse = ++_viewUse;
            _views[key] = view;
            return view;
        }

        public void ReleaseView(int partIndex, int variantIndex)
        {
            var key = (partIndex, variantIndex);
            if (!_views.TryGetValue(key, out MeshSourceView view))
                return;
            view.ReferenceCount--;
            LiveViewLeaseCount--;
            if (view.ReferenceCount < 0) throw new InvalidOperationException("Native source view released without a lease");
            if (view.ReferenceCount == 0 && !view.IsReady)
            {
                view.Dispose(); _views.Remove(key);
            }
            long bytes = ViewBytes();
            while (bytes > 128L * 1024 * 1024)
            {
                (int Part, int Variant) oldest = (-1, -1);
                ulong lastUse = ulong.MaxValue;
                foreach (var candidate in _views)
                    if (candidate.Value.ReferenceCount == 0 && candidate.Value.LastUse < lastUse) { oldest = candidate.Key; lastUse = candidate.Value.LastUse; }
                if (oldest.Part < 0) break;
                var unused = _views[oldest];
                bytes -= unused.NativeBytes;
                unused.Dispose();
                _views.Remove(oldest);
            }
        }

        public CapturePayloadView AcquireCapture(int partIndex, int variantIndex)
        {
            string address = Catalog.Parts[partIndex].CaptureAddress;
            if (string.IsNullOrEmpty(address)) return null;
            var key = (partIndex, variantIndex);
            LiveViewLeaseCount++;
            if (_captures.TryGetValue(key, out CapturePayloadView captured))
            {
                captured.ReferenceCount++;
                return captured;
            }
            try
            {
                var payload = Resources.Load<CompiledCapturePayloadSO>(address);
                if (payload != null) payload.Bind(Catalog);
                var variant = payload == null ? null : payload.VariantAt(variantIndex);
                if (variant == null) throw new InvalidOperationException("Capture payload is missing for part " + partIndex);
                captured = CapturePayloadView.Read(variant);
            }
            catch
            {
                LiveViewLeaseCount--;
                throw;
            }
            captured.ReferenceCount = 1;
            _captures[key] = captured;
            return captured;
        }

        public void ReleaseCapture(int partIndex, int variantIndex)
        {
            var key = (partIndex, variantIndex);
            if (!_captures.TryGetValue(key, out CapturePayloadView captured)) return;
            captured.ReferenceCount--;
            LiveViewLeaseCount--;
            if (captured.ReferenceCount > 0) return;
            captured.Dispose();
            _captures.Remove(key);
        }

        public long ViewBytes()
        {
            long bytes = 0;
            foreach (var view in _views.Values) bytes += view.NativeBytes;
            return bytes;
        }

        public int CachedViewCount => _views.Count;
    }
}
