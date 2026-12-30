using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    // A way of wearing a hat that says something about the wearer. Ranges are fractions of each hat's own limits
    // (HatProfile), so one personality suits a beanie and a fedora alike: -1 is as far back / down / small as that hat
    // goes, 1 as far forward / up / big. Side is "towards the side it leans" when EitherSide is set.
    internal sealed class HatPersonality
    {
        public readonly string Id;
        public readonly string Name;
        public readonly string Look;
        public readonly float Weight;
        public readonly HatKind Suits;
        public Vector2 Tilt, Side, Turn, Raise, Size, Width;
        // The lean goes left or right at random (cocked, artsy); the turn then swings towards the same side.
        public bool EitherSide;
        public bool TurnFollowsSide;
        // Turn may go either way (backwards, sideways).
        public bool EitherTurn;
        // Values cluster in the middle of the range (two draws averaged) instead of spreading evenly.
        public bool Soft = true;

        public HatPersonality(string id, string name, string look, float weight, HatKind suits = HatKind.All)
        {
            Id = id; Name = name; Look = look; Weight = weight; Suits = suits;
        }
    }

    internal static class HatPersonalities
    {
        public const string RandomId = "random";

        // Ordered as the creator shows them: from the most buttoned-up to the most playful. Seven ways that each read at
        // a glance (2026-11-23): straight, pushed back, pulled low, cocked over one side, slouched back to one side, and
        // for caps backwards and sideways. Each range is kept narrow enough that every roll still reads as that way.
        // A side lean may go past the rolled side limit (up to 1.5 of it, still inside the hand reach of 1.6): at the old
        // limit a cocked hat was too subtle to see.
        public static readonly IReadOnlyList<HatPersonality> All = new List<HatPersonality>
        {
            new HatPersonality("neat", "Neat", "Regular hat wear.", 34f)
                { Tilt = V(-.06f, .06f), Side = V(-.06f, .06f), Turn = V(-.04f, .04f), Raise = V(-.08f, .08f), Size = V(-.1f, .1f) },
            new HatPersonality("laid_back", "Laid-back", "Taking it easy.", 18f)
                { Tilt = V(-.95f, -.65f), Side = V(-.12f, .12f), Turn = V(-.1f, .1f), Raise = V(.15f, .45f), Size = V(0f, .15f) },
            new HatPersonality("low_key", "Low-key", "Would rather not be noticed.", 14f)
                { Tilt = V(.7f, 1f), Side = V(-.1f, .1f), Turn = V(-.08f, .08f), Raise = V(-1f, -.65f), Size = V(0f, .2f) },
            new HatPersonality("cocky", "Cocky", "Knows it looks good.", 14f, HatKind.All & ~HatKind.Headphones)
                { Tilt = V(.1f, .3f), Side = V(1.2f, 1.5f), Turn = V(.15f, .35f), Raise = V(-.25f, 0f), Size = V(-.05f, .1f), EitherSide = true, TurnFollowsSide = true },
            new HatPersonality("artsy", "Artsy", "Thinking about something else.", 10f, HatKind.Hats & ~HatKind.WideBrim)
                { Tilt = V(-.6f, -.4f), Side = V(1.1f, 1.4f), Turn = V(.35f, .65f), Raise = V(0f, .25f), Width = V(0f, .4f), EitherSide = true, TurnFollowsSide = true },
            new HatPersonality("backwards", "Backwards", "Cap turned round. Cool times!", 7f, HatKind.Cap)
                { Tilt = V(-.25f, .1f), Side = V(-.12f, .12f), Turn = V(.95f, 1f), Raise = V(0f, .3f), EitherTurn = true },
            new HatPersonality("sideways", "Sideways", "Also another way to put it.", 3f, HatKind.Cap)
                { Tilt = V(-.2f, .05f), Side = V(-.15f, .15f), Turn = V(.42f, .55f), Raise = V(-.05f, .2f), EitherTurn = true },
        };

        static Vector2 V(float min, float max) => new Vector2(min, max);

        // Personalities taken out on 2026-11-23 (too close to another, or too subtle to read), and the one each now
        // loads as: a saved character or archetype that names one keeps working. An archetype's weights for a removed
        // one are added to its replacement's.
        static readonly Dictionary<string, string> Replaced = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "stern", "low_key" },        // the same direction as Low-key (down, deeper), half as far
            { "hand_me_down", "low_key" }, // deep and slipping forward
            { "eager", "laid_back" },      // the same direction as Laid-back (back, higher), half as far
            { "perched", "laid_back" },    // up on the head, a little back
            { "scruffy", "neat" },         // a bit of everything around straight: at its middle, Neat
        };

        // The personality an id stands for today: itself, or the one a removed personality loads as.
        public static string Resolve(string id) => id != null && Replaced.TryGetValue(id, out var now) ? now : id;

        // An archetype's list with removed personalities folded into their replacements (weights added), in the order
        // they first appear. Null and empty stay as they are.
        internal static List<HatPersonalityChoice> Resolved(List<HatPersonalityChoice> list)
        {
            if (list == null || !list.Exists(choice => choice != null && Replaced.ContainsKey(choice.Id ?? ""))) return list;
            var result = new List<HatPersonalityChoice>();
            foreach (var choice in list)
            {
                if (choice == null) continue;
                string id = Resolve(choice.Id);
                var existing = result.Find(item => item.Id == id);
                if (existing != null) existing.Weight += Mathf.Max(0f, choice.Weight);
                else result.Add(new HatPersonalityChoice { Id = id, Weight = choice.Weight });
            }
            return result;
        }

        // What an archetype rolls when it carries no hat rule of its own (never set, or saved as Spawner/Default or Off
        // before the archetype panel offered only Random and Personalities): the calm ways only, mostly Neat, now and
        // then pushed back or pulled low. Read at roll time; saved files are not rewritten.
        public static readonly IReadOnlyList<HatPersonalityChoice> Mild = new List<HatPersonalityChoice>
        {
            new HatPersonalityChoice { Id = "neat", Weight = 70f },
            new HatPersonalityChoice { Id = "laid_back", Weight = 15f },
            new HatPersonalityChoice { Id = "low_key", Weight = 15f },
        };

        public static List<HatPersonalityChoice> MildCopy()
        {
            var list = new List<HatPersonalityChoice>();
            foreach (var choice in Mild) list.Add(choice.Copy());
            return list;
        }

        // The rule an archetype's characters actually roll with: Pure Random, or Personalities with a weight list (empty:
        // every personality at its own weight). Random and Personalities are kept as set; an empty or Off rule gives the
        // mild mix; a Spawner/Default rule with weights set by hand keeps those weights as Personalities.
        internal static (HatStyleMode Mode, List<HatPersonalityChoice> Personalities) ArchetypeRule(HatStyleSettings rules)
        {
            var mode = rules?.Mode ?? HatStyleMode.Default;
            var list = rules?.Personalities;
            bool listed = list != null && list.Count > 0;
            if (mode == HatStyleMode.PureRandom) return (HatStyleMode.PureRandom, listed ? list : new List<HatPersonalityChoice>());
            if (mode == HatStyleMode.Personalities || (mode == HatStyleMode.Default && listed))
                return (HatStyleMode.Personalities, listed ? list : new List<HatPersonalityChoice>());
            return (HatStyleMode.Personalities, MildCopy());
        }

        static Dictionary<string, HatPersonality> _byId;
        public static HatPersonality Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (_byId == null)
            {
                _byId = new Dictionary<string, HatPersonality>(StringComparer.Ordinal);
                foreach (var personality in All) _byId.Add(personality.Id, personality);
            }
            return _byId.TryGetValue(Resolve(id), out var found) ? found : null;
        }

        public static string NameOf(string id) => id == RandomId ? "Random" : Find(id)?.Name ?? "";

        // Every decision is keyed under "hatstyle/", so it is its own stream: no other roll of a seeded character moves.
        public static HatStyle Roll(HatPersonality personality, HatProfile profile, RecipeRandom random)
        {
            float Draw(string key, Vector2 range)
            {
                if (range.x == range.y) return range.x;
                float t = personality.Soft ? (random.Value("hatstyle/" + key + "/a") + random.Value("hatstyle/" + key + "/b")) * .5f : random.Value("hatstyle/" + key);
                return Mathf.Lerp(range.x, range.y, t);
            }
            float side = Draw("side", personality.Side);
            float turn = Draw("turn", personality.Turn);
            float sideSign = random.Value("hatstyle/side/sign") < .5f ? -1f : 1f;
            if (personality.EitherSide) side *= sideSign;
            if (personality.TurnFollowsSide) turn = Mathf.Abs(turn) * (personality.EitherSide ? sideSign : Mathf.Sign(side == 0f ? 1f : side));
            else if (personality.EitherTurn && random.Value("hatstyle/turn/sign") < .5f) turn = -turn;
            var style = new HatStyle(
                profile.TiltFrom(Draw("tilt", personality.Tilt)),
                side * profile.TiltSide,
                // Only a cap is ever turned at random (a buyer still turns other hats by hand). A cap may face any way,
                // but only Backwards and Sideways mean to: the others turn it a little. The turn draws stay, so no
                // other value of a seed moves.
                profile.TurnsFully ? turn * (personality.EitherTurn ? profile.Turn : profile.CasualTurn) : 0f,
                profile.RaiseFrom(Draw("raise", personality.Raise)),
                profile.SizeFrom(Draw("size", personality.Size)),
                Draw("width", personality.Width) * profile.Width);
            return profile.Clamp(style).Rounded();
        }

        // Pure random: anything inside the hat's limits, kept off the very edges (three quarters of each), and a cap may
        // face any way.
        public static HatStyle RollAny(HatProfile profile, RecipeRandom random)
        {
            float Any(string key) => random.Range("hatstyle/any/" + key, -.75f, .75f);
            var style = new HatStyle(
                profile.TiltFrom(Any("tilt")),
                Any("side") * profile.TiltSide,
                profile.TurnsFully ? random.Range("hatstyle/any/turn", -180f, 180f) : 0f, // only a cap turns at random
                profile.RaiseFrom(Any("raise")),
                profile.SizeFrom(Any("size")),
                Any("width") * profile.Width);
            return profile.Clamp(style).Rounded();
        }

        // The personalities a character may roll: the archetype's list (its weights), or every personality at its own
        // weight; only those that suit the worn hat. With no hat worn yet, the ones for any hat.
        public static List<(HatPersonality Personality, float Weight)> Candidates(HatStyleSettings archetype, HatKind hat)
        {
            var result = new List<(HatPersonality, float)>();
            bool listed = archetype?.Personalities != null && archetype.Personalities.Count > 0;
            foreach (var personality in All)
            {
                if ((personality.Suits & hat) == 0) continue;
                float weight = personality.Weight;
                if (listed)
                {
                    // A removed personality's weight goes to the one it loads as (Resolve).
                    weight = 0f;
                    foreach (var choice in archetype.Personalities)
                        if (choice != null && Resolve(choice.Id) == personality.Id) weight += Mathf.Max(0f, choice.Weight);
                    if (weight <= 0f) continue;
                }
                result.Add((personality, weight));
            }
            // An archetype that only allows cap looks still gives its other hats a style.
            if (result.Count == 0) result.Add((Find("neat"), 1f));
            return result;
        }
    }
}
