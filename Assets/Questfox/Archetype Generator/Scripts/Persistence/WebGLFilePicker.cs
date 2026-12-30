using System.Runtime.InteropServices;

namespace QFS
{
    internal static class WebGLFilePicker
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void QFS_PickJsonFile(string receiverObjectName, string methodName);
#endif

        public static void Open(string receiverObjectName, string methodName)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            QFS_PickJsonFile(receiverObjectName, methodName);
#endif
        }
    }
}
