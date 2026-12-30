using System;
using System.Collections.Generic;

namespace QFS
{
    internal sealed partial class GeometryKey
    {
        internal static void AppendHatStyle(List<float> values, HatStyle style, List<int> offsets)
        {
            offsets?.Add(values.Count);
            values.Add(style.TiltForward); values.Add(style.TiltSide); values.Add(style.Turn);
            values.Add(style.Raise); values.Add(style.Size); values.Add(style.Width);
        }

        GeometryKey(GeometryKey basis, int[] offsets, HatStyle style, int[] glassesOffsets, float glassesDown, int hash)
        {
            BindingHash = basis.BindingHash; Layout = basis.Layout; BodyIndex = basis.BodyIndex;
            StandaloneSegment = basis.StandaloneSegment; StandalonePartIndex = basis.StandalonePartIndex;
            _sources = basis._sources; _liveHatSolver = basis._liveHatSolver; _hashCode = hash;
            _stableValues = (float[])basis._stableValues.Clone();
            foreach (int i in offsets)
            {
                _stableValues[i] = CanonicalFloat(style.TiltForward); _stableValues[i + 1] = CanonicalFloat(style.TiltSide);
                _stableValues[i + 2] = CanonicalFloat(style.Turn); _stableValues[i + 3] = CanonicalFloat(style.Raise);
                _stableValues[i + 4] = CanonicalFloat(style.Size); _stableValues[i + 5] = CanonicalFloat(style.Width);
            }
            foreach (int i in glassesOffsets) _stableValues[i] = CanonicalFloat(glassesDown);
        }
    }

    internal sealed class HatGeometryKeys
    {
        readonly Dictionary<RenderGroupPlan, GeometryKey.HatTemplate> groups = new Dictionary<RenderGroupPlan, GeometryKey.HatTemplate>();
        readonly List<float> operators = new List<float>();
        float[] settings = Array.Empty<float>();
        ResolvedCharacter basis;
        CharacterCatalogSO catalog;
        bool tucked;

        internal void Bind(ResolvedCharacter target, CharacterCatalogSO content)
        {
            operators.Clear();
            HatHairReaction.AppendOperators(operators);
            bool tuck = HatSkinTuck.AppliesTo(target, content);
            if (basis != null && content == catalog && basis.Parts == target.Parts && basis.Morphs == target.Morphs && basis.HatDefinitionId == target.HatDefinitionId
                && basis.BodyIndex == target.BodyIndex && basis.HatStyle.IsDefault == target.HatStyle.IsDefault && basis.HairReaction == target.HairReaction
                && basis.HatFits == target.HatFits && basis.HatBack130 == target.HatBack130 && basis.GlassesDefinitionId == target.GlassesDefinitionId
                && (basis.GlassesRoomAsked == null) == (target.GlassesRoomAsked == null) && (basis.GlassesChinDown > 0f) == (target.GlassesChinDown > 0f)
                && tucked == tuck && SameOperators()) return;
            basis = target; catalog = content; tucked = tuck;
            settings = operators.ToArray(); groups.Clear();
        }

        bool SameOperators()
        {
            if (settings.Length != operators.Count) return false;
            for (int i = 0; i < settings.Length; i++) if (settings[i] != operators[i]) return false;
            return true;
        }

        internal GeometryKey For(RenderGroupPlan plan, ResolvedCharacter target)
        {
            if (!groups.TryGetValue(plan, out var template))
            {
                template = HatStyleRuntime.Restyles(plan, target, catalog) ? new GeometryKey.HatTemplate(plan, target, catalog) : null;
                groups.Add(plan, template);
                return template?.Basis;
            }
            return template?.At(target);
        }
    }
}
