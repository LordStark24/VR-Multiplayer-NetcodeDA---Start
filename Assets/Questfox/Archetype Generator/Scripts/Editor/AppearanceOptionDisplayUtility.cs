using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace QFS
{
    // Shared display-name/"empty option"/gender-grouping logic for ArchetypeGeneratorAppearanceOptionDrawer,
    // AppearanceOptionPickerWindow and DefinitionsBrowserWindow, so all of them render "no selection"
    // placeholders (EmptyHair, EmptyAccessoryBackpack, etc.) and the Male/Female split the same way.
    internal static class AppearanceOptionDisplayUtility
    {
        // These placeholder assets all follow the "Empty*" naming convention (EmptyHair,
        // EmptyBot, EmptyAccessoryBackpack, ...) under Models/EmptySlots — there's no
        // dedicated flag on DefinitionBaseSO to mark them, so the name prefix is the signal.
        internal static bool IsEmptyOption(DefinitionBaseSO definition)
        {
            return definition != null && definition.name.StartsWith("Empty", StringComparison.Ordinal);
        }

        internal static string GetTypeLabel(Type type)
        {
            return ObjectNames.NicifyVariableName(type.Name.Replace("DefinitionSO", string.Empty));
        }

        internal static string GetDisplayName(DefinitionBaseSO definition)
        {
            if (definition == null)
                return "None";

            if (IsEmptyOption(definition))
            {
                string category = definition is AccessoryDefinitionSO accessory && accessory.AccessoryType != AccessoryTypeEnum.None
                    ? accessory.AccessoryType.ToString()
                    : GetTypeLabel(definition.GetType());
                return $"Empty {category}";
            }

            return string.IsNullOrEmpty(definition.UIName) ? definition.name : definition.UIName;
        }

        // BodyDefinitionSO.Id values used to tell the two bodies apart — see DefinitionsManager,
        // which filters items per-body the same way via ExcludeFromBody.
        internal const string MaleBodyId = "male";
        internal const string FemaleBodyId = "female";

        internal static readonly string[] PreferredGenderOrder = { "Male", "Female", "Other" };

        internal static BodyDefinitionSO FindBodyById(string id)
        {
            foreach (var guid in AssetDatabase.FindAssets("t:BodyDefinitionSO"))
            {
                var body = AssetDatabase.LoadAssetAtPath<BodyDefinitionSO>(AssetDatabase.GUIDToAssetPath(guid));
                if (body != null && string.Equals(body.Id, id, StringComparison.OrdinalIgnoreCase))
                    return body;
            }
            return null;
        }

        // A body definition's own gender comes from its Id rather than ExcludeFromBody (a body
        // doesn't exclude itself). Everything else is unisex unless it excludes one of the two
        // known bodies, in which case it only belongs to the other body's gender group.
        internal static IEnumerable<string> GetGenderGroups(DefinitionBaseSO definition, BodyDefinitionSO maleBody, BodyDefinitionSO femaleBody)
        {
            if (definition is BodyDefinitionSO body)
            {
                if (string.Equals(body.Id, MaleBodyId, StringComparison.OrdinalIgnoreCase))
                    yield return "Male";
                else if (string.Equals(body.Id, FemaleBodyId, StringComparison.OrdinalIgnoreCase))
                    yield return "Female";
                else
                    yield return "Other";
                yield break;
            }

            bool excludesMale = maleBody != null && definition.ExcludeFromBody.Contains(maleBody);
            bool excludesFemale = femaleBody != null && definition.ExcludeFromBody.Contains(femaleBody);

            if (!excludesMale) yield return "Male";
            if (!excludesFemale) yield return "Female";
        }

        internal static int GenderOrder(string genderGroup)
        {
            int index = Array.IndexOf(PreferredGenderOrder, genderGroup);
            return index >= 0 ? index : PreferredGenderOrder.Length;
        }
    }
}
