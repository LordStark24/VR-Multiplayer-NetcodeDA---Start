using System.Collections.Generic;
using UnityEngine;
using System.Linq;

namespace QFS
{
    internal class CameraRig : MonoBehaviour
    {
        [System.Serializable]
        public class Target
        {
            public CameraPosition CameraPosition;
            public Vector3 Offset;
            public Vector3 TotalOffset;
            public string FocusName;
            public RangedFloat Zoom;
            public float ScrollSpeed = 1f;
            [Range(0, 1)] public float AnimationStrength = 1;
            [HideInInspector] public Transform Focus;
            [HideInInspector] public Vector3 StoredPosition;

            public void UpdateStoredPosition()
            {
                if (Focus == null) return;
                StoredPosition = Focus.position + TotalOffset;
            }
        }
        public List<Target> Targets => _targets.Append(_globalTarget).ToList();

        public Camera Camera;
        public GeneratorManager Character;
        public Vector3 TotalOffset;
        public float ZoomOffset;
        [SerializeField] private List<Target> _targets = new List<Target>();
        [SerializeField] private Target _globalTarget;

        private const float ClipMargin = 1.5f;

        private Animator Animator => Character?.Animator;

        private Target _currentTarget;
        private float _currentAnimationStrength;
        private Vector3 _currentFocus;
        private Vector3 _currentPosition;
        private float _currentZoom;

        public Target GetTargetForPosition(CameraPosition cameraPosition)
        {
            foreach (var target in _targets)
                if (target.CameraPosition == cameraPosition)
                    return target;
            return null;
        }

        // Distance between the currently selected camera position and the global/overview position
        // — CameraManager scales scroll-zoom speed against this so a fixed number of scroll notches
        // always covers about the same blend range, whether this particular camera position sits
        // close to the global view or far from it.
        public float GetZoomRange()
        {
            if (_currentTarget == null || _globalTarget == null) return 0f;

            _currentTarget.UpdateStoredPosition();
            UpdateGlobalStoredPosition();

            Vector3 currentPosition = _currentTarget.StoredPosition + _currentTarget.Offset;
            Vector3 globalPosition = _globalTarget.StoredPosition + _globalTarget.Offset;
            return Vector3.Distance(currentPosition, globalPosition);
        }

        public float? GetScrollSpeed() => _currentTarget?.ScrollSpeed;

        private void OnEnable() => CameraManager.Instance.Register(this);

        private void OnDisable() => CameraManager.Instance.Unregister(this);

        private void OnDestroy()
        {
            if (Camera == null || Camera.targetTexture == null) return;

            var rt = Camera.targetTexture;
            Camera.targetTexture = null;
            rt.Release();
            Destroy(rt);
        }

        private void Start()
        {
            ApplyCharacterRotation(CameraManager.Instance.CurrentAngle);
            ApplyCurrentValues();
        }

        // Called once per frame by CameraManager, after it reads input and updates the shared
        // orbit angle / zoom blend, so every character's camera reacts to the exact same values.
        // zoomSmoothness only ever smooths the scroll-driven position/focus/FOV catch-up below —
        // sharedAngle (orbit) is applied as-is in ApplyCurrentValues, no smoothing involved.
        public void Tick(float sharedAngle, float sharedBlend, float zoomSmoothness)
        {
            if (_currentTarget == null)
                return;

            ApplyCharacterRotation(sharedAngle);
            _currentTarget.UpdateStoredPosition();
            UpdateCurrentValues(sharedBlend, zoomSmoothness);
            ApplyCurrentValues();
        }

        public void SnapToDesiredPosition() => SnapKeepingFollowLag();

        public void SnapToCharacter()
        {
            if (_currentTarget == null) return;
            ApplyCharacterRotation(CameraManager.Instance.CurrentAngle);
            SnapKeepingFollowLag(() =>
            {
                _currentTarget.UpdateStoredPosition();
                UpdateGlobalStoredPosition();
            });
            ApplyCurrentValues();
        }

        // Snaps run after every re-render (randomize, preview, load). Between them the camera trails the
        // swaying focus bone, so a hard snap removes that trailing gap and the whole character visibly
        // jumps on screen. Only the change in where the targets are (height, shoes, body) is applied.
        private void SnapKeepingFollowLag(System.Action refreshTargets = null)
        {
            float blend = CameraManager.Instance.CurrentBlend;
            Vector3 focusLag = _currentFocus - DesiredFocus(blend);
            Vector3 positionLag = _currentPosition - DesiredPosition(blend);
            refreshTargets?.Invoke();
            UpdateCurrentValues(blend, 0f, instant: true);
            _currentFocus += focusLag;
            _currentPosition += positionLag;
        }

