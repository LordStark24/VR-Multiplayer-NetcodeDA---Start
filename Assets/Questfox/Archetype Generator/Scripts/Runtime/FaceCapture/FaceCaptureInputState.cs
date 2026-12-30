using System;

namespace QFS
{
    internal sealed class FaceCaptureInputState
    {
        internal const double MaxLiveAgeSeconds = .25;

        private readonly FaceCaptureFrame _persistent = new FaceCaptureFrame();
        private readonly FaceCaptureFrame _live = new FaceCaptureFrame();
        private readonly FaceCaptureFrame _apiTake = new FaceCaptureFrame();
        private readonly FaceCaptureFrame _liveTake = new FaceCaptureFrame();
        private readonly FaceCaptureFrame _apiReleased = new FaceCaptureFrame();
        private readonly FaceCaptureFrame _liveReleased = new FaceCaptureFrame();

        internal event Action<FaceCaptureFrame> LiveFrameConsumed;

        internal void Consume(FaceCaptureFrameBuffer api, FaceCaptureFrameBuffer live)
        {
            var apiResult = api.TakeInto(_apiTake, _apiReleased);
            if (apiResult.Released) _persistent.Clear();
            if (apiResult.ReleasedChannels) _persistent.ReleaseChannels(_apiReleased);
            if (apiResult.HasFrame) _persistent.MergeFrom(_apiTake);
            var liveResult = live.TakeInto(_liveTake, _liveReleased);
            if (liveResult.Released) _live.Clear();
            if (liveResult.ReleasedChannels) _live.ReleaseChannels(_liveReleased);
            if (liveResult.HasFrame)
            {
                _live.MergeFrom(_liveTake);
                LiveFrameConsumed?.Invoke(_liveTake);
            }
        }

        internal void Select(FaceCaptureFrame into) => Select(into, System.Diagnostics.Stopwatch.GetTimestamp());

        internal void Select(FaceCaptureFrame into, FaceCaptureFrame playback)
        {
            Select(into);
            for (int output = 0; output < FaceCaptureShapes.OutputCount; output++)
                if (!_persistent.Provided[output] && playback.Provided[output])
                    into.Set(output, playback.Weights[output]);
            if (!_persistent.HasEyeAngles && playback.HasEyeAngles) into.SetEyeAngles(playback.LeftEye, playback.RightEye);
            if (!_persistent.HasHeadRotation && playback.HasHeadRotation) into.SetHeadRotation(playback.HeadRotation);
            if (!_persistent.HasHeadPosition && playback.HasHeadPosition) into.SetHeadPosition(playback.HeadPosition);
        }

        internal void Select(FaceCaptureFrame into, long nowTicks)
        {
            into.Clear();
            for (int output = 0; output < FaceCaptureShapes.OutputCount; output++)
            {
                if (_persistent.Provided[output])
                {
                    into.Set(output, _persistent.Weights[output], _persistent.Raw[output]);
                    continue;
                }
                if (!Fresh(_live.Provided[output], _live.ReceiptTicks[output], nowTicks)) continue;
                into.Set(output, _live.Weights[output], _live.Raw[output]);
            }
            if (_persistent.HasEyeAngles) into.SetEyeAngles(_persistent.LeftEye, _persistent.RightEye, _persistent.RawEyes);
            else if (Fresh(_live.HasEyeAngles, _live.EyeReceiptTicks, nowTicks)) into.SetEyeAngles(_live.LeftEye, _live.RightEye, _live.RawEyes);
            if (_persistent.HasHeadRotation) into.SetHeadRotation(_persistent.HeadRotation, _persistent.RawHeadRotation);
            else if (Fresh(_live.HasHeadRotation, _live.HeadRotationReceiptTicks, nowTicks)) into.SetHeadRotation(_live.HeadRotation, _live.RawHeadRotation);
            if (_persistent.HasHeadPosition) into.SetHeadPosition(_persistent.HeadPosition, _persistent.RawHeadPosition);
            else if (Fresh(_live.HasHeadPosition, _live.HeadPositionReceiptTicks, nowTicks)) into.SetHeadPosition(_live.HeadPosition, _live.RawHeadPosition);
        }

        internal void ReleasePersistent() => _persistent.Clear();

        internal void RestorePlaybackLogical(FaceCaptureFrame into, FaceCaptureFrame logical)
        {
            for (int output = 0; output < FaceCaptureShapes.OutputCount; output++)
                if (!_persistent.Provided[output] && logical.Provided[output]) into.Set(output, logical.Weights[output]);
            if (!_persistent.HasEyeAngles && logical.HasEyeAngles) into.SetEyeAngles(logical.LeftEye, logical.RightEye);
            if (!_persistent.HasHeadRotation && logical.HasHeadRotation) into.SetHeadRotation(logical.HeadRotation);
            if (!_persistent.HasHeadPosition && logical.HasHeadPosition) into.SetHeadPosition(logical.HeadPosition);
        }

        internal void ReleaseLive() => _live.Clear();

        internal bool LiveHasAny
        {
            get
            {
                if (_live.HasEyeAngles || _live.HasHeadRotation || _live.HasHeadPosition) return true;
                foreach (bool provided in _live.Provided) if (provided) return true;
                return false;
            }
        }

        private static bool Fresh(bool provided, long ticks, long nowTicks)
        {
            if (!provided) return false;
            if (ticks <= 0 || nowTicks < ticks) return false;
            return (nowTicks - ticks) / (double)System.Diagnostics.Stopwatch.Frequency <= MaxLiveAgeSeconds;
        }
    }
}
