using UnityEngine;

namespace QFS
{
    internal sealed class SkinDetailBinding
    {
        internal const string Keyword = "_QFS_SKIN_DETAIL";
        internal const string IncludeGuid = "d8d71d9ae76143d4893f5cfa80ebd028";

        internal static float EncodeSeed(int seed)
        {
            uint value = unchecked((uint)seed);
            return (value ^ ((value >> 24) * 0x9e3779b9u)) & 0x00ffffffu;
        }

        // Two values in one float, 10 bits each (exact in a 32-bit float): high * 1024 + low.
        private static float Pack(float high, float highRange, float low, float lowRange) =>
            Mathf.Round(Mathf.Clamp01(high / highRange) * 1023f) * 1024f + Mathf.Round(Mathf.Clamp01(low / lowRange) * 1023f);

        // Freckle zones as the shader reads them: x nose and cheeks, y forehead and chin, z spread and clusters,
        // w legs and the Start point.
        internal static Vector4 PackFreckleZones(SkinDetailSettings detail)
        {
            var zones = detail.GetFreckleZones();
            return new Vector4(Pack(zones.x, 2f, zones.y, 2f), Pack(zones.z, 2f, zones.w, 2f),
                Pack(detail.GetFreckleSpread(), 1f, detail.GetFreckleClusters(), 1f), Pack(detail.GetFreckleLegs(), 2f, detail.FreckleStart, 1f));
        }
        private readonly Material _material;
        private readonly Shader _originalShader;
        private SkinDetailProfileSO _profile;
        private int _bodyIndex = -1;
        private Vector3 _expression;
        private string _frecklePaint;
        private int _paintShown;
        internal bool DrivesExpression { get; private set; }
        internal float DisplacementRadius { get; private set; }

        internal SkinDetailBinding(Material material)
        {
            _material = material;
            _originalShader = material.shader;
        }

