using System;
using System.Text;

namespace QFS
{
    // Reads just a recipe JSON's top-level Id/Name/IsArchetype/BodyDefinitionId fields via plain
    // substring search — no JSON parse tree (Json.Deserialize) and no definition resolution
    // (RecipeSerializer.FromJson). Archetypes store their entire randomization option-pool in the
    // same JSON as a regular recipe and can run into the megabytes; anything that only needs to
    // list/preview a recipe (picker rows, folder scans) should use this instead of a full parse,
    // which for a big archetype file is genuinely slow (full parse tree + resolving every slot
    // option against DefinitionResolver) and was causing a large stutter just to show a thumbnail
    // and a name.
    internal readonly struct RecipeJsonHeader
    {
        // Recipes saved before CreatedDate existed (or any recipe JSON missing the field for
        // whatever reason) fall back to this fixed instant rather than "now", so re-scanning the
        // same legacy file doesn't produce a different sort position every session.
        public static readonly long DefaultCreatedDate = new DateTimeOffset(2026, 7, 20, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

        public readonly string Id;
        // Deprecated — recipes are now named after their JSON file, not this field. Still parsed
        // so legacy files with it don't error, but nothing should read it for display anymore.
        public readonly string Name;
        public readonly bool IsArchetype;
        public readonly string BodyDefinitionId;
        public readonly long CreatedDate; // Unix seconds (UTC)

        // False if this JSON doesn't look like a recipe at all (e.g. a face blend shape preset
        // living alongside recipes in the same folder) — mirrors the BodyDefinitionId presence
        // check used elsewhere (ColorPaletteLibraryJsonEditor) to distinguish recipe JSON.
        public bool IsRecipe => !string.IsNullOrEmpty(BodyDefinitionId);

        private RecipeJsonHeader(string id, string name, bool isArchetype, string bodyDefinitionId, long createdDate)
        {
            Id = id;
            Name = name;
            IsArchetype = isArchetype;
            BodyDefinitionId = bodyDefinitionId;
            CreatedDate = createdDate == 0 ? DefaultCreatedDate : createdDate;
        }

        public static RecipeJsonHeader Read(string json) => new(
            ExtractString(json, "Id"),
            ExtractString(json, "Name"),
            ExtractBool(json, "IsArchetype"),
            ExtractString(json, "BodyDefinitionId"),
            ExtractLong(json, "CreatedDate"));

        private static string ExtractString(string json, string field)
        {
            int idx = FindValueStart(json, field);
            if (idx < 0 || idx >= json.Length || json[idx] != '"') return null;
            idx++;

            var sb = new StringBuilder();
            while (idx < json.Length && json[idx] != '"')
            {
                if (json[idx] == '\\' && idx + 1 < json.Length)
                {
                    idx++;
                    sb.Append(json[idx] switch { 'n' => '\n', 'r' => '\r', 't' => '\t', var c => c });
                }
                else
                {
                    sb.Append(json[idx]);
                }
                idx++;
            }
            return sb.ToString();
        }

        private static bool ExtractBool(string json, string field)
        {
            int idx = FindValueStart(json, field);
            return idx >= 0 && idx + 4 <= json.Length && json.AsSpan(idx, 4).SequenceEqual("true");
        }

        private static long ExtractLong(string json, string field)
        {
            int idx = FindValueStart(json, field);
            if (idx < 0) return 0;

            int start = idx;
            if (idx < json.Length && (json[idx] == '-' || json[idx] == '+')) idx++;
            while (idx < json.Length && char.IsDigit(json[idx])) idx++;
            if (idx == start) return 0;

            return long.TryParse(json.AsSpan(start, idx - start), out var value) ? value : 0;
        }

        // Finds where a top-level "field": value pair's value begins (just past any whitespace
        // following the colon). Returns -1 if the field isn't present.
        private static int FindValueStart(string json, string field)
        {
            if (string.IsNullOrEmpty(json)) return -1;
            var key = "\"" + field + "\"";
            int idx = json.IndexOf(key, StringComparison.Ordinal);
            if (idx < 0) return -1;
            idx = json.IndexOf(':', idx + key.Length);
            if (idx < 0) return -1;
            idx++;
            while (idx < json.Length && char.IsWhiteSpace(json[idx])) idx++;
            return idx;
        }
    }
}
