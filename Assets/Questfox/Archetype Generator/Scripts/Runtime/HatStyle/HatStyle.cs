using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace QFS
{
    /// <summary>
    /// How a worn hat sits on the head: tipped forward or back, tipped to a side, turned, raised or sunk, and sized.
    /// All zero (default) is the hat as it was made, so characters saved before this existed look the same.
    /// Directions are the wearer's own: her right, her front.
    /// <para>Each value is held to the worn hat's limits when the character is built, by kind of hat
    /// (TiltForward forward / back in degrees, TiltSide either way, Turn either way, Raise up / down in cm, Size up / down
    /// in percent, Width either way in percent):
    /// cap 19.2 / 16, 11.2, any turn, 1.0 / 1.28, 8 / 5, 5;
    /// beanie 11.2 / 18, 12.8, 25, 2.4 / 1.28, 8 / 5, 6;
    /// bucket hat 16 / 15, 14.4, 30, 1.0 / 1.6, 8 / 6, 5;
    /// beret 11.2 / 14, 25.6, 40, 0.8 / 1.28, 8 / 6, 8;
    /// brimmed hat (fedora, panama) 19.2 / 17, 17.6, 30, 1.0 / 1.6, 8 / 6, 5;
    /// wide-brimmed straw hat 14.4 / 18, 12.8, 30, 1.0 / 1.28, 6 / 6, 5;
    /// headphones 35.2 / 26, 8, 8, 0.5 / 0.48, 3 / 3, 3;
    /// any other hat 14.4 / 12, 12.8, 25, 0.8 / 1.28, 6 / 5, 5.
    /// A hat you add is matched by its id (cap, beanie, beret, bucket, fedora, panama...), else "any other hat".
    /// Random styles stay further in: forward tilt and sinking up to the limits above divided by 1.6, side tilt up to
    /// 1.5 / 1.6 of the limit above (a hat cocked to one side).
    /// A recipe's JSON keeps 0.1 degree, 0.01 cm and 0.1 percent.</para>
    /// </summary>
    [Serializable]
    public struct HatStyle : IEquatable<HatStyle>
    {
        /// <summary>Degrees. + pulls the front down over the eyes, - pushes the hat back.</summary>
        [Tooltip("Tilt in degrees. \n+: pulls the front down over the eyes. -: pushes the hat back.")]
        public float TiltForward;
        /// <summary>Degrees. + tips the hat down on the wearer's right side, - on the left.</summary>
        [Tooltip("Side tilt in degrees. \n+: tips down on the wearer's right. -: on the left.")]
        public float TiltSide;
        /// <summary>Degrees. + turns the front to the wearer's right. 180 is a cap worn backwards (only caps turn that far). Kept in (-180, 180].</summary>
        [Tooltip("Turn in degrees. \n+: front to the wearer's right. 180: cap worn backwards.")]
        public float Turn;
        /// <summary>Centimetres. + sits higher on the head, - deeper.</summary>
        [Tooltip("Height in cm. \n+: sits higher on the head. -: deeper.")]
        public float Raise;
        /// <summary>Percent. + a bigger hat, - a smaller one. The hat settles a little deeper as it grows.</summary>
        [Tooltip("Size in percent. \n+: bigger hat. -: smaller. Bigger hats settle a little deeper.")]
        public float Size;
        /// <summary>Percent. + wider side to side, - narrower.</summary>
        [Tooltip("Width in percent. \n+: wider. -: narrower.")]
        public float Width;

        /// <summary>A hat style: degrees, degrees, degrees, centimetres, percent, percent (see the fields).</summary>
        public HatStyle(float tiltForward, float tiltSide, float turn, float raise, float size, float width)
        {
            TiltForward = tiltForward; TiltSide = tiltSide; Turn = turn; Raise = raise; Size = size; Width = width;
        }

        /// <summary>True when every value is 0: the hat as it was made.</summary>
        public bool IsDefault => TiltForward == 0f && TiltSide == 0f && Turn == 0f && Raise == 0f && Size == 0f && Width == 0f;

        internal bool IsFinite => Finite(TiltForward) && Finite(TiltSide) && Finite(Turn) && Finite(Raise) && Finite(Size) && Finite(Width);
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        // Values are kept to what a person could set by hand (0.1 degree, 0.01 cm, 0.1 percent), so a style read back
        // from JSON builds the same geometry key as the one that was saved.
        internal HatStyle Rounded() => new HatStyle(Round(TiltForward, 10f), Round(TiltSide, 10f), Round(WrapTurn(Turn), 10f), Round(Raise, 100f), Round(Size, 10f), Round(Width, 10f));
        private static float Round(float value, float steps) { float r = Mathf.Round(value * steps) / steps; return r == 0f ? 0f : r; }

        // -180 and 180 are the same turn; the stored value is always in (-180, 180].
        internal static float WrapTurn(float degrees)
        {
            degrees %= 360f;
            if (degrees > 180f) degrees -= 360f;
            if (degrees <= -180f) degrees += 360f;
            return degrees;
        }

        public bool Equals(HatStyle other) => TiltForward == other.TiltForward && TiltSide == other.TiltSide && Turn == other.Turn
            && Raise == other.Raise && Size == other.Size && Width == other.Width;
        public override bool Equals(object obj) => obj is HatStyle other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(TiltForward, TiltSide, Turn, Raise, Size, Width);
        public static bool operator ==(HatStyle left, HatStyle right) => left.Equals(right);
        public static bool operator !=(HatStyle left, HatStyle right) => !left.Equals(right);

        public override string ToString() => string.Format(CultureInfo.InvariantCulture,
            "tilt {0:0.#}°, side {1:0.#}°, turn {2:0.#}°, raise {3:0.##} cm, size {4:0.#}%, width {5:0.#}%", TiltForward, TiltSide, Turn, Raise, Size, Width);
    }

    /// <summary>
    /// How characters rolled from an archetype get their hat style. Set on a spawner, spawn request or the Paint Tool,
    /// it rules the built-in base archetype's characters, and Off keeps every hat as made; an archetype of your own
    /// rolls by its own choice (Pure Random or Personalities; without one, the calm ways).
    /// </summary>
    public enum HatStyleMode
    {
        [Tooltip("Spawner, spawn request or Paint Tool: Personalities. \nArchetype without its own choice: calm hat wear, mostly Neat.")]
        // Shown by that name in the Inspector (the Spawner and the Paint Tool, where it acts as Personalities), so it reads
        // as the creator and the manual say. Display only: the stored value stays Default (0).
        [InspectorName("Personalities (default)")]
        Default = 0,
        [Tooltip("Every hat sits normally, whatever the archetype says.")]
        Off = 1,
        [Tooltip("Complete random hat wear. Might look funny.\nOr not.")]
        PureRandom = 2,
        [Tooltip("Pick between the pre-existing hat wear styles.")]
        Personalities = 3
    }

    // One personality an archetype allows, with its weight (the same as item weights: relative to the others).
    [Serializable]
    internal sealed class HatPersonalityChoice
    {
        public string Id;
        public float Weight = 1f;
        public HatPersonalityChoice Copy() => new HatPersonalityChoice { Id = Id, Weight = Weight };
    }

    // A recipe's hat style. A character uses Style (and remembers which Personality it was rolled from, for the UI).
    // An archetype uses Mode and Personalities to decide how its characters roll one.
    [Serializable]
    internal sealed class HatStyleSettings
    {
        public HatStyle Style;
        public string Personality = "";
        public HatStyleMode Mode;
        // Empty: every personality, at its own weight.
        public List<HatPersonalityChoice> Personalities = new List<HatPersonalityChoice>();

        public bool IsDefault => Style.IsDefault && string.IsNullOrEmpty(Personality) && Mode == HatStyleMode.Default && (Personalities == null || Personalities.Count == 0);

        public HatStyleSettings Copy() => new HatStyleSettings
        {
            Style = Style, Personality = Personality ?? "", Mode = Mode,
            Personalities = Personalities == null ? new List<HatPersonalityChoice>() : Personalities.ConvertAll(choice => choice.Copy())
        };

        internal HatStyleDto ToDto()
        {
            if (IsDefault) return null;
            var rounded = Style.Rounded();
            return new HatStyleDto
            {
                TiltForward = rounded.TiltForward, TiltSide = rounded.TiltSide, Turn = rounded.Turn, Raise = rounded.Raise, Size = rounded.Size, Width = rounded.Width,
                Personality = string.IsNullOrEmpty(Personality) ? null : Personality,
                Mode = Mode == HatStyleMode.Default ? (HatStyleMode?)null : Mode,
                Personalities = Personalities == null || Personalities.Count == 0 ? null : Personalities.ConvertAll(choice => new HatPersonalityChoiceDto { Id = choice.Id, Weight = choice.Weight })
            };
        }

        internal static HatStyleSettings FromDto(HatStyleDto dto)
        {
            var settings = new HatStyleSettings();
            if (dto == null) return settings;
            settings.Style = dto.Values;
            // A personality taken out since the file was saved loads as the nearest one that is left (HatPersonalities.Resolve).
            settings.Personality = HatPersonalities.Resolve(dto.Personality) ?? "";
            settings.Mode = dto.Mode ?? HatStyleMode.Default;
            if (dto.Personalities != null)
                foreach (var choice in dto.Personalities)
                    if (choice != null && !string.IsNullOrEmpty(choice.Id)) settings.Personalities.Add(new HatPersonalityChoice { Id = choice.Id, Weight = choice.Weight });
            settings.Personalities = HatPersonalities.Resolved(settings.Personalities);
            return settings;
        }
    }

    // In the recipe JSON as "HatStyle"; left out entirely when everything is at its default, so older files and
    // characters without a style read and write exactly as before.
    [Serializable]
    internal class HatStyleDto
    {
        public float TiltForward;
        public float TiltSide;
        public float Turn;
        public float Raise;
        public float Size;
        public float Width;
        public string Personality;
        // Archetypes only; left out of a character's file.
        public HatStyleMode? Mode;
        public List<HatPersonalityChoiceDto> Personalities;

        public HatStyle Values => new HatStyle(TiltForward, TiltSide, Turn, Raise, Size, Width);

        public HatStyleDto Copy() => new HatStyleDto
        {
            TiltForward = TiltForward, TiltSide = TiltSide, Turn = Turn, Raise = Raise, Size = Size, Width = Width, Personality = Personality, Mode = Mode,
            Personalities = Personalities?.ConvertAll(choice => new HatPersonalityChoiceDto { Id = choice.Id, Weight = choice.Weight })
        };
    }

    [Serializable]
    internal class HatPersonalityChoiceDto
    {
        public string Id;
        public float Weight = 1f;
    }
}
