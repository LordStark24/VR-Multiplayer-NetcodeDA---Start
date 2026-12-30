using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    internal static class CompiledRecipeRulesCompiler
    {
        public static CompiledRecipeRules Compile(CharacterCompilationSession session, List<BodyDefinitionSO> bodies, List<DefinitionBaseSO> definitions)
        {
            var rules = new CompiledRecipeRules();
            var translation = LoadTranslation();

            foreach (var body in bodies)
            {
                rules.SamplingBodies.Add(RecipeSamplingCompiler.Compile(body, translation));
                rules.BodyChoices.Add(new CompiledChoice { DefinitionId = body.Id, CompatibleBodyIds = new List<string> { body.Id } });
                var bodyPool = new CompiledBodyPools { BodyDefinitionId = body.Id };
                foreach (var bodySlot in body.Slots)
                {
                    var slotPool = new CompiledSlotPool { Slot = (int)bodySlot.BodySlot };
                    var candidates = definitions
                        .Where(d => d.ReferenceSlot != null
                            && d.ReferenceSlot.BodySlot == bodySlot.BodySlot
                            && d.IsCompatibleWithBody(body))
                        .OrderBy(d => d.Id, StringComparer.Ordinal);
                    foreach (var candidate in candidates.Where(d => !(d is FacialHairDefinitionSO) && (!(d is HairDefinitionSO hair) || !hair.IsHairBang)))
                        slotPool.Main.Add(Choice(candidate, bodies));

                    foreach (var candidate in candidates.OfType<HairDefinitionSO>().Where(h => h.IsHairBang))
                        slotPool.Support.Add(Choice(candidate, bodies));
                    foreach (var candidate in candidates.OfType<FacialHairDefinitionSO>())
                        slotPool.Support.Add(Choice(candidate, bodies));
                    slotPool.HasSupportPool = body.UsesBangs && slotPool.Support.Count > 0;

                    bodyPool.Slots.Add(slotPool);
                }

                foreach (AccessoryTypeEnum accessoryType in Enum.GetValues(typeof(AccessoryTypeEnum)))
                {
                    if (accessoryType == AccessoryTypeEnum.None)
                        continue;
                    var pool = new CompiledAccessoryPool { AccessoryType = accessoryType.ToString() };
                    foreach (var candidate in definitions.OfType<AccessoryDefinitionSO>()
                        .Where(a => a.AccessoryType == accessoryType && a.IsCompatibleWithBody(body))
                        .OrderBy(a => a.Id, StringComparer.Ordinal))
                        pool.Choices.Add(Choice(candidate, bodies));
                    bodyPool.Accessories.Add(pool);
                }

                rules.BodyPools.Add(bodyPool);
            }

            CompileHatAdaptations(session, definitions, rules);
            CompileMorphRanges(bodies, definitions, rules);
            CompileConstraints(translation, rules);
            return rules;
        }

        private static CompiledChoice Choice(DefinitionBaseSO definition, List<BodyDefinitionSO> bodies) => new CompiledChoice
        {
            DefinitionId = definition.Id, IsEmptyChoice = definition.PrefabTemplate == null,
            IncompatibleWith = definition.IncompatibleWith.Where(d => d != null).Select(d => d.Id).ToList(),
            CompatibleBodyIds = bodies.Where(definition.IsCompatibleWithBody).Select(body => body.Id).ToList()
        };

        private static BlendShapeTranslationSO LoadTranslation()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:BlendShapeTranslationSO"))
            {
                var translation = AssetDatabase.LoadAssetAtPath<BlendShapeTranslationSO>(AssetDatabase.GUIDToAssetPath(guid));
                if (translation != null)
                    return translation;
            }
            return null;
        }

        private static void CompileHatAdaptations(CharacterCompilationSession session, List<DefinitionBaseSO> definitions, CompiledRecipeRules rules)
        {
            foreach (var hair in definitions.OfType<HairDefinitionSO>().Where(h => h.PrefabTemplate != null))
            {
                if (hair.PerHatAdaptions != null)
                {
                    foreach (var adaptation in hair.PerHatAdaptions)
                    {
                        if (adaptation.Hat == null)
                            continue;
                        rules.HatAdaptations.Add(new CompiledHatAdaptation
                        {
                            HairDefinitionId = hair.Id,
                            HatDefinitionId = adaptation.Hat.Id,
                            ReplacementHairDefinitionId = ResolveReplacement(adaptation.Mode, adaptation.ReplaceWith, hair)
                        });
                    }
                }
                foreach (var version in hair.WornItemVersions ?? new List<HairWornItemVersion>())
                {
                    if (version.WornItem == null || version.ReplaceWith == null)
                        continue;
                    rules.WornItemHairVersions.Add(new CompiledWornItemHairVersion
                    {
                        HairDefinitionId = hair.Id,
                        WornItemDefinitionId = version.WornItem.Id,
                        ReplacementHairDefinitionId = version.ReplaceWith.Id
                    });
                }
                rules.HatAdaptations.Add(new CompiledHatAdaptation
                {
                    HairDefinitionId = hair.Id,
                    HatDefinitionId = null,
                    ReplacementHairDefinitionId = ResolveReplacement(hair.DefaultAdaptionMode, hair.HatAdaptionDefinition, hair)
                });
            }
        }

        private static string ResolveReplacement(HairAdaptionMode mode, HairDefinitionSO replaceWith, HairDefinitionSO baseHair)
        {
            if (mode != HairAdaptionMode.ReplaceMesh || replaceWith == null)
                return null;
            return replaceWith.Id;
        }

        private static void CompileMorphRanges(List<BodyDefinitionSO> bodies, List<DefinitionBaseSO> definitions, CompiledRecipeRules rules)
        {
            foreach (var body in bodies)
            {
                foreach (var global in body.GlobalBlendShapes)
                    rules.GlobalMorphRanges.Add(new CompiledMorphRange { ChannelName = global.BlendShapeName, Min = 0f, Max = 100f });
                foreach (var bodySlot in body.Slots)
                {
                    foreach (var slotBs in bodySlot.SlotBlendShapes)
                        rules.SlotMorphRanges.Add(new CompiledMorphRange { ChannelName = slotBs.BlendShapeName, Min = 0f, Max = slotBs.Value });
                }
            }
            foreach (var definition in definitions)
            {
                foreach (var slot in definition.Slots)
                {
                    foreach (var slotBs in slot.SlotBlendShapes)
                        rules.AccessoryMorphRanges.Add(new CompiledMorphRange { ChannelName = slotBs.BlendShapeName, Min = 0f, Max = slotBs.Value });
                }
            }

        }

        private static void CompileConstraints(BlendShapeTranslationSO translation, CompiledRecipeRules rules)
        {
            if (translation == null)
                return;
            foreach (var candidate in translation.GetAllTranslations())
            {
                if (candidate.MaxSum >= 0 && candidate.MaxSumWith != null)
                {
                    foreach (var partner in candidate.MaxSumWith)
                    {
                        if (partner == null)
                            continue;
                        rules.MorphConstraints.Add(new CompiledMorphConstraint
                        {
                            OwnerName = candidate.BlendShape,
                            PartnerName = partner.BlendShapeName,
                            MaxSum = candidate.MaxSum,
                            Invert = partner.Invert
                        });
                    }
                }
                if (candidate.TieMovementTo != null)
                {
                    foreach (var tie in candidate.TieMovementTo)
                    {
                        if (tie == null || string.IsNullOrEmpty(tie.BlendShapeName))
                            continue;
                        rules.MorphConstraints.Add(new CompiledMorphConstraint
                        {
                            OwnerName = candidate.BlendShape,
                            PartnerName = tie.BlendShapeName,
                            TieMovement = true,
                            Curve = tie.Values.OrderBy(point => point.Value).Select(point => new Vector2(point.Value, point.Result)).ToList()
                        });
                    }
                }
            }
        }
    }
}
