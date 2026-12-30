using System;
using System.Threading;

namespace QFS
{
    internal sealed class FaceCapturePublisher : IDisposable
    {
        private readonly FaceCaptureFrameBuffer _buffer;
        private readonly long _generation;

        internal FaceCapturePublisher(FaceCaptureFrameBuffer buffer, long generation)
        {
            _buffer = buffer;
            _generation = generation;
        }

        public void Publish(FaceCaptureFrame frame) => _buffer.Publish(frame, _generation, System.Diagnostics.Stopwatch.GetTimestamp(), FaceCaptureConventions.Identity);

        internal void PublishReceived(FaceCaptureFrame frame, long receiptTicks, FaceCaptureConventions conventions) => _buffer.Publish(frame, _generation, receiptTicks, conventions);

        public void Dispose() => _buffer.CloseSource(_generation);
    }

    internal sealed class FaceCaptureFrameBuffer
    {
        private readonly object _lock = new object();
        private readonly FaceCaptureFrame _pending = new FaceCaptureFrame();
        private readonly FaceCaptureFrame _released = new FaceCaptureFrame();
        private bool _hasPending;
        private bool _hasReleased;
        private long _published;
        private long _merged;
        private long _generation;
        private bool _sourceOpen;
        private bool _releaseRequested;
        private long _sourceFrames;
        private long _lastSourceReceiptTicks;

        public long PublishedFrames => Interlocked.Read(ref _published);

        public long MergedFrames => Interlocked.Read(ref _merged);

        public void Publish(FaceCaptureFrame frame)
        {
            lock (_lock)
            {
                if (_sourceOpen) throw new InvalidOperationException("Publish through the active source handle");
                PublishCore(frame, System.Diagnostics.Stopwatch.GetTimestamp(), FaceCaptureConventions.Identity);
            }
        }

        public FaceCapturePublisher OpenSource()
        {
            lock (_lock)
            {
                if (_sourceOpen) throw new InvalidOperationException("The bound live slot already has a source");
                return OpenLocked();
            }
        }

        internal bool TryOpenSource(out FaceCapturePublisher publisher)
        {
            lock (_lock)
            {
                if (_sourceOpen)
                {
                    publisher = null;
                    return false;
                }
                publisher = OpenLocked();
                return true;
            }
        }

        private FaceCapturePublisher OpenLocked()
        {
            _generation++;
            _sourceOpen = true;
            _sourceFrames = 0;
            _lastSourceReceiptTicks = 0;
            ReleaseAllLocked();
            return new FaceCapturePublisher(this, _generation);
        }

        internal void Publish(FaceCaptureFrame frame, long generation, long receiptTicks, FaceCaptureConventions conventions)
        {
            lock (_lock)
            {
                if (!_sourceOpen || generation != _generation) return;
                PublishCore(frame, receiptTicks, conventions);
                _sourceFrames++;
                _lastSourceReceiptTicks = receiptTicks;
            }
        }

        private void PublishCore(FaceCaptureFrame frame, long receiptTicks, FaceCaptureConventions conventions)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            frame.ValidateProvided();
            if (_hasPending) Interlocked.Increment(ref _merged);
            _pending.MergeFrom(frame);
            if (frame.HasEyeAngles) _pending.SetEyeAngles(conventions.EyeAngles(frame.LeftEye), conventions.EyeAngles(frame.RightEye), frame.RawEyes);
            if (frame.HasHeadRotation) _pending.HeadRotation = conventions.HeadRotation(frame.HeadRotation.normalized);
            _pending.StampProvided(frame, receiptTicks);
            _hasPending = true;
            Interlocked.Increment(ref _published);
        }

        internal void ReadSource(out long frames, out long lastReceiptTicks)
        {
            lock (_lock)
            {
                frames = _sourceFrames;
                lastReceiptTicks = _lastSourceReceiptTicks;
            }
        }

        internal void CloseSource(long generation)
        {
            lock (_lock)
            {
                if (!_sourceOpen || generation != _generation) return;
                _sourceOpen = false;
                _generation++;
                ReleaseAllLocked();
            }
        }

        internal void RequestRelease()
        {
            lock (_lock) ReleaseAllLocked();
        }

        internal void Release(int output)
        {
            if (output < 0 || output >= FaceCaptureShapes.OutputCount) throw new ArgumentOutOfRangeException(nameof(output), output, "Not a face capture output");
            lock (_lock)
            {
                _pending.Provided[output] = false;
                _pending.Weights[output] = 0f;
                _released.Provided[output] = true;
                _hasReleased = true;
            }
        }

        internal void Release(FaceCapturePoses poses)
        {
            lock (_lock)
            {
                _pending.ReleasePoses(poses);
                _released.MarkPoses(poses);
                _hasReleased = true;
            }
        }

        internal void Release(FaceCaptureFrame channels)
        {
            lock (_lock)
            {
                _pending.ReleaseChannels(channels);
                _released.MergeFrom(channels);
                _hasReleased = true;
            }
        }

        private void ReleaseAllLocked()
        {
            _pending.Clear();
            _hasPending = false;
            _released.Clear();
            _hasReleased = false;
            _releaseRequested = true;
        }

        internal bool TryTake(FaceCaptureFrame into) => TakeInto(into, null).HasFrame;

        internal readonly struct Receipt
        {
            internal readonly bool HasFrame;
            internal readonly bool Released;
            internal readonly bool ReleasedChannels;

            internal Receipt(bool hasFrame, bool released, bool releasedChannels)
            {
                HasFrame = hasFrame;
                Released = released;
                ReleasedChannels = releasedChannels;
            }
        }

        internal Receipt TakeInto(FaceCaptureFrame into, FaceCaptureFrame released)
        {
            lock (_lock)
            {
                bool releasedAll = _releaseRequested;
                bool releasedChannels = _hasReleased;
                _releaseRequested = false;
                if (releasedChannels)
                {
                    released?.Clear();
                    released?.MergeFrom(_released);
                    _released.Clear();
                    _hasReleased = false;
                }
                if (!_hasPending) return new Receipt(false, releasedAll, releasedChannels);
                into.Clear();
                into.MergeFrom(_pending);
                _pending.Clear();
                _hasPending = false;
                return new Receipt(true, releasedAll, releasedChannels);
            }
        }

        internal void Discard()
        {
            lock (_lock)
            {
                _pending.Clear();
                _hasPending = false;
            }
        }
    }
}
