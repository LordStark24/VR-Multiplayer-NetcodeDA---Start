using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace QFS
{
    internal sealed class FaceCaptureSubscription : IDisposable
    {
        private readonly object _lock = new object();
        private readonly FaceCapturePublisher _publisher;
        private Action _release;
        private FaceCaptureConventions _conventions;

        public FaceCaptureReceiver Receiver { get; }

        public string Actor { get; }

        public string Key { get; }

        public int SettingsRevision { get; private set; }

        internal FaceCaptureConventions Conventions
        {
            get { lock (_lock) return _conventions; }
        }

        internal FaceCaptureSubscription(FaceCaptureReceiver receiver, FaceCapturePublisher publisher, string actor, string key,
            int settingsRevision, FaceCaptureConventions conventions, Action release)
        {
            Receiver = receiver;
            _publisher = publisher;
            Actor = actor;
            Key = key;
            SettingsRevision = settingsRevision;
            _conventions = conventions;
            _release = release;
        }

        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();

        internal bool TryRefresh(FaceCaptureConnection connection)
        {
            connection.Validate();
            string actor = connection.Actor ?? string.Empty;
            var conventions = connection.Conventions;
            int revision = connection.PlaybackRevision;
            lock (_lock)
            {
                if (_release == null || connection.Key != Key || actor != Actor) return false;
                _conventions = conventions;
                SettingsRevision = revision;
                Receiver.SetConventions(_publisher, conventions);
                return true;
            }
        }
    }

    internal static class FaceCaptureConnections
    {
        private sealed class Session
        {
            internal readonly FaceCaptureReceiver Receiver;
            internal int Subscriptions;
            internal bool Stopping;

            internal Session(FaceCaptureReceiver receiver) => Receiver = receiver;
        }

        private static readonly object Gate = new object();
        private static readonly Dictionary<string, Session> Receivers = new Dictionary<string, Session>(StringComparer.Ordinal);

        static FaceCaptureConnections() => UnityEngine.Application.quitting += ShutdownAll;

        public static IReadOnlyList<FaceCaptureReceiver> Active
        {
            get { lock (Gate) return Receivers.Values.Select(session => session.Receiver).ToArray(); }
        }

        public static FaceCaptureSubscription Subscribe(FaceCaptureConnection connection, FaceCaptureFrameBuffer buffer)
        {
            connection.Validate();
            string actor = connection.Actor ?? string.Empty;
            string key = connection.Key;
            int revision = connection.PlaybackRevision;
            var conventions = connection.Conventions;
            var publisher = buffer.OpenSource();
            try
            {
                lock (Gate)
                {
                    bool created = !Receivers.TryGetValue(key, out var session);
                    if (created)
                    {
                        session = new Session(Create(connection));
                        Receivers.Add(session.Receiver.Key, session);
                    }
                    else if (session.Receiver.RequestedFps != connection.RequestedFps)
                    {
                        throw new InvalidOperationException("The face capture receiver on " + key + " is frozen at "
                            + session.Receiver.RequestedFps + " fps and cannot also serve " + connection.RequestedFps
                            + " fps. Give that request its own connection asset and receive port.");
                    }
                    if (session.Stopping) throw new InvalidOperationException("The previous receiver is still stopping: " + key);
                    bool attached = false;
                    try
                    {
                        session.Receiver.Subscribe(publisher, actor, conventions);
                        session.Subscriptions++;
                        attached = true;
                        var subscription = new FaceCaptureSubscription(session.Receiver, publisher, actor, key, revision, conventions,
                            () => Release(session, publisher));
                        if (created) session.Receiver.Start();
                        return subscription;
                    }
                    catch
                    {
                        if (attached)
                        {
                            session.Receiver.Unsubscribe(publisher);
                            session.Subscriptions--;
                        }
                        if (created) Receivers.Remove(session.Receiver.Key);
                        throw;
                    }
                }
            }
            catch
            {
                publisher.Dispose();
                throw;
            }
        }

        private static void Release(Session session, FaceCapturePublisher publisher)
        {
            publisher.Dispose();
            lock (Gate)
            {
                session.Receiver.Unsubscribe(publisher);
                session.Subscriptions--;
                if (session.Subscriptions > 0) return;
                session.Stopping = true;
            }
            Stop(session);
        }

        private static void Stop(Session session)
        {
            session.Receiver.Dispose();
            lock (Gate)
                if (session.Receiver.State == FaceCaptureReceiverState.Stopped
                    && Receivers.TryGetValue(session.Receiver.Key, out var current) && ReferenceEquals(current, session))
                    Receivers.Remove(session.Receiver.Key);
        }

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void ShutdownAll()
        {
            Session[] sessions;
            lock (Gate)
            {
                sessions = Receivers.Values.ToArray();
                foreach (var session in sessions) session.Stopping = true;
            }
            foreach (var session in sessions)
                try { Stop(session); }
                catch (Exception exception) { UnityEngine.Debug.LogException(exception); }
        }

        private static FaceCaptureReceiver Create(FaceCaptureConnection connection)
        {
            switch (connection.Kind)
            {
                case FaceCaptureSourceKind.IFacialMocap:
                    return new IFacialMocapReceiver(connection, Fmv3.Port);
                case FaceCaptureSourceKind.RokokoStudio:
                    return new RokokoStudioReceiver(connection);
                default:
                    throw new ArgumentOutOfRangeException(nameof(connection), connection.Kind, "Unknown face capture source kind");
            }
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void ShutdownBeforeReload() => UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += ShutdownAll;
#endif
    }
}
