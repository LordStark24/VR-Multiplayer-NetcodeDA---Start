namespace QFS
{
    internal struct SpeechPresentation
    {
        private int _lastMarkPlusOne;
        private float _time;
        private SpeechContactKind _shown;

        internal SpeechContactKind Select(SpeechPerformance performance, float time)
        {
            if (_lastMarkPlusOne > 0 && time == _time) return _shown;
            if (time < _time) _lastMarkPlusOne = 0;
            int index = performance.ContactIndex(time);
            if (index < 0) return SpeechContactKind.None;
            var contacts = performance.Contacts;
            var contact = contacts[index];
            if (!contact.Estimated && _lastMarkPlusOne > 0)
            {
                if (contact.FirstMark >= _lastMarkPlusOne && index > 0)
                {
                    var previous = contacts[index - 1];
                    if (!previous.Estimated && previous.FirstMark >= _lastMarkPlusOne && time < previous.MarkEnd + SpeechCompiler.TimedContactMargin)
                        contact = previous;
                }
                else if (contact.FirstMark < _lastMarkPlusOne && index + 1 < contacts.Count)
                {
                    var next = contacts[index + 1];
                    if (!next.Estimated && time > next.MarkStart - SpeechCompiler.TimedContactMargin) contact = next;
                }
            }
            _lastMarkPlusOne = contact.LastMark + 1;
            _time = time;
            _shown = contact.Kind;
            return _shown;
        }
    }
}
