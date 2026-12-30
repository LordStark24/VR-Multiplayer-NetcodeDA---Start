using System;
using System.Collections.Generic;

namespace QFS
{
    internal sealed class SpeechTimeWarp
    {
        private readonly List<float> _sources = new List<float>();
        private readonly List<float> _targets = new List<float>();

        internal void Add(float source, float target)
        {
            int last = _sources.Count - 1;
            _sources.Add(last < 0 ? source : Math.Max(_sources[last], source));
            _targets.Add(last < 0 ? target : Math.Max(_targets[last], target));
        }

        internal float Map(float time)
        {
            int count = _sources.Count;
            if (count == 0) return time;
            int after = 0, end = count;
            while (after < end)
            {
                int mid = (after + end) / 2;
                if (_sources[mid] <= time) after = mid + 1;
                else end = mid;
            }
            if (after == 0) return Math.Max(0f, _targets[0] + time - _sources[0]);
            if (after == count) return _targets[count - 1] + time - _sources[count - 1];
            float from = _sources[after - 1], to = _sources[after];
            return _targets[after - 1] + (time - from) / (to - from) * (_targets[after] - _targets[after - 1]);
        }
    }
}
