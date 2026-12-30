using UnityEngine;

namespace QFS
{
    public sealed partial class CharacterSpeech
    {
        private readonly float[] _channels = new float[SpeechPerformance.Channels];
        private readonly float[] _lineWeights = new float[FaceCaptureShapes.ArKitCount];
        private SpeechLowering _lowering;
        private FaceCaptureVisemeTable _loweredTable;
        private int _loweredRevision = -1;
        private string _loweredBody;
        private float _grant = 1f;
        private SpeechPublication _publication = SpeechPublication.NotYetShown;
        private SpeechLine _published;

        public bool HasFace => Readiness == SpeechReadiness.Ready;

        public SpeechReadiness Readiness
        {
            get
            {
                if (_capture == null || _capture.Speech != this || !_capture.isActiveAndEnabled) return SpeechReadiness.NoFace;
                var assembly = _capture.Assembly;
                if (assembly?.FaceChannels == null || assembly.FaceChannels.IsEmpty)
                    return assembly != null && assembly.IsBuilding ? SpeechReadiness.Preparing : SpeechReadiness.NoFace;
                return Lowering().Readiness(assembly.FaceChannels);
            }
        }

        private string BodyId => _capture != null && _capture.Assembly != null && _capture.Assembly.Current != null ? _capture.Assembly.Current.BodyDefinitionId : null;

        internal SpeechPublication PublicationOf(SpeechLine line)
        {
            if (line.Released) return SpeechPublication.Released;
            var readiness = Readiness;
            if (readiness == SpeechReadiness.NoFace) return SpeechPublication.NoFace;
            if (readiness == SpeechReadiness.Preparing) return SpeechPublication.Preparing;
            if (line != _published) return SpeechPublication.NotYetShown;
            return _publication == SpeechPublication.Publishing && readiness == SpeechReadiness.Partial ? SpeechPublication.Partial : _publication;
        }

        internal float SampleMouth(bool otherSourceDrivesMouth, float deltaTime, float[] arkit)
        {
            var releasing = _releasing != null && !_releasing.Released ? _releasing : null;
            var line = _current ?? releasing;
            _published = line;
            if (line == null)
            {
                _publication = SpeechPublication.NotYetShown;
                _grant = 1f;
                return 0f;
            }
            if (_capture == null || _capture.Assembly?.FaceChannels?.Deforms((int)FaceCaptureShape.JawOpen) != true)
            {
                _publication = SpeechPublication.NoFace;
                return 0f;
            }
            if (otherSourceDrivesMouth)
            {
                _publication = SpeechPublication.YieldedToOtherSource;
                _grant = 0f;
                return 0f;
            }
            if (line.Clock != SpeechClock.GameTime || line.IsListening) deltaTime = _unscaledDelta > 0f ? _unscaledDelta : deltaTime;
            if (_grant < 1f) _grant = Mathf.Min(1f, _grant + Mathf.Max(deltaTime, 0f) / SpeechLine.FadeIn);
            var contact = Compose(line, deltaTime, arkit);
            float lineEngagement = line.Engagement(contact);
            Scale(arkit, lineEngagement * _grant);
            float engagement = lineEngagement;
            bool crossfading = releasing != null && releasing != line && contact == SpeechContactKind.None;
            if (crossfading)
            {
                float releasingEngagement = Mathf.Min(releasing.Engagement(), 1f - lineEngagement);
                Compose(releasing, deltaTime, _lineWeights);
                for (int output = 0; output < FaceCaptureShapes.ArKitCount; output++) arkit[output] += _lineWeights[output] * releasingEngagement * _grant;
                engagement += releasingEngagement;
            }
            float active = Mathf.Min(1f, engagement) * _grant;
            _publication = active > 0f ? SpeechPublication.Publishing : SpeechPublication.NotYetShown;
            return active;
        }

        private SpeechContactKind Compose(SpeechLine line, float deltaTime, float[] into)
        {
            var style = line.Style != null ? line.Style : StyleOrNatural;
            if (!line.IsListening)
            {
                var contact = SpeechMouth.Compose(line.Performance, Mathf.Min(line.Time, line.Duration), style, Lowering(), _channels, into, ref line.Presentation, line.IsRecorded, line.Singing, BodyId == "male");
                if (contact == SpeechContactKind.None)
                {
                    float beam = line.BeamAt(line.Time);
                    if (beam > 0f)
                    {
                        int jaw = (int)FaceCaptureShape.JawOpen;
                        into[jaw] = Mathf.Max(into[jaw], beam * Mathf.Min(.155f * style.JawAmount, style.MaxJaw));
                        float lift = beam * .17f * style.Articulation * style.LipAmount;
                        into[(int)FaceCaptureShape.MouthUpperUpLeft] += lift;
                        into[(int)FaceCaptureShape.MouthUpperUpRight] += lift;
                    }
                }
                return contact;
            }
            line.Sample(line.Time, _channels, deltaTime);
            SpeechMouth.Shape(style, _channels, BodyId == "male");
            Lowering().Lower(_channels, into);
            return SpeechContactKind.None;
        }

        private static void Scale(float[] weights, float amount)
        {
            if (amount >= 1f) return;
            for (int output = 0; output < FaceCaptureShapes.ArKitCount; output++) weights[output] *= amount;
        }

        internal SpeechLowering Lowering()
        {
            var table = _capture != null ? _capture.Visemes : null;
            int revision = table != null ? table.Revision : 0;
            string body = BodyId;
            if (_lowering != null && table == _loweredTable && revision == _loweredRevision && body == _loweredBody) return _lowering;
            bool own = table != null && table.Weights != null;
            _lowering = new SpeechLowering(own ? table.Weights : FaceCaptureBodyDefaults.For(body).VisemeWeights());
            _loweredTable = table;
            _loweredRevision = revision;
            _loweredBody = body;
            return _lowering;
        }
    }
}
