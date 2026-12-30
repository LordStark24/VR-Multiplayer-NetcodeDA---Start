#ifndef QFS_SKIN_DETAIL_INCLUDED
#define QFS_SKIN_DETAIL_INCLUDED

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/GlobalSamplers.hlsl"

#define QFS_SKIN_MAP_PARAMETERS UnityTexture2D Map0, UnityTexture2D Map1, UnityTexture2D Map2, UnityTexture2D Map3, UnityTexture2D Map4, UnityTexture2D Map5, UnityTexture2D Map6, UnityTexture2D Chart, UnityTexture2D BodyMask, float4 Scale0, float4 Scale1, float4 Scale2, float4 Scale3, float4 Scale4, float4 Scale5, float4 Scale6, float4 Bias0, float4 Bias1, float4 Bias2, float4 Bias3, float4 Bias4, float4 Bias5, float4 Bias6, float4 FaceRect, float4 Artist, float4 MapScale, float BodyMaskEnabled
#define QFS_SKIN_MAP_ARGUMENTS Map0, Map1, Map2, Map3, Map4, Map5, Map6, Chart, BodyMask, Scale0, Scale1, Scale2, Scale3, Scale4, Scale5, Scale6, Bias0, Bias1, Bias2, Bias3, Bias4, Bias5, Bias6, FaceRect, Artist, MapScale, BodyMaskEnabled
#define QFS_SKIN_EXPRESSION_PARAMETERS float Weight0, float Weight1, float Weight2, float Weight3, float Weight4, float Weight5, float Weight6, float Weight7, float Weight8, float Weight9, float Weight10, float Weight11, float Weight12, float Weight13, float Weight14, float Weight15
#define QFS_SKIN_EXPRESSION_ARGUMENTS Weight0, Weight1, Weight2, Weight3, Weight4, Weight5, Weight6, Weight7, Weight8, Weight9, Weight10, Weight11, Weight12, Weight13, Weight14, Weight15

#if defined(_QFS_SKIN_DETAIL)
#if defined(SHADER_API_GLES3)
#define QFS_SD_LOOP [loop]
#else
#define QFS_SD_LOOP [unroll]
#endif

// Browsers and OpenGL ES 3 allow 16 textures in one shader, lights and shadows included. The skin details fit next to
// the main light's shadows; with one more lighting feature the lines that come with expressions and a profile's own body
// mask are left out there, or the skin would not be drawn at all.
#if defined(SHADER_API_GLES3) && (defined(_ADDITIONAL_LIGHT_SHADOWS) || defined(_SCREEN_SPACE_OCCLUSION) || defined(LOD_FADE_CROSSFADE) \
    || defined(_REFLECTION_PROBE_BLENDING) || defined(_REFLECTION_PROBE_ATLAS) || defined(_LIGHT_COOKIES) \
    || defined(_DBUFFER_MRT1) || defined(_DBUFFER_MRT2) || defined(_DBUFFER_MRT3))
#define QFS_SD_FEWER_TEXTURES
#endif

float3 QFS_SD_Expression(float4 expression, QFS_SKIN_EXPRESSION_PARAMETERS)
{
    if (expression.w >= -0.5) return expression.xyz;
    float sad = Weight0 + Weight8, relaxed = Weight2 + Weight10, anger = Weight3 + Weight11;
    float happy = Weight4 + Weight12, fear = Weight5 + Weight13, surprised = Weight6 + Weight14, excited = Weight7 + Weight15;
    return float3(0.45 * relaxed + happy + 0.9 * excited, 0.9 * fear + surprised + 0.7 * excited + 0.5 * sad,
        0.6 * sad + anger + 0.55 * fear) * (-expression.w - 1);
}

uint QFS_SD_Mix(uint h) { h ^= h >> 16; h *= 0x7feb352du; h ^= h >> 15; h *= 0x846ca68bu; h ^= h >> 16; return h; }

float4 QFS_SD_Hash4(float2 cell, float seed)
{
    int2 c = int2(cell);
    uint h = QFS_SD_Mix((uint)c.x * 0x8da6b343u ^ QFS_SD_Mix((uint)c.y * 0xd8163841u ^ (uint)(int)seed * 0xcb1ab31fu));
    uint4 v = uint4(h, QFS_SD_Mix(h + 0x9e3779b9u), QFS_SD_Mix(h + 0x3c6ef372u), QFS_SD_Mix(h + 0xdaa66d2bu));
    return float4(v >> 8) * (1.0 / 16777216.0);
}

