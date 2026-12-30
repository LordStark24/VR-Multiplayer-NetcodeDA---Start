using System;
using UnityEngine;

namespace QFS
{
    // Freckle looks that hang together: a few hand-tuned looks (a dusting on the nose, a sun-kissed saddle over nose
    // and cheeks, full cheeks, a light sprinkle, heavy all over), each a set of ranges for the amount, spread,
    // clusters, Start point, zones, body areas and size, so a roll varies the look without breaking it. The forehead
    // stays light in every look but All over. Tone and how often each look comes up follow the skin and hair: red hair and light skin
    // get ginger to warm tones and the fuller looks more often, dark skin dark brown tones and the lighter looks.
    // Used by the Freckles tab's dice and by every new character that rolls freckles (RecipeSamplingProgram).
    internal static class FreckleLooks
    {
        internal enum Look { Dusting, Saddle, Cheeks, Sprinkle, Heavy }

        private struct Ranges
        {
            public Vector2 Amount, Spread, Clusters, Start, Size, Nose, Cheeks, Forehead, Chin, Torso, Arms, Legs, Hands;
        }

        // Amount and size are rolled together with a "grain": fine grain gives smaller and more freckles, coarse grain larger
        // and fewer, so five clicks on one look show clearly different densities and freckle sizes, not only areas.
        // Size ranges (2026-11-24, were about .9 to 1.1 ... 1.3: always tiny): a fine dusting stays in the lower part of
        // the Size slider (.9 to 3), the bolder looks reach up to about 65 to 70 % of it. Large freckles come with fewer
        // of them: the grain lowers the amount, and the shader's freckle cells grow with the size.
        private const float SizeLean = 1.35f;

        private static Ranges Of(Look look)
        {
            switch (look)
            {
                // A dusting over the nose, spilling a little onto the inner cheeks.
                case Look.Dusting: return new Ranges
                {
                    Amount = V(.55f, .95f), Spread = V(.2f, .36f), Clusters = V(.25f, .55f), Start = V(0f, .14f), Size = V(.9f, 1.75f),
                    Nose = V(1.45f, 1.85f), Cheeks = V(.45f, .85f), Forehead = V(0f, .08f), Chin = V(0f, .12f),
                    Torso = V(0f, .1f), Arms = V(.2f, .4f), Legs = V(.1f, .3f), Hands = V(0f, .2f)
                };
                // Sun-kissed: a band across the nose and the upper cheeks.
                case Look.Saddle: return new Ranges
                {
                    Amount = V(.72f, 1.1f), Spread = V(.38f, .55f), Clusters = V(.35f, .6f), Start = V(.24f, .45f), Size = V(.9f, 2.15f),
                    Nose = V(1.25f, 1.55f), Cheeks = V(1.2f, 1.5f), Forehead = V(.04f, .18f), Chin = V(.08f, .28f),
                    Torso = V(.2f, .5f), Arms = V(.5f, .9f), Legs = V(.3f, .6f), Hands = V(.2f, .5f)
                };
                // Cheeks full of freckles, a little lighter on the nose: the nose weight stays well under 1 (at 1 and above
                // a nose fills like the cheeks) and the Start point sits up the bridge and out on the cheeks, so the tip
                // and the wings get the fewest. (Nose .85 to 1.2 and Start .3 to .52 before 2026-11-24: as full as the cheeks.)
                case Look.Cheeks: return new Ranges
                {
                    Amount = V(.82f, 1.22f), Spread = V(.5f, .68f), Clusters = V(.45f, .75f), Start = V(.4f, .6f), Size = V(.9f, 2.35f),
                    Nose = V(.5f, .72f), Cheeks = V(1.4f, 1.75f), Forehead = V(.1f, .3f), Chin = V(.3f, .55f),
                    Torso = V(.4f, .7f), Arms = V(.7f, 1.1f), Legs = V(.5f, .8f), Hands = V(.3f, .6f)
                };
                // Few freckles, scattered evenly and thinly over the middle of the face.
                case Look.Sprinkle: return new Ranges
                {
                    Amount = V(.5f, .78f), Spread = V(.65f, .85f), Clusters = V(.1f, .28f), Start = V(.1f, .3f), Size = V(.95f, 2.4f),
                    Nose = V(1.05f, 1.35f), Cheeks = V(.95f, 1.25f), Forehead = V(.45f, .8f), Chin = V(.55f, .85f),
                    Torso = V(.3f, .6f), Arms = V(.5f, .8f), Legs = V(.3f, .6f), Hands = V(.2f, .4f)
                };
                // All over: densest across nose and cheeks, still clearly freckled on forehead, temples and chin.
                default: return new Ranges
                {
                    Amount = V(1.2f, 1.75f), Spread = V(.72f, .92f), Clusters = V(.4f, .68f), Start = V(.1f, .35f), Size = V(.9f, 2.2f),
                    Nose = V(1.35f, 1.65f), Cheeks = V(1.35f, 1.65f), Forehead = V(.85f, 1.25f), Chin = V(1f, 1.4f),
                    Torso = V(.8f, 1.2f), Arms = V(1f, 1.4f), Legs = V(.8f, 1.2f), Hands = V(.6f, 1f)
                };
            }
            static Vector2 V(float a, float b) => new Vector2(a, b);
        }

