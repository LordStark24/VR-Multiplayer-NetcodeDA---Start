using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    // The Start point slider's preview on the face: while the slider is held (and about a second after it is let go)
    // soft markers glow on the character's skin where nose and cheek freckles start, one on the nose and one on each
    // cheek, moving along the growth lines as the slider moves. The skin shader draws them (SkinDetail.hlsl,
    // QFS_SD_StartPreview) from one global value, so they sit on the skin and follow the head; nothing is stored in a
    // material or the recipe, and captures (thumbnails, the filmstrip) switch it off while they render.
    // The marker places come from the face's zone map: the middle of the band where the growth line reads the start
    // position the shader uses (0.85 x Start point along the nose, 0.75 x Start point along the cheek), weighted by the
    // zone, in face chart millimetres.
    internal sealed class FreckleStartPreview : MonoBehaviour
    {
        internal static readonly int Property = Shader.PropertyToID("_QFS_FreckleStartPreview");
        private const float FadeIn = .12f, Hold = .9f, FadeOut = .5f;
        private const int Steps = 32;

        // Per body: the nose marker height and the cheek marker (|x|, y) for Start point 0, 1/32, ... 1.
        private static readonly Dictionary<SkinDetailProfileSO, Vector3[]> Tables = new Dictionary<SkinDetailProfileSO, Vector3[]>();
        private static bool _shown;

        private float _value;
        private bool _held;
        private float _lastActive = -1f;
        private float _alpha;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Tables.Clear();
            _shown = false;
            SkinDetailFeature.FacePreview = false;
        }

        // For checks: the strength now shown (0 = off).
        internal static float Strength => Shader.GetGlobalVector(Property).x;

        internal static void Attach(UISkinDetailSlider slider)
        {
            var preview = slider.gameObject.AddComponent<FreckleStartPreview>();
            slider.Held += preview.SetHeld;
            slider.Shown += preview.Show;
        }

        // Turns the preview off for a capture; Restore puts it back.
        internal static Vector4 Suspend()
        {
            var value = Shader.GetGlobalVector(Property);
            if (value.x > 0f) Shader.SetGlobalVector(Property, Vector4.zero);
            return value;
        }

        internal static void Restore(Vector4 value)
        {
            if (value.x > 0f) Shader.SetGlobalVector(Property, value);
        }

        private void SetHeld(bool held)
        {
            _held = held;
            if (held) { _value = CurrentStart(); KeepFace(true); }
            _lastActive = Time.unscaledTime;
        }

        // At Freckles 0 (or with the freckles off, or only painted ones) a face has nothing to draw and its skin detail
        // shader is off, so the markers could not show. While the preview shows, the creator keeps faces on
        // (SkinDetailFeature.FacePreview) and the character is drawn again once when it starts and once when it ends.
        private static void KeepFace(bool on)
        {
            if (SkinDetailFeature.FacePreview == on) return;
            SkinDetailFeature.FacePreview = on;
            var manager = RecipeManager.Instance;
            if (manager != null && manager.CurrentRecipe != null) manager.PreviewSkinDetails(details => details);
        }

        private void Show(float value)
        {
            _value = value;
            _lastActive = Time.unscaledTime;
        }

        private static float CurrentStart()
        {
            var manager = RecipeManager.Instance;
            return manager != null && manager.CurrentRecipe != null ? manager.CurrentRecipe.SkinColor.Details.Normalized().FreckleStart : 0f;
        }

        private void LateUpdate()
        {
            float now = Time.unscaledTime;
            if (_held) _lastActive = now;
            float target = _lastActive < 0f ? 0f : Mathf.Clamp01(1f - (now - _lastActive - Hold) / FadeOut);
            _alpha = target > _alpha ? Mathf.MoveTowards(_alpha, target, Time.unscaledDeltaTime / FadeIn) : target;
            if (_alpha <= 0f || !Markers(_value, out var markers)) { Clear(); if (!_held) KeepFace(false); return; }
            Shader.SetGlobalVector(Property, new Vector4(_alpha, markers.x, markers.y, markers.z));
            _shown = true;
        }

        private void OnDisable()
        {
            _held = false;
            _lastActive = -1f;
            _alpha = 0f;
            Clear();
            KeepFace(false);
        }

        private static void Clear()
        {
            if (!_shown) return;
            Shader.SetGlobalVector(Property, Vector4.zero);
            _shown = false;
        }

        // The markers of the character being edited.
        private static bool Markers(float start, out Vector3 markers)
        {
            markers = default;
            var generator = CharacterCreator.Instance != null ? CharacterCreator.Instance.ActiveGenerator : null;
            var profile = generator != null ? FrecklePainter.FaceProfile(generator.Assembly, out _) : null;
            if (profile == null || profile.Chart == null || profile.FreckleZoneMap == null) return false;
            if (!Tables.TryGetValue(profile, out var table)) Tables[profile] = table = Build(profile);
            if (table == null) return false;
            float f = Mathf.Clamp01(start) * Steps;
            int i = Mathf.Min((int)f, Steps - 1);
            markers = Vector3.Lerp(table[i], table[i + 1], f - i);
            return true;
        }

        private static Vector3[] Build(SkinDetailProfileSO profile)
        {
            var chart = FrecklePainter.ChartOf(profile);
            var zones = ReadBack(profile.FreckleZoneMap, out int width, out int height);
            if (zones == null) return null;
            int size = FrecklePaintMap.Size;
            // The texels of the nose and cheek zones: (growth line, zone weight, chart position).
            var nose = new List<(float line, float weight, Vector2 chart)>();
            var cheeks = new List<(float line, float weight, Vector2 chart)>();
            for (int y = 0; y < size; y++)
            {
                int row = Mathf.Min(height - 1, (int)((y + .5f) / size * height)) * width;
                for (int x = 0; x < size; x++)
                {
                    int column = Mathf.Min(width / 2 - 1, (int)((x + .5f) / size * (width / 2)));
                    Color area = zones[row + column], line = zones[row + column + width / 2];
                    var c = chart[y * size + x];
                    if (area.r > .05f) nose.Add((line.r, area.r * area.r, c));
                    if (area.g > .05f) cheeks.Add((line.g, area.g * area.g, new Vector2(Mathf.Abs(c.x), c.y)));
                }
            }
            var table = new Vector3[Steps + 1];
            for (int s = 0; s <= Steps; s++)
            {
                float start = s / (float)Steps;
                var n = Centre(nose, start * .85f);
                var c = Centre(cheeks, start * .75f);
                table[s] = new Vector3(n.y, c.x, c.y);
            }
            return table;

            // The middle of the zone's band at this growth line value: a narrow band, wider if little of the zone is on it.
            static Vector2 Centre(List<(float line, float weight, Vector2 chart)> texels, float at)
            {
                foreach (float band in new[] { .05f, .15f, .4f })
                {
                    double sum = 0, x = 0, y = 0;
                    foreach (var t in texels)
                    {
                        float d = (t.line - at) / band;
                        double w = t.weight * Mathf.Exp(-d * d);
                        sum += w; x += w * t.chart.x; y += w * t.chart.y;
                    }
                    if (sum >= .5) return new Vector2((float)(x / sum), (float)(y / sum));
                }
                return default;
            }
        }

        private static Color[] ReadBack(Texture texture, out int width, out int height)
        {
            width = texture.width; height = texture.height;
            var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var previous = RenderTexture.active;
            var read = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
            try
            {
                Graphics.Blit(texture, target);
                RenderTexture.active = target;
                read.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                return read.GetPixels();
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                RuntimeObjects.Destroy(read);
            }
        }
    }
}
