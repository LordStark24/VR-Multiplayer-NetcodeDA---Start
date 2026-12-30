using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        sealed class SourceFrames
        {
            sealed class Frame
            {
                public float Weight;
                public int[] Index;
                public Vector3[] D, N, T;
            }

            public readonly int Revision;
            readonly Mesh _mesh;
            readonly string[] _names;
            readonly Frame[][] _frames;
            readonly Vector3[] _d, _n, _t;

            public SourceFrames(Mesh mesh, int revision)
            {
                _mesh = mesh;
                Revision = revision;
                int channels = mesh.blendShapeCount;
                _names = new string[channels];
                _frames = new Frame[channels][];
                for (int c = 0; c < channels; c++)
                {
                    _names[c] = mesh.GetBlendShapeName(c);
                    _frames[c] = new Frame[mesh.GetBlendShapeFrameCount(c)];
                }
                _d = new Vector3[mesh.vertexCount]; _n = new Vector3[_d.Length]; _t = new Vector3[_d.Length];
            }

            Frame Read(int channel, int frame)
            {
                var read = _frames[channel][frame];
                if (read != null) return read;
                _mesh.GetBlendShapeFrameVertices(channel, frame, _d, _n, _t);
                int count = 0;
                bool normals = false, tangents = false;
                for (int v = 0; v < _d.Length; v++)
                {
                    bool d = !Zero(_d[v]), n = !Zero(_n[v]), t = !Zero(_t[v]);
                    if (!d && !n && !t) continue;
                    count++; normals |= n; tangents |= t;
                }
                read = new Frame { Weight = _mesh.GetBlendShapeFrameWeight(channel, frame), Index = new int[count], D = new Vector3[count],
                    N = normals ? new Vector3[count] : null, T = tangents ? new Vector3[count] : null };
                int at = 0;
                for (int v = 0; v < _d.Length; v++)
                {
                    if (Zero(_d[v]) && Zero(_n[v]) && Zero(_t[v])) continue;
                    read.Index[at] = v; read.D[at] = _d[v];
                    if (normals) read.N[at] = _n[v];
                    if (tangents) read.T[at] = _t[v];
                    at++;
                }
                Array.Clear(_d, 0, _d.Length); Array.Clear(_n, 0, _n.Length); Array.Clear(_t, 0, _t.Length);
                _frames[channel][frame] = read;
                return read;
            }

            Frame LastOf(int channel) => Read(channel, _frames[channel].Length - 1);

            public void AddTo(int channel, float weight, Vector3[] sum)
            {
                var frame = LastOf(channel);
                float k = weight / frame.Weight;
                for (int i = 0; i < frame.Index.Length; i++) sum[frame.Index[i]] += frame.D[i] * k;
            }

            public void Last(int channel, out int[] index, out Vector3[] d, out float weight)
            {
                var frame = LastOf(channel);
                index = frame.Index; d = frame.D; weight = frame.Weight;
            }

            public void Fill(int channel, Vector3[] d, Vector3[] n, Vector3[] t, out float weight)
            {
                var frame = LastOf(channel);
                Array.Clear(d, 0, d.Length); Array.Clear(n, 0, n.Length); Array.Clear(t, 0, t.Length);
                for (int i = 0; i < frame.Index.Length; i++)
                {
                    int v = frame.Index[i];
                    d[v] = frame.D[i];
                    if (frame.N != null) n[v] = frame.N[i];
                    if (frame.T != null) t[v] = frame.T[i];
                }
                weight = frame.Weight;
            }

            public void AppendTo(Mesh target)
            {
                for (int channel = 0; channel < _frames.Length; channel++)
                    for (int at = 0; at < _frames[channel].Length; at++)
                    {
                        var frame = Read(channel, at);
                        for (int i = 0; i < frame.Index.Length; i++)
                        {
                            int v = frame.Index[i];
                            _d[v] = frame.D[i];
                            if (frame.N != null) _n[v] = frame.N[i];
                            if (frame.T != null) _t[v] = frame.T[i];
                        }
                        target.AddBlendShapeFrame(_names[channel], frame.Weight, _d, frame.N != null ? _n : null, frame.T != null ? _t : null);
                        for (int i = 0; i < frame.Index.Length; i++)
                        {
                            int v = frame.Index[i];
                            _d[v] = Vector3.zero; _n[v] = Vector3.zero; _t[v] = Vector3.zero;
                        }
                    }
            }
        }

        static void AddShape(SourceFrames frames, Mesh mesh, int shape, float weight, Vector3[] sum, Vector3[] d, Vector3[] n, Vector3[] t)
        {
            if (frames != null) frames.AddTo(shape, weight, sum);
            else AddShape(mesh, shape, weight, sum, d, n, t);
        }

        static LidMeasure MeasureLids(SourceFrames frames, Mesh mesh, Vector3[] blink, IEnumerable<int> expressions)
        {
            if (frames == null) return MeasureLids(mesh, blink, expressions);
            var m = new LidMeasure();
            float max = 0f;
            foreach (var d in blink) max = Mathf.Max(max, d.sqrMagnitude);
            if (max <= 0f) return m;
            for (int v = 0; v < blink.Length; v++)
                if (blink[v].sqrMagnitude > 0.25f * max) m.Energy += blink[v].sqrMagnitude;
            foreach (int i in expressions)
            {
                frames.Last(i, out var index, out var dv, out float weight);
                float dot = 0f;
                for (int k = 0; k < index.Length; k++)
                    if (blink[index[k]].sqrMagnitude > 0.25f * max) dot += Vector3.Dot(dv[k], blink[index[k]]);
                m.Closure[i] = dot / m.Energy * 100f / weight;
            }
            return m;
        }

        static float[] RightSides(Vector3[] vertices, Vector3 eyeL, Vector3 eyeR, Vector3 axis)
        {
            var rightSide = new float[vertices.Length];
            for (int v = 0; v < vertices.Length; v++)
                rightSide[v] = Vector3.Dot(vertices[v] - (eyeL + eyeR) * 0.5f, axis) > 0f ? 1f : 0f;
            return rightSide;
        }
    }
}
