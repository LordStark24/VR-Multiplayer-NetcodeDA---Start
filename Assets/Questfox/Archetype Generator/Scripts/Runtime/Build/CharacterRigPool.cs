using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class CharacterRigPool
    {
        public const int MaxShellsPerBody = 32;

        private readonly Dictionary<int, List<GameObject>> _shells = new Dictionary<int, List<GameObject>>();
        private const string Untagged = "Untagged";

        // A body as it left the prefab, put back before the next character gets it.
        private sealed class Original
        {
            public Transform[] Transforms;
            public Vector3[] Positions, Scales;
            public Quaternion[] Rotations;
            public int[] Layers;
            public string[] Tags;
            public bool[] Active;
            public readonly List<Component> Components = new List<Component>();
            public Avatar Avatar;
            public float Speed;
            public AnimatorCullingMode CullingMode;
            public AnimatorUpdateMode UpdateMode;
            public bool ApplyRootMotion, FireEvents, StabilizeFeet, KeepState;
        }

        private readonly Dictionary<GameObject, Original> _originals = new Dictionary<GameObject, Original>();
        private readonly List<Component> _components = new List<Component>();
        // In Play mode the last character's own renderers are destroyed at the end of the frame, so a body that still
        // holds something on its return is looked at again in a later frame.
        private readonly List<(GameObject shell, CompiledBody body, int frame)> _toInspect = new List<(GameObject, CompiledBody, int)>();
        private string _pooledCatalogHash;
        private readonly Transform _poolRoot;
        private readonly List<(GameObject shell, CompiledBody body, ICharacterPhysicsLease fence, string version)> _pendingReturns
            = new List<(GameObject, CompiledBody, ICharacterPhysicsLease, string)>();
        public int PendingReturnCount => _pendingReturns.Count;
        private int _returnCursor;
        private bool _shuttingDown;

        public CharacterRigPool(Transform poolRoot)
        {
            _poolRoot = poolRoot;
        }

        public int PooledShellCount
        {
            get
            {
                int total = _toInspect.Count;
                foreach (var pair in _shells)
                    total += pair.Value.Count;
                return total;
            }
        }

        public GameObject Rent(CompiledBody body, Transform parent)
        {
            if (!_shells.TryGetValue(body.BodyOrdinal, out var ready) || ready.Count == 0) InspectOne(body.BodyOrdinal);
            if (_shells.TryGetValue(body.BodyOrdinal, out var list))
            {
                while (list.Count > 0)
                {
                    GameObject shell = list[list.Count - 1];
                    list.RemoveAt(list.Count - 1);
                    if (shell == null)
                        continue;
                    shell.transform.SetParent(parent, false);
                    shell.SetActive(true);
                    return shell;
                }
            }
            GameObject instance = UnityEngine.Object.Instantiate(body.RigShellPrefab, parent, false);
            if (!Application.isPlaying) instance.hideFlags = HideFlags.DontSave;
            instance.SetActive(true);
            IdleHands.Ensure(instance.GetComponentInChildren<Animator>(true)); // the idle's forearm twist (Play mode only)
            CaptureOriginal(instance);
            return instance;
        }

        public void Return(GameObject shell, CompiledBody body, ICharacterPhysicsLease fence = null, string catalogHash = null)
        {
            if (shell == null)
                return;
            if (fence != null && fence.HasPendingDestruction)
            {
                shell.transform.SetParent(_shuttingDown ? null : _poolRoot, false);
                shell.SetActive(false);
                _pendingReturns.Add((shell, body, fence, catalogHash));
                return;
            }
            if (_shuttingDown)
            {
                DestroyShell(shell);
                return;
            }
            if (catalogHash != null && catalogHash != _pooledCatalogHash)
            {
                DestroyShell(shell);
                return;
            }
            shell.transform.SetParent(_poolRoot, false);
            shell.SetActive(false);
            if (IsUnchanged(shell)) Keep(shell, body);
            else if (Application.isPlaying) _toInspect.Add((shell, body, Time.frameCount));
            else DestroyShell(shell);
        }

        private void Keep(GameObject shell, CompiledBody body)
        {
            if (!_shells.TryGetValue(body.BodyOrdinal, out var list))
            {
                list = new List<GameObject>();
                _shells[body.BodyOrdinal] = list;
            }
            if (list.Count >= MaxShellsPerBody)
            {
                DestroyShell(shell);
                return;
            }
            Restore(shell, body);
            list.Add(shell);
        }

        // One body looked at again per frame, or, when a character needs one now, until one of its kind can be used.
        private void InspectOne(int neededOrdinal)
        {
            for (int index = _toInspect.Count - 1; index >= 0; index--)
            {
                var entry = _toInspect[index];
                if (entry.frame == Time.frameCount || neededOrdinal >= 0 && entry.body.BodyOrdinal != neededOrdinal) continue;
                _toInspect.RemoveAt(index);
                bool unchanged = entry.shell != null && IsUnchanged(entry.shell);
                if (unchanged) Keep(entry.shell, entry.body);
                else DestroyShell(entry.shell);
                if (unchanged || neededOrdinal < 0) return;
            }
        }

        public void BeginShutdown() => _shuttingDown = true;

        public void InvalidateVersion(string catalogHash)
        {
            if (string.Equals(_pooledCatalogHash, catalogHash, StringComparison.Ordinal))
                return;
            foreach (var pair in _shells)
            {
                foreach (var shell in pair.Value)
                {
                    if (shell != null) DestroyShell(shell);
                }
            }
            _shells.Clear();
            foreach (var entry in _toInspect) if (entry.shell != null) DestroyShell(entry.shell);
            _toInspect.Clear();
            _pooledCatalogHash = catalogHash;
        }

        public int ReleaseUnusedContent()
        {
            if (_pendingReturns.Count != 0) throw new InvalidOperationException("Rig reset requested with pending physics destruction");
            int destroyed = PooledShellCount;
            foreach (var pair in _shells)
            {
                foreach (var shell in pair.Value)
                {
                    if (shell != null) DestroyShell(shell);
                }
            }
            _shells.Clear();
            foreach (var entry in _toInspect) if (entry.shell != null) DestroyShell(entry.shell);
            _toInspect.Clear();
            return destroyed;
        }

        public void DrainReturns()
        {
            for (int index = _pendingReturns.Count - 1; index >= 0; index--)
            {
                var pending = _pendingReturns[index];
                if (pending.fence.HasPendingDestruction) continue;
                _pendingReturns.RemoveAt(index);
                Return(pending.shell, pending.body, catalogHash: pending.version);
            }
        }

        public void DrainReturnOne()
        {
            InspectOne(-1);
            if (_pendingReturns.Count == 0) return;
            if (_returnCursor >= _pendingReturns.Count) _returnCursor = 0;
            var pending = _pendingReturns[_returnCursor];
            if (pending.fence.HasPendingDestruction) { _returnCursor++; return; }
            _pendingReturns.RemoveAt(_returnCursor);
            Return(pending.shell, pending.body, catalogHash: pending.version);
        }

        // Objects or components a game added (a sword in the hand, ragdoll parts, a script) or took away: such a body
        // is not used again. The hands' idle motion is our own and stays.
        private bool IsUnchanged(GameObject root)
        {
            if (!_originals.TryGetValue(root, out var original)) return false;
            root.GetComponentsInChildren(true, _components);
            int next = 0;
            bool same = true;
            foreach (var component in _components)
            {
                if (component is IdleHandMotion) continue;
                if (component == null || next >= original.Components.Count || original.Components[next] != component) { same = false; break; }
                next++;
            }
            _components.Clear();
            return same && next == original.Components.Count;
        }

        private void CaptureOriginal(GameObject root)
        {
            var original = new Original { Transforms = root.GetComponentsInChildren<Transform>(true) };
            root.GetComponentsInChildren(true, original.Components);
            int count = original.Transforms.Length;
            original.Positions = new Vector3[count];
            original.Rotations = new Quaternion[count];
            original.Scales = new Vector3[count];
            original.Layers = new int[count];
            original.Tags = new string[count];
            original.Active = new bool[count];
            for (int i = 0; i < count; i++)
            {
                var bone = original.Transforms[i];
                original.Positions[i] = bone.localPosition;
                original.Rotations[i] = bone.localRotation;
                original.Scales[i] = bone.localScale;
                original.Layers[i] = bone.gameObject.layer;
                original.Tags[i] = bone.CompareTag(Untagged) ? Untagged : bone.tag;
                original.Active[i] = bone.gameObject.activeSelf;
            }
            var animator = root.GetComponentInChildren<Animator>(true);
            if (animator != null)
            {
                original.Avatar = animator.avatar;
                original.Speed = animator.speed;
                original.CullingMode = animator.cullingMode;
                original.UpdateMode = animator.updateMode;
                original.ApplyRootMotion = animator.applyRootMotion;
                original.FireEvents = animator.fireEvents;
                original.StabilizeFeet = animator.stabilizeFeet;
                original.KeepState = animator.keepAnimatorStateOnDisable;
            }
            _originals[root] = original;
        }

        private void Restore(GameObject root, CompiledBody body)
        {
            var original = _originals[root];
            for (int i = 0; i < original.Transforms.Length; i++)
            {
                var bone = original.Transforms[i];
                bone.localPosition = original.Positions[i];
                bone.localRotation = original.Rotations[i];
                bone.localScale = original.Scales[i];
                var owner = bone.gameObject;
                if (owner.layer != original.Layers[i]) owner.layer = original.Layers[i];
                if (!owner.CompareTag(original.Tags[i])) owner.tag = original.Tags[i];
                if (i > 0 && owner.activeSelf != original.Active[i]) owner.SetActive(original.Active[i]); // 0: the pool's own switch
            }
            var animator = root.GetComponentInChildren<Animator>(true);
            if (animator == null) return;
            animator.speed = original.Speed;
            animator.cullingMode = original.CullingMode;
            animator.updateMode = original.UpdateMode;
            animator.applyRootMotion = original.ApplyRootMotion;
            animator.fireEvents = original.FireEvents;
            animator.stabilizeFeet = original.StabilizeFeet;
            animator.keepAnimatorStateOnDisable = original.KeepState;
            if (body == null || body.BodyController == null) return;
            animator.enabled = body.RigShellPrefab.GetComponentInChildren<Animator>(true).enabled;
            if (animator.avatar != original.Avatar) animator.avatar = original.Avatar;
            animator.runtimeAnimatorController = body.BodyController;
            animator.Rebind();
        }

        private void DestroyShell(GameObject shell)
        {
            _originals.Remove(shell);
            RuntimeObjects.Destroy(shell);
        }
    }
}
