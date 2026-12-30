using System.Runtime.InteropServices;

namespace QFS
{
    internal static class WebGLFilesystem
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void QFS_SyncFS();

        public static void Sync() => QFS_SyncFS();
#else
        public static void Sync() { }
#endif
    }
}
