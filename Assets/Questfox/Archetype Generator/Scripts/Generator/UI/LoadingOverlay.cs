using System;
using System.Collections;
using UnityEngine;

namespace QFS
{
    // Generic "this is going to freeze the frame for a bit" wrapper: shows a full-screen spinner,
    // waits long enough for it to actually be rendered, then runs the (still fully synchronous)
    // heavy action and hides the spinner again. The codebase has no infrastructure to make these
    // operations non-blocking, so this doesn't remove the stutter — it just makes sure the user sees
    // a spinner appear right before it and disappear right after, instead of the UI silently
    // locking up with no feedback.
    internal class LoadingOverlay : MonoBehaviour
    {
        public static LoadingOverlay Instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnPlaySessionStart() => Instance = null;

        [SerializeField] private GameObject container;

        // Reference-counted so overlapping RunBlocking calls (e.g. one triggered from inside
        // another's callback chain) can't hide the overlay out from under a still-running caller.
        private int _activeCount;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            container.SetActive(false);
        }

        public void RunBlocking(Action action)
        {
            if (action == null) return;
            StartCoroutine(RunBlockingRoutine(action));
        }

        private IEnumerator RunBlockingRoutine(Action action)
        {
            Show();
            // Two frames: the first lets Unity actually present the frame with the spinner visible
            // before the synchronous work below freezes it; the second absorbs any layout/animator
            // catch-up from the container only just having been activated.
            yield return null;
            yield return null;

            try { action(); }
            finally { Hide(); }
        }

        public void Show()
        {
            _activeCount++;
            container.SetActive(true);
        }

        public void Hide()
        {
            _activeCount = Mathf.Max(0, _activeCount - 1);
            if (_activeCount == 0)
                container.SetActive(false);
        }
    }
}
