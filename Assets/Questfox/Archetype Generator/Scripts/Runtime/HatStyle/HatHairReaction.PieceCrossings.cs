using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    internal static partial class HatHairReaction
    {
        [BurstCompile]
        struct PieceCrossings : IDisposable
        {
            const int Open = 0, Inside = 1, Outside = 2, OnSurface = 3, ShallowInside = 4;
            const float InnerClearance = .0005f;

            NativeArray<Vector3> _points, _placed;
            NativeArray<int2> _edges, _pairs;
            NativeArray<int> _starts, _neighbours;
            NativeArray<float> _open, _under, _ownedOpen, _ownedUnder;
            NativeArray<float2> _height;
            NativeArray<int2> _side;
            Matrix4x4 _frame, _toHat;
            Vector3 _pivot, _shift;
            Quaternion _turn;
            float _scale, _hatScale;
            int _count, _allowed, _deep;

            internal PieceCrossings(PieceTopology piece, Field field, float scale)
            {
                this = default;
                // Scratch for one piece. On the main thread Temp memory is only given back when the frame ends (a crowd
                // spawned in one frame held about 1 GB of it), TempJob memory when it is disposed below.
                var scratch = HatPrep.OnWorker ? Allocator.Temp : Allocator.TempJob;
                _points = new NativeArray<Vector3>(piece.Points, scratch);
                _edges = new NativeArray<int2>(piece.Edges, scratch); _starts = new NativeArray<int>(piece.Starts, scratch);
                _neighbours = new NativeArray<int>(piece.Neighbours, scratch);
                _open = field.NativeOpen.IsCreated ? field.NativeOpen : (_ownedOpen = new NativeArray<float>(field.HatOpen, scratch));
                _under = field.NativeUnder.IsCreated ? field.NativeUnder : (_ownedUnder = new NativeArray<float>(field.Under ?? Array.Empty<float>(), scratch));
                _placed = new NativeArray<Vector3>(_points.Length, scratch, NativeArrayOptions.UninitializedMemory);
                _side = new NativeArray<int2>(_points.Length, scratch, NativeArrayOptions.UninitializedMemory);
                _height = new NativeArray<float2>(_points.Length, scratch, NativeArrayOptions.UninitializedMemory);
                _pairs = new NativeArray<int2>(LabPieceNotes == null ? 0 : 2 * (_edges.Length + _points.Length), scratch);
                _frame = field.Frame; _toHat = field.RigToHat; _pivot = field.Pivot; _scale = scale;
                _hatScale = 1f / Mathf.Max(1e-6f, Mathf.Pow(Mathf.Abs(_toHat.determinant), 1f / 3f));
            }

            internal int Count(Vector3 shift, Quaternion turn, int allowed = int.MaxValue, List<(int, int)> found = null) => Count(shift, turn, out _, allowed, found);

            // deep: the crossings that go more than ClothSlack under the cloth; the others only graze its inside.
            internal int Count(Vector3 shift, Quaternion turn, out int deep, int allowed = int.MaxValue, List<(int, int)> found = null)
            {
                deep = Scanned(shift, turn, allowed);
                if (found != null) for (int i = 0; i < _count; i++) found.Add((_pairs[i].x, _pairs[i].y));
                return _count;
            }

            int Scanned(Vector3 shift, Quaternion turn, int allowed)
            {
                _shift = shift; _turn = turn; _count = 0; _deep = 0; _allowed = allowed;
                Count(ref this);
                return _deep;
            }

            int Side(Vector3 p, out float surface)
            {
                var local = _frame.MultiplyPoint3x4(p) - _pivot; float r = local.magnitude;
                surface = 0f; if (r < 1e-4f) return Open;
                const float open = DirectionGrid.Open * 0.5f;
                surface = DirectionLookup.ReadCovered(_open, DirectionLookup.Find(local / r, DirectionGrid.Width, DirectionGrid.Height), open);
                if (surface >= open) return Open;
                surface *= _scale;
                float depth = r * _scale - surface;
                return depth >= -ClothSlack && depth < -InnerClearance ? ShallowInside : Classify(depth);
            }

            int Below(Vector3 p, out float surface)
            {
                surface = 0f; if (_under.Length == 0) return Open;
                var m = _toHat.MultiplyPoint3x4(p) - _pivot;
                const float cell = 2f * HatOverhead.Half / HatOverhead.Cells;
                int x = Mathf.FloorToInt((m.x + HatOverhead.Half) / cell), z = Mathf.FloorToInt((m.z + HatOverhead.Half) / cell);
                if ((uint)x >= HatOverhead.Cells || (uint)z >= HatOverhead.Cells) return Open;
                surface = _under[z * HatOverhead.Cells + x]; if (float.IsInfinity(surface)) return Open;
                float depth = (m.y - surface) * _hatScale; surface *= _hatScale; return Classify(depth);
            }

            static int Classify(float d)
            {
                if (d < -ClothSlack) return Inside;
                return d > ClothSlack ? Outside : OnSurface;
            }

            [BurstCompile(FloatMode = FloatMode.Strict, CompileSynchronously = true)]
            public static void Count(ref PieceCrossings q, int dry = 0) { if (dry == 0) q.Scan(); }

            void Scan()
            {
                for (int i = 0; i < _points.Length; i++)
                {
                    var p = _pivot + _turn * (_points[i] - _pivot) + _shift; _placed[i] = p;
                    _side[i] = new int2(Side(p, out float inside), Below(p, out float below)); _height[i] = new float2(inside, below);
                }
                for (int s = 0; s < 2; s++)
                {
                    for (int i = 0; i < _edges.Length; i++)
                    {
                        var e = _edges[i]; int a = _side[e.x][s], b = _side[e.y][s];
                        if (!(a == Outside && InsideEdge(b) || b == Outside && InsideEdge(a)) || !Sheet(e.x, e.y, s)) continue;
                        if (s == 0)
                        {
                            var pa = _placed[e.x]; var pb = _placed[e.y];
                            if (Side(Vector3.Lerp(pa,pb,0.25f),out _) == Open || Side(Vector3.Lerp(pa,pb,0.5f),out _) == Open || Side(Vector3.Lerp(pa,pb,0.75f),out _) == Open) continue;
                        }
                        if (Found(e, a == Inside || b == Inside)) return;
                    }
                    for (int i = 0; i < _points.Length; i++)
                    {
                        int side = _side[i][s];
                        if (side != OnSurface && side != ShallowInside) continue;
                        int under = -1, past = -1;
                        for (int j = _starts[i]; j < _starts[i + 1]; j++)
                        {
                            int k = _neighbours[j]; if (!Sheet(k,i,s)) continue;
                            if (_side[k][s] == Inside) under = k; else if (_side[k][s] == Outside) past = k;
                        }
                        if (under >= 0 && past >= 0 && Sheet(under,past,s) && Found(new int2(under,past))) return;
                    }
                }
            }

            static bool InsideEdge(int side) => side == Inside || side == ShallowInside;
            bool Sheet(int a, int b, int s) => Mathf.Abs(_height[a][s] - _height[b][s]) < ClothJump;
            bool Found(int2 edge, bool deep = true) { if (_pairs.Length > 0) _pairs[_count] = edge; if (deep) _deep++; return ++_count > _allowed; }

            public void Dispose()
            {
                if (!_points.IsCreated) return;
                _points.Dispose(); _placed.Dispose(); _edges.Dispose(); _starts.Dispose(); _neighbours.Dispose(); _pairs.Dispose();
                if (_ownedOpen.IsCreated) _ownedOpen.Dispose();
                if (_ownedUnder.IsCreated) _ownedUnder.Dispose();
                _height.Dispose(); _side.Dispose();
            }
        }
    }
}
