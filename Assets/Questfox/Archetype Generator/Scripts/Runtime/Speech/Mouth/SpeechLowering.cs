using System;
using System.Collections.Generic;

namespace QFS
{
    internal sealed class SpeechLowering
    {
        private readonly int[][] _shapes = new int[FaceCaptureShapes.VisemeCount][];
        private readonly float[][] _weights = new float[FaceCaptureShapes.VisemeCount][];

        internal SpeechLowering(float[] table)
        {
            table = Table = FaceCaptureVisemeDefaults.WithoutTongue(table);
            var shapes = new List<int>();
            var weights = new List<float>();
            for (int viseme = 0; viseme < FaceCaptureShapes.VisemeCount; viseme++)
            {
                shapes.Clear();
                weights.Clear();
                for (int shape = 0; shape < FaceCaptureShapes.ArKitCount; shape++)
                {
                    float weight = table[FaceCaptureVisemeDefaults.Index((FaceCaptureViseme)viseme, (FaceCaptureShape)shape)];
                    if (weight == 0f || shape == (int)FaceCaptureShape.JawOpen) continue;
                    if ((FaceCaptureShapes.RegionOf(shape) & FaceRegion.JawMouth) == 0)
                    {
                        ForeignColumns++;
                        continue;
                    }
                    shapes.Add(shape);
                    weights.Add(weight);
                }
                _shapes[viseme] = shapes.ToArray();
                _weights[viseme] = weights.ToArray();
            }
        }

        internal int ForeignColumns { get; }

        internal float[] Table { get; }

        internal SpeechReadiness Readiness(CharacterFaceCaptureChannels face)
        {
            if (!face.Deforms((int)FaceCaptureShape.JawOpen)) return SpeechReadiness.NoFace;
            if (!SpeechLabiodentalTarget.AvailableOn(face)) return SpeechReadiness.Partial;
            for (int viseme = (int)FaceCaptureViseme.TH; viseme < _shapes.Length; viseme++)
                foreach (int shape in _shapes[viseme])
                    if (!face.Deforms(shape)) return SpeechReadiness.Partial;
            return SpeechReadiness.Ready;
        }

        internal void Lower(float[] channels, float[] arkit)
        {
            Array.Clear(arkit, 0, FaceCaptureShapes.ArKitCount);
            arkit[(int)FaceCaptureShape.JawOpen] = channels[SpeechPerformance.Jaw];
            for (int viseme = 1; viseme < SpeechPerformance.Channels; viseme++)
            {
                float amount = channels[viseme];
                if (amount == 0f) continue;
                var shapes = _shapes[viseme];
                var weights = _weights[viseme];
                for (int entry = 0; entry < shapes.Length; entry++) arkit[shapes[entry]] += amount * weights[entry];
            }
        }
    }
}
