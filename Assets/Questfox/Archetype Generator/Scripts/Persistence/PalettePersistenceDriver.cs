using System.Collections;
using UnityEngine;

namespace QFS
{
    [AddComponentMenu("")]
    internal class PalettePersistenceDriver : MonoBehaviour
    {
        private WaitForSeconds _interval;

        private void Awake()
        {
            _interval = new WaitForSeconds(1f);
            StartCoroutine(FlushLoop());
        }

        private IEnumerator FlushLoop()
        {
            while (true)
            {
                yield return _interval;
                RuntimeColorPaletteStore.Flush();
            }
        }

        private void OnApplicationQuit() => RuntimeColorPaletteStore.Flush();

        private void OnApplicationFocus(bool focused)
        {
            if (!focused)
                RuntimeColorPaletteStore.Flush();
        }
    }
}
