using System;
using System.Threading;
using System.Threading.Tasks;

namespace QFS
{
    internal sealed class SpeechClipPreparation
    {
        private Task<SpeechTicket> _running;
        private SpeechClipInputs _runningInputs;
        private SpeechClipInputs _queued;
        private SpeechClipInputs _failed;

        internal SpeechTicket Published { get; private set; }

        internal SpeechClipInputs PublishedInputs { get; private set; }

        internal int Superseded { get; private set; }

        internal Exception Failure { get; private set; }

        internal bool IsPreparing => _running != null;

        internal SpeechTicket For(SpeechClip clip, CharacterSpeech speech, bool preview, out SpeechClipInputs inputs)
        {
            Poll(clip);
            if (PublishedInputs == null || !PublishedInputs.Matches(clip, speech))
            {
                if (preview && PublishedInputs != null && ReferenceEquals(PublishedInputs.Speech, speech)) Request(clip, speech);
                else
                {
                    Publish(new SpeechClipInputs(clip, speech), null);
                    if (preview) SpeechClip.RaisePrepared(clip);
                }
            }
            inputs = PublishedInputs;
            return Published;
        }

        internal void Poll(SpeechClip clip)
        {
            if (_running == null || !_running.IsCompleted) return;
            var task = _running;
            var inputs = _runningInputs;
            var queued = _queued;
            _running = null;
            _runningInputs = null;
            _queued = null;
            if (!inputs.Matches(clip, inputs.Speech) || PublishedInputs != null && !ReferenceEquals(PublishedInputs.Speech, inputs.Speech))
            {
                if (task.IsFaulted) task.Exception.Handle(error => true);
                Superseded++;
            }
            else if (task.IsFaulted)
            {
                Failure = task.Exception.GetBaseException();
                _failed = inputs;
            }
            else if (PublishedInputs == null || !PublishedInputs.Matches(clip, inputs.Speech)) Publish(inputs, task.Result);
            if (queued != null && (PublishedInputs == null || !PublishedInputs.Matches(clip, queued.Speech))) Start(clip, new SpeechClipInputs(clip, queued.Speech));
            if (task.IsFaulted || ReferenceEquals(PublishedInputs, inputs)) SpeechClip.RaisePrepared(clip);
        }

        private void Request(SpeechClip clip, CharacterSpeech speech)
        {
            if (_failed != null && _failed.Matches(clip, speech)) return;
            if (_running == null)
            {
                Start(clip, new SpeechClipInputs(clip, speech));
                return;
            }
            if (_runningInputs.Matches(clip, speech) || (_queued != null && _queued.Matches(clip, speech))) return;
            if (_queued != null) Superseded++;
            _queued = new SpeechClipInputs(clip, speech);
        }

        private void Start(SpeechClip clip, SpeechClipInputs inputs)
        {
            _runningInputs = inputs;
            _running = SpeechTicket.PrepareAsync(inputs.Text, inputs.Options);
            var context = SynchronizationContext.Current;
            if (context != null) _running.ConfigureAwait(false).GetAwaiter().OnCompleted(() => context.Post(Finish, clip));
        }

        private void Publish(SpeechClipInputs inputs, SpeechTicket ticket)
        {
            Published = ticket ?? SpeechTicket.Prepare(inputs.Text, inputs.Options);
            PublishedInputs = inputs;
            Failure = null;
            _failed = null;
        }

        private void Finish(object state)
        {
            var clip = (SpeechClip)state;
            if (clip != null) Poll(clip);
        }
    }
}