        internal void Apply(AppearanceRecord record, bool direct)
        {
            bool active = record != null && record.HasSkinDetails;
            DrivesExpression = active && record.SkinDetailFace && record.SkinDetails.ExpressionLines > 0f;
            if (!active)
            {
                _material.DisableKeyword(Keyword);
                if (_profile != null)
                {
                    _material.SetFloat(Keyword, 0f);
                    _material.SetTexture("_SkinChart", null);
                    _material.SetTexture("_SkinBodyMask", null);
                    _material.SetTexture("_SkinZoneMap", null);
                    for (int map = 0; map < 7; map++) _material.SetTexture("_SkinMap" + map, null);
                }
                _profile = null;
                _bodyIndex = -1;
                DisplacementRadius = 0f;
                BindFrecklePaint(null, false);
                if (direct) _material.shader = _originalShader;
                return;
            }
            var catalog = CharacterContent.LoadCatalog();
            if (direct && _material.shader != catalog.DirectSkinShader)
            {
                _material.shader = catalog.DirectSkinShader;
                _bodyIndex = -1;
            }
            if (_bodyIndex != record.SkinDetailBodyIndex)
            {
                var body = catalog.Bodies[record.SkinDetailBodyIndex];
                _profile = body.SkinDetailProfile ?? body.AcquireSkinDetailProfile();
                _material.SetTexture("_SkinChart", _profile.Chart);
                _material.SetTexture("_SkinBodyMask", _profile.BodyMask);
                _material.SetFloat("_SkinBodyMaskEnabled", _profile.BodyMask != null ? 1f : 0f);
                _material.SetTexture("_SkinZoneMap", _profile.FreckleZoneMap);
                _material.SetVector("_SkinFaceRect", _profile.FaceRect);
                // z: 1 when the profile has a freckle zone map (else the face keeps the older density map).
                _material.SetVector("_SkinMapScale", new Vector4(_profile.MapUvScale.x, _profile.MapUvScale.y, _profile.FreckleZoneMap != null ? 1f : 0f, _paintShown));
                var artist = _profile.Artist;
                _material.SetVector("_SkinArtist", new Vector4(artist.FreckleDensity, artist.AgePigment, artist.WrinkleRelief, artist.FormStrength));
                _material.SetVector("_SkinExpression", new Vector4(_expression.x * artist.ExpressionStrength, _expression.y * artist.ExpressionStrength,
                    _expression.z * artist.ExpressionStrength, artist.ExpressionStrength));
                for (int map = 0; map < 7; map++)
                {
                    _material.SetTexture("_SkinMap" + map, _profile.GetMap(map));
                    _material.SetVector("_SkinScale" + map, _profile.GetDecodeScale(map));
                    _material.SetVector("_SkinBias" + map, _profile.GetDecodeBias(map));
                }
                _bodyIndex = record.SkinDetailBodyIndex;
            }
            var scale = _profile.GetDecodeScale(4);
            var bias = _profile.GetDecodeBias(4);
            var maskScale = _profile.GetDecodeScale(3);
            var maskBias = _profile.GetDecodeBias(3);
            float radius = (Mathf.Max(Mathf.Abs(bias.x), Mathf.Abs(bias.x + scale.x)) + Mathf.Max(Mathf.Abs(bias.y), Mathf.Abs(bias.y + scale.y)))
                * Mathf.Max(Mathf.Abs(maskBias.w), Mathf.Abs(maskBias.w + maskScale.w));
            DisplacementRadius = record.SkinDetailFace && record.SkinDetails.Age > 0f
                ? radius * 0.001f * record.SkinDetails.Form * record.SkinDetails.Regions.x * _profile.Artist.FormStrength : 0f;
            if (direct)
            {
                var detail = record.SkinDetails.Normalized();
                _material.SetVector("_SkinFreckles", new Vector4(detail.FreckleMode == FreckleMode.Procedural ? detail.Freckles : 0f, EncodeSeed(detail.Seed), detail.Size, 1f));
                _material.SetVector("_SkinAge", new Vector4(detail.Age, EncodeSeed(detail.AgeSeed), detail.Pigment, detail.Wrinkles));
                _material.SetVector("_SkinSettings", new Vector4(detail.Tone, detail.Form, record.SkinSurfaceCode, detail.ExpressionLines));
                _material.SetVector("_SkinRegions", detail.Regions);
                _material.SetVector("_SkinFreckleRegions", detail.FreckleRegions);
                _material.SetVector("_SkinFreckleZones", PackFreckleZones(detail));
            }
            BindFrecklePaint(record.SkinDetailFace && record.SkinDetails.HasFrecklePaint ? record.SkinDetails.FrecklePaint : null,
                record.SkinDetails.FreckleSource == FreckleSource.Generated);
            _material.SetFloat(Keyword, 1f);
            _material.EnableKeyword(Keyword);
        }

        // The face's hand painting (FrecklePaintMap), with _SkinMapScale.w telling the shader what to read from it: 1 the
        // painted freckles, 2 the erasing, 3 both, 0 nothing. eraseOnly (Generated): the painted freckles are hidden, the
        // erasing still keeps its skin clean of the generated ones.
        private void BindFrecklePaint(string paint, bool eraseOnly)
        {
            if (!string.Equals(paint, _frecklePaint, System.StringComparison.Ordinal))
            {
                var texture = FrecklePaintMap.Acquire(paint);
                FrecklePaintMap.Release(_frecklePaint);
                _frecklePaint = texture != null ? paint : null;
                if (_material.HasProperty(FrecklePaintMap.TextureProperty)) _material.SetTexture(FrecklePaintMap.TextureProperty, texture);
            }
            int shown = FrecklePaintMap.Content(_frecklePaint) & (eraseOnly ? FrecklePaintMap.HasErased : FrecklePaintMap.HasPainted | FrecklePaintMap.HasErased);
            if (shown == _paintShown || !_material.HasProperty(FrecklePaintMap.TextureProperty)) { _paintShown = shown; return; }
            _paintShown = shown;
            var scale = _material.GetVector("_SkinMapScale");
            scale.w = shown;
            _material.SetVector("_SkinMapScale", scale);
        }

        internal void Release() => BindFrecklePaint(null, false);

        internal void SetExpression(Vector3 activation)
        {
            if (!DrivesExpression || _expression == activation) return;
            _expression = activation;
            float strength = _profile.Artist.ExpressionStrength;
            _material.SetVector("_SkinExpression", new Vector4(activation.x * strength, activation.y * strength, activation.z * strength, strength));
        }
    }
}
