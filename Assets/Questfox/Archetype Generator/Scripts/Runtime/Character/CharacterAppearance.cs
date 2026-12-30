using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class CharacterAppearance
    {
        private readonly List<CharacterMaterialBinding> _bindings = new List<CharacterMaterialBinding>();
        private readonly Dictionary<string, CharacterMaterialBinding> _byKey = new Dictionary<string, CharacterMaterialBinding>();
        private readonly Dictionary<(CharacterMaterialBinding binding, int record), AppearanceRecord> _overlayOriginals
            = new Dictionary<(CharacterMaterialBinding, int), AppearanceRecord>();
        private bool _dirty;
        private readonly List<CharacterMaterialBinding> _skinExpressionBindings = new List<CharacterMaterialBinding>();
        internal bool HasSkinExpressions => _skinExpressionBindings.Count > 0;
        internal float SkinDisplacementRadius
        {
            get
            {
                float radius = 0f;
                foreach (var binding in _bindings) radius = UnityEngine.Mathf.Max(radius, binding.SkinDisplacementRadius);
                return radius;
            }
        }

        internal void UpdateSkinExpressionBinding(CharacterMaterialBinding binding)
        {
            if (binding.DrivesSkinExpression)
            {
                if (!_skinExpressionBindings.Contains(binding)) _skinExpressionBindings.Add(binding);
            }
            else _skinExpressionBindings.Remove(binding);
        }

        internal void SetSkinExpression(Vector3 activation)
        {
            foreach (var binding in _skinExpressionBindings) binding.SetSkinExpression(activation);
        }

        public bool HasDirtyRecords => _dirty;
        public IReadOnlyList<CharacterMaterialBinding> Bindings => _bindings;

        // Renderers drawing the same material slot (the levels of one part) share its binding; each acquisition is
        // one reference, returned through RemoveBinding.
        public CharacterMaterialBinding AcquireBinding(string key, out bool created)
        {
            CharacterMaterialBinding binding = null;
            created = key == null || !_byKey.TryGetValue(key, out binding);
            if (created)
            {
                binding = new CharacterMaterialBinding { Key = key };
                Adopt(binding);
            }
            binding.References++;
            return binding;
        }

        public void RemoveBinding(CharacterMaterialBinding binding)
        {
            if (--binding.References > 0) return;
            binding.Owner?.Forget(binding);
            binding.Release();
        }

        public void TransferBinding(CharacterMaterialBinding binding, CharacterAppearance target)
        {
            if (binding.Owner == target) return;
            binding.Owner?.Forget(binding);
            target.Adopt(binding);
        }

        private void Adopt(CharacterMaterialBinding binding)
        {
            binding.Owner = this;
            _bindings.Add(binding);
            if (binding.Key != null && !_byKey.ContainsKey(binding.Key)) _byKey.Add(binding.Key, binding);
            UpdateSkinExpressionBinding(binding);
        }

        private void Forget(CharacterMaterialBinding binding)
        {
            _bindings.Remove(binding);
            _skinExpressionBindings.Remove(binding);
            if (binding.Key != null && _byKey.TryGetValue(binding.Key, out var mapped) && mapped == binding) _byKey.Remove(binding.Key);
            binding.Owner = null;
        }

        public void MarkDirty()
        {
            _dirty = true;
        }

        public void Flush()
        {
            if (!_dirty)
                return;
            for (int i = 0; i < _bindings.Count; i++)
                _bindings[i].FlushTable();
            _dirty = false;
        }

        public void SetTintOverlay(HashSet<int> partIndices, Color color)
        {
            if (partIndices == null || partIndices.Count == 0)
                return;

            bool changed = false;
            for (int i = 0; i < _bindings.Count; i++)
            {
                var binding = _bindings[i];
                foreach (var recordPart in binding.RecordParts)
                {
                    if (!partIndices.Contains(recordPart.PartIndex))
                        continue;
                    var record = binding.GetRecord(recordPart.RecordIndex);
                    if (record == null)
                        continue;
                    var key = (binding, recordPart.RecordIndex);
                    if (!_overlayOriginals.ContainsKey(key)) _overlayOriginals.Add(key, record);
                    var overlay = _overlayOriginals[key].Copy();
                    overlay.SetAllChannelsFlat(color);
                    binding.SetRecord(recordPart.RecordIndex, overlay);
                    changed = true;
                }
            }

            if (changed)
            {
                MarkDirty();
                Flush();
            }
        }

        public void ApplyEyeState(SnapshotEyeState eyes)
        {
            for (int i = 0; i < _bindings.Count; i++)
            {
                Material material = _bindings[i].Material;
                if (material != null && material.shader != null && material.shader.name == "Shader Graphs/Eye")
                    OriginalMaterialProgram.ApplyEyeState(material, eyes);
            }
        }

        public void ClearTintOverlays()
        {
            foreach (var entry in _overlayOriginals) entry.Key.binding.SetRecord(entry.Key.record, entry.Value);
            _overlayOriginals.Clear();
            MarkDirty();
            Flush();
        }

        public void ReleaseAll()
        {
            for (int i = 0; i < _bindings.Count; i++)
            {
                _bindings[i].Owner = null;
                _bindings[i].Release();
            }
            _bindings.Clear();
            _byKey.Clear();
            _overlayOriginals.Clear();
            _dirty = false;
            _skinExpressionBindings.Clear();
        }
    }
}
