using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    [InitializeOnLoad]
    internal sealed class CharacterEditorContext : IDisposable
    {
        private static CharacterEditorContext _current;
        private readonly CharacterRuntimeHost _host;

        static CharacterEditorContext()
        {
            CharacterRuntimeHost.EditorHostProvider = Acquire;
            CharacterRuntimeHost.ReleaseEditorHost = Release;
            CharacterCatalogCompiler.SuspendPreviews = SuspendForPublication;
            AssemblyReloadEvents.beforeAssemblyReload += () => { NoteShownCharacters(); CharacterRuntimeHost.ReleaseForDomainReload(); };
            EditorApplication.update += SpawnShownAgain;
            EditorApplication.playModeStateChanged += state => { if (state == PlayModeStateChange.ExitingEditMode) Release(); else if (state == PlayModeStateChange.ExitingPlayMode) CharacterRuntimeHost.ReleaseForDomainReload(); };
            EditorApplication.quitting += Release;
        }

        private CharacterEditorContext()
        {
            _host = CharacterRuntimeHost.CreateHost();
            EditorApplication.update += Tick;
        }

        // Characters are runtime objects and go away with a script reload. The spawners that showed one spawn again
        // afterwards, as they do when the scene is opened.
        private static void NoteShownCharacters()
        {
            if (EditorApplication.isPlaying || _current == null || _current._host == null) return;
            foreach (var actor in _current._host.RegisteredActors)
            {
                if (actor.Owner == null || actor.Current == null) continue;
                var spawner = actor.Owner.GetComponentInParent<CharacterSpawnerBase>(true);
                if (spawner != null) spawner.NoteShownBeforeReload();
            }
        }

        private static CharacterSpawnerBase[] _spawnAgain;
        private static int _spawnAgainNext;

        // A few per editor update, so a scene full of characters doesn't hold the editor up after every reload.
        private static void SpawnShownAgain()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            _spawnAgain ??= UnityFind.All<CharacterSpawnerBase>(includeInactive: false);
            double start = EditorApplication.timeSinceStartup;
            while (_spawnAgainNext < _spawnAgain.Length)
            {
                var spawner = _spawnAgain[_spawnAgainNext++];
                if (spawner == null || !spawner.TakeShownBeforeReload() || !spawner.HasRecipe) continue;
                try { spawner.SpawnCharacter(); }
                catch (Exception error) { Debug.LogException(error, spawner); }
                if (EditorApplication.timeSinceStartup - start > .02) return;
            }
            _spawnAgain = null;
            EditorApplication.update -= SpawnShownAgain;
            SceneView.RepaintAll();
        }

        private static CharacterRuntimeHost Acquire()
        {
            if (_current == null) _current = new CharacterEditorContext();
            return _current._host;
        }

        private void Tick()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;
            _host.Tick();
            _host.FrameDriver.RunFrame((float)EditorApplication.timeSinceStartup);
            _host.FrameDriver.RunLateFrame();
        }

        private static void Release()
        {
            _current?.Dispose();
            _current = null;
        }

        public void Dispose()
        {
            EditorApplication.update -= Tick;
            if (_host == null) return;
            foreach (var actor in _host.FrameDriver.Actors.ToArray())
                if (actor.Owner != null) actor.Owner.DeleteActiveCharacter();
            _host.ReleaseServices();
            UnityEngine.Object.DestroyImmediate(_host.gameObject);
        }

        private static IDisposable SuspendForPublication() => new PreviewPublication();

        private sealed class PreviewPublication : IDisposable
        {
            private readonly List<(GeneratorManager owner, RecipeSnapshot snapshot, CharacterRecipeSO recipe)> _previews
                = new List<(GeneratorManager, RecipeSnapshot, CharacterRecipeSO)>();

            public PreviewPublication()
            {
                if (!CharacterRuntimeHost.Exists) return;
                var host = CharacterRuntimeHost.Instance;
                // Every registered character, not only the frame driver's: one built on an inactive object never joins
                // the frame driver, and one whose object was deleted in edit mode (no OnDestroy there) is left behind.
                foreach (var actor in host.RegisteredActors)
                {
                    if (actor.Owner == null || actor.Owner.Assembly != actor)
                    {
                        actor.Release();
                        continue;
                    }
                    if (actor.Current == null) continue;
                    _previews.Add((actor.Owner, actor.CaptureCurrentSnapshot(), actor.Owner.ActiveRecipe));
                    actor.Owner.DeleteActiveCharacter(keepRecipes: true);
                }
                host.Scheduler.CancelAll();
                host.Service.DrainAbandoned(true);
                host.ReleaseUnusedContent();
                host.Content.Unload();
            }

            public void Dispose()
            {
                foreach (var preview in _previews)
                    if (preview.owner != null)
                        preview.owner.ApplySpawnRequest(preview.snapshot, preview.recipe, (CharacterPhysicsMode)preview.snapshot.PhysicsMode, true);
            }
        }
    }
}
