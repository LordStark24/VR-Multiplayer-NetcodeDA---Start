using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Jobs;

namespace QFS
{
    [DefaultExecutionOrder(10000), AddComponentMenu("")]
    internal sealed class CharacterFrameDriver : MonoBehaviour
    {
        private readonly List<CharacterAssembly> _actors = new List<CharacterAssembly>();
        private readonly List<CharacterAssembly> _pendingRegister = new List<CharacterAssembly>();
        private readonly List<CharacterAssembly> _pendingUnregister = new List<CharacterAssembly>();
        private bool _iterating;

        public int RegisteredCount => _actors.Count + _pendingRegister.Count;
        internal IReadOnlyList<CharacterAssembly> Actors => _actors;

        public void Register(CharacterAssembly assembly)
        {
            _pendingUnregister.Remove(assembly);
            if (_iterating)
            {
                if (!_pendingRegister.Contains(assembly))
                    _pendingRegister.Add(assembly);
                return;
            }
            if (!_actors.Contains(assembly))
                _actors.Add(assembly);
        }

        public void Unregister(CharacterAssembly assembly)
        {
            _pendingRegister.Remove(assembly);
            if (_iterating)
            {
                if (!_pendingUnregister.Contains(assembly))
                    _pendingUnregister.Add(assembly);
                return;
            }
            _actors.Remove(assembly);
        }

        public void UnregisterAll()
        {
            _actors.Clear();
            _pendingRegister.Clear();
            _pendingUnregister.Clear();
        }

        public void ReleaseAll()
        {
            FlushPending();
            var actors = _actors.ToArray();
            foreach (var actor in actors) actor.Release();
            UnregisterAll();
        }

        private void Update()
        {
            RunFrame(Time.time);
        }

        public void RunFrame(float now)
        {
            FlushPending();
            if (HatStyleRuntime.Enabled) CharacterRuntimeHost.Instance.DrainHatStyles();
            _iterating = true;
            try
            {
                for (int i = 0; i < _actors.Count; i++)
                {
                    CharacterAssembly actor = _actors[i];
                    if (actor != null)
                    {
                        try
                        {
                            if (actor.AttachedCapture != null) actor.SuppressEmotions = actor.AttachedCapture.ReplacesEmotions;
                            actor.RunExpressionFrame(now);
                        }
                        catch (Exception error) { ReportOnce(actor, error); }
                    }
                }
            }
            finally
            {
                _iterating = false;
                FlushPending();
            }
        }

        private void LateUpdate()
        {
            RunLateFrame();
        }

        public void RunLateFrame()
        {
            FlushPending();
            _iterating = true;
            try
            {
                var fence = default(JobHandle);
                for (int i = 0; i < _actors.Count; i++)
                {
                    CharacterAssembly actor = _actors[i];
                    if (actor != null)
                    {
                        try { fence = JobHandle.CombineDependencies(fence, actor.ScheduleLateFrame()); }
                        catch (Exception error) { ReportOnce(actor, error); }
                    }
                }
                fence.Complete();
                for (int i = 0; i < _actors.Count; i++)
                {
                    try { _actors[i].PublishLateFrame(); }
                    catch (Exception error) { ReportOnce(_actors[i], error); }
                }
            }
            finally
            {
                _iterating = false;
                FlushPending();
            }
        }

        // One character's fault (a renderer or bone a script took away) must not stop the characters after it.
        private static void ReportOnce(CharacterAssembly actor, Exception error)
        {
            if (actor.FrameFaultReported) return;
            actor.FrameFaultReported = true;
            var owner = actor.Owner;
            Debug.LogError($"[Archetype Generator] '{(owner != null ? owner.name : "A character")}' could not update its face or detail levels. Usually a script changed "
                + "or removed one of its renderers, materials or bones; spawn the character again to repair it. Other characters are not affected. "
                + "(Shown once for this character.)\n" + error, owner);
        }

        private void FlushPending()
        {
            for (int index = _actors.Count - 1; index >= 0; index--)
                if (_actors[index].Owner == null) _actors[index].Release();
            for (int i = 0; i < _pendingUnregister.Count; i++)
                _actors.Remove(_pendingUnregister[i]);
            _pendingUnregister.Clear();
            for (int i = 0; i < _pendingRegister.Count; i++)
            {
                if (!_actors.Contains(_pendingRegister[i]))
                    _actors.Add(_pendingRegister[i]);
            }
            _pendingRegister.Clear();
        }
    }
}