        // How a skin and hair colour (sRGB, as stored in recipes) read for freckles.
        internal struct Colouring
        {
            public bool RedHair;
            // 0 dark .. 1 very light skin; .5 when unknown.
            public float SkinLightness;

            public static Colouring Of(Color? skin, Color? hair)
            {
                var c = new Colouring { SkinLightness = .5f };
                if (skin.HasValue)
                {
                    var s = skin.Value;
                    float luma = .299f * s.r + .587f * s.g + .114f * s.b;
                    c.SkinLightness = Mathf.InverseLerp(.35f, .85f, luma);
                }
                if (hair.HasValue)
                {
                    var hc = hair.Value;
                    Color.RGBToHSV(hc, out float h, out float sat, out float v);
                    // Copper, auburn and ginger: a red to orange hue, strongly coloured, red well above green (brown
                    // hair has the same hue but red and green closer together), not near black.
                    c.RedHair = (h < 30f / 360f || h > 345f / 360f) && sat > .55f && hc.r > .3f && hc.r > 1.75f * hc.g;
                }
                return c;
            }

            // A recipe's skin colour and hair colour (the head's colour, which the eyebrows follow).
            public static Colouring Of(RecipeDto recipe)
            {
                Color? skin = null, hair = null;
                var s = recipe?.SkinColor?.Colors?.Find(item => item.Type == ColorCategory.Skin)?.Color;
                if (s != null) skin = new Color(s.R, s.G, s.B);
                var head = recipe?.Slots?.Find(item => item.Slot == Slots.Head);
                var h = head?.CategoryWideColor?.Presets?.Count > 0 && head.CategoryWideColor.Presets[0].Colors?.Count > 0 ? head.CategoryWideColor.Presets[0].Colors[0].Color : null;
                if (h != null) hair = new Color(h.R, h.G, h.B);
                return Of(skin, hair);
            }
        }

        // The chance of freckles for this colouring, from the chance set for everyone: red hair about twice as likely,
        // light skin a little more, dark skin less. 0 stays 0 and 1 stays 1.
        internal static float ChanceFor(float chance, Colouring colouring)
        {
            chance = Mathf.Clamp01(chance);
            if (chance <= 0f || chance >= 1f) return chance;
            float k = colouring.RedHair ? 2.2f : 1f;
            k *= Mathf.Lerp(.55f, 1.3f, colouring.SkinLightness);
            return 1f - Mathf.Pow(1f - chance, k);
        }

        internal static Look Pick(float roll, Colouring colouring)
        {
            // Weights: dusting, saddle, cheeks, sprinkle, heavy.
            float[] w = colouring.RedHair ? new[] { .14f, .26f, .24f, .12f, .24f }
                : colouring.SkinLightness < .35f ? new[] { .42f, .34f, .12f, .1f, .02f }
                : colouring.SkinLightness > .7f ? new[] { .24f, .3f, .2f, .14f, .12f }
                : new[] { .32f, .32f, .16f, .12f, .08f };
            float total = 0f; foreach (var x in w) total += x;
            float t = roll * total;
            for (int i = 0; i < w.Length; i++) { if (t < w[i]) return (Look)i; t -= w[i]; }
            return Look.Saddle;
        }