        // The overview target is refreshed only on snaps, tab switches and scroll-zoom. Its focus bone (a
        // foot) sways with the idle animation and sits to the side of the character root, the axis that
        // orbiting turns the character around: centring on the bone shifted the full-body framing on every
        // refresh, and following it while orbiting swung the camera around the character. The root
        // neither sways nor moves while orbiting, so it gives the horizontal centre; only the bone's
        // height (shoes, body height) moves the framing.
        private void UpdateGlobalStoredPosition()
        {
            _globalTarget.UpdateStoredPosition();
            var root = Character?.ActiveTarget;
            if (root == null || _globalTarget.Focus == null) return;
            Vector3 centre = root.position;
            Vector3 stored = _globalTarget.StoredPosition;
            _globalTarget.StoredPosition = new Vector3(centre.x + _globalTarget.TotalOffset.x, stored.y, centre.z + _globalTarget.TotalOffset.z);
        }

        private Vector3 DesiredFocus(float blend) =>
            Vector3.Lerp(_currentTarget.StoredPosition, _globalTarget.StoredPosition, blend);

        private Vector3 DesiredPosition(float blend) =>
            Vector3.Lerp(_currentTarget.StoredPosition + _currentTarget.Offset, _globalTarget.StoredPosition + _globalTarget.Offset, blend);

        // Orbiting the character instead of the camera gives the same apparent view (same trick
        // ThumbnailStudio.Render uses for its bodyYawDegrees) — the camera stays parked at its fixed
        // anchor and LookAt keeps it aimed at the (now-rotated) focus bone.
        void ApplyCharacterRotation(float angle)
        {
            var target = Character?.ActiveTarget;
            if (target == null) return;
            target.rotation = Quaternion.Euler(0f, -angle, 0f);
        }

        void UpdateCurrentValues(float blend, float zoomSmoothness, bool instant = false)
        {
            Vector3 focus           = DesiredFocus(blend);
            Vector3 position        = DesiredPosition(blend);
            float zoom              = Mathf  .Lerp(_currentTarget.Zoom.Max                              , _globalTarget.Zoom.Max                             , blend);
            float animationStrength = Mathf  .Lerp(_currentTarget.AnimationStrength                     , _globalTarget.AnimationStrength                    , blend);

            _currentFocus = instant ? focus : Vector3.Lerp(_currentFocus, focus, zoomSmoothness);
            _currentPosition = instant ? position : Vector3.Lerp(_currentPosition, position, zoomSmoothness);

            _currentZoom = instant ? zoom : Mathf.Lerp(_currentZoom, zoom, zoomSmoothness);

            _currentAnimationStrength = instant ? animationStrength : Mathf.Lerp(_currentAnimationStrength, animationStrength, zoomSmoothness);
        }

        void ApplyCurrentValues()
        {
            Camera.transform.position = (_currentPosition + Vector3.forward * 10) + TotalOffset;
            Camera.fieldOfView = _currentZoom + ZoomOffset;
            if (Animator != null)
                Animator.SetLayerWeight(1, (1f - _currentAnimationStrength));
            Camera.transform.LookAt(_currentFocus);
            FitClipPlanesToCharacter();
        }

        // HDRP fits the sun's shadow map to the camera's clip range. The prefab's 5–15 m spread one shadow
        // pixel over about 5 mm of the face, and HDRP's High shadow filter draws a shadow sharp when its
        // caster is close to the skin, so hair and hats left stepped, noisy shadows on face and neck. The
        // character stays within about a metre of the focus bone, so the range hugs it. URP blurs the same
        // coarse map with a fixed filter and keeps the prefab's range.
        private void FitClipPlanesToCharacter()
        {
            if (CharacterRenderPipeline.Kind != CharacterPipelineKind.HighDefinition) return;
            float distance = Vector3.Distance(Camera.transform.position, _currentFocus);
            Camera.nearClipPlane = Mathf.Max(0.1f, distance - ClipMargin);
            Camera.farClipPlane = distance + ClipMargin;
        }

        public void SetCameraPosition(CameraPosition cameraPosition, bool instant = false)
        {
            _currentTarget = GetTargetForPosition(cameraPosition);
            _currentTarget.UpdateStoredPosition();
            UpdateGlobalStoredPosition();
            UpdateCurrentValues(CameraManager.Instance.CurrentBlend, 0f, instant);
        }

        public void LockCamera()
        {
        }

        public void UnlockCamera()
        {
        }

    }
}
