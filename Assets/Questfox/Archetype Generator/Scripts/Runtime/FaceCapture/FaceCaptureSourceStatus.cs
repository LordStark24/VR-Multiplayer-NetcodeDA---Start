namespace QFS
{
    public readonly struct FaceCaptureSourceStatus
    {
        internal FaceCaptureSourceStatus(FaceCaptureSourceState state, string message, long framesReceived, double secondsSinceFrame, long framesRejected)
        {
            State = state;
            Message = message;
            FramesReceived = framesReceived;
            SecondsSinceFrame = secondsSinceFrame;
            FramesRejected = framesRejected;
        }

        public FaceCaptureSourceState State { get; }

        public string Message { get; }

        public long FramesReceived { get; }

        public double SecondsSinceFrame { get; }

        public long FramesRejected { get; }

        public bool IsReceiving => State == FaceCaptureSourceState.Receiving;
    }
}
