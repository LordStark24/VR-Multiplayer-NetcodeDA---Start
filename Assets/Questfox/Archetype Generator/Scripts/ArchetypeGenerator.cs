using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace QFS
{
    public static class ArchetypeGenerator
    {
        public enum ItemType
        {
            Hair,
            FacialHair,
            Top,
            Bottom,
            FullOutfit,
            Shoes,
            Hands,
            Glasses,
            Backpack,
            Hat,
            Neck,
            Earring,
            Wrist
        }

        public static DefinitionBaseSO GetItem(string id)
        {
            DefinitionResolver.TryResolveDefinition(id, out var definition);
            return definition;
        }

        public static List<DefinitionBaseSO> GetAllItemsOfType(ItemType type)
        {
            var all = DefinitionsManager.Instance.GetAllDefinitions();

            return type switch
            {
                ItemType.Hair => ByModelType(all, DefinitionModelType.Hair),
                ItemType.FacialHair => ByModelType(all, DefinitionModelType.FacialHair),
                ItemType.Top => ByModelType(all, DefinitionModelType.Top),
                ItemType.Bottom => ByModelType(all, DefinitionModelType.Bottom),
                ItemType.FullOutfit => ByModelType(all, DefinitionModelType.Top_Bottom),
                ItemType.Shoes => ByModelType(all, DefinitionModelType.Feet),
                ItemType.Hands => ByModelType(all, DefinitionModelType.Hands),
                ItemType.Glasses => ByAccessoryType(all, AccessoryTypeEnum.Glasses),
                ItemType.Backpack => ByAccessoryType(all, AccessoryTypeEnum.Backpack),
                ItemType.Hat => ByAccessoryType(all, AccessoryTypeEnum.Hat),
                ItemType.Neck => ByAccessoryType(all, AccessoryTypeEnum.Neck),
                ItemType.Earring => ByAccessoryType(all, AccessoryTypeEnum.Earring),
                ItemType.Wrist => ByAccessoryType(all, AccessoryTypeEnum.Wrist),
                _ => new List<DefinitionBaseSO>()
            };
        }

        private static List<DefinitionBaseSO> ByModelType(List<DefinitionBaseSO> source, DefinitionModelType modelType) =>
            source.Where(d => d.ModelType == modelType).ToList();

        private static List<DefinitionBaseSO> ByAccessoryType(List<DefinitionBaseSO> source, AccessoryTypeEnum accessoryType) =>
            source.OfType<AccessoryDefinitionSO>().Where(a => a.AccessoryType == accessoryType).Cast<DefinitionBaseSO>().ToList();

        /// <summary>
        /// Hat fit, for every character: a hat that its hat style turns, tips, raises or sizes is seated on the head,
        /// and hair the hat would cut through moves out of its way (under the hat, or slid clear of it). On by default.
        /// Off: every hat sits where version 1.3.0 put it and hair under it is not moved. Still new with it off: a few
        /// hairstyles keep the shapes they got for wearing under hats (Pigtails Up keeps two low pigtails), and the hat
        /// style still moves the hat (set a spawner's Hat Style to Off for hats as made). Takes effect at once: spawned
        /// characters that wear a hat are built again.
        /// A character has hat fit only when this and its own setting (CharacterSpawner.HatFitEnabled,
        /// CharacterSpawnRequest.WithHatFitEnabled) are on. Not saved: every start of Play (also with Enter Play Mode
        /// Options and no domain reload) and every start of a built game begins with it on; to keep it off, set it at
        /// start, for example in a static method marked
        /// [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]. In the editor outside Play it
        /// keeps the value last set (also a value set during Play) until the scripts reload, then it is on again.
        /// </summary>
        public static bool HatFitEnabled
        {
            get => HatHairReaction.Mode != HatHairReactionMode.Off && HatFit.Enabled;
            set
            {
                var mode = value ? HatHairReaction.On : HatHairReactionMode.Off;
                if (HatHairReaction.Mode == mode && HatFit.Enabled == value) return;
                HatHairReaction.Mode = mode;
                HatFit.Enabled = value;
                RebuildSpawned((recipe, current) => current.HatDefinitionId != null);
            }
        }

        /// <summary>
        /// The glasses style, for every character: glasses worn down the nose (CharacterSpawner.SetGlassesDown, a recipe's
        /// glasses style, or a random roll), with the small chin-down that comes with them. On by default.
        /// Off: every pair sits as made and no chin follows, whatever a recipe or a roll says. The values stay in the
        /// recipes and in GetRecipeJson, so switching it on again brings them back. Takes effect at once: spawned
        /// characters with lowered glasses are built again. A character's own setting (CharacterSpawner.GlassesStyleEnabled,
        /// CharacterSpawnRequest.WithGlassesStyleEnabled) can switch it off for that character. Not saved: every start of
        /// Play (also with Enter Play Mode Options and no domain reload) and every start of a built game begins with it
        /// on; to keep it off, set it at start, as for HatFitEnabled. In the editor outside Play it keeps the value last
        /// set (also a value set during Play) until the scripts reload, then it is on again.
        /// </summary>
        public static bool GlassesStyleEnabled
        {
            get => GlassesStyleSettings.Enabled;
            set
            {
                if (GlassesStyleSettings.Enabled == value) return;
                GlassesStyleSettings.Enabled = value;
                RebuildSpawned((recipe, current) => current.GlassesDefinitionId != null
                    && (recipe.GlassesStyle.Down != 0f || HatGlassesRoom.MayPush(current, CharacterContent.LoadCatalog())));
            }
        }

        // Both project switches back on at every start of Play and of a built game. A domain reload does this by itself;
        // without one (Enter Play Mode Options) the values set in the last Play would stay. This runs before any
        // BeforeSceneLoad method, so a buyer's own start-up code that switches one off still wins. Only the values are
        // reset: no character is built again (none exists yet at this point).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void ResetProjectSwitches()
        {
            HatHairReaction.Mode = HatHairReaction.Default;
            HatFit.Enabled = HatFit.CreatorDefault;
            GlassesStyleSettings.Enabled = true;
        }

        // Every spawned character the change can touch is built again from its own recipe; only the parts that change
        // are rebuilt (the hat and the hair under it, or the glasses).
        private static void RebuildSpawned(Func<CharacterRecipeSO, ResolvedCharacter, bool> touches)
        {
            foreach (var manager in UnityFind.All<GeneratorManager>(includeInactive: true))
            {
                var recipe = manager.ActiveRecipe;
                var current = manager.Assembly != null ? manager.Assembly.Current : null;
                if (recipe == null || current == null || !touches(recipe, current)) continue;
                manager.Apply(recipe, preserveLiveState: true);
            }
        }

        public static async Task<CharacterSpawner[]> SpawnBatchAsync(
            IReadOnlyList<CharacterSpawnRequest> requests,
            CharacterSpawnMode mode = CharacterSpawnMode.Streaming,
            CancellationToken cancellation = default)
        {
            if (requests == null || requests.Count == 0)
                return Array.Empty<CharacterSpawner>();

            var host = CharacterRuntimeHost.Instance;
            if (!host.Content.TryLoad(out string error)) throw new InvalidOperationException(error);
            var spawners = new CharacterSpawner[requests.Count];
            var captures = new RecipeSnapshot[requests.Count];
            var managers = new GeneratorManager[requests.Count];
            var generations = new ulong[requests.Count];
            var sources = new Dictionary<CharacterRecipeSO, (RecipeDto rules, string name)>();
            var concreteJson = new Dictionary<CharacterRecipeSO, string>();

            try
            {
            for (int i = 0; i < requests.Count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                while (mode == CharacterSpawnMode.Streaming && host.Scheduler.RemainingFrameBudgetMs < 6f)
                {
                    cancellation.ThrowIfCancellationRequested();
                    await Task.Yield();
                }
                using var work = host.Scheduler.MeasureWork(mode == CharacterSpawnMode.Streaming, atomic: true);
                var request = requests[i];
                var root = new GameObject("QFSSpawnedCharacter" + i);
                root.transform.SetPositionAndRotation(request.Position, request.Rotation);
                var spawner = root.AddComponent<CharacterSpawner>();
                spawners[i] = spawner;
                var manager = root.AddComponent<GeneratorManager>();
                managers[i] = manager;
                spawner.HatFitEnabled = request.HatFitEnabled;
                spawner.GlassesStyleEnabled = request.GlassesStyleEnabled;
                if (request.Snapshot != null) captures[i] = request.Snapshot.Clone();
                else if (request.Recipe.IsArchetype)
                {
                    if (request.Seed.HasValue) spawner.SetSeed(request.Seed.Value);
                    if (!sources.TryGetValue(request.Recipe, out var source))
                    {
                        source = (RecipeSampler.CaptureSamplingSource(request.Recipe), request.Recipe.NameWithoutSuffix + " Sample");
                        sources.Add(request.Recipe, source);
                    }
                    captures[i] = RecipeSampler.SampleCapturedArchetype(source.rules, source.name, request.Seed, request.HatStyleMode, request.GlassesStyleMode);
                }
                else
                {
                    captures[i] = RecipeSampler.CaptureConcrete(request.Recipe);
                    if (!concreteJson.TryGetValue(request.Recipe, out string json))
                    { json = RecipeSerializer.ToJson(request.Recipe); concreteJson.Add(request.Recipe, json); }
                    captures[i].SourceRecipeJson = json;
                }
                captures[i].PhysicsMode = (int)request.PhysicsMode;
                spawner.LodLevelCount = request.LodLevelCount;
                manager.ApplySpawnRequest(captures[i], null, request.PhysicsMode, immediate: false);
                generations[i] = manager.Assembly.Generation;

            }

            if (mode == CharacterSpawnMode.Immediate)
            {
                // Every character planned first: the hat wearers' map jobs then run side by side (HatPrep).
                foreach (var manager in managers)
                    manager.Assembly.PlanAhead();
                foreach (var manager in managers)
                    manager.Assembly.ScheduleNativeWork();
                foreach (var manager in managers)
                {
                    if (manager != null)
                        manager.CompleteBuildImmediately();
                }
            }
            else
            {
                while (true)
                {
                    cancellation.ThrowIfCancellationRequested();
                    bool anyBuilding = false;
                    foreach (var manager in managers)
                    {
                        if (manager != null && manager.Assembly != null && manager.Assembly.IsBuilding)
                        {
                            anyBuilding = true;
                            break;
                        }
                    }
                    if (!anyBuilding)
                        break;
                    await Task.Yield();
                }
            }

            for (int index = 0; index < managers.Length; index++)
            {
                while (mode == CharacterSpawnMode.Streaming && host.Scheduler.RemainingFrameBudgetMs < 4f)
                { cancellation.ThrowIfCancellationRequested(); await Task.Yield(); }
                cancellation.ThrowIfCancellationRequested();
                using var work = host.Scheduler.MeasureWork(mode == CharacterSpawnMode.Streaming, atomic: true);
                var manager = managers[index];
                if (manager == null || manager.Assembly == null || manager.Assembly.IsReleased || manager.Assembly.Generation != generations[index])
                    throw new OperationCanceledException("Batch character generation was released or superseded");
                if (manager.Assembly.LastBuildFailure != null) throw new InvalidOperationException("Batch character build failed", manager.Assembly.LastBuildFailure);
                spawners[index].CompleteSpawnSettings();
                manager.CompleteSpawnRequest();
            }
            // The batch's hat maps, now that it is done, unless more builds run (then at a later frame; HatPrep.LetGo).
            if (host.BuildsQuiet) HatPrep.LetGoNow();
            return spawners;
            }
            catch
            {
                foreach (var spawner in spawners)
                    if (spawner != null) { spawner.DeleteCharacter(); RuntimeObjects.Destroy(spawner.gameObject); }
                throw;
            }
        }
    }
}
