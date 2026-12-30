using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
#if !ENABLE_LEGACY_INPUT_MANAGER && QFS_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

namespace QFS
{
    // The Demo scene's EventSystem is baked with the classic StandaloneInputModule, which calls
    // UnityEngine.Input directly and throws InvalidOperationException in any project where Active
    // Input Handling is set to "Input System Package (New)" only. We can't bake an
    // InputSystemUIInputModule into the scene instead — that reference would show as a missing
    // script in this authoring project, since it deliberately doesn't have the Input System
    // package installed (see QFS.Runtime.asmdef's name-only "Unity.InputSystem" reference).
    // Swapping the module at runtime, guarded the same way as the rest of the pack, works
    // regardless of which input backend the importing project has chosen.
    //
    // There is a third case: "Input System Package (New)" without the package installed (Unity 6's
    // High Definition 3D template comes like that). QFS_INPUT_SYSTEM (versionDefines in
    // QFS.Runtime.asmdef) is only set when the package is there, so the pack still compiles, but no
    // input backend exists. The classic module would then throw every frame, so we switch it off and
    // tell the user once how to fix the project.
    internal static class EventSystemInputModuleBootstrap
    {
        internal const string NoInputMessage =
            "Archetype Generator: this project has no input backend, so the demo can't react to the mouse or keyboard. " +
            "Active Input Handling is set to \"Input System Package (New)\", but the Input System package isn't installed. " +
            "To fix it, install the Input System package (Package Manager, Unity Registry), " +
            "or set Edit > Project Settings > Player > Other Settings > Active Input Handling to \"Both\".";

#if !ENABLE_LEGACY_INPUT_MANAGER && !QFS_INPUT_SYSTEM
        private static bool _noInputReported;
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Init()
        {
#if !ENABLE_LEGACY_INPUT_MANAGER && !QFS_INPUT_SYSTEM
            // Reset here, not only by the domain reload, so it shows once per Play session even with
            // domain reload switched off in Enter Play Mode Options.
            _noInputReported = false;
#endif
            EnsureCompatibleInputModule();
            SceneManager.sceneLoaded += (_, _) => EnsureCompatibleInputModule();
        }

        private static void EnsureCompatibleInputModule()
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            // Old or Both: StandaloneInputModule works fine as-is.
            return;
#else
            var eventSystem = Object.FindAnyObjectByType<EventSystem>();
            if (eventSystem == null) return;

            var legacyModule = eventSystem.GetComponent<StandaloneInputModule>();
            if (legacyModule == null || !legacyModule.enabled) return;

            legacyModule.enabled = false;

#if QFS_INPUT_SYSTEM
            var newModule = eventSystem.GetComponent<InputSystemUIInputModule>();
            if (newModule == null)
            {
                newModule = eventSystem.gameObject.AddComponent<InputSystemUIInputModule>();
#if QFS_INPUT_SYSTEM_1_10
                // The module's default sends six lines per wheel notch where the classic module sends one, so
                // every scroll list in the creator jumped six times as far as it does with the classic input.
                newModule.scrollDeltaPerTick = 1f;
#endif
            }
            newModule.AssignDefaultActions();
            newModule.enabled = true;
#else
            if (_noInputReported) return;
            _noInputReported = true;
            Debug.LogWarning(NoInputMessage);
#endif
#endif
        }
    }
}
