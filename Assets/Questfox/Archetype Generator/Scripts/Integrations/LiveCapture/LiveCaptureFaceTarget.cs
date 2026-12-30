using Unity.LiveCapture.ARKitFaceCapture;
using UnityEngine;

namespace QFS
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(FaceActor))]
    [AddComponentMenu("Archetype Generator/Live Capture Face Target")]
    public sealed class LiveCaptureFaceTarget : MonoBehaviour
    {
        public CharacterFaceCapture Capture;
    }
}
