using UnityEngine;

namespace QFS
{
    public class MessageBoard : MonoBehaviour
    {
        public static MessageBoard Instance { get; private set; }

        [SerializeField] private MessageBoardInstance _messageInstancePrefab;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
            }
            else
            {
                Instance = this;
            }
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        // Parented straight under this transform, which already has a VerticalLayoutGroup set up in
        // the scene to stack messages — each instance fades out and destroys itself after its own
        // lifetime (see MessageBoardInstance).
        public void Show(string message)
        {
            var instance = Instantiate(_messageInstancePrefab, transform);
            instance.Populate(message);
        }
    }
}
