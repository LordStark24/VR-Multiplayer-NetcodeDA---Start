using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class ColliderDependencyBindings
    {
        public sealed class Mapping
        {
            public string ChannelName;
            public int MorphIndex = -1;
            public float Multiplier = 1f;
            public float Offset;
            public bool ClampMin;
            public float Min;
            public bool ClampMax;
            public float Max;
            public Vector3 PositionScale;
            public Vector3 RotationScale;
            public Vector3 Scale;
            public float RadiusScale;
            public float HeightScale;
            internal uint LastRevision;
        }

        public sealed class BoundCollider
        {
            public Transform ColliderTransform;
            public Vector3 BaseLocalPosition;
            public Quaternion BaseLocalRotation = Quaternion.identity;
            public Vector3 BaseLocalEuler;
            public Vector3 BaseLocalScale = Vector3.one;
            public float BaseRadius;
            public float BaseHeight;
            public Action<float, float> SetSize;
            public List<Mapping> Mappings = new List<Mapping>();
            public uint LastRevision;
            public bool Dirty = true;
            public Action InputsChanged;
        }

        private readonly List<BoundCollider> _colliders = new List<BoundCollider>();
        private CharacterMorphState _morphs;

        public int Count => _colliders.Count;

        public void Bind(BoundCollider collider)
        {
            _colliders.Add(collider);
        }

        public void Clear()
        {
            _colliders.Clear();
            _morphs = null;
        }

        public void Remove(Transform transform)
        {
            _colliders.RemoveAll(collider => collider.ColliderTransform == transform);
        }

        public void RemoveDestroyed()
        {
            for (int i = _colliders.Count - 1; i >= 0; i--)
            {
                if (_colliders[i].ColliderTransform == null)
                    _colliders.RemoveAt(i);
            }
        }

        public bool NeedsUpdate(CharacterMorphState morphs)
        {
            foreach (var collider in _colliders)
            {
                if (!ReferenceEquals(_morphs, morphs)) return true;
                if (collider.Dirty) return true;
                foreach (var mapping in collider.Mappings)
                {
                    if (mapping.MorphIndex < 0)
                        continue;
                    uint revision = morphs.Revision(new MorphId(mapping.MorphIndex));
                    if (collider.Dirty || revision != mapping.LastRevision)
                        return true;
                }
            }
            return false;
        }

        public void Apply(CharacterMorphState morphs)
        {
            bool stateChanged = !ReferenceEquals(_morphs, morphs);
            _morphs = morphs;
            foreach (var collider in _colliders)
            {
                if (collider.ColliderTransform == null)
                    continue;

                bool changed = collider.Dirty || stateChanged;
                foreach (var mapping in collider.Mappings)
                {
                    if (mapping.MorphIndex < 0)
                        continue;
                    uint revision = morphs.Revision(new MorphId(mapping.MorphIndex));
                    changed |= revision != mapping.LastRevision;
                }
                if (!changed)
                    continue;

                Vector3 position = collider.BaseLocalPosition;
                Vector3 rotationEuler = collider.BaseLocalEuler;
                Vector3 scale = collider.BaseLocalScale;
                float radius = collider.BaseRadius;
                float height = collider.BaseHeight;

                foreach (var mapping in collider.Mappings)
                {
                    float value = mapping.MorphIndex >= 0 ? morphs.GetValue(new MorphId(mapping.MorphIndex)) : 0f;
                    float mapped = value * mapping.Multiplier + mapping.Offset;
                    if (mapping.ClampMin && mapped < mapping.Min)
                        mapped = mapping.Min;
                    if (mapping.ClampMax && mapped > mapping.Max)
                        mapped = mapping.Max;
                    position += Vector3.Scale(mapping.PositionScale, mapped * Vector3.one);
                    rotationEuler += mapping.RotationScale * mapped;
                    scale += mapping.Scale * mapped;
                    radius += mapping.RadiusScale * mapped;
                    height += mapping.HeightScale * mapped;
                    if (mapping.MorphIndex >= 0) mapping.LastRevision = morphs.Revision(new MorphId(mapping.MorphIndex));
                }

                collider.ColliderTransform.localPosition = position;
                collider.ColliderTransform.localRotation = collider.BaseLocalRotation * Quaternion.Euler(rotationEuler);
                collider.ColliderTransform.localScale = scale;
                collider.SetSize?.Invoke(radius, height);
                collider.Dirty = false;
                collider.InputsChanged?.Invoke();
            }
        }
    }
}
