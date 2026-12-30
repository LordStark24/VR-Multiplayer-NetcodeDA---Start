using System;

namespace QFS
{
    internal static partial class HatStyleRuntime
    {
        sealed class Comparison : IDisposable
        {
            readonly bool previous, previousDirectional;
            bool disposed;
            internal Comparison(bool previous, bool previousDirectional) { this.previous = previous; this.previousDirectional = previousDirectional; }
            public void Dispose()
            {
                if (disposed) return;
                var host = CharacterRuntimeHost.Instance;
                if (host.RegisteredActors.Count != 0 || host.HasWorkInFlight)
                    throw new InvalidOperationException("Release comparison actors before restoring hat evaluation");
                host.ReleaseUnusedContent();
                ClearMaps();
                Enabled = previous;
                DirectionalHair = previousDirectional;
                disposed = true;
            }
        }
    }
}
