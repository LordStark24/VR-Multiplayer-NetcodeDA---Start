using System;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal enum FaceCaptureCalibrationStep { Neutral, Centre, LookRight, LookUp, HeadRight }

    internal sealed class FaceCaptureCalibration
    {
        internal const float Seconds = 1.5f;
        internal const int MinimumFrames = 10;

        internal static readonly string[] Instructions =
        {
            "Relax your face completely and look straight at the camera.",
            "Look at the centre of the screen, head straight and relaxed.",
            "Keep your head still and look at the right edge of the screen.",
            "Keep your head still and look at the top edge of the screen.",
            "Look at the centre of the screen and turn your head to your right."
        };

        private readonly FaceCapturePerformerProfile _profile;
        private readonly FaceCaptureConnection _connection;
        private readonly double[] _weightSums = new double[FaceCaptureShapes.ArKitCount];
        private readonly int[] _weightCounts = new int[FaceCaptureShapes.ArKitCount];
        private Vector2 _eyeSum;
        private int _eyeCount;
        private Vector4 _headSum;
        private Quaternion _headFirst;
        private int _headCount;
        private Vector3 _positionSum;
        private int _positionCount;

        internal FaceCaptureCalibration(FaceCapturePerformerProfile profile, FaceCaptureConnection connection)
        {
            _profile = profile;
            _connection = connection;
        }

        internal FaceCaptureCalibrationStep Step { get; private set; }

        internal int Frames { get; private set; }

        internal void Begin(FaceCaptureCalibrationStep step)
        {
            Step = step;
            Frames = 0;
            Array.Clear(_weightSums, 0, _weightSums.Length);
            Array.Clear(_weightCounts, 0, _weightCounts.Length);
            _eyeSum = Vector2.zero;
            _eyeCount = 0;
            _headSum = Vector4.zero;
            _headCount = 0;
            _positionSum = Vector3.zero;
            _positionCount = 0;
        }

        internal void Feed(FaceCaptureRawFrame frame)
        {
            Frames++;
            for (int i = 0; i < FaceCaptureShapes.ArKitCount; i++)
            {
                if (!frame.IsProvided(i) || !frame.IsRaw(i)) continue;
                _weightSums[i] += frame.Weight(i);
                _weightCounts[i]++;
            }
            if (frame.HasEyeAngles && frame.RawEyes)
            {
                _eyeSum += (frame.LeftEye + frame.RightEye) * .5f;
                _eyeCount++;
            }
            if (frame.HasHeadRotation && frame.RawHeadRotation)
            {
                var rotation = frame.HeadRotation;
                if (_headCount == 0) _headFirst = rotation;
                if (Quaternion.Dot(_headFirst, rotation) < 0f) rotation = new Quaternion(-rotation.x, -rotation.y, -rotation.z, -rotation.w);
                _headSum += new Vector4(rotation.x, rotation.y, rotation.z, rotation.w);
                _headCount++;
            }
            if (frame.HasHeadPosition && frame.RawHeadPosition)
            {
                _positionSum += frame.HeadPosition;
                _positionCount++;
            }
        }

        internal string Finish()
        {
            switch (Step)
            {
                case FaceCaptureCalibrationStep.Neutral: return FinishNeutral();
                case FaceCaptureCalibrationStep.Centre: return FinishCentre();
                case FaceCaptureCalibrationStep.LookRight: return FinishEye(0, "horizontal", "right");
                case FaceCaptureCalibrationStep.LookUp: return FinishEye(1, "vertical", "up");
                default: return FinishHead();
            }
        }

        private string FinishNeutral()
        {
            int shapes = 0;
            for (int i = 0; i < FaceCaptureShapes.ArKitCount; i++) if (_weightCounts[i] >= MinimumFrames) shapes++;
            if (shapes == 0) return "No raw face weights arrived. Check that the source is streaming.";
            Record(_profile, "Calibrate Neutral Face");
            for (int i = 0; i < FaceCaptureShapes.ArKitCount; i++)
                if (_weightCounts[i] >= MinimumFrames) _profile.Neutral[i] = Mathf.Clamp((float)(_weightSums[i] / _weightCounts[i]), 0f, .9f);
            Stamp();
            return "Neutral face stored for " + shapes + " shapes.";
        }

        private string FinishCentre()
        {
            if (_eyeCount < MinimumFrames && _headCount < MinimumFrames) return "No eye or head data arrived. This source may not send them.";
            Record(_profile, "Calibrate Centre");
            if (_eyeCount >= MinimumFrames) _profile.GazeNeutral = _eyeSum / _eyeCount;
            if (_headCount >= MinimumFrames) _profile.HeadNeutral = MeanHead();
            if (_positionCount >= MinimumFrames) _profile.HeadPositionNeutral = _positionSum / _positionCount;
            Stamp();
            return "Centre stored.";
        }

        private string FinishEye(int component, string direction, string toward)
        {
            if (_eyeCount < MinimumFrames) return "No eye data arrived. This source may not send eye rotations.";
            float angle = (_eyeSum / _eyeCount)[component] - _profile.GazeNeutral[component];
            if (Mathf.Abs(angle) < 2f) return "No " + direction + " eye movement was detected. Look further " + toward + " and repeat.";
            if (angle > 0f) return "The " + direction + " eye direction is correct.";
            if (_connection == null) return "The eyes turn the wrong way. This source has no connection asset: flip the eye axis sign on its mapper.";
            Record(_connection, "Calibrate Eye Axis");
            var signs = _connection.EyeAxisSigns;
            if (component == 0) signs.y = -signs.y;
            else signs.x = -signs.x;
            _connection.EyeAxisSigns = signs;
            Refresh(_connection);
            return "The " + direction + " eye axis was flipped. Repeat 'Centre', then this step.";
        }

        private string FinishHead()
        {
            if (_headCount < MinimumFrames) return "No head rotation arrived. This source may not send it.";
            var relative = Quaternion.Inverse(_profile.HeadNeutral) * MeanHead();
            float yaw = Mathf.DeltaAngle(0f, relative.eulerAngles.y);
            if (Mathf.Abs(yaw) < 5f) return "No head turn was detected. Turn further and repeat.";
            if (yaw > 0f) return "The head direction is correct.";
            if (_connection == null) return "The head turns the wrong way. This source has no connection asset: flip the head axis sign on its mapper.";
            Record(_connection, "Calibrate Head Axis");
            var signs = _connection.HeadAxisSigns;
            signs.y = -signs.y;
            signs.z = -signs.z;
            _connection.HeadAxisSigns = signs;
            Refresh(_connection);
            return "The head axis was flipped. Repeat 'Centre', then this step.";
        }

        internal static void Refresh(FaceCaptureConnection connection) => connection.MarkPlaybackSettingsChanged();

        private Quaternion MeanHead()
        {
            var mean = _headSum / _headCount;
            return Quaternion.Normalize(new Quaternion(mean.x, mean.y, mean.z, mean.w));
        }

        private void Stamp() => _profile.CalibratedAt = DateTime.UtcNow.ToString("u");

        private static void Record(UnityEngine.Object target, string label)
        {
            Undo.RecordObject(target, label);
            EditorUtility.SetDirty(target);
        }
    }
}
