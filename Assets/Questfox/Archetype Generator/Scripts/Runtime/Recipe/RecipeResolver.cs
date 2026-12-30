using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class RecipeResolver
    {
        private readonly CharacterCatalogSO _catalog;
        private readonly TextureLibrarySO _library;

        public RecipeResolver(CharacterCatalogSO catalog, TextureLibrarySO library)
        {
            _catalog = catalog;
            _library = library;
        }

        public bool TryResolve(RecipeSnapshot snapshot, CharacterPhysicsMode physicsMode, out ResolvedCharacter resolved, out string error)
        {
            resolved = null;
            error = null;
            if (snapshot == null || string.IsNullOrEmpty(snapshot.BodyDefinitionId))
            {
                error = "snapshot has no body definition";
                return false;
            }
            if (!snapshot.Validate(out error)) return false;

            int bodyIndex = _catalog.FindBodyIndex(snapshot.BodyDefinitionId);
            if (bodyIndex < 0)
            {
                error = "body definition not in catalog: " + snapshot.BodyDefinitionId;
                return false;
            }

            resolved = new ResolvedCharacter
            {
                BodyDefinitionId = snapshot.BodyDefinitionId,
                BodyIndex = bodyIndex,
                Eyes = snapshot.Eyes.Clone(),
                Height = snapshot.Height,
                HeadSize = snapshot.HeadSize,
                Shoulders = snapshot.Shoulders,
                ExpressionPoint = snapshot.ExpressionPoint,
                MouthOpen = snapshot.MouthOpen,
                WanderEnabled = snapshot.WanderEnabled,
                PhysicsMode = physicsMode,
                ClothingPhysicsEnabled = snapshot.ClothingPhysicsEnabled,
                CatalogHash = _catalog.CatalogHash
            };

            if (!TryResolveBodyParts(resolved, out error))
                return false;
            if (!TryResolveSelections(resolved, snapshot, out error))
                return false;
            resolved.HatDefinitionId = FindHatDefinitionId(snapshot);
            resolved.HatStyle = HatProfiles.Clamp(resolved.HatDefinitionId, snapshot.HatStyle).Rounded();
            // Hat fit (the hair reaction and the fit together) off for this character: the hat sits as in 1.3.0 and hair
            // under it is not moved.
            resolved.HairReaction = snapshot.HatFitOff ? HatHairReactionMode.Off : HatHairReaction.ModeFor(_catalog, resolved.HatDefinitionId);
            resolved.HatFits = !snapshot.HatFitOff && HatFit.AppliesTo(_catalog, resolved.HatDefinitionId, resolved.HatStyle);
            // Off for this character or for the project (ArchetypeGenerator.HatFitEnabled): a hat moved since 1.3.0 sits
            // where 1.3.0 had it.
            resolved.HatBack130 = (snapshot.HatFitOff || HatHairReaction.Mode == HatHairReactionMode.Off || !HatFit.Enabled)
                && HatStylePlacement.MovedSince130(resolved.HatDefinitionId);
            resolved.GlassesDefinitionId = FindAccessoryDefinitionId(snapshot, "Glasses");
            // The glasses style off, for the project (ArchetypeGenerator.GlassesStyleEnabled) or this character (its
            // spawner's or spawn request's): every pair as made, and so no chin.
            resolved.GlassesDown = resolved.GlassesDefinitionId != null && GlassesStyleSettings.Enabled && !snapshot.GlassesStyleOff
                ? GlassesStyleSettings.Clean(snapshot.GlassesDown) : 0f;
            if (DrawnSkinDetails(snapshot).HasEffect)
            {
                if (string.IsNullOrEmpty(_catalog.Bodies[bodyIndex].SkinDetailProfileAddress))
                {
                    error = "Body '" + snapshot.BodyDefinitionId + "' needs an authored skin detail profile before using procedural skin details";
                    return false;
                }
                foreach (var part in resolved.Parts)
                    foreach (var material in part.Materials)
                    {
                        var descriptor = _catalog.Materials[material.DescriptorIndex];
                        if (!descriptor.IsBodyMaterial || descriptor.ProgramKind == MaterialProgram.ApparelOptimized) continue;
                        error = "Skin material '" + descriptor.SourceMaterialName + "' uses unsupported shader '" + descriptor.SourceShaderName
                            + "'; procedural skin details require Apparel or CharacterSkin";
                        return false;
                    }
            }
            if (!TryResolveMorphs(resolved, snapshot, out error))
                return false;
            ResolveCuts(resolved);
            List<int> activeCutAnchors = resolved.ActiveCutAnchorIndices;
            resolved.Parts.RemoveAll(part => part.Role == (int)PartRole.BodyPart
                && _catalog.PartAssets[part.PartIndex].BodyCutAnchorIndices.Exists(activeCutAnchors.Contains));
            if (resolved.PhysicsMode != CharacterPhysicsMode.Disabled)
                for (int index = 0; index < _catalog.PhysicsDefinitions.Count; index++)
                {
                    var physics = _catalog.PhysicsDefinitions[index];
                    if (!resolved.Parts.Exists(p => p.DefinitionId == physics.DefinitionId)) continue;
                    if (resolved.PhysicsMode == CharacterPhysicsMode.Authored && physics.LockedShapePolicySlot >= 0 && !resolved.ClothingPhysicsEnabled) continue;
                    resolved.PhysicsDefinitionIndices.Add(index);
                }
            // A hat styled so low that it would touch the glasses pushes them down the nose just far enough to clear it
            // (HatGlassesRoom); the chin keeps following the glasses style that was set. Read from the shapes, so it
            // needs the parts and shape keys resolved above; worked out when first read (on the hat map job of a crowd's
            // or a streamed build), not here.
            resolved.GlassesChinDown = resolved.GlassesDown;
            if (resolved.GlassesDefinitionId != null && GlassesStyleSettings.Enabled && !snapshot.GlassesStyleOff && HatGlassesRoom.MayPush(resolved, _catalog))
                resolved.AskGlassesRoom(_catalog);
            // Zero-first-frame negative weights are rejected by GeometryBuild.PreparePart, which
            // already reads the channel frames it validates. Touching part assets here would make
            // resolve latency depend on lazy Resources.Load residency (tens of ms per first-touch
            // part in-editor) and break the streamed spawn budget law.
            return true;
        }

        internal ResolvedCharacter Restyle(ResolvedCharacter current, HatStyle raw, bool fitOff, bool glassesOff, float glassesDown)
        {
            var resolved = current.CopyForStyle();
            resolved.GlassesDown = resolved.GlassesDefinitionId != null && GlassesStyleSettings.Enabled && !glassesOff ? GlassesStyleSettings.Clean(glassesDown) : 0f;
            resolved.GlassesChinDown = resolved.GlassesDown;
            resolved.HatStyle = HatProfiles.Clamp(resolved.HatDefinitionId, raw).Rounded();
            resolved.HairReaction = fitOff ? HatHairReactionMode.Off : HatHairReaction.ModeFor(_catalog, resolved.HatDefinitionId);
            resolved.HatFits = !fitOff && HatFit.AppliesTo(_catalog, resolved.HatDefinitionId, resolved.HatStyle);
            resolved.HatBack130 = (fitOff || HatHairReaction.Mode == HatHairReactionMode.Off || !HatFit.Enabled)
                && HatStylePlacement.MovedSince130(resolved.HatDefinitionId);
            if (resolved.GlassesDefinitionId != null && GlassesStyleSettings.Enabled && !glassesOff && HatGlassesRoom.MayPush(resolved, _catalog))
                resolved.AskGlassesRoom(_catalog);
            HatFit.ShareHeld(current, resolved);
            HatHairReaction.ShareBasis(current, resolved);
            return resolved;
        }

        private bool TryResolveBodyParts(ResolvedCharacter resolved, out string error)
        {
            error = null;
            int bodyIndex = resolved.BodyIndex;
            var bodyEntry = _catalog.Bodies[bodyIndex];
            int definitionIndex = _catalog.FindDefinitionIndex(bodyEntry.DefinitionId);
            if (definitionIndex < 0)
            {
                error = "body definition entry missing: " + bodyEntry.DefinitionId;
                return false;
            }
            var definition = _catalog.Definitions[definitionIndex];
            foreach (int partIndex in definition.PartIndices)
            {
                var part = CreateResolvedPart(partIndex, definitionIndex, PartRole.BodyPart);
                if (part != null)
                    resolved.Parts.Add(part);
            }
            return true;
        }

        private bool TryResolveSelections(ResolvedCharacter resolved, RecipeSnapshot snapshot, out string error)
        {
            error = null;
            string hatDefinitionId = FindHatDefinitionId(snapshot);
            var fullOutfit = snapshot.Selections.Find(s => s.Role == (int)PartRole.Main && s.Slot == (int)Slots.Top_Bottom);
            string fullId = fullOutfit != null ? FirstOption(fullOutfit.OptionIds) : null;
            bool wearsFull = !string.IsNullOrEmpty(fullId) && _catalog.TryGetDefinition(fullId, out var fullDefinition) && fullDefinition.PartIndices.Count > 0;

            var accessoryTypes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var selection in snapshot.Selections)
            {
                if (selection.Role == (int)PartRole.AccessoryItem && !accessoryTypes.Add(selection.AccessoryType)) continue;
                if (wearsFull && (selection.Slot == (int)Slots.Top || selection.Slot == (int)Slots.Bottom)) continue;
                string selectedId = FirstOption(selection.OptionIds);
                if (string.IsNullOrEmpty(selectedId))
                    continue;

                int definitionIndex = _catalog.FindDefinitionIndex(selectedId);
                if (definitionIndex < 0)
                {
                    error = "selected definition not in catalog: " + selectedId;
                    return false;
                }

                var definition = _catalog.Definitions[definitionIndex];
                selectedId = ResolveHatAdaptedHair(selectedId, definition, hatDefinitionId, resolved);
                if (definition.Category == (int)PartCategory.Hair)
                    selectedId = ResolveWornItemHairVersion(selectedId, snapshot, wearsFull);
                definitionIndex = _catalog.FindDefinitionIndex(selectedId);
                if (definitionIndex < 0)
                {
                    error = "hat-adapted hair not in catalog: " + selectedId;
                    return false;
                }
                definition = _catalog.Definitions[definitionIndex];
                if (definition.IncompatibleWith.Contains(resolved.BodyDefinitionId)
                    || definition.BodyExclusions.Contains(resolved.BodyDefinitionId))
                {
                    // Authored incompatibility (cross-body body parts are marked at compile
                    // time; ExcludeFromBody is the authored per-body rule): the option simply
                    // cannot be worn on this body.
                    continue;
                }

                var role = (PartRole)selection.Role;
                foreach (int partIndex in definition.PartIndices)
                {
                    var part = CreateResolvedPart(partIndex, definitionIndex, role);
                    if (part != null)
                        resolved.Parts.Add(part);
                }
            }
            return true;
        }

        private static string FirstOption(List<string> optionIds)
        {
            return optionIds.Count == 0 ? null : optionIds[0];
        }

        // The worn item of an accessory type that has a mesh (not an empty option such as "no glasses").
        private string FindAccessoryDefinitionId(RecipeSnapshot snapshot, string accessoryType)
        {
            foreach (var selection in snapshot.Selections)
            {
                if (selection.AccessoryType != accessoryType) continue;
                string id = FirstOption(selection.OptionIds);
                if (!string.IsNullOrEmpty(id) && _catalog.TryGetDefinition(id, out var definition) && definition.PartIndices.Count > 0) return id;
            }
            return null;
        }

        private string FindHatDefinitionId(RecipeSnapshot snapshot)
        {
            foreach (var selection in snapshot.Selections)
            {
                if (selection.AccessoryType != "Hat")
                    continue;
                string hat = FirstOption(selection.OptionIds);
                if (!string.IsNullOrEmpty(hat))
                    return hat;
            }
            return null;
        }

        private string ResolveHatAdaptedHair(string selectedId, CatalogDefinitionEntry definition, string hatDefinitionId, ResolvedCharacter resolved)
        {
            if (definition.Category != (int)PartCategory.Hair)
                return selectedId;
            if (!string.IsNullOrEmpty(definition.TopLevelHairId)) selectedId = definition.TopLevelHairId;
            if (string.IsNullOrEmpty(hatDefinitionId) || !_catalog.TryGetDefinition(hatDefinitionId, out var hat) || hat.IgnoreHatAdaptations || hat.PartIndices.Count == 0)
                return selectedId;
            if (_catalog.RecipeRules == null)
                return selectedId;
            foreach (var adaptation in _catalog.RecipeRules.HatAdaptations)
            {
                if (!string.Equals(adaptation.HairDefinitionId, selectedId, StringComparison.Ordinal))
                    continue;
                if (!string.IsNullOrEmpty(adaptation.HatDefinitionId)
                    && !string.Equals(adaptation.HatDefinitionId, hatDefinitionId, StringComparison.Ordinal))
                    continue;
                string version = !string.IsNullOrEmpty(adaptation.ReplacementHairDefinitionId) ? adaptation.ReplacementHairDefinitionId : adaptation.DefaultReplacementHairDefinitionId;
                if (string.IsNullOrEmpty(version))
                    continue;
                return version;
            }
            return selectedId;
        }

        // A worn item can ask the hair for another version of itself (e.g. the Hoodie: long hair without the part that
        // would go into the hood). Applied after the hat version, so a hat version can have its own.
        private string ResolveWornItemHairVersion(string hairId, RecipeSnapshot snapshot, bool wearsFull)
        {
            var versions = _catalog.RecipeRules?.WornItemHairVersions;
            if (versions == null || versions.Count == 0) return hairId;
            foreach (var version in versions)
            {
                if (!string.Equals(version.HairDefinitionId, hairId, StringComparison.Ordinal)) continue;
                foreach (var selection in snapshot.Selections)
                {
                    if (wearsFull && (selection.Slot == (int)Slots.Top || selection.Slot == (int)Slots.Bottom)) continue;
                    if (string.Equals(FirstOption(selection.OptionIds), version.WornItemDefinitionId, StringComparison.Ordinal))
                        return version.ReplacementHairDefinitionId;
                }
            }
            return hairId;
        }

        private ResolvedPart CreateResolvedPart(int partIndex, int definitionIndex, PartRole role)
        {
            // Reads only light catalog-entry metadata: PhysicsDefinitionIndex,
            // CarriesForeignComponents and the materials occurrence list are mirrored into
            // CatalogPartEntry at compile time so resolve never loads part assets.
            var partEntry = _catalog.Parts[partIndex];
            var definition = _catalog.Definitions[definitionIndex];

            var part = new ResolvedPart
            {
                PartIndex = partIndex,
                DefinitionIndex = definitionIndex,
                DefinitionId = partEntry.DefinitionId,
                Category = partEntry.Category,
                Role = (int)role,
                Slot = definition.Slot,
                PhysicsDefinitionIndex = partEntry.PhysicsDefinitionIndex,
                CarriesForeignComponents = partEntry.CarriesForeignComponents
            };

            foreach (var occurrence in partEntry.Materials)
            {
                var descriptor = occurrence.DescriptorIndex >= 0 && occurrence.DescriptorIndex < _catalog.Materials.Count
                    ? _catalog.Materials[occurrence.DescriptorIndex]
                    : null;
                var record = new ResolvedMaterialRecord { DescriptorIndex = occurrence.DescriptorIndex };
                record.Record = descriptor != null
                    ? AppearanceRecord.FromDescriptorDefaults(descriptor)
                    : new AppearanceRecord();
                part.Materials.Add(record);
            }
            return part;
        }

        private bool TryResolveMorphs(ResolvedCharacter resolved, RecipeSnapshot snapshot, out string error)
        {
            error = null;
            foreach (var morph in snapshot.Morphs)
            {
                if (resolved.TryFindMorph(morph.Name, out var existing)) continue;
                int morphIndex = _catalog.FindMorphIndex(morph.Name);
                if (morphIndex < 0)
                    continue;
                var entry = _catalog.Morphs[morphIndex];
                resolved.Morphs.Add(new ResolvedMorph
                {
                    MorphIndex = morphIndex,
                    Name = morph.Name,
                    Value = morph.Value,
                    ChannelClass = entry.ChannelClass
                });
            }
            ClampEyeDepth(resolved);
            if (resolved.TryFindMorph(GeneratorManager.FATNESS_BLENDSHAPE, out var fatness))
                foreach (var adaptation in new[] { ("Adpt_Cloth_Tight", (100f - fatness.Value) / 5f), ("Adpt_Cloth_Big", 0f) })
                {
                    int index = _catalog.FindMorphIndex(adaptation.Item1);
                    if (index < 0) continue;
                    if (resolved.TryFindMorph(adaptation.Item1, out var current)) current.Value = adaptation.Item2;
                    else resolved.Morphs.Add(new ResolvedMorph { Name = adaptation.Item1, MorphIndex = index, Value = adaptation.Item2, ChannelClass = _catalog.Morphs[index].ChannelClass });
                }
            ApplyWornItemAdaptations(resolved);
            ApplyAgeMorphs(resolved, snapshot);
            return true;
        }

        internal const string EyeDepthMorph = "FC_Eye_Forward";

        // Eye's Depth is built inside its slider's range: a character saved when the slider went further out (to 100,
        // where the eyeball swings out through the lower lid when the eye turns), or an archetype whose range runs past
        // the slider, gets the slider's end. Only this slider: other shipped archetype ranges run past their sliders and
        // pulling those in would change existing characters.
        private void ClampEyeDepth(ResolvedCharacter resolved)
        {
            var bodies = _catalog.RecipeRules?.SamplingBodies;
            if (bodies == null || bodies.Count == 0) return;
            string bodyId = resolved.BodyIndex >= 0 && resolved.BodyIndex < _catalog.Bodies.Count ? _catalog.Bodies[resolved.BodyIndex].DefinitionId : null;
            var body = bodies.Find(item => item.BodyId == bodyId) ?? bodies[0];
            var translation = body.Translations.Find(item => item.Positive == EyeDepthMorph);
            if (translation == null) return;
            if (resolved.TryFindMorph(translation.Positive, out var outward))
                outward.Value = Mathf.Clamp(outward.Value, 0f, translation.Max);
            if (!string.IsNullOrEmpty(translation.Negative) && resolved.TryFindMorph(translation.Negative, out var inward))
                inward.Value = Mathf.Clamp(inward.Value, 0f, translation.NegativeMax);
        }

        private HashSet<string> _wornItemAdaptMorphs;

        // Adapt shape keys that worn items switch on in each other (e.g. boots tuck trousers in): only the items worn now
        // decide them, never a value kept in the snapshot. The highest value of any worn item wins.
        private void ApplyWornItemAdaptations(ResolvedCharacter resolved)
        {
            if (_wornItemAdaptMorphs == null)
            {
                _wornItemAdaptMorphs = new HashSet<string>(StringComparer.Ordinal);
                foreach (var definition in _catalog.Definitions)
                    if (definition.AdaptMorphNames != null)
                        foreach (var name in definition.AdaptMorphNames) _wornItemAdaptMorphs.Add(name);
            }
            if (_wornItemAdaptMorphs.Count == 0) return;
            foreach (var morph in resolved.Morphs)
                if (_wornItemAdaptMorphs.Contains(morph.Name)) morph.Value = 0f;
            foreach (var part in resolved.Parts)
            {
                var definition = _catalog.Definitions[part.DefinitionIndex];
                if (definition.AdaptMorphNames == null) continue;
                for (int i = 0; i < definition.AdaptMorphNames.Count && i < definition.AdaptMorphValues.Count; i++)
                {
                    string name = definition.AdaptMorphNames[i];
                    float value = definition.AdaptMorphValues[i];
                    if (resolved.TryFindMorph(name, out var current)) { current.Value = Mathf.Max(current.Value, value); continue; }
                    int index = _catalog.FindMorphIndex(name);
                    if (index < 0) continue;
                    resolved.Morphs.Add(new ResolvedMorph { Name = name, MorphIndex = index, Value = value, ChannelClass = _catalog.Morphs[index].ChannelClass });
                }
            }
        }

        // With skin details switched off the stored values stay in the snapshot (so saves keep them) but nothing is drawn.
        private static SkinDetailSettings DrawnSkinDetails(RecipeSnapshot snapshot) =>
            SkinDetailFeature.Enabled ? snapshot.SkinDetails.Drawn() : default;

        private void ApplyAgeMorphs(ResolvedCharacter resolved, RecipeSnapshot snapshot)
        {
            var detail = DrawnSkinDetails(snapshot).Normalized();
            if (detail.Age <= 0f || detail.Form <= 0f) return;
            foreach (var offset in _catalog.Bodies[resolved.BodyIndex].SkinAgeMorphs)
            {
                int index = _catalog.FindMorphIndex(offset.Name);
                if (index < 0) continue;
                float addition = offset.Weight * detail.Age * detail.Form * detail.Regions.x;
                if (resolved.TryFindMorph(offset.Name, out var existing)) existing.Value = Mathf.Clamp(existing.Value + addition, -100f, 100f);
                else resolved.Morphs.Add(new ResolvedMorph { Name = offset.Name, MorphIndex = index, Value = Mathf.Clamp(addition, -100f, 100f), ChannelClass = _catalog.Morphs[index].ChannelClass });
            }
        }

        private void ResolveCuts(ResolvedCharacter resolved)
        {
            foreach (var part in resolved.Parts)
            {
                if (part.Role != (int)PartRole.Main && part.Role != (int)PartRole.BodyPart)
                    continue;
                var definition = _catalog.Definitions[part.DefinitionIndex];
                if (definition.SlotsToCut == null || definition.SlotsToCut.Count == 0)
                    continue;
                var body = _catalog.BodyAssets[resolved.BodyIndex];
                foreach (var cutSlotName in definition.SlotsToCut)
                {
                    if (!int.TryParse(cutSlotName, out int slotValue))
                    {
                        if (!Enum.TryParse(cutSlotName, out Slots parsed))
                            continue;
                        slotValue = (int)parsed;
                    }
                    foreach (var cut in body.BodyCuts)
                    {
                        if (cut.Slot != slotValue)
                            continue;
                        foreach (int anchor in cut.AnchorIndices)
                            if (!resolved.ActiveCutAnchorIndices.Contains(anchor))
                                resolved.ActiveCutAnchorIndices.Add(anchor);
                    }
                }
            }
        }

        public void ApplyColors(ResolvedCharacter resolved, RecipeSnapshot snapshot)
        {
            foreach (var part in resolved.Parts)
            {
                var definition = _catalog.Definitions[part.DefinitionIndex];
                var partEntry = _catalog.Parts[part.PartIndex];
                for (int submesh = 0; submesh < part.Materials.Count; submesh++)
                {
                    var record = part.Materials[submesh].Record;
                    var descriptor = _catalog.Materials[part.Materials[submesh].DescriptorIndex];
                    bool indexed = ApplyTintSlotDefaults(record, definition, partEntry, partEntry.Materials[submesh].SourceMaterialName);
                    indexed |= ApplySnapshotOverrides(record, snapshot, definition, partEntry, part.Materials[submesh], part.Role);
                    if (descriptor.IsBodyMaterial)
                    {
                        if (snapshot.HasSkinColor) ApplySkinChannels(record, snapshot, part);
                        record.SkinDetails = DrawnSkinDetails(snapshot).Normalized();
                        record.SkinDetailBodyIndex = resolved.BodyIndex;
                        record.SkinDetailFace = partEntry.ExpressionBearing;
                        record.SkinDetailBodyUvCode = partEntry.BodySkinUvCode;
                        record.SkinDetailPreview = SkinDetailFeature.Enabled && SkinDetailFeature.FacePreview && record.SkinDetailFace;
                        ApplyAgePalette(record);
                        indexed |= snapshot.HasSkinColor || record.HasSkinDetails;
                    }
                    if (descriptor.ProgramKind == MaterialProgram.ApparelOptimized && (part.Category == (int)PartCategory.Hair || part.Category == (int)PartCategory.FacialHair))
                        indexed |= ApplyAgedHair(record, DrawnSkinDetails(snapshot), definition, partEntry, partEntry.Materials[submesh].SourceMaterialName);
                    if (!indexed && descriptor.ProgramKind == MaterialProgram.ApparelOptimized)
                    {
                        record.BaseTint = record.RTint = record.GTint = record.BTint = Color.white;
                        record.BaseMetallic = record.RMetallic = record.GMetallic = record.BMetallic = 0f;
                        record.BaseSmoothness = record.RSmoothness = record.GSmoothness = record.BSmoothness = 0f;
                    }
                    ResolveTextureAddresses(record, descriptor);
                }
            }
        }

        private bool ApplyTintSlotDefaults(AppearanceRecord record, CatalogDefinitionEntry definition, CatalogPartEntry partEntry, string materialName)
        {
            bool written = false;
            foreach (var tint in definition.TintSlots)
            {
                if (!string.Equals(tint.AnchorRendererName, partEntry.SourceRendererName, StringComparison.Ordinal))
                    continue;
                if (!string.IsNullOrEmpty(tint.MaterialName) && !string.Equals(tint.MaterialName, materialName, StringComparison.Ordinal)) continue;
                written |= ApplyPreset(record, 0, tint.Base, tint.BaseUsed);
                written |= ApplyPreset(record, 1, tint.R, tint.RUsed);
                written |= ApplyPreset(record, 2, tint.G, tint.GUsed);
                written |= ApplyPreset(record, 3, tint.B, tint.BUsed);
            }
            return written;
        }

        private bool ApplyPreset(AppearanceRecord record, int channel, CompiledColorPreset preset, bool used)
        {
            if (preset == null || preset.IsDefaultWhite || !used)
                return false;
            if (!string.IsNullOrEmpty(preset.TextureGuid))
            {
                if (!_library.TryFindAddressByGuid(preset.TextureGuid, out var address)) throw new InvalidOperationException("Uncompiled palette texture " + preset.TextureGuid);
                record.BaseAddress = address;
                preset = new CompiledColorPreset { Color = Color.white, Metallic = 0f, Smoothness = 0f };
            }
            switch (channel)
            {
                case 0:
                    record.BaseTint = preset.Color;
                    record.BaseMetallic = preset.Metallic;
                    record.BaseSmoothness = preset.Smoothness;
                    break;
                case 1:
                    record.RTint = preset.Color;
                    record.RMetallic = preset.Metallic;
                    record.RSmoothness = preset.Smoothness;
                    break;
                case 2:
                    record.GTint = preset.Color;
                    record.GMetallic = preset.Metallic;
                    record.GSmoothness = preset.Smoothness;
                    break;
                case 3:
                    record.BTint = preset.Color;
                    record.BMetallic = preset.Metallic;
                    record.BSmoothness = preset.Smoothness;
                    break;
            }
            return true;
        }

        private bool ApplySnapshotOverrides(AppearanceRecord record, RecipeSnapshot snapshot, CatalogDefinitionEntry definition, CatalogPartEntry partEntry, ResolvedMaterialRecord occurrence, int role)
        {
            bool written = false;
            foreach (var overrideData in snapshot.ColorOverrides)
            {
                bool isCategoryWide = string.IsNullOrEmpty(overrideData.DefinitionId);
                if (role == (int)PartRole.BodyPart) continue;
                if (!definition.ReferenceAnchorNames.Contains(partEntry.SourceRendererName)
                    || !string.Equals(definition.ReferenceTintMaterialName, FindOccurrenceMaterialName(partEntry, occurrence), StringComparison.Ordinal)) continue;
                if (!isCategoryWide)
                {
                    if (!string.Equals(overrideData.DefinitionId, definition.DefinitionId, StringComparison.Ordinal))
                        continue;
                }
                else if (definition.Slot != overrideData.Slot)
                {
                    continue;
                }
                if (!string.IsNullOrEmpty(overrideData.AnchorRendererName)
                    && !string.Equals(overrideData.AnchorRendererName, partEntry.SourceRendererName, StringComparison.Ordinal))
                    continue;
                if (!string.IsNullOrEmpty(overrideData.MaterialName))
                {
                    string sourceName = FindOccurrenceMaterialName(partEntry, occurrence);
                    if (!string.Equals(overrideData.MaterialName, sourceName, StringComparison.Ordinal))
                        continue;
                }
                ApplyOverrideChannel(record, overrideData);
                written = true;
            }
            return written;
        }

        private static string FindOccurrenceMaterialName(CatalogPartEntry partEntry, ResolvedMaterialRecord occurrence)
        {
            foreach (var material in partEntry.Materials)
            {
                if (material.DescriptorIndex == occurrence.DescriptorIndex)
                    return material.SourceMaterialName;
            }
            return null;
        }

        private void ApplyOverrideChannel(AppearanceRecord record, SnapshotColorOverride overrideData)
        {
            Color color = overrideData.Color;
            float metallic = overrideData.Metallic;
            float smoothness = overrideData.Smoothness;
            if (overrideData.HasTexture)
            {
                TextureAddress address;
                bool found = !string.IsNullOrEmpty(overrideData.TextureId) ? _library.TryFindAddressById(overrideData.TextureId, out address)
                    : _library.TryFindAddress(overrideData.Texture, out address);
                if (!found) throw new InvalidOperationException("Uncompiled palette texture " + overrideData.TextureId);
                record.BaseAddress = address;
                color = Color.white;
                metallic = 0f;
                smoothness = 0f;
            }
            switch (overrideData.Channel)
            {
                case 0:
                    record.BaseTint = color; record.BaseMetallic = metallic; record.BaseSmoothness = smoothness; break;
                case 1:
                    record.RTint = color; record.RMetallic = metallic; record.RSmoothness = smoothness; break;
                case 2:
                    record.GTint = color; record.GMetallic = metallic; record.GSmoothness = smoothness; break;
                case 3:
                    record.BTint = color; record.BMetallic = metallic; record.BSmoothness = smoothness; break;
                case 4:
                    record.ATint = color; record.AMetallic = metallic; record.ASmoothness = smoothness; break;
            }
        }

        private void ApplySkinChannels(AppearanceRecord record, RecipeSnapshot snapshot, ResolvedPart part)
        {
            record.BaseTint = Color.white;
            record.BaseMetallic = 0f;
            record.BaseSmoothness = 0f;

            ApplySkinChannel(record, 4, snapshot, "Eyebrow");
            ApplySkinChannel(record, 1, snapshot, "Skin");
            ApplySkinChannel(record, 2, snapshot, "Pupils");
            ApplySkinChannel(record, 3, snapshot, "Lips");
        }

        private static void ApplyAgePalette(AppearanceRecord record)
        {
            var detail = record.SkinDetails;
            float age = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 1f, detail.Age)) * detail.Regions.x;
            if (age <= 0f) return;
            var lips = record.BTint;
            float luma = lips.r * 0.3f + lips.g * 0.59f + lips.b * 0.11f;
            record.BTint = Color.Lerp(lips, new Color(luma * 1.18f, luma * 0.92f, luma * 0.9f, lips.a), 0.55f * age);
            var brow = record.ATint;
            record.ATint = Color.Lerp(brow, new Color(0.52f, 0.5f, 0.48f, brow.a), 0.8f * age * detail.HairGrey);
        }

        private static bool ApplyAgedHair(AppearanceRecord record, SkinDetailSettings detail, CatalogDefinitionEntry definition, CatalogPartEntry part, string materialName)
        {
            float amount = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.45f, 1f, detail.Age)) * detail.HairGrey;
            if (amount <= 0f) return false;
            bool baseUsed = false, rUsed = false, gUsed = false, bUsed = false;
            foreach (var slot in definition.TintSlots)
            {
                if (!string.Equals(slot.AnchorRendererName, part.SourceRendererName, StringComparison.Ordinal)
                    || !string.IsNullOrEmpty(slot.MaterialName) && !string.Equals(slot.MaterialName, materialName, StringComparison.Ordinal)) continue;
                baseUsed |= slot.BaseUsed;
                rUsed |= slot.RUsed;
                gUsed |= slot.GUsed;
                bUsed |= slot.BUsed;
            }
            if (baseUsed) record.BaseTint = GreyHair(record.BaseTint, amount);
            if (rUsed) record.RTint = GreyHair(record.RTint, amount);
            if (gUsed) record.GTint = GreyHair(record.GTint, amount);
            if (bUsed) record.BTint = GreyHair(record.BTint, amount);
            return baseUsed || rUsed || gUsed || bUsed;
        }

        private static Color GreyHair(Color color, float amount)
        {
            float value = .82f + .18f * (color.r * .3f + color.g * .59f + color.b * .11f);
            return Color.Lerp(color, new Color(.68f * value, .66f * value, .63f * value, color.a), amount);
        }

        private void ApplySkinChannel(AppearanceRecord record, int channel, RecipeSnapshot snapshot, string category)
        {
            var skin = snapshot.FindSkinChannel(category);
            if (skin == null)
                return;
            Color color = skin.HasPalette ? skin.Color : Color.white;
            float metallic = skin.HasPalette ? skin.Metallic : 0f;
            float smoothness = skin.HasPalette ? skin.Smoothness : 0.5f;
            int textureIndex = channel == 1 && DrawnSkinDetails(snapshot).FreckleMode != FreckleMode.Procedural ? skin.UsedTextureIndex : 0;
            bool numeric = skin.TextureIds.Count > 0;
            bool usesTexture = textureIndex >= 0 && (numeric ? textureIndex < skin.TextureIds.Count && !string.IsNullOrEmpty(skin.TextureIds[textureIndex])
                : textureIndex < skin.Textures.Count && skin.Textures[textureIndex] != null);
            if (usesTexture)
            {
                TextureAddress address;
                bool found = numeric ? _library.TryFindAddressById(skin.TextureIds[textureIndex], out address) : _library.TryFindAddress(skin.Textures[textureIndex], out address);
                if (!found) throw new InvalidOperationException("Uncompiled " + category + " texture");
                record.BaseAddress = address;
                color = Color.white;
                metallic = 0f;
                smoothness = 0f;
            }
            switch (channel)
            {
                case 1:
                    record.RTint = color; record.RMetallic = metallic; record.RSmoothness = smoothness;
                    break;
                case 2:
                    record.GTint = color; record.GMetallic = metallic; record.GSmoothness = smoothness;
                    break;
                case 3:
                    record.BTint = color; record.BMetallic = metallic; record.BSmoothness = smoothness;
                    break;
                case 4:
                    record.ATint = color; record.AMetallic = metallic; record.ASmoothness = smoothness;
                    break;
            }
        }

        private TextureAddress LookupTextureAddress(SnapshotSkinChannel skin, RecipeSnapshot snapshot)
        {
            if (skin.Textures != null && skin.Textures.Count > 0 && _library != null)
            {
                if (skin.UsedTextureIndex >= 0 && skin.UsedTextureIndex < skin.Textures.Count
                    && _library.TryFindAddress(skin.Textures[skin.UsedTextureIndex], out TextureAddress address)) return address;
            }
            return TextureAddress.Invalid;
        }

        private void ResolveTextureAddresses(AppearanceRecord record, MaterialDescriptor descriptor)
        {
            if (descriptor == null || _library == null)
                return;
            if (record.BaseAddress.IsValid == false && !string.IsNullOrEmpty(descriptor.BaseTextureGuid)
                && _library.TryFindAddressByGuid(descriptor.BaseTextureGuid, out TextureAddress baseAddress))
                record.BaseAddress = baseAddress;
            if (record.MaskAddress.IsValid == false && !string.IsNullOrEmpty(descriptor.MaskTextureGuid)
                && _library.TryFindAddressByGuid(descriptor.MaskTextureGuid, out TextureAddress maskAddress, "mask"))
                record.MaskAddress = maskAddress;
            if (record.NormalAddress.IsValid == false && !string.IsNullOrEmpty(descriptor.NormalTextureGuid)
                && _library.TryFindAddressByGuid(descriptor.NormalTextureGuid, out TextureAddress normalAddress, "normal"))
                record.NormalAddress = normalAddress;
        }
    }
}
