using UnityEngine;

namespace QFS
{
    [AddComponentMenu("")]
    internal sealed class CharacterRuntimeCleanup : MonoBehaviour
    {
        private CharacterContent _content;
        private GeometryStore _store;
        private CharacterRigPool _pool;
        private ICharacterPhysicsBackend _backend;
        // FindObjectsByType does not return HideAndDontSave objects, so domain-reload cleanup needs its own list.
        private static readonly System.Collections.Generic.List<CharacterRuntimeCleanup> Pending = new System.Collections.Generic.List<CharacterRuntimeCleanup>();
        public static int PendingCount => Pending.Count;

        public static void Release(CharacterContent content, GeometryStore store, CharacterRigPool pool, ICharacterPhysicsBackend backend)
        {
            if (store.LiveLeaseCount == 0 && pool.PendingReturnCount == 0)
            {
                content.Unload(); store.ReleaseUnusedContent(); pool.ReleaseUnusedContent();
                return;
            }
            var owner = new GameObject("QFSRuntimeCleanup") { hideFlags = HideFlags.HideAndDontSave };
            if (Application.isPlaying) DontDestroyOnLoad(owner);
            var cleanup = owner.AddComponent<CharacterRuntimeCleanup>();
            cleanup._content = content; cleanup._store = store; cleanup._pool = pool; cleanup._backend = backend;
            Pending.Add(cleanup);
        }

        private void Update()
        {
            _backend?.DrainPendingCompletions();
            _pool.DrainReturns();
            if (_store.LiveLeaseCount != 0 || _pool.PendingReturnCount != 0) return;
            Finish();
            Destroy(gameObject);
        }

        private void Finish()
        {
            if (!Pending.Remove(this)) return;
            _content.Unload(); _store.ReleaseUnusedContent(); _pool.ReleaseUnusedContent();
        }

        internal static void FinishForDomainReload()
        {
            foreach (var cleanup in Pending.ToArray())
            {
                cleanup._backend?.Shutdown(true); cleanup._pool.DrainReturns(); cleanup.Finish();
                UnityEngine.Object.DestroyImmediate(cleanup.gameObject);
            }
        }
    }
}
