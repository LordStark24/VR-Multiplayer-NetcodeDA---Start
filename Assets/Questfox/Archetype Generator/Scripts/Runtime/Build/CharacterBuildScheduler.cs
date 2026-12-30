using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;

namespace QFS
{
    [AddComponentMenu("")]
    internal sealed class CharacterBuildScheduler : MonoBehaviour
    {
        public const float DefaultMainThreadBudgetMs = 8f;
        private readonly List<CharacterBuildOperation> _active = new List<CharacterBuildOperation>();
        private int _cursor;
        private bool _running;
        private int _measurementFrame = -1;
        private double _frameWorkMs;
        private int _workDepth;
        private long _workStarted;
        private double _excludedPublicMs;
        private double _workExcludedStart;
        public CharacterBuildService Service { get; set; }
        public CharacterRuntimeHost Host { get; set; }
        public float MainThreadBudgetMs { get; set; } = DefaultMainThreadBudgetMs;
        public float LargestAtomicOperationMs { get; private set; }
        public int ActiveCount => _active.Count;
        public int PendingCount => _active.Count;
        // An operation still to finish (finished ones stay listed until the next budget run).
        public bool HasLiveWork { get { foreach (var operation in _active) if (!operation.IsTerminal) return true; return false; } }
        public float FrameElapsedMs => (float)(_frameWorkMs + (_workDepth > 0 ? MillisecondsSince(_workStarted) - (_excludedPublicMs - _workExcludedStart) : 0));
        public float MaxFrameElapsedMs { get; private set; }
        public double RemainingFrameBudgetMs { get { EnsureFrame(); return MainThreadBudgetMs - FrameElapsedMs; } }
        public bool CanStartQuantum => RemainingFrameBudgetMs > 0;

        public readonly struct WorkScope : IDisposable
        {
            private readonly CharacterBuildScheduler _owner;
            private readonly long _started;
            private readonly bool _atomic;
            private readonly double _excludedStart;
            internal WorkScope(CharacterBuildScheduler owner, bool atomic)
            {
                _owner = owner; _started = Stopwatch.GetTimestamp(); _atomic = atomic; _excludedStart = owner._excludedPublicMs;
                if (owner._workDepth++ == 0) { owner._workStarted = _started; owner._workExcludedStart = _excludedStart; }
            }
            public void Dispose()
            {
                if (_owner == null) return;
                if (_atomic) _owner.RecordAtomic(_started, _excludedStart);
                if (--_owner._workDepth == 0) _owner._frameWorkMs += MillisecondsSince(_owner._workStarted) - (_owner._excludedPublicMs - _owner._workExcludedStart);
                _owner.MaxFrameElapsedMs = Math.Max(_owner.MaxFrameElapsedMs, _owner.FrameElapsedMs);
            }
        }

        public WorkScope MeasureWork(bool enabled = true, bool atomic = false)
        {
            if (!enabled) return default;
            EnsureFrame();
            return new WorkScope(this, atomic);
        }

        private void EnsureFrame()
        {
            if (_measurementFrame == Time.frameCount) return;
            _measurementFrame = Time.frameCount; _frameWorkMs = 0;
        }

        private static double MillisecondsSince(long started) => (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
        public void ExcludePublicWork(double milliseconds) => _excludedPublicMs += milliseconds;
        private void RecordAtomic(long started, double excludedStart)
        {
            float elapsed = (float)(MillisecondsSince(started) - (_excludedPublicMs - excludedStart));
            if (elapsed > LargestAtomicOperationMs)
            {
                LargestAtomicOperationMs = elapsed;
            }
        }

        public void Enqueue(CharacterBuildOperation operation)
        {
            if (!operation.IsTerminal && !_active.Contains(operation)) _active.Add(operation);
        }

        public void RunBudget()
        {
            if (Service == null || _running) return;
            if (!Application.isPlaying) { _measurementFrame = Time.frameCount; _frameWorkMs = 0; }
            using var work = MeasureWork();
            _running = true;
            Host?.BeginSubmissionScan();
            try
            {
                bool hostTurn = _active.Count == 0;
                bool attemptedQuantum = false;
                int waiting = 0;
                while (CanStartQuantum)
                {
                    bool advanced = false;
                    long started = Stopwatch.GetTimestamp();
                    double excludedStart = _excludedPublicMs;
                    bool hostWork = hostTurn || _active.Count == 0;
                    if (hostWork) advanced = Host != null && Host.StepHostWork();
                    else
                    {
                        if (_cursor >= _active.Count) _cursor = 0;
                        var operation = _active[_cursor];
                        var stage = operation.Current;
                        int ewmaIndex = (int)stage;
                        if (RemainingFrameBudgetMs < _stageEwmaMs[ewmaIndex] && (attemptedQuantum || _frameWorkMs > 0))
                        {
                            _cursor++;
                            waiting++;
                            if (waiting >= Math.Max(2, _active.Count * 2 + 2)) break;
                            hostTurn = !hostTurn;
                            continue;
                        }
                        advanced = Service.StepOperation(operation, RemainingFrameBudgetMs);
                        double quantumMs = MillisecondsSince(started) - (_excludedPublicMs - excludedStart);
                        _stageEwmaMs[ewmaIndex] = Math.Max(0.25, Math.Max(quantumMs, 0.85 * _stageEwmaMs[ewmaIndex]));
                        if (operation.IsTerminal) _active.RemoveAt(_cursor);
                        else _cursor++;
                    }
                    attemptedQuantum = true;
                    RecordAtomic(started, excludedStart);
                    if (advanced) waiting = 0;
                    else if (++waiting >= Math.Max(2, _active.Count * 2 + 2)) break;
                    hostTurn = !hostTurn;
                }
            }
            finally { _running = false; }
        }

        private readonly double[] _stageEwmaMs = new double[System.Enum.GetValues(typeof(CharacterBuildOperation.Stage)).Length];
        internal void WarmStageEwma(CharacterBuildOperation.Stage stage, double milliseconds) => _stageEwmaMs[(int)stage] = Math.Max(_stageEwmaMs[(int)stage], milliseconds);

        public void ResetMeasurements()
        {
            _measurementFrame = -1; _frameWorkMs = 0; MaxFrameElapsedMs = 0; LargestAtomicOperationMs = 0;
            Array.Clear(_stageEwmaMs, 0, _stageEwmaMs.Length);
        }

        public void CompleteImmediately(CharacterBuildOperation operation)
        {
            if (!operation.IsTerminal) Service.CompleteImmediately(operation);
            _active.Remove(operation);
        }

        public void CancelAll()
        {
            foreach (var operation in _active.ToArray()) Service.ReleaseOperation(operation);
            _active.Clear(); _cursor = 0;
        }

        public void Remove(CharacterBuildOperation operation)
        {
            if (!_running) _active.Remove(operation);
        }
    }
}
