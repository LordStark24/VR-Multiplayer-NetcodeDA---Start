using System;
using System.Diagnostics;
using System.Threading;

namespace QFS
{
    internal enum FaceCaptureReceiverState { Stopped, Connecting, Streaming, Waiting, Failed }

    internal abstract class FaceCaptureReceiver : IDisposable
    {
        private readonly object _lock = new object();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private sealed class Subscriber
        {
            internal readonly FaceCapturePublisher Publisher;
            internal readonly string Actor;
            internal readonly FaceCaptureConventions Conventions;

            internal Subscriber(FaceCapturePublisher publisher, string actor, FaceCaptureConventions conventions)
            {
                Publisher = publisher;
                Actor = actor;
                Conventions = conventions;
            }
        }

        private Subscriber[] _subscribers = Array.Empty<Subscriber>();
        private Thread _thread;
        private volatile bool _stopping;
        private volatile FaceCaptureReceiverState _state = FaceCaptureReceiverState.Stopped;
        private volatile string _status = "Stopped";
        private long _framesReceived;
        private long _framesRejected;
        private long _lastFrameMilliseconds = -1;
        private long _packetReceiptTicks;

        protected FaceCaptureReceiver(FaceCaptureConnection connection)
        {
            Key = connection.Key;
            Address = connection.Address ?? string.Empty;
            Port = connection.EffectivePort;
            RequestedFps = connection.RequestedFps;
        }

        public string Key { get; }

        public string Address { get; }

        public int Port { get; }

        public int RequestedFps { get; }

        public FaceCaptureReceiverState State => _state;

        public string Status => _status;

        public long FramesReceived => Interlocked.Read(ref _framesReceived);

        public long FramesRejected => Interlocked.Read(ref _framesRejected);

        public double SecondsSinceFrame
        {
            get
            {
                long last = Interlocked.Read(ref _lastFrameMilliseconds);
                return last < 0 ? double.PositiveInfinity : (_clock.ElapsedMilliseconds - last) / 1000.0;
            }
        }

        protected bool Stopping => _stopping;

        protected double Now => _clock.Elapsed.TotalSeconds;

        internal void Subscribe(FaceCapturePublisher publisher, string actor, FaceCaptureConventions conventions)
        {
            lock (_lock)
            {
                var next = new Subscriber[_subscribers.Length + 1];
                Array.Copy(_subscribers, next, _subscribers.Length);
                next[_subscribers.Length] = new Subscriber(publisher, actor ?? string.Empty, conventions);
                Volatile.Write(ref _subscribers, next);
            }
        }

        internal void Unsubscribe(FaceCapturePublisher publisher)
        {
            lock (_lock)
            {
                int index = -1;
                for (int i = 0; i < _subscribers.Length; i++)
                    if (_subscribers[i].Publisher == publisher) index = i;
                if (index < 0) return;
                var next = new Subscriber[_subscribers.Length - 1];
                Array.Copy(_subscribers, 0, next, 0, index);
                Array.Copy(_subscribers, index + 1, next, index, next.Length - index);
                Volatile.Write(ref _subscribers, next);
            }
        }

        internal void SetConventions(FaceCapturePublisher publisher, FaceCaptureConventions conventions)
        {
            lock (_lock)
            {
                for (int i = 0; i < _subscribers.Length; i++)
                {
                    if (_subscribers[i].Publisher != publisher) continue;
                    var next = (Subscriber[])_subscribers.Clone();
                    next[i] = new Subscriber(publisher, _subscribers[i].Actor, conventions);
                    Volatile.Write(ref _subscribers, next);
                    return;
                }
            }
        }

        internal void Start()
        {
            lock (_lock)
            {
                SetState(FaceCaptureReceiverState.Connecting, "Starting");
                _thread = new Thread(Main) { IsBackground = true, Name = "QFS Face Capture " + Key };
                _thread.Start();
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                _stopping = true;
                foreach (var subscriber in Volatile.Read(ref _subscribers)) subscriber.Publisher.Dispose();
                if (_thread != null && _thread.IsAlive && !_thread.Join(1000))
                {
                    SetState(FaceCaptureReceiverState.Failed, "Receiver did not stop within one second; port remains owned.");
                    return;
                }
                _thread = null;
                SetState(FaceCaptureReceiverState.Stopped, "Stopped");
            }
        }

        protected abstract void Run();

        protected void SetState(FaceCaptureReceiverState state, string status)
        {
            _state = state;
            _status = status;
        }

        protected void Reject() => Interlocked.Increment(ref _framesRejected);

        protected void StampDatagramReceipt() => _packetReceiptTicks = Stopwatch.GetTimestamp();

        protected void Received()
        {
            Interlocked.Increment(ref _framesReceived);
            Interlocked.Exchange(ref _lastFrameMilliseconds, _clock.ElapsedMilliseconds);
        }

        protected void Deliver(FaceCaptureFrame frame, string actor, bool first)
        {
            var subscribers = Volatile.Read(ref _subscribers);
            for (int i = 0; i < subscribers.Length; i++)
            {
                string wanted = subscribers[i].Actor;
                bool match = wanted.Length == 0 ? first : actor != null && string.Equals(wanted, actor, StringComparison.OrdinalIgnoreCase);
                if (match) subscribers[i].Publisher.PublishReceived(frame, _packetReceiptTicks, subscribers[i].Conventions);
            }
        }

        private void Main()
        {
            try
            {
                Run();
            }
            catch (Exception exception)
            {
                SetState(FaceCaptureReceiverState.Failed, exception.Message);
                Interlocked.Increment(ref _framesRejected);
            }
        }
    }
}
