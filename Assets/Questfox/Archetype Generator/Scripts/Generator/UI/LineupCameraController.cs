using UnityEngine;

namespace QFS
{
    /// <summary>
    /// Controls the lineup preview camera. Operates in fixed-pose mode where the
    /// camera transform is set directly in the scene to frame the full 5×2 grid.
    /// Reframe is kept as a no-op for backwards compatibility.
    /// </summary>
    internal class LineupCameraController : MonoBehaviour
    {
        /// <summary>
        /// When true the camera uses its current scene transform without any code-driven
        /// repositioning. Flip to false to re-enable dynamic framing during development.
        /// </summary>
        [SerializeField] private bool _useFixedPose = true;

        /// <summary>Fixed world-space position applied on Awake when _useFixedPose is true.</summary>
        [SerializeField] private Vector3 _fixedPosition = new Vector3(8.6f, 2.5f, 9.0f);

        /// <summary>Fixed euler rotation applied on Awake when _useFixedPose is true.</summary>
        [SerializeField] private Vector3 _fixedRotationEuler = new Vector3(12f, 180f, 0f);

        [SerializeField] private float _fixedFov = 40f;

        private Camera _camera;

        private void Awake()
        {
            _camera = GetComponent<Camera>();

            if (_useFixedPose)
                ApplyFixedPose();
        }

        /// <summary>
        /// No-op. Camera framing is now fixed for the 5×2 grid layout.
        /// Kept for backwards compatibility.
        /// </summary>
        public void Reframe(int slotCount) { }

        // -----------------------------------------------------------------------
        // Private helpers
        // -----------------------------------------------------------------------

        private void ApplyFixedPose()
        {
            transform.position = _fixedPosition;
            transform.rotation = Quaternion.Euler(_fixedRotationEuler);

            if (_camera != null)
                _camera.fieldOfView = _fixedFov;
        }
    }
}
