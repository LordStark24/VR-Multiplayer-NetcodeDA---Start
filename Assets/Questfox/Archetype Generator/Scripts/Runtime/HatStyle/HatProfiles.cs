using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [Flags]
    internal enum HatKind
    {
        None = 0,
        Cap = 1,
        Beanie = 2,
        Bucket = 4,
        Beret = 8,
        Headphones = 16,
        Brimmed = 32,
        WideBrim = 64,
        Other = 128,
        All = Cap | Beanie | Bucket | Beret | Headphones | Brimmed | WideBrim | Other,
        Hats = All & ~Headphones
    }

    // How far each hat may go: past these a hat leaves the head, swallows the face or shows its own inside. Set per kind
    // of hat from how the stock hats look (Hat Style Lab sheets, 2026-11-17); personalities are written as fractions of
    // these, so the same "laid-back" pushes a beanie and a fedora back by what suits each.
    internal readonly struct HatProfile
    {
        public readonly HatKind Kind;
        public readonly float TiltForward, TiltBack, TiltSide, Turn, RaiseUp, RaiseDown, SizeUp, SizeDown, Width;
        // By hand a hat may go further than a rolled one in three ways: tipped down over the eyes, tipped to the side and
        // pulled down deep (the hat over one eye, the oblique look). Rolls (personalities, pure random) stay inside the
        // limits above; what a hand-set style may reach is these three times Reach.
        public const float HandReach = 1.6f;
        public readonly float Reach;
        // Added to the skull's middle: headphones turn about the ears, not the crown.
        public readonly Vector3 PivotOffset;

        public HatProfile(HatKind kind, float tiltForward, float tiltBack, float tiltSide, float turn, float raiseUp, float raiseDown,
            float sizeUp, float sizeDown, float width, Vector3 pivotOffset = default, float reach = HandReach)
        {
            Kind = kind; TiltForward = tiltForward; TiltBack = tiltBack; TiltSide = tiltSide; Turn = turn; RaiseUp = raiseUp; RaiseDown = raiseDown;
            SizeUp = sizeUp; SizeDown = sizeDown; Width = width; PivotOffset = pivotOffset; Reach = reach;
        }

        // The limits the creator's hat style control works in: the hand reach applied, nothing further to add.
        public HatProfile Hand() => new HatProfile(Kind, TiltForward * Reach, TiltBack, TiltSide * Reach, Turn, RaiseUp, RaiseDown * Reach,
            SizeUp, SizeDown, Width, PivotOffset, 1f);

        // Only a cap reads as a different look all the way round (worn backwards); a round hat stops turning once its
        // details (band, bow, seam) have swung far enough to look deliberate.
        public bool TurnsFully => Turn >= 179.9f;
        // How far a hat turns when it isn't meant to face another way (a cap's full turn is for wearing it backwards).
        public float CasualTurn => TurnsFully ? 30f : Turn;
        // (HatFit): whether a styled hat of this kind is re-seated on the head. Headphones are not.
        public bool Fits => Kind != HatKind.Headphones;

        public HatStyle Clamp(HatStyle style) => new HatStyle(
            Mathf.Clamp(style.TiltForward, -TiltBack, TiltForward * Reach),
            Mathf.Clamp(style.TiltSide, -TiltSide * Reach, TiltSide * Reach),
            TurnsFully ? HatStyle.WrapTurn(style.Turn) : Mathf.Clamp(HatStyle.WrapTurn(style.Turn), -Turn, Turn),
            Mathf.Clamp(style.Raise, -RaiseDown * Reach, RaiseUp),
            Mathf.Clamp(style.Size, -SizeDown, SizeUp),
            Mathf.Clamp(style.Width, -Width, Width));

        // A different hat keeps the way it was worn: each value moves to the same share of this hat's limits. The old
        // style is first held to the old hat's limits, so a turn saved on a hat that may no longer turn carries as 0.
        public HatStyle CarryFrom(HatProfile from, HatStyle style)
        {
            var s = from.Clamp(style);
            float Ratio(float value, float fromLimit, float toLimit) => fromLimit > 0f ? value / fromLimit * toLimit : value;
            return Clamp(new HatStyle(
                TiltFrom(from.TiltFraction(s.TiltForward)),
                Ratio(s.TiltSide, from.TiltSide, TiltSide),
                from.TurnsFully || TurnsFully ? s.Turn : Ratio(s.Turn, from.Turn, Turn),
                RaiseFrom(from.RaiseFraction(s.Raise)),
                SizeFrom(from.SizeFraction(s.Size)),
                Ratio(s.Width, from.Width, Width))).Rounded();
        }

        // A fraction of the limit on each side (-1 = all the way back/down/smaller, 1 = all the way forward/up/bigger).
        public float TiltFrom(float fraction) => fraction >= 0f ? fraction * TiltForward : fraction * TiltBack;
        public float RaiseFrom(float fraction) => fraction >= 0f ? fraction * RaiseUp : fraction * RaiseDown;
        public float SizeFrom(float fraction) => fraction >= 0f ? fraction * SizeUp : fraction * SizeDown;
        public float TiltFraction(float degrees) => degrees >= 0f ? (TiltForward > 0f ? degrees / TiltForward : 0f) : (TiltBack > 0f ? degrees / TiltBack : 0f);
        public float RaiseFraction(float cm) => cm >= 0f ? (RaiseUp > 0f ? cm / RaiseUp : 0f) : (RaiseDown > 0f ? cm / RaiseDown : 0f);
        public float SizeFraction(float percent) => percent >= 0f ? (SizeUp > 0f ? percent / SizeUp : 0f) : (SizeDown > 0f ? percent / SizeDown : 0f);
    }

    internal static class HatProfiles
    {
        //                                             kind               fwd   back  side  turn   up    down  size+ size- width
        public static readonly HatProfile Cap        = new HatProfile(HatKind.Cap,        12f, 16f,  7f, 180f, 1.0f, 0.8f, 8f, 5f, 5f);
        public static readonly HatProfile Beanie     = new HatProfile(HatKind.Beanie,      7f, 18f,  8f,  25f, 2.4f, 0.8f, 8f, 5f, 6f);
        public static readonly HatProfile Bucket     = new HatProfile(HatKind.Bucket,     10f, 15f,  9f,  30f, 1.0f, 1.0f, 8f, 6f, 5f);
        public static readonly HatProfile Beret      = new HatProfile(HatKind.Beret,       7f, 14f, 16f,  40f, 0.8f, 0.8f, 8f, 6f, 8f);
        public static readonly HatProfile Headphones = new HatProfile(HatKind.Headphones, 22f, 26f,  5f,   8f, 0.5f, 0.3f, 3f, 3f, 3f, new Vector3(0f, -0.03f, -0.018f));
        public static readonly HatProfile Brimmed    = new HatProfile(HatKind.Brimmed,    12f, 17f, 11f,  30f, 1.0f, 1.0f, 8f, 6f, 5f);
        // The women's fedora and the Panama: as Brimmed, but they always face front (turn 0), and they get only a little
        // smaller (3 %), narrower (3) or pulled down (0.75 cm, 1.2 cm by hand). A turn hardly reads on these round hats,
        // and with their loose band, turned and tight styles were where the crown came through.
        public static readonly HatProfile FrontBrimmed = new HatProfile(HatKind.Brimmed,    12f, 17f, 11f,   0f, 1.0f, 0.75f, 8f, 3f, 3f);
        // The men's Straw Hat: as Brimmed, but it always faces front (turn 0) and gets only a little wider or narrower (3).
        // Turned, smaller and narrower, the hair came through its band.
        public static readonly HatProfile FrontStraw = new HatProfile(HatKind.Brimmed,      12f, 17f, 11f,   0f, 1.0f, 1.0f, 8f, 6f, 3f);
        public static readonly HatProfile WideBrim   = new HatProfile(HatKind.WideBrim,    9f, 18f,  8f,  30f, 1.0f, 0.8f, 6f, 6f, 5f);
        public static readonly HatProfile Other      = new HatProfile(HatKind.Other,       9f, 12f,  8f,  25f, 0.8f, 0.8f, 6f, 5f, 5f);

        // The stock hats. A hat a buyer adds is matched by its id or name (cap, beanie, beret...), else Other.
        static readonly Dictionary<string, HatProfile> ById = new Dictionary<string, HatProfile>(StringComparer.Ordinal)
        {
            { "baseball_cap", Cap }, { "baseball", Cap },
            { "beanie_hat", Beanie }, { "beanie", Beanie },
            { "bucket_hat", Bucket }, { "bucket", Bucket },
            { "french_hat", Beret }, { "french", Beret },
            { "headphones", Headphones }, { "male_hat_headphones", Headphones },
            { "hat_normal_straw", FrontBrimmed }, { "male_panama_hat", FrontBrimmed },
            { "hat_normal_straw_2", Brimmed }, { "male_hat_straw", FrontStraw },
            { "straw_hat", WideBrim }, { "straw", WideBrim },
        };

        public static HatProfile For(string hatDefinitionId)
        {
            if (string.IsNullOrEmpty(hatDefinitionId)) return Other;
            if (ById.TryGetValue(hatDefinitionId, out var profile)) return profile;
            string id = hatDefinitionId.ToLowerInvariant();
            if (id.Contains("headphone") || id.Contains("earmuff")) return Headphones;
            if (id.Contains("cap")) return Cap;
            if (id.Contains("beanie") || id.Contains("knit") || id.Contains("tuque")) return Beanie;
            if (id.Contains("beret") || id.Contains("french")) return Beret;
            if (id.Contains("bucket")) return Bucket;
            if (id.Contains("sombrero") || id.Contains("sun")) return WideBrim;
            if (id.Contains("fedora") || id.Contains("panama") || id.Contains("trilby") || id.Contains("bowler") || id.Contains("cowboy")) return Brimmed;
            return Other;
        }

        public static HatStyle Clamp(string hatDefinitionId, HatStyle style) => For(hatDefinitionId).Clamp(style);

        // Hair versions a hat borrows from another hat: worn as made, such a version is not taken as fitted to this hat,
        // so its hair gives way to the hat as it does once the hat is moved. Greek Long under the French Hat wears the
        // women's Baseball Cap's version, whose ponytail sits high to clear the cap's strap and so cut into the beret.
        static readonly HashSet<(string Hat, string Hair)> Borrowed = new HashSet<(string Hat, string Hair)>
        {
            ("french_hat", "greek_long_hat_adapt"),
        };

        public static bool BorrowsHair(string hatDefinitionId, string hairDefinitionId) => Borrowed.Contains((hatDefinitionId, hairDefinitionId));
    }
}
