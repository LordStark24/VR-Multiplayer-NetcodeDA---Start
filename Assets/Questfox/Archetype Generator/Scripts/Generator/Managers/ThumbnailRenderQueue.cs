using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [AddComponentMenu("")]
    internal class ThumbnailRenderQueue : MonoBehaviour
    {
        private class Request
        {
            public CharacterRecipeSO Recipe;
            public int Width;
            public int Height;
            public bool FaceCloseup;
            public Action<Texture2D> OnComplete;
            public Func<bool> IsCurrent;
        }

        private static ThumbnailRenderQueue _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnPlaySessionStart() => _instance = null;

        public static ThumbnailRenderQueue Instance
        {
            get
            {
                if (_instance == null)
                {
                    var go = new GameObject("ThumbnailRenderQueue");
                    _instance = go.AddComponent<ThumbnailRenderQueue>();
                    DontDestroyOnLoad(go);
                }
                return _instance;
            }
        }

        private readonly Queue<Request> _requests = new();
        private Coroutine _coroutine;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }

            _instance = this;
        }

        public void Enqueue(CharacterRecipeSO recipe, int width, int height, bool faceCloseup, Action<Texture2D> onComplete, Func<bool> isCurrent = null)
        {
            if (recipe == null) return;

            _requests.Enqueue(new Request
            {
                Recipe = recipe.CloneRuntime(),
                Width = width,
                Height = height,
                FaceCloseup = faceCloseup,
                OnComplete = onComplete,
                IsCurrent = isCurrent
            });

            _coroutine ??= StartCoroutine(Process());
        }

        private IEnumerator Process()
        {
            while (_requests.Count > 0)
            {
                yield return null;

                var request = _requests.Dequeue();
                Texture2D texture = null;
                try
                {
                    if (request.IsCurrent != null && !request.IsCurrent()) continue;
                    texture = ThumbnailStudio.Instance.Render(request.Recipe, request.Width, request.Height, request.FaceCloseup);
                    request.OnComplete?.Invoke(texture);
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }
                finally
                {
                    RuntimeObjects.Destroy(request.Recipe);
                }
            }

            _coroutine = null;
        }
    }
}
