using UnityEngine;

namespace QFS
{
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    internal sealed class SpeechAudioTap : MonoBehaviour
    {
        internal readonly SpeechAudioLevels Levels = new SpeechAudioLevels();

        internal static bool Supported => Application.platform != RuntimePlatform.WebGLPlayer;

        internal static SpeechAudioTap Lease(AudioSource source)
        {
            if (source.GetComponents<AudioSource>().Length != 1) return null;
            var tap = source.GetComponent<SpeechAudioTap>();
            if (tap == null)
            {
                tap = source.gameObject.AddComponent<SpeechAudioTap>();
                tap.hideFlags = HideFlags.HideInInspector | HideFlags.DontSave;
            }
            return tap;
        }

        private void OnAudioFilterRead(float[] data, int channels) => Levels.Push(data, channels);
    }
}
