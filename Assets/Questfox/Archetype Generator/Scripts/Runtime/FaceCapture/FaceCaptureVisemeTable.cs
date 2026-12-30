using System;
using UnityEngine;

namespace QFS
{
    [CreateAssetMenu(menuName = "Archetype Generator/Face Capture/Viseme Table", fileName = "Viseme Table")]
    public sealed class FaceCaptureVisemeTable : ScriptableObject
    {
        [SerializeField] internal float[] Weights = FaceCaptureVisemeDefaults.Create();

        [NonSerialized] private int _revision;

        internal int Revision => _revision;

        public float this[FaceCaptureViseme viseme, FaceCaptureShape shape]
        {
            get => Weights[FaceCaptureVisemeDefaults.Index(viseme, shape)];
            set
            {
                if (!float.IsFinite(value) || value < 0f)
                    throw new ArgumentOutOfRangeException(nameof(value), value, "Viseme coefficients must be finite and not negative.");
                Weights[FaceCaptureVisemeDefaults.Index(viseme, shape)] = value;
                _revision++;
            }
        }

        internal void Validate()
        {
            int count = FaceCaptureShapes.VisemeCount * FaceCaptureShapes.ArKitCount;
            if (Weights == null || Weights.Length != count) throw new ArgumentException("A viseme table needs 15 by 52 coefficients.");
            for (int index = 0; index < Weights.Length; index++)
                if (!float.IsFinite(Weights[index]) || Weights[index] < 0f)
                    throw new ArgumentException("Invalid viseme coefficient " + index);
        }

        internal float[] Copy() => Weights == null ? FaceCaptureVisemeDefaults.Create() : (float[])Weights.Clone();

        private void OnValidate() => _revision++;
    }
}
