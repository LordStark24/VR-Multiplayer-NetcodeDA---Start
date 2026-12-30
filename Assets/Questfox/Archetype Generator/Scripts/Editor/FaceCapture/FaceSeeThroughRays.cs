using UnityEngine;

namespace QFS
{
    internal sealed class FaceSeeThroughRays
    {
        private readonly FaceRayIndex _occluders;
        private readonly FaceRayIndex _surface;
        private readonly Vector3[] _origins;
        private readonly Vector3[] _directions;
        private readonly float _reach;
        private readonly bool[] _blockedAtRest;

        internal FaceSeeThroughRays(FaceRayIndex occluders, FaceRayIndex surface, Vector3[] origins, Vector3[] directions, float reach)
        {
            _occluders = occluders;
            _surface = surface;
            _origins = origins;
            _directions = directions;
            _reach = reach;
            var rest = occluders.FirstHits(origins, directions, reach, true);
            _blockedAtRest = new bool[rest.Length];
            int baseline = 0;
            for (int i = 0; i < rest.Length; i++)
            {
                if (float.IsInfinity(rest[i])) continue;
                _blockedAtRest[i] = true;
                baseline++;
            }
            Baseline = baseline;
        }

        internal int Baseline { get; }

        internal int Count(Vector3[] occluders, Vector3[] surface)
        {
            _occluders.Update(occluders);
            _surface.Update(surface);
            var front = _occluders.FirstHits(_origins, _directions, _reach, true);
            var entered = _surface.FirstHits(_origins, _directions, _reach, false);
            int through = 0;
            for (int i = 0; i < front.Length; i++)
                if (_blockedAtRest[i] && float.IsInfinity(front[i]) && !float.IsInfinity(entered[i])) through++;
            return through;
        }
    }
}
