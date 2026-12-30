using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;

namespace QFS
{
    internal sealed class FaceCaptureBuild
    {
        private readonly float[] _visemes;
        private readonly string[] _excludedDefinitions;

        public readonly string Signature;
        public readonly string GeometrySignature;

        public FaceCaptureBuild(float[] visemes, IEnumerable<string> excludedDefinitions)
        {
            if (visemes != null)
            {
                if (visemes.Length != FaceCaptureShapes.VisemeCount * FaceCaptureShapes.ArKitCount)
                    throw new ArgumentException("A viseme table holds " + FaceCaptureShapes.VisemeCount * FaceCaptureShapes.ArKitCount + " weights", nameof(visemes));
                foreach (float value in visemes)
                    if (!float.IsFinite(value)) throw new ArgumentException("Viseme weights must be finite", nameof(visemes));
                _visemes = FaceCaptureVisemeDefaults.WithoutTongue(visemes);
            }
            _excludedDefinitions = (excludedDefinitions ?? Array.Empty<string>()).Where(id => !string.IsNullOrEmpty(id)).Distinct()
                .OrderBy(id => id, StringComparer.Ordinal).ToArray();
            var builder = new StringBuilder("fc:");
            var identity = _visemes ?? FaceCaptureVisemeDefaults.Create();
            foreach (float value in identity) builder.Append(GeometryKey.CanonicalFloat(value).ToString("R", CultureInfo.InvariantCulture)).Append(',');
            GeometrySignature = "fc" + Hash128.Compute(builder.ToString());
            builder.Append(_visemes == null ? "#body-defaults#" : "#explicit-table#");
            foreach (string id in _excludedDefinitions) builder.Append(id).Append(',');
            Signature = "fc" + Hash128.Compute(builder.ToString());
        }

        public bool Excludes(string definitionId) =>
            definitionId != null && Array.BinarySearch(_excludedDefinitions, definitionId, StringComparer.Ordinal) >= 0;

        internal float VisemeWeight(int index) => _visemes[index];

        internal float VisemeWeight(int viseme, int shape) => _visemes[viseme * FaceCaptureShapes.ArKitCount + shape];

        internal float VisemeWeight(FaceCaptureViseme viseme, FaceCaptureShape shape) =>
            _visemes[FaceCaptureVisemeDefaults.Index(viseme, shape)];

        internal bool HasVisemes => _visemes != null;

        public FaceCaptureBuild ForBody(string bodyDefinitionId)
        {
            return _visemes != null ? this : new FaceCaptureBuild(FaceCaptureBodyDefaults.For(bodyDefinitionId).VisemeWeights(), _excludedDefinitions);
        }
    }
}
