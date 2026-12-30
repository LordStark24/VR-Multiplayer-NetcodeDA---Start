using System.Collections.Generic;

namespace QFS
{
    internal sealed class FaceCapturePlaybackTimeline
    {
        private const int CheckpointInterval = 128;
        private readonly FaceCapturePerformance _performance;
        private readonly FaceCaptureLogicalSampler _sampler;
        private readonly FaceCaptureLogicalSmoother _history = new FaceCaptureLogicalSmoother();
        private readonly FaceCaptureLogicalSmoother _query = new FaceCaptureLogicalSmoother();
        private readonly FaceCaptureFrame _logical = new FaceCaptureFrame();
        private readonly FaceCaptureFrame _historyFrame = new FaceCaptureFrame();
        private int _historyIndex = -1;
        private List<FaceCaptureLogicalSmoother> _checkpoints;

        internal FaceCapturePlaybackTimeline(FaceCapturePerformance performance)
        {
            _performance = performance;
            _sampler = new FaceCaptureLogicalSampler(performance);
        }

        internal void Reset()
        {
            _historyIndex = -1;
            _history.Reset();
            _query.Reset();
        }

        internal void PrepareRandomAccess()
        {
            if (_performance.Policy.Smoothing <= 0f || _checkpoints != null) return;
            _checkpoints = new List<FaceCaptureLogicalSmoother>();
            Reset();
            for (int frame = 0; frame < _performance.FrameCount; frame++)
            {
                AdvanceHistory(frame);
                if (frame % CheckpointInterval != 0) continue;
                var checkpoint = new FaceCaptureLogicalSmoother();
                checkpoint.CopyFrom(_history);
                _checkpoints.Add(checkpoint);
            }
            Reset();
        }

        internal void Sample(float time, FaceCaptureFrame into)
        {
            _sampler.Sample(time, _logical);
            into.Clear();
            into.MergeFrom(_logical);
            float smoothing = _performance.Policy.Smoothing;
            if (smoothing <= 0f) return;
            if (_checkpoints != null)
            {
                int sourceFrame = FrameAt(time);
                int checkpoint = sourceFrame / CheckpointInterval;
                int checkpointFrame = checkpoint * CheckpointInterval;
                if (sourceFrame < 0) Reset();
                else if (_historyIndex < checkpointFrame || _historyIndex > sourceFrame)
                {
                    _history.CopyFrom(_checkpoints[checkpoint]);
                    _historyIndex = checkpointFrame;
                }
            }
            else if (_historyIndex >= 0 && time < _performance.Time(_historyIndex)) Reset();
            while (_historyIndex + 1 < _performance.FrameCount && _performance.Time(_historyIndex + 1) <= time)
            {
                AdvanceHistory(_historyIndex + 1);
            }
            _query.CopyFrom(_history);
            float delta = _historyIndex < 0 ? 0f : time - _performance.Time(_historyIndex);
            _query.Apply(into, delta, smoothing);
        }

        private void AdvanceHistory(int next)
        {
            float stamp = _performance.Time(next);
            float elapsed = _historyIndex < 0 ? 0f : stamp - _performance.Time(_historyIndex);
            _sampler.Sample(stamp, _historyFrame);
            _history.Apply(_historyFrame, elapsed, _performance.Policy.Smoothing);
            _historyIndex = next;
        }

        private int FrameAt(float time)
        {
            int low = 0, high = _performance.FrameCount;
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if (_performance.Time(middle) <= time) low = middle + 1;
                else high = middle;
            }
            return low - 1;
        }

        internal void CopyLogicalFrame(FaceCaptureFrame into)
        {
            into.Clear();
            into.MergeFrom(_logical);
        }
    }
}