        // Ginger to warm on red hair, warm to light brown on light skin, warm to dark brown on darker skin. (Light skin
        // started at .28 to .52 before round 8: too pale to read on very light skin.)
        internal static float Tone(float roll, Colouring colouring)
        {
            Vector2 range = colouring.RedHair ? new Vector2(.12f, .38f)
                : new Vector2(Mathf.Lerp(.62f, .34f, colouring.SkinLightness), Mathf.Lerp(.85f, .58f, colouring.SkinLightness));
            return Mathf.Lerp(range.x, range.y, roll);
        }

        // The tone a look would pick for this colouring, in the middle of its range: a skin colour change moves the
        // stored tone by the difference between this for the new and the old colouring (RecipeManager).
        internal static float SuggestedTone(Colouring colouring) => Tone(.5f, colouring);

        // These details with a freckle look rolled in: every freckle value comes from the look (amount, spread, clusters,
        // Start point, zones, body areas, size, tone and a new pattern); age and the rest stay. The look is drawn
        // generated (Freckle source Both, no painting) and switched on. value(key) is a random number 0..1 per key.
        // keepAmount, keepSize: a value the creator keeps (a padlock, CreatorLocks); the grain then follows it, so the other
        // of the two still fits it (a kept large size gets fewer freckles, a kept high amount smaller ones). The caller
        // puts the kept value back.
        internal static SkinDetailSettings Roll(SkinDetailSettings details, Func<string, float> value, Colouring colouring, out Look look, Look? only = null,
            float? keepAmount = null, float? keepSize = null)
        {
            look = only ?? Pick(value("look"), colouring);
            var r = Of(look);
            var d = details.Normalized();
            d.FreckleMode = FreckleMode.Procedural;
            d.HasUpperBounds = false;
            d.UpperBounds = default;
            // Grain: 0 fine (small, many), 1 coarse (large, fewer); the amount leans against it but keeps its own roll.
            float grain = value("grain");
            if (keepSize.HasValue) grain = Mathf.Pow(Mathf.InverseLerp(r.Size.x, r.Size.y, keepSize.Value), 1f / SizeLean);
            else if (keepAmount.HasValue) grain = Mathf.Lerp(grain, 1f - Mathf.InverseLerp(r.Amount.x, r.Amount.y, keepAmount.Value), .6f);
            d.Freckles = Mathf.Lerp(r.Amount.x, r.Amount.y, Mathf.Lerp(value("amount"), 1f - grain, .6f));
            d.FreckleSpread = Get(r.Spread, "spread");
            d.FreckleClusters = Get(r.Clusters, "clusters");
            d.FreckleStart = Get(r.Start, "start");
            // Leaning small (a power of the grain), so most rolls stay fine to medium and about one in four or five gets
            // the look's large freckles, at the top of its range.
            d.Size = Mathf.Lerp(r.Size.x, r.Size.y, Mathf.Pow(Mathf.Clamp01(grain + (value("size") - .5f) * .2f), SizeLean));
            d.Tone = Tone(value("tone"), colouring);
            d.FreckleZones = new Vector4(Get(r.Nose, "nose"), Get(r.Cheeks, "cheeks"), Get(r.Forehead, "forehead"), Get(r.Chin, "chin"));
            d.HasFreckleZones = true;
            d.FreckleRegions = new Vector4(1f, Get(r.Torso, "torso"), Get(r.Arms, "arms"), Get(r.Hands, "hands"));
            d.HasFreckleRegions = true;
            d.FreckleLegs = Get(r.Legs, "legs");
            d.Seed = Mathf.FloorToInt(value("pattern") * 1e7f) + 1;
            d.FrecklePaint = null;
            d.FreckleSource = FreckleSource.Both;
            d.FrecklesOff = false;
            return d.Normalized();

            float Get(Vector2 range, string key) => Mathf.Lerp(range.x, range.y, value(key));
        }
    }
}
