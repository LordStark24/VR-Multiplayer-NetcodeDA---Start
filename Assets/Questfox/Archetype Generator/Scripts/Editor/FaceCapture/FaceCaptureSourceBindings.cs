using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal sealed class FaceCaptureSourceBindings
    {
        private readonly Dictionary<int, List<EditorCurveBinding>> _candidates = new Dictionary<int, List<EditorCurveBinding>>();
        private readonly Dictionary<int, EditorCurveBinding> _selected = new Dictionary<int, EditorCurveBinding>();
        private AnimationClip _clip;

        internal static FaceCaptureSourceBindings FromClip(AnimationClip clip)
        {
            var bindings = new FaceCaptureSourceBindings { _clip = clip };
            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
            {
                if (!TryOutput(binding, out int output)) continue;
                if (!bindings._candidates.TryGetValue(output, out var candidates)) bindings._candidates[output] = candidates = new List<EditorCurveBinding>();
                candidates.Add(binding);
            }
            return bindings;
        }

        internal bool Select(int output, string path)
        {
            if (!_candidates.TryGetValue(output, out var candidates)) return false;
            foreach (var binding in candidates)
                if (binding.path == path)
                {
                    _selected[output] = binding;
                    return true;
                }
            return false;
        }

        internal IReadOnlyList<string> PathsForOutput(int output)
        {
            if (!_candidates.TryGetValue(output, out var candidates)) return Array.Empty<string>();
            var paths = new List<string>();
            foreach (var binding in candidates)
                if (!paths.Contains(binding.path)) paths.Add(binding.path);
            return paths;
        }

        internal bool TryResolve(int output, out EditorCurveBinding binding, out string error)
        {
            error = null;
            if (_selected.TryGetValue(output, out binding)) return true;
            if (!_candidates.TryGetValue(output, out var candidates) || candidates.Count == 0) return false;
            if (SameCurves(candidates))
            {
                binding = candidates[0];
                return true;
            }
            binding = default;
            error = FaceCaptureShapes.NameOf(output) + " moves differently on "
                + string.Join(" and ", candidates.Select(candidate => candidate.path))
                + ". Keep the face's curves in the clip, remove the others and convert it again.";
            return false;
        }

        // Beard, teeth and lashes usually follow the face: the same shape with the same curve on each mesh.
        private bool SameCurves(List<EditorCurveBinding> candidates)
        {
            if (candidates.Count == 1) return true;
            var first = AnimationUtility.GetEditorCurve(_clip, candidates[0]);
            foreach (var candidate in candidates.Skip(1))
            {
                var other = AnimationUtility.GetEditorCurve(_clip, candidate);
                var keys = first.keys.Concat(other.keys).ToArray();
                float tolerance = .01f * keys.Select(key => Mathf.Abs(key.value)).DefaultIfEmpty().Max();
                if (keys.Any(key => Mathf.Abs(first.Evaluate(key.time) - other.Evaluate(key.time)) > tolerance)) return false;
            }
            return true;
        }

        internal IEnumerable<int> Outputs => _candidates.Keys.OrderBy(output => output);

        internal static bool TryOutput(EditorCurveBinding binding, out int output)
        {
            output = -1;
            if (binding.type != typeof(SkinnedMeshRenderer)) return false;
            if (!binding.propertyName.StartsWith("blendShape", StringComparison.Ordinal)) return false;
            return FaceCaptureShapes.TryParse(binding.propertyName, out output);
        }
    }
}