float QFS_SD_Noise(float2 p, float seed)
{
    float2 i = floor(p), f = frac(p), u = f * f * (3 - 2 * f);
    float a = QFS_SD_Hash4(i, seed).x, b = QFS_SD_Hash4(i + float2(1, 0), seed).x;
    float c = QFS_SD_Hash4(i + float2(0, 1), seed).x, d = QFS_SD_Hash4(i + float2(1, 1), seed).x;
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

float2 QFS_SD_Rotate(float2 p, float a) { float s, c; sincos(a, s, c); return float2(c * p.x + s * p.y, -s * p.x + c * p.y); }

float3 QFS_SD_Melanin(float tone, float k)
{
    float3 golden = float3(0.30, 0.86, 1.95), warm = float3(0.48, 1.00, 1.70), deep = float3(0.78, 1.05, 1.32);
    float t = saturate(tone + (k - 0.5) * 0.55);
    return t < 0.5 ? lerp(golden, warm, t * 2) : lerp(warm, deep, t * 2 - 1);
}

// Freckle colour (Freckle tone): light ginger at 0, the warm freckle of the old default at 0.35, warm brown, dark brown
// at 1. Absorption per channel, so the same tone reads on light and dark skin. Aging marks keep QFS_SD_Melanin.
float3 QFS_SD_FreckleMelanin(float tone, float k)
{
    float3 ginger = float3(0.08, 0.48, 1.30), warm = float3(0.42, 0.95, 1.75), brown = float3(0.72, 1.18, 1.70), dark = float3(1.08, 1.62, 2.10);
    float t = saturate(tone + (k - 0.5) * 0.4);
    return t < 0.35 ? lerp(ginger, warm, t / 0.35) : t < 0.65 ? lerp(warm, brown, (t - 0.35) / 0.3) : lerp(brown, dark, (t - 0.65) / 0.35);
}

float3 QFS_SD_Pigment(float tone, float k, bool freckle) { return freckle ? QFS_SD_FreckleMelanin(tone, k) : QFS_SD_Melanin(tone, k); }

// Freckles on light skin: the same absorption takes the same share of light on any skin, but bright skin sits where
// the display's tone curve flattens, so the marks read paler there than on medium skin. A little more absorption on
// bright skin (up to 1.45 x on very light skin, none on medium and dark skin) evens that out.
float QFS_SD_LightSkinFreckles(float3 skin)
{
    return lerp(1.0, 1.45, smoothstep(0.3, 0.65, dot(skin, float3(0.3, 0.59, 0.11))));
}

float QFS_SD_Blob(float2 d, float r, float4 k, float irregular, float softness, float aa)
{
    float sn, cs;
    sincos(k.x * 6.2832, sn, cs);
    float2 e = float2(cs * d.x + sn * d.y, -sn * d.x + cs * d.y) / float2(r, r * lerp(0.82, 1.0, k.y));
    float rr = max(dot(e, e), 1e-8);
    float2 c = e * rsqrt(rr);
    float c2 = c.x * c.x - c.y * c.y, s2 = 2 * c.x * c.y;
    float c3 = c.x * (4 * c.x * c.x - 3), s3 = c.y * (3 - 4 * c.y * c.y);
    float2 ph2 = float2(k.z - 0.5, k.w - 0.5) * 2, ph3 = float2(k.w - 0.5, 0.5 - k.z) * 2;
    float wob = 1 + irregular * (0.24 * (c2 * ph2.x + s2 * ph2.y) + 0.14 * (c3 * ph3.x + s3 * ph3.y));
    return 1 - smoothstep(1 - softness - aa / r, 1 + aa / r, sqrt(rr) / wob);
}

// The skin step map of a mark layer turned by angle a (its p is the chart turned by QFS_SD_Rotate).
float2x2 QFS_SD_TurnSkin(float2x2 skin, float a)
{
    float s, c; sincos(a, s, c);
    float2x2 r = float2x2(c, s, -s, c);
    return mul(r, mul(skin, transpose(r)));
}

// The hand painting as freckle marks read it, so a mark can be decided at its own centre:
//   uv, toUv: the paint texture coordinate of the pixel, and chart millimetres to paint coordinates (the local inverse
//     of the chart), to find a point a few millimetres away;
//   angle: the layer's turn (its p is the chart turned by QFS_SD_Rotate);
//   flags: 1 painted freckles, 2 erasing, 3 both, 0 none (no lookups);
//   strength: the paint strength (the artist's freckle strength).
struct QFS_SD_PaintLookup
{
    float2 uv;
    float2x2 toUv;
    float angle;
    float flags;
    float strength;
};

float QFS_SD_PaintValue(UnityTexture2D PaintMap, float2 uv)
{
    return (SAMPLE_TEXTURE2D_LOD(PaintMap.tex, sampler_LinearClamp, uv, 0).r * 255.0 - 128.0) / 127.0;
}

// skin: maps a step in p to a step on the skin (identity where the chart is true to the skin), so marks stay round there.
// keep: the erasing at the pixel. With erasing in the painting (paint.flags 2 or 3) each mark is kept or removed whole by
// the erasing at its own centre instead (a partly erased spot keeps some whole marks), so an eraser edge never cuts a
// freckle in half; keep then only fades the faint average drawn from afar. The texture is read only for marks that are
// there before erasing.
float3 QFS_SD_Marks(float2 p, float cell, float2 radius, float prob, float strength, float irregular, float footprint, float seed, float tone, bool freckle, float merge, float2x2 skin,
    UnityTexture2D PaintMap, QFS_SD_PaintLookup paint, float keep)
{
    float rMean = (radius.x + radius.y) * 0.5;
    float detail = smoothstep(0.35, 1.2, rMean / footprint);
    float3 acc = 0;
    prob = saturate(prob);
    bool erases = paint.flags > 1.5;
    float near = erases ? prob : prob * keep;
    if (detail > 0 && near > 0.001)
    {
        float2 b = floor(p / cell);
        QFS_SD_LOOP for (int j = -1; j <= 1; j++)
        QFS_SD_LOOP for (int i = -1; i <= 1; i++)
        {
            float2 c = b + float2(i, j);
            float4 h = QFS_SD_Hash4(c, seed);
            float live = saturate((near - h.w) * 12);
            if (live <= 0) continue;
            float2 center = (c + 0.08 + 0.84 * h.xy) * cell;
            if (erases)
            {
                // Erasing: a mark goes when the erasing at its centre passes the mark's own threshold (0.04 to 0.9).
                float v = QFS_SD_PaintValue(PaintMap, paint.uv + mul(paint.toUv, QFS_SD_Rotate(center - p, -paint.angle)));
                live *= saturate(((1 - saturate(-v)) - lerp(0.04, 0.9, frac(h.w * 29.37))) * 12);
                if (live <= 0) continue;
            }
            float4 k = QFS_SD_Hash4(c, seed + 101);
            float r = lerp(radius.x, radius.y, h.z * h.z);
            float2 d = mul(skin, p - center);
            float soft = lerp(0.55, 0.95, k.y * k.z);
            float spot = QFS_SD_Blob(d, r, k, irregular, soft, footprint);
            if (merge > 0 && frac(h.w * 7.13) < merge)
            {
                float2 o = (float2(k.z, k.w) - 0.5) * 2.2 * r;
                spot = max(spot, 0.85 * QFS_SD_Blob(d - o, r * lerp(0.45, 0.8, k.x), k.wzyx, irregular, soft, footprint));
            }
            float o = frac(h.w * 17.31);
            float opacity = strength * lerp(0.18, 1.0, o * o * (3 - 2 * o)) * live;
            acc += spot * opacity * QFS_SD_Pigment(tone, frac(k.x * 13.7), freckle);
        }
    }
    float area = 3.14159 * rMean * rMean * 0.55 / (cell * cell);
    return lerp(prob * keep * area * strength * 0.68 * QFS_SD_Pigment(tone, 0.5, freckle), acc, detail);
}

QFS_SD_PaintLookup QFS_SD_NoPaint()
{
    QFS_SD_PaintLookup none;
    none.uv = 0; none.toUv = float2x2(0, 0, 0, 0); none.angle = 0; none.flags = 0; none.strength = 0;
    return none;
}

// Age marks: no hand painting.
float3 QFS_SD_Marks(float2 p, float cell, float2 radius, float prob, float strength, float irregular, float footprint, float seed, float tone, float merge, UnityTexture2D PaintMap)
{
    return QFS_SD_Marks(p, cell, radius, prob, strength, irregular, footprint, seed, tone, false, merge, float2x2(1, 0, 0, 1), PaintMap, QFS_SD_NoPaint(), 1);
}

// A freckle layer's lookup: its turn.
QFS_SD_PaintLookup QFS_SD_Layer(QFS_SD_PaintLookup paint, float angle)
{
    paint.angle = angle;
    return paint;
}

// Painted freckles: dots of their own, on one fixed grid in chart millimetres (2.2 mm cells) with a fixed pattern, so the
// look, Pattern ID, Amount, Clusters, Spread, Start point and the face areas never move them. Each dot is decided at its
// own centre by the painting there (chance: 1.8 times the painted value): erased or unpainted centres hold no dot, and a
// brush edge never cuts one in half. About half the dots are large and strong, the rest medium and lighter, as the
// generated freckles' middle layers at Size 1. Size (scale) grows or shrinks every dot in place; while the largest dots
// stay within 0.93 of a cell the 3 x 3 cells around the pixel are read, above that (Size over about 1.5) the 5 x 5 cells
// (a uniform loop: one way for the whole draw). here: the painted value at the pixel, for the faint average from afar.
float3 QFS_SD_PaintedDotGrid(float2 chart, float scale, float footprint, float tone, float2x2 skin, UnityTexture2D PaintMap, QFS_SD_PaintLookup paint, float here)
{
    const float cell = 2.2, angle = 1.91, seed = 7919, gain = 1.8;
    float2 p = QFS_SD_Rotate(chart, angle);
    float2x2 turned = QFS_SD_TurnSkin(skin, angle);
    float rMax = min(1.35 * scale, 1.75 * cell);
    int reach = rMax > 0.93 * cell ? 2 : 1;
    float rMean = 0.82 * scale;
    float detail = smoothstep(0.35, 1.2, rMean / footprint);
    float3 acc = 0;
    if (detail > 0)
    {
        float2 b = floor(p / cell);
        [loop] for (int j = -reach; j <= reach; j++)
        [loop] for (int i = -reach; i <= reach; i++)
        {
            float2 c = b + float2(i, j);
            float4 h = QFS_SD_Hash4(c, seed);
            float2 center = (c + 0.08 + 0.84 * h.xy) * cell;
            float v = saturate(QFS_SD_PaintValue(PaintMap, paint.uv + mul(paint.toUv, QFS_SD_Rotate(center - p, -angle)))) * paint.strength;
            float live = saturate((saturate(v * gain) - h.w) * 12);
            if (live <= 0) continue;
            float4 k = QFS_SD_Hash4(c, seed + 101);
            bool large = k.w < 0.45;
            float2 radius = large ? float2(0.80, 1.35) : float2(0.55, 0.95);
            float rr = min(lerp(radius.x, radius.y, h.z * h.z) * scale, rMax);
            float soft = lerp(0.55, 0.95, k.y * k.z);
            float spot = QFS_SD_Blob(mul(turned, p - center), rr, k, large ? 0.22 : 0.3, soft, footprint);
            float o = frac(h.w * 17.31);
            acc += spot * (large ? 0.70 : 0.58) * lerp(0.18, 1.0, o * o * (3 - 2 * o)) * live * QFS_SD_FreckleMelanin(tone, frac(k.x * 13.7));
        }
    }
    float area = 3.14159 * rMean * rMean * 0.55 / (cell * cell);
    return lerp(saturate(here * gain) * area * 0.65 * 0.68 * QFS_SD_FreckleMelanin(tone, 0.5), acc, detail);
}

// Surface stretch from the zone map: v = (s - 1) * (cos 2a, sin 2a) for a stretch s along direction a.
// Returns the chart-to-skin step map I + (s - 1) * dir * dir^T.
float2x2 QFS_SD_SkinStretch(float2 v)
{
    float s = length(v) * 0.5;
    return float2x2(1 + s + 0.5 * v.x, 0.5 * v.y, 0.5 * v.y, 1 + s - 0.5 * v.x);
}

// footprint is in skin millimetres per pixel; skin maps chart steps to skin steps (see QFS_SD_SkinStretch).
// density: the generated density at the pixel (the painting draws its own dots, QFS_SD_PaintedDots); keep: the erasing
// at the pixel (see QFS_SD_Marks).
float3 QFS_SD_Freckles(float2 chart, float density, float amount, float seed, float scale, float tone, float footprint, float clusters, float haze, float2x2 skin,
    UnityTexture2D PaintMap, QFS_SD_PaintLookup paint, float keep)
{
    float2 p = chart + QFS_SD_Hash4(float2(seed, 17), 3).xy * 900 - 450;
    float broad = QFS_SD_Noise(p / 26.0, seed + 4);
    float cluster = QFS_SD_Noise(p / 9.0, seed + 5) * 0.6 + QFS_SD_Noise(p / 3.4, seed + 6) * 0.4;
    float clump = max(lerp(0.75, 0.3 + 1.5 * cluster * cluster, clusters * 2), 0);
    float d = density * amount * lerp(0.6, 1.4, broad) * clump;
    float core = saturate(d), grow = lerp(0.8, 1.15, core);
    // Where a chart millimetre covers more skin, more cells may hold a mark, so the skin gets the same density.
    float dm = d * min(determinant(skin), 2.5);
    // A slow, small wobble only: a fast one (1.9 mm, 0.8 * size) sheared the marks into streaks, worse at larger sizes.
    if (footprint < 1.775 * scale * grow / 0.35)
        p += (float2(QFS_SD_Noise(p / (4.0 * scale), seed + 7), QFS_SD_Noise(p / (4.0 * scale) + 31.7, seed + 7)) - 0.5) * 0.3 * scale;
    float3 a = 0;
    QFS_SD_LOOP for (int n = 0; n < 4; n++)
    {
        float angle = n == 0 ? 0.37 : n == 1 ? 1.91 : n == 2 ? 2.71 : 4.13;
        float cell = n == 0 ? 2.0 : n == 1 ? 3.1 : n == 2 ? 2.3 : 6.0;
        float2 radius = n == 0 ? float2(0.40, 0.62) : n == 1 ? float2(0.78, 1.38) : n == 2 ? float2(0.55, 0.95) : float2(1.35, 2.20);
        float prob = n == 0 ? dm * 0.55 : n == 1 ? dm * 1.15 : n == 2 ? (dm - 0.35) * 1.3 : core * saturate(dm) * 0.7;
        a += QFS_SD_Marks(QFS_SD_Rotate(p, angle), cell * scale, radius * scale * (n == 0 ? 1.0 : grow), saturate(prob),
            n == 0 ? 0.18 : n == 1 ? 0.70 : n == 2 ? 0.58 : 0.45, n == 0 ? 0.35 : n == 1 ? 0.22 : n == 2 ? 0.3 : 0.4, footprint,
            seed + (n == 0 ? 1 : n == 1 ? 2 : n == 2 ? 8 : 3), n == 0 ? tone * 0.8 : n == 3 ? tone + 0.12 : tone, true, n == 3 ? 0.25 : 0.0,
            QFS_SD_TurnSkin(skin, angle), PaintMap, QFS_SD_Layer(paint, angle), keep);
    }
    a *= 1.0 + 0.7 * saturate(tone - 0.45);
    haze = saturate(haze) * (0.55 + 0.45 * broad);
    return a + haze * (0.17 * QFS_SD_FreckleMelanin(tone * 0.6, 0.5) + float3(0.0, 0.06, 0.045));
}

// Painted freckles (the brush): dots of their own (QFS_SD_PaintedDotGrid), on a fixed grid with a fixed pattern, about
// the generated freckles' middle layers at Size 1. Only Size (scale: every dot's radius, in place) and
// Tone change them; nothing else of the look does. here: the painted value at the pixel (0..1 times the strength), which
// also lays a faint tan under them (no noise, so it never moves either).
float3 QFS_SD_PaintedDots(float2 chart, float scale, float tone, float footprint, float2x2 skin, UnityTexture2D PaintMap, QFS_SD_PaintLookup paint, float here)
{
    float3 a = 0;
    a += QFS_SD_PaintedDotGrid(chart, scale, footprint, tone, skin, PaintMap, paint, here);
    a *= 1.0 + 0.7 * saturate(tone - 0.45);
    float haze = 0.43 * saturate(2.0 * here);
    return a + haze * (0.17 * QFS_SD_FreckleMelanin(tone * 0.6, 0.5) + float3(0.0, 0.06, 0.045));
}

// Two values packed in one float, 10 bits each (high * 1024 + low), back to 0..1.
float2 QFS_SD_Unpack(float v)
{
    float high = floor(v / 1024.0);
    return float2(high, v - high * 1024.0) / 1023.0;
}

// Face freckle density from the zone map, two panels side by side in face rect space:
//   left  RGBA: nose area, cheek area, forehead (how early), chin and mouth (how early);
//   right RGBA: nose growth line (0 tip, 1 top of the bridge), cheek growth line (0 beside the nose, 1 outer cheek),
//               surface stretch (v / 4 + 0.5, see QFS_SD_SkinStretch).
// Nose and cheeks start at a point on their growth line (zones.w low half: the Start point, 0 = nose tip and inner
// cheek) and reach further along it as the amount rises; forehead and chin keep their painted earliness. A zone's
// weight scales its earliness, so 0 keeps it clean. Noise in millimetres breaks the front into a ragged, patchy edge,
// and density stays highest where freckles started.
// Returns the freckle density and a smoother density for the faint tan under them (no ragged edge, so no patch outline),
// and the surface stretch at this point.
float2 QFS_SD_ZoneDensity(UnityTexture2D ZoneMap, float2 ruv, float2 dx, float2 dy, float2 chart, float4 zones, float amount, float seed, out float2 stretch)
{
    stretch = 0;
    if (amount <= 0) return 0;
    float2 panel = float2(0.5, 1);
    float4 z = SAMPLE_TEXTURE2D_GRAD(ZoneMap.tex, sampler_LinearClamp, ruv * panel, dx * panel, dy * panel);
    float4 g = SAMPLE_TEXTURE2D_GRAD(ZoneMap.tex, sampler_LinearClamp, ruv * panel + float2(0.5, 0), dx * panel, dy * panel);
    stretch = g.zw * 4 - 2;
    float2 noseCheeks = QFS_SD_Unpack(zones.x) * 2, foreheadChin = QFS_SD_Unpack(zones.y) * 2, shape = QFS_SD_Unpack(zones.z);
    float start = QFS_SD_Unpack(zones.w).y;
    // Earliest at the start point, later further along the line (both ways), never quite 0 so high amounts fill the zone.
    float nose = z.r * lerp(0.2, 1, saturate(1 - abs(g.x - start * 0.85)));
    float cheeks = z.g * lerp(0.2, 1, saturate(1 - abs(g.y - start * 0.75)));
    // The areas overlap and fade into each other (zone map version 3); where two fade together they add up softly
    // (1 - (1 - a)(1 - b)) instead of the larger one alone, so no thin band shows between nose and cheek, bridge and
    // forehead, cheek and chin.
    float4 e = float4(nose * noseCheeks.x, cheeks * noseCheeks.y, z.b * foreheadChin.x, z.a * foreheadChin.y);
    float4 o = 1 - saturate(e);
    float early = max(max(max(e.x, e.y), max(e.z, e.w)), 1 - o.x * o.y * o.z * o.w);
    if (early <= 0.002) return 0;
    float edge = smoothstep(0, 0.2, early);
    float2 p = chart + QFS_SD_Hash4(float2(seed, 23), 9).xy * 700;
    float n = QFS_SD_Noise(p / 13.0, seed + 31) * 0.6 + QFS_SD_Noise(p / 5.0, seed + 32) * 0.4;
    float reach = 0.12 + amount * lerp(0.3, 0.9, shape.x);
    float front = early + (n - 0.5) * lerp(0.15, 0.7, shape.y);
    // A wide front, so the freckles thin out over a distance where they end, whatever the sliders.
    float grown = smoothstep(1 - reach - 0.1, 1 - reach + 0.25, front);
    // Fewer (and, through the density, smaller) freckles toward the edge of every area: density falls a little faster
    // than the area's earliness.
    float strength = (0.12 + 0.88 * pow(saturate(early), 1.3)) * edge * amount;
    // The lower nose is pink in most skins, which hides light marks: a little more there so tip and wings still read.
    float tip = z.r * saturate(1 - g.x * 2.5) * noseCheeks.x;
    return float2(grown * (1 + 0.35 * saturate(tip)), smoothstep(1 - reach - 0.35, 1 - reach + 0.35, early) * 0.6) * strength;
}

// Freckle paint: where the user painted freckles on, or erased them, by hand (one value per texel in face-rect UV,
// 0.5 = untouched, up to 1 = painted on, down to 0 = erased). Painted freckles are dots of their own
// (QFS_SD_PaintedDots) on a fixed layout: the look, the pattern and the sliders other than Size and Tone never move
// them, and they do not depend on the amount slider (at amount 0 only the painted freckles show). Erasing removes every
// mark there, generated or painted, whatever the sliders do later (the marks are decided at their centres, in
// QFS_SD_Marks; painted dots never sit on erased skin), and fades the tan under them. flags: 1 painted freckles, 2
// erasing, 3 both (Generated shows only the erasing). face: 0 outside the face's own UV piece (the chart's blue), where
// paint never shows. Returns the painted value at the pixel (0..1 times strength; 0 when the painted freckles are not
// shown) and the erasing here (keep).
float QFS_SD_PaintedFreckles(UnityTexture2D PaintMap, float2 ruv, float2 dx, float2 dy, float strength, float flags, float face, out float keep)
{
    float p = (SAMPLE_TEXTURE2D_GRAD(PaintMap.tex, sampler_LinearClamp, ruv, dx, dy).r * 255.0 - 128.0) / 127.0 * face;
    keep = flags > 1.5 ? 1.0 - saturate(-p) : 1;
    return frac(flags * 0.5) > 0.25 ? saturate(p) * strength : 0;
}

// The zone map's surface stretch alone (its right panel, blue and alpha), for painted freckles where the amount is 0.
float2 QFS_SD_PaintStretch(UnityTexture2D ZoneMap, float2 ruv, float2 dx, float2 dy)
{
    float2 panel = float2(0.5, 1);
    return SAMPLE_TEXTURE2D_GRAD(ZoneMap.tex, sampler_LinearClamp, ruv * panel + float2(0.5, 0), dx * panel, dy * panel).zw * 4 - 2;
}

// Start point preview (Freckles tab): while the Start point slider is held, and a moment after, soft markers glow where
// nose and cheek freckles start. A global set by the panel, never a material value, so it is never saved or exported:
// x = strength (0 = off), y = the nose marker on the midline (chart millimetres), zw = the cheek marker (|x|, y).
// The panel finds the markers on the growth lines with the same start positions as QFS_SD_ZoneDensity (0.85 and 0.75).
float4 _QFS_FreckleStartPreview;

float3 QFS_SD_StartPreview(float3 color, float2 chart, float2x2 skin, float footprint)
{
    float4 m = _QFS_FreckleStartPreview;
    float2 nose = mul(skin, chart - float2(0, m.y));
    float2 cheek = mul(skin, chart - float2(chart.x < 0 ? -m.z : m.z, m.w));
    float r = min(length(nose), length(cheek));
    float aa = max(footprint, 0.25);
    // A soft warm glow with a faint ring 5.5 mm out, over a wide, faint halo.
    float core = exp(-r * r / 6.0);
    float ring = 1 - smoothstep(0.3, 0.3 + 1.4 * aa, abs(r - 5.5));
    float halo = exp(-r * r / 50.0) * 0.3;
    float glow = saturate(m.x) * saturate(core * 0.75 + ring * 0.45 + halo);
    return lerp(color, float3(1.0, 0.9, 0.72), glow * 0.65) + glow * float3(0.12, 0.1, 0.06);
}

float3 QFS_SD_AgeWeights(float age)
{
    return float3(smoothstep(0.05, 0.45, age), smoothstep(0.3, 0.75, age), smoothstep(0.6, 1.0, age));
}

float4 QFS_SD_SpatialHash(float3 cell, float seed)
{
    int3 c = int3(cell);
    uint h = QFS_SD_Mix((uint)c.x * 0x8da6b343u ^ QFS_SD_Mix((uint)c.y * 0xd8163841u)
        ^ QFS_SD_Mix((uint)c.z * 0xcb1ab31fu ^ (uint)(int)seed));
    return float4(uint4(h, QFS_SD_Mix(h + 0x9e3779b9u), QFS_SD_Mix(h + 0x3c6ef372u), QFS_SD_Mix(h + 0xdaa66d2bu)) >> 8) / 16777216.0;
}

float3 QFS_SD_SpatialMarks(float3 p, float cell, float2 radii, float probability, float strength, float footprint, float seed, float tone, bool freckle)
{
    probability = saturate(probability);
    float span = radii.y - radii.x;
    float meanRadius = radii.x + span / 3;
    float detail = smoothstep(0.35, 1.2, meanRadius / footprint);
    float3 pigment = 0;
    if (detail > 0 && probability > 0.001)
    {
        float3 origin = floor(p / cell - 0.5);
        QFS_SD_LOOP for (int z = 0; z < 2; z++)
        QFS_SD_LOOP for (int y = 0; y < 2; y++)
        QFS_SD_LOOP for (int x = 0; x < 2; x++)
        {
            float3 c = origin + float3(x, y, z);
            float4 h = QFS_SD_SpatialHash(c, seed);
            float live = saturate((probability - h.w) * 12);
            if (live <= 0) continue;
            float4 k = QFS_SD_SpatialHash(c, seed + 101);
            float radius = lerp(radii.x, radii.y, k.x * k.x);
            float3 delta = (p - (c + 0.08 + 0.84 * h.xyz) * cell) / radius;
            delta *= lerp(float3(0.86, 1.0, 1.12), float3(1.12, 0.86, 1.0), k.z);
            float aa = min(0.2, footprint / radius);
            float spot = 1 - smoothstep(0.45 - aa, 1 + aa, length(delta));
            pigment += spot * live * strength * lerp(0.25, 1.0, k.y) * QFS_SD_Pigment(tone, k.w, freckle);
        }
    }
    float radiusMoment = radii.x * radii.x * radii.x + radii.x * radii.x * span + 0.6 * radii.x * span * span + span * span * span / 7;
    float aa = min(0.2, footprint / meanRadius);
    float inner = 0.45 - aa, width = 0.55 + 2 * aa;
    float coverage = inner * inner * inner + 1.5 * inner * inner * width + 0.9 * inner * width * width + 0.2 * width * width * width;
    float occupancy = probability < 1.0 / 12.0 ? 6 * probability * probability : probability - 1.0 / 24.0;
    float volume = 4.18879 * radiusMoment * coverage / (cell * cell * cell);
    return lerp(occupancy * volume * strength * 0.625 * QFS_SD_Pigment(tone, 0.5, freckle), pigment, detail);
}

void QFS_SD_Body(float3 position, float4 surface, float4 fr, float4 ag, float4 settings, float4 regions, float4 freckleRegions, float legs, float4 artist, float2 uv,
    inout float3 color, inout float3 normalTS, inout float smoothness, inout float occlusion)
{
    float3 regionMask = saturate(1 - abs(surface.x - float3(1, 2, 3)));
    float region = dot(regionMask, regions.yzw);
    legs = QFS_SD_Unpack(legs).x * 2;
    float limbs = lerp(freckleRegions.z, legs, 1 - smoothstep(1050, 1200, position.y));
    float freckleRegion = dot(regionMask, float3(freckleRegions.y, limbs, freckleRegions.w));
    float eligibility = saturate(surface.y) * region;
    float freckleEligibility = saturate(surface.y) * freckleRegion;
    if ((freckleEligibility <= 0 || fr.x <= 0) && (eligibility <= 0 || ag.x <= 0)) return;
    float footprint = clamp(max(length(ddx(position)), length(ddy(position))), 0.02, 80);
    float sun = saturate(surface.z);
    float scale = max(fr.z, 0.9);
    float3 p = position + QFS_SD_Hash4(float2(fr.y, 17), 3).xyz * 900 - 450;
    float cluster = QFS_SD_Noise(p.xy / 22 + p.z * float2(0.012, -0.017), fr.y + 7);
    float density = freckleEligibility * sun * fr.x * artist.x * lerp(0.45, 1.5, cluster * cluster);
    float3 pigment = 0;
    if (density > 0)
    {
        QFS_SD_LOOP for (int n = 0; n < 2; n++)
            pigment += QFS_SD_SpatialMarks(p, (n == 0 ? 3.2 : 7.4) * scale, (n == 0 ? float2(0.65, 1.25) : float2(1.3, 2.3)) * scale,
                n == 0 ? density : density * 0.35, n == 0 ? 0.75 : 0.43, footprint, fr.y + (n == 0 ? 2 : 11), n == 0 ? settings.x : settings.x + 0.1, true);
        pigment += density * 0.035 * QFS_SD_FreckleMelanin(settings.x, 0.5);
        pigment *= QFS_SD_LightSkinFreckles(color);
    }
    if (ag.x > 0 && eligibility > 0)
    {
        float age = saturate(ag.x);
        float mature = smoothstep(0.3, 0.85, age);
        float elder = smoothstep(0.6, 1, age);
        float3 a = position + QFS_SD_Hash4(float2(ag.y, 31), 5).xyz * 900;
        float mottle = QFS_SD_Noise(a.xy / 8 + a.z * float2(0.031, 0.017), ag.y + 3);
        float spots = eligibility * sun * sun * ag.z * artist.y * (0.08 * mature + 0.3 * elder) * lerp(0.4, 1.6, mottle);
        pigment += QFS_SD_SpatialMarks(a, 9.5, float2(1.2, 3.2), spots, 0.65, footprint, ag.y + 41, 0.85, false);
        pigment += eligibility * sun * mature * ag.z * artist.y * smoothstep(0.45, 0.85, mottle) * 0.07 * QFS_SD_Melanin(0.6, 0.5);
        float height = surface.w * mature * ag.w * artist.z * eligibility;
        float2 ux = ddx(uv), uy = ddy(uv);
        float3 px = ddx(position), py = ddy(position);
        float determinant = ux.x * uy.y - ux.y * uy.x;
        if (abs(determinant) > 1e-10)
        {
            float2 slope = float2(ddx(height) * uy.y - ddy(height) * ux.y, ddy(height) * ux.x - ddx(height) * uy.x);
            float2 metric = float2(length(px * uy.y - py * ux.y), length(py * ux.x - px * uy.x));
            slope *= sign(determinant) / max(metric, 1e-6);
            normalTS = normalize(float3(normalTS.xy / max(normalTS.z, 0.25) - slope, 1));
        }
        float cavity = saturate(-height / 0.45);
        color *= 1 - cavity * float3(0.05, 0.12, 0.11);
        occlusion *= 1 - cavity * 0.3;
        smoothness *= lerp(1, 0.7, saturate(age * eligibility));
    }
    color *= exp(-pigment);
}

float4 QFS_SD_Row(UnityTexture2D Table, float record, float row)
{
    return SAMPLE_TEXTURE2D_LOD(Table.tex, Table.samplerstate, float2((record + 0.5) / 32.0, (row + 0.5) / 15.0), 0);
}

float QFS_SD_Record(float id, float channel, float uv1, float uv2, float uv3)
{
    return id >= 0 ? id : channel < 1.5 ? uv1 : channel < 2.5 ? uv2 : uv3;
}

void QFS_SD_Surface(QFS_SKIN_MAP_PARAMETERS, UnityTexture2D ZoneMap, UnityTexture2D FrecklePaint, float4 fr, float4 ag, float4 settings, float4 regions, float4 freckleRegions, float4 zones, float3 expression, float2 uv, float4 uv1, float4 uv2, float4 uv3,
    inout float3 baseColor, inout float3 normalTS, inout float smoothness, inout float occlusion)
{
    if (fr.w < 0.5) return;
    if (settings.z < -0.5 || settings.z > 4.5)
    {
        float code = settings.z < 0 ? -settings.z : settings.z - 4;
        float4 body = code < 1.5 ? uv2 : uv3;
#if !defined(QFS_SD_FEWER_TEXTURES)
        if (BodyMaskEnabled > 0.5)
        {
            float4 control = saturate(BodyMask.tex.Sample(sampler_LinearClamp, uv));
            body.yzw *= control.rgb;
            ag.z *= control.a;
        }
#endif
        QFS_SD_Body(code < 2.5 ? uv1.yzw : uv2.yzw, body, fr, ag, settings, regions, freckleRegions, zones.w, Artist, uv,
            baseColor, normalTS, smoothness, occlusion);
        if (settings.z < 0 || body.x >= 0.5) return;
    }
    // Hand painting: _SkinMapScale.w 1 painted freckles, 2 erasing, 3 both, 0 none.
    float paintFlags = MapScale.w;
    bool painted = paintFlags > 0.5;
    bool preview = _QFS_FreckleStartPreview.x > 0;
    if (settings.z < 0.5 || regions.x <= 0 && freckleRegions.x <= 0 && !painted && !preview) return;
    fr.x *= Artist.x * freckleRegions.x;
    ag.z *= Artist.y;
    ag.w *= Artist.z;
    settings.y *= Artist.w;
    float2 ruv = (uv - FaceRect.xy) / FaceRect.zw;
    if (any(ruv < 0.002) || any(ruv > 0.998)) return;
    float3 act = expression * settings.w * lerp(0.65, 1.3, saturate(ag.x)) * regions.x;
    bool expressive = act.x + act.y + act.z > 0.001;
    if (fr.x <= 0 && ag.x <= 0 && !expressive && !painted && !preview) return;
    float2 dx = ddx(ruv), dy = ddy(ruv);
    float4 chartSample = SAMPLE_TEXTURE2D_GRAD(Chart.tex, sampler_LinearClamp, ruv, dx, dy);
    float2 chart = chartSample.rg;
    // Blue: 1 outside the face's own UV piece (on some heads the neck, the back of the head, the ears and the inside of
    // the mouth share the face rect, and both sides of them share their UVs); painting never shows there.
    float facePiece = 1 - saturate(chartSample.b);
    float2 chartX = ddx(chart), chartY = ddy(chart);
    float footprint = clamp(max(length(chartX), length(chartY)), 0.02, 40);
    float3 absorb = 0;
    // Face freckle density and the tan under it (x, y), from the zones or the older density map, then the paint.
    float2 freckled = 0;
    float clusters = 0.5;
    // Marks are drawn in skin millimetres: the zone map's stretch corrects the chart, for painted freckles too.
    float2x2 skin = float2x2(1, 0, 0, 1);
    float skinFootprint = footprint;
    if (MapScale.z > 0.5 && (fr.x > 0 || painted || preview))
    {
        float2 stretch;
        if (fr.x > 0) freckled = QFS_SD_ZoneDensity(ZoneMap, ruv, dx, dy, chart, zones, fr.x, fr.y, stretch);
        else stretch = QFS_SD_PaintStretch(ZoneMap, ruv, dx, dy);
        clusters = QFS_SD_Unpack(zones.z).y;
        skin = QFS_SD_SkinStretch(stretch);
        skinFootprint = clamp(max(length(mul(skin, chartX)), length(mul(skin, chartY))), 0.02, 40);
    }
    float2 paintUv = ruv, paintDx = dx, paintDy = dy;
    ruv *= MapScale.xy; dx *= MapScale.xy; dy *= MapScale.xy;
    float4 d0 = SAMPLE_TEXTURE2D_GRAD(Map0.tex, sampler_LinearClamp, ruv, dx, dy) * Scale0 + Bias0;
    if (fr.x > 0 && MapScale.z < 0.5 && d0.z > 0)
        freckled = d0.z * fr.x;
    float keep = 1, here = 0;
    QFS_SD_PaintLookup paint = QFS_SD_NoPaint();
    // Characters without painting skip this and the painted dots below as a real branch (paintFlags is one value per
    // material, so every pixel of a draw takes the same way).
    [branch] if (painted)
    {
        here = QFS_SD_PaintedFreckles(FrecklePaint, paintUv, paintDx, paintDy, Artist.x, paintFlags, facePiece, keep);
        freckled.y *= keep;
        // Chart millimetres to paint coordinates: the inverse of how the chart changes across two chart texels each way at
        // this point. Read from the chart itself, not from screen derivatives: those change from one 2 x 2 pixel block to
        // the next, so the pixels of one mark would look up slightly different centres and a mark at an eraser edge broke
        // up into a checkerboard.
        float2 step = Chart.texelSize.xy * 2;
        float2 du = (SAMPLE_TEXTURE2D_LOD(Chart.tex, sampler_LinearClamp, paintUv + float2(step.x, 0), 0).rg
            - SAMPLE_TEXTURE2D_LOD(Chart.tex, sampler_LinearClamp, paintUv - float2(step.x, 0), 0).rg) / (2 * step.x);
        float2 dv = (SAMPLE_TEXTURE2D_LOD(Chart.tex, sampler_LinearClamp, paintUv + float2(0, step.y), 0).rg
            - SAMPLE_TEXTURE2D_LOD(Chart.tex, sampler_LinearClamp, paintUv - float2(0, step.y), 0).rg) / (2 * step.y);
        float det = du.x * dv.y - dv.x * du.y;
        if (abs(det) > 1e-6 && facePiece > 0.5)
        {
            paint.uv = paintUv;
            paint.toUv = float2x2(dv.y, -dv.x, -du.y, du.x) / det;
            paint.flags = paintFlags;
            paint.strength = Artist.x;
        }
    }
    float3 freckleAbsorb = 0;
    if (freckled.x > 0 || freckled.y > 0)
        freckleAbsorb += QFS_SD_Freckles(chart, freckled.x, 1, fr.y, max(fr.z, 0.9), settings.x, skinFootprint, clusters, freckled.y, skin, FrecklePaint, paint, keep);
    // Painted dots: only with painted freckles shown and a valid lookup at this pixel.
    [branch] if (frac(paint.flags * 0.5) > 0.25)
        freckleAbsorb += QFS_SD_PaintedDots(chart, max(fr.z, 0.9), settings.x, skinFootprint, skin, FrecklePaint, paint, here);
    absorb += freckleAbsorb * QFS_SD_LightSkinFreckles(baseColor);
    if (ag.x > 0 && regions.x > 0)
    {
        float age = saturate(ag.x), relief = ag.w, pigment = ag.z;
        float3 w = QFS_SD_AgeWeights(age) * regions.x;
        float4 d1 = SAMPLE_TEXTURE2D_GRAD(Map1.tex, sampler_LinearClamp, ruv, dx, dy) * Scale1 + Bias1;
        float4 d2 = SAMPLE_TEXTURE2D_GRAD(Map2.tex, sampler_LinearClamp, ruv, dx, dy) * Scale2 + Bias2;
        float4 d3 = SAMPLE_TEXTURE2D_GRAD(Map3.tex, sampler_LinearClamp, ruv, dx, dy) * Scale3 + Bias3;
        float4 b2 = SAMPLE_TEXTURE2D_GRAD(Map2.tex, sampler_LinearClamp, ruv, dx * 10, dy * 10) * Scale2 + Bias2;
        float4 b3 = SAMPLE_TEXTURE2D_GRAD(Map3.tex, sampler_LinearClamp, ruv, dx * 10, dy * 10) * Scale3 + Bias3;
        float4 d4 = SAMPLE_TEXTURE2D_GRAD(Map4.tex, sampler_LinearClamp, ruv, dx, dy) * Scale4 + Bias4;
        float2 slope = (d1.xy * w.x + d1.zw * w.y + d2.xy * w.z) * relief + d4.zw * smoothstep(0.3, 1.0, age) * settings.y * regions.x * 0.5;
        normalTS = normalize(float3(normalTS.xy / max(normalTS.z, 0.25) - slope, 1));
        baseColor *= lerp(1, float3(1.05, 0.95, 0.92), saturate(length(slope) * 3.0));
        float h0 = d2.z * w.x + d2.w * w.y + d3.x * w.z;
        float hb = b2.z * w.x + b2.w * w.y + b3.x * w.z;
        float cav = saturate((hb - h0) * relief / 0.45);
        cav = cav * cav * (3 - 2 * cav) * 0.8;
        baseColor *= 1 - cav * float3(0.07, 0.15, 0.14);
        occlusion *= 1 - 0.5 * cav;
        smoothness *= lerp(1, 0.68, saturate(age * regions.x)) * (1 - 0.35 * cav);
        float2 p = chart + frac(ag.y / 1024.0) * 37888.0;
        float mottle = QFS_SD_Noise(p / 7.0, ag.y + 3) * 0.6 + QFS_SD_Noise(p / 2.6, ag.y + 4) * 0.4;
        float sun = d0.w;
        absorb += pigment * w.y * smoothstep(0.45, 0.85, mottle) * sun * 0.08 * QFS_SD_Melanin(0.55, 0.5);
        float spotProb = sun * sun * pigment * (0.06 * w.y + 0.22 * w.z) * lerp(0.4, 1.6, mottle);
        QFS_SD_LOOP for (int n = 0; n < 2; n++)
            absorb += QFS_SD_Marks(n == 0 ? p + 311.0 : QFS_SD_Rotate(p, 2.3) + 97.0, n == 0 ? 10.0 : 4.2, n == 0 ? float2(0.8, 2.4) : float2(0.35, 0.7),
                n == 0 ? spotProb : spotProb * 1.2, n == 0 ? 0.34 : 0.16, n == 0 ? 1.15 : 0.6, footprint, ag.y + (n == 0 ? 41 : 43), n == 0 ? 0.86 : 0.75,
                n == 0 ? 0.7 : 0.0, FrecklePaint);
        absorb += pigment * w.y * d0.z * float3(0.0, 0.13, 0.09) * (0.6 + 0.4 * mottle);
        baseColor *= lerp(1, float3(0.88, 0.80, 0.80), saturate(d3.y * w.y * pigment * 0.8));
        float luma = dot(baseColor, float3(0.3, 0.59, 0.11));
        baseColor = lerp(baseColor, luma * float3(1.10, 0.97, 0.92), saturate(d3.z * w.y * pigment * 0.4));
        baseColor = lerp(baseColor, luma * float3(1.05, 1.0, 0.96), saturate(0.10 * w.z * pigment));
    }
#if !defined(QFS_SD_FEWER_TEXTURES)
    if (expressive)
    {
        float4 e5 = SAMPLE_TEXTURE2D_GRAD(Map5.tex, sampler_LinearClamp, ruv, dx, dy) * Scale5 + Bias5;
        float4 e6 = SAMPLE_TEXTURE2D_GRAD(Map6.tex, sampler_LinearClamp, ruv, dx, dy) * Scale6 + Bias6;
        float4 b6 = SAMPLE_TEXTURE2D_GRAD(Map6.tex, sampler_LinearClamp, ruv, dx * 10, dy * 10) * Scale6 + Bias6;
        float2 slope = e5.xy * act.x + e5.zw * act.y + e6.xy * act.z;
        normalTS = normalize(float3(normalTS.xy / max(normalTS.z, 0.25) - slope, 1));
        baseColor *= lerp(1, float3(1.05, 0.95, 0.92), saturate(length(slope) * 3.0));
        float cav = saturate(((b6.z - e6.z) * act.x + (b6.w - e6.w) * max(act.y, act.z)) / 0.45);
        cav = cav * cav * (3 - 2 * cav);
        baseColor *= 1 - cav * float3(0.07, 0.14, 0.13);
        occlusion *= 1 - 0.45 * cav;
    }
#endif
    baseColor *= exp(-absorb);
    if (preview) baseColor = QFS_SD_StartPreview(baseColor, chart, skin, skinFootprint);
}

float3 QFS_SD_Offset(UnityTexture2D Map3, UnityTexture2D Map4, float4 Scale3, float4 Scale4, float4 Bias3, float4 Bias4,
    float4 FaceRect, float4 MapScale, float4 fr, float4 ag, float4 settings, float4 regions, float3 normalOS, float2 uv)
{
    if (fr.w < 0.5 || settings.z < 0.5 || ag.x <= 0 || settings.y <= 0 || regions.x <= 0) return 0;
    float2 ruv = (uv - FaceRect.xy) / FaceRect.zw;
    if (any(ruv < 0.002) || any(ruv > 0.998)) return 0;
    ruv *= MapScale.xy;
    float4 d3 = SAMPLE_TEXTURE2D_LOD(Map3.tex, sampler_LinearClamp, ruv, 2) * Scale3 + Bias3;
    float4 d4 = SAMPLE_TEXTURE2D_LOD(Map4.tex, sampler_LinearClamp, ruv, 2) * Scale4 + Bias4;
    float k = smoothstep(0.3, 1.0, saturate(ag.x)) * d3.w * settings.y * regions.x * 0.001;
    float3 normalWS = normalize(TransformObjectToWorldNormal(normalOS));
    float3 down = float3(0, -1, 0);
    float3 sagWS = down - normalWS * dot(down, normalWS);
    return TransformWorldToObjectDir((normalWS * d4.x + sagWS * d4.y) * k, false);
}
#endif

void QFS_SkinDirectSurface_float(float3 BaseColor, float3 Normal, float Smoothness, float Occlusion, float2 UV,
    QFS_SKIN_MAP_PARAMETERS, float4 Freckles, float4 Age, float4 Settings, float4 Regions, float4 FreckleRegions, float4 UV1, float4 UV2, float4 UV3, float4 Expression, QFS_SKIN_EXPRESSION_PARAMETERS,
    UnityTexture2D ZoneMap, float4 FreckleZones, UnityTexture2D FrecklePaint,
    out float3 OutColor, out float3 OutNormal, out float OutSmoothness, out float OutOcclusion)
{
    OutColor = BaseColor; OutNormal = Normal; OutSmoothness = Smoothness; OutOcclusion = Occlusion;
#if defined(_QFS_SKIN_DETAIL)
    QFS_SD_Surface(QFS_SKIN_MAP_ARGUMENTS, ZoneMap, FrecklePaint, Freckles, Age, Settings, Regions, FreckleRegions, FreckleZones, QFS_SD_Expression(Expression, QFS_SKIN_EXPRESSION_ARGUMENTS), UV, UV1, UV2, UV3, OutColor, OutNormal, OutSmoothness, OutOcclusion);
#endif
}

// The table shader's own textures leave no room for the skin details in browsers and on OpenGL ES 3. Characters built
// there draw their skin with the direct shader above; an exported prefab shows its skin without the details.
void QFS_SkinTableSurface_float(float3 BaseColor, float3 Normal, float Smoothness, float Occlusion, float2 UV,
    QFS_SKIN_MAP_PARAMETERS, UnityTexture2D Table, float RecordId, float RecordChannel, float4 UV1, float4 UV2, float4 UV3, float4 Expression, QFS_SKIN_EXPRESSION_PARAMETERS,
    UnityTexture2D ZoneMap, UnityTexture2D FrecklePaint,
    out float3 OutColor, out float3 OutNormal, out float OutSmoothness, out float OutOcclusion)
{
    OutColor = BaseColor; OutNormal = Normal; OutSmoothness = Smoothness; OutOcclusion = Occlusion;
#if defined(_QFS_SKIN_DETAIL) && !defined(SHADER_API_GLES3)
    float record = QFS_SD_Record(RecordId, RecordChannel, UV1.x, UV2.x, UV3.x);
    float4 fr = QFS_SD_Row(Table, record, 10);
    if (fr.w >= 0.5)
    {
        // Freckle zones live in spare channels: row 7 alpha, row 9 blue and alpha, and row 10 alpha above its flag
        // (legs and the Start point, packed).
        float4 zones = float4(QFS_SD_Row(Table, record, 7).a, QFS_SD_Row(Table, record, 9).ba, fr.w - 1);
        QFS_SD_Surface(QFS_SKIN_MAP_ARGUMENTS, ZoneMap, FrecklePaint, fr, QFS_SD_Row(Table, record, 11), QFS_SD_Row(Table, record, 12), QFS_SD_Row(Table, record, 13), QFS_SD_Row(Table, record, 14), zones, QFS_SD_Expression(Expression, QFS_SKIN_EXPRESSION_ARGUMENTS),
            UV, UV1, UV2, UV3, OutColor, OutNormal, OutSmoothness, OutOcclusion);
    }
#endif
}

void QFS_SkinDirectVertex_float(float3 Position, float3 Normal, float2 UV,
    UnityTexture2D Map3, UnityTexture2D Map4, float4 Scale3, float4 Scale4, float4 Bias3, float4 Bias4, float4 FaceRect,
    float4 Artist, float4 MapScale, float4 Freckles, float4 Age, float4 Settings, float4 Regions, float4 FreckleRegions, float4 UV1, float4 UV2, float4 UV3, out float3 Out)
{
    Out = Position;
#if defined(_QFS_SKIN_DETAIL)
    Settings.y *= Artist.w;
    float code = Settings.z - 4;
    float4 body = code < 1.5 ? UV2 : UV3;
    if (Settings.z < 4.5 || body.x < 0.5)
        Out += QFS_SD_Offset(Map3, Map4, Scale3, Scale4, Bias3, Bias4, FaceRect, MapScale, Freckles, Age, Settings, Regions, Normal, UV);
#endif
}

void QFS_SkinTableVertex_float(float3 Position, float3 Normal, float2 UV,
    UnityTexture2D Map3, UnityTexture2D Map4, float4 Scale3, float4 Scale4, float4 Bias3, float4 Bias4, float4 FaceRect,
    float4 Artist, float4 MapScale, UnityTexture2D Table, float RecordId, float RecordChannel, float4 UV1, float4 UV2, float4 UV3, out float3 Out)
{
    Out = Position;
#if defined(_QFS_SKIN_DETAIL) && !defined(SHADER_API_GLES3)
    float record = QFS_SD_Record(RecordId, RecordChannel, UV1.x, UV2.x, UV3.x);
    float4 settings = QFS_SD_Row(Table, record, 12);
    float code = settings.z - 4;
    float4 body = code < 1.5 ? UV2 : UV3;
    if (settings.z > 0.5 && (settings.z < 4.5 || body.x < 0.5))
    {
        settings.y *= Artist.w;
        Out += QFS_SD_Offset(Map3, Map4, Scale3, Scale4, Bias3, Bias4, FaceRect, MapScale, QFS_SD_Row(Table, record, 10), QFS_SD_Row(Table, record, 11),
            settings, QFS_SD_Row(Table, record, 13), Normal, UV);
    }
#endif
}
#endif
