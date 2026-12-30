using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace QFS
{
    internal class CameraManager
    {
        private const float LegacyMouseDeltaSensitivity = 0.1f;

        // Mouse input is displacement, not velocity. Preserve the former 60 FPS sensitivity
        // without coupling drag sensitivity to rendering frame time.
        private const float DegreesPerMouseAxisUnit = 800f / 60f;
        private const float ScrollZoomSpeed = 2f;

        // Lerp factor for zoom's position/focus/FOV catch-up each frame (see
        // CameraRig.UpdateCurrentValues) — higher is snappier. Which one applies on a given frame is
        // chosen in Tick: CategoryZoomSmoothness while the blend is settling after a category switch
        // (SetCamerasPosition), ScrollZoomSmoothness on any frame the scroll wheel actually moved the
        // blend. Orbit rotation has its own short catch-up (OrbitSmoothness below).
        private const float CategoryZoomSmoothness = 0.04f;
        private const float ScrollZoomSmoothness = 1f;

        // Floor for the zoomed-in slowdown below — at _currentBlend == 0 (fully zoomed in) speed
        // drops to this fraction of its normal rate rather than to a dead stop. See HandleScrollZoom.
        private const float MinZoomInSlowdownFactor = 0.1f;

        private static CameraManager _instance;
        public static CameraManager Instance => _instance ??= new CameraManager();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnPlaySessionStart() => _instance = null;

        private readonly List<CameraRig> _rigs = new();
        private readonly List<RaycastResult> _raycastResultsBuffer = new();

        private float _currentAngle;
        // Where the mouse has dragged the turn to; _currentAngle follows it over a few frames. Mouse deltas
        // arrive unevenly (whole pixels, some frames none), and turning the character in those steps makes
        // cloth (long bang strands most) jump frame to frame. A short catch-up keeps the turn even.
        private float _targetAngle;
        // Per-frame catch-up at 60 FPS, frame-rate independent; 1 would be the old instant turn.
        private const float OrbitSmoothness = 0.3f;
        private float _currentBlend = 1f;
        private CameraPosition _currentCameraPosition = CameraPosition.Body;

        public float CurrentAngle => _currentAngle;
        public float CurrentBlend => _currentBlend;
        public CameraPosition CurrentCameraPosition => _currentCameraPosition;

        public void Register(CameraRig rig)
        {
            if (!_rigs.Contains(rig))
                _rigs.Add(rig);
        }

        public void Unregister(CameraRig rig) => _rigs.Remove(rig);

        // Runs on real frame time (Time.unscaledDeltaTime), not game time: the turn and zoom catch-ups must
        // keep moving while a game pauses with Time.timeScale = 0 (a pause or customization menu), where
        // Time.deltaTime is 0 and every catch-up would stop. At time scale 1 both are the same.
        public void Tick() => Tick(Time.unscaledDeltaTime);

        internal void Tick(float unscaledDeltaTime)
        {
            HandleOrbit();
            _currentAngle = Mathf.Lerp(_currentAngle, _targetAngle, FrameRateIndependentLerpFactor(OrbitSmoothness, unscaledDeltaTime));
            bool scrolled = HandleScrollZoom();

            float rawZoomSmoothness = scrolled ? ScrollZoomSmoothness : CategoryZoomSmoothness;
            float zoomSmoothness = FrameRateIndependentLerpFactor(rawZoomSmoothness, unscaledDeltaTime);

            for (int i = 0; i < _rigs.Count; i++)
                _rigs[i].Tick(_currentAngle, _currentBlend, zoomSmoothness);
        }

        private static float FrameRateIndependentLerpFactor(float perFrameFactor, float deltaTime)
        {
            if (perFrameFactor >= 1f) return 1f;
            return 1f - Mathf.Pow(1f - perFrameFactor, deltaTime * 60f);
        }

        public void SetCamerasPosition(CameraPosition cameraPosition, bool instant = false)
        {
            // Selecting a different item within the same category (e.g. swapping to another pair of
            // pants while the Bottom panel is open) calls this again with the SAME CameraPosition —
            // only reset the zoom blend when the position is actually changing, so it doesn't snap
            // the user's scroll-zoom back to the category default on every single item pick.
            SetCamerasPosition(cameraPosition, cameraPosition == CameraPosition.Body ? 1f : 0f, instant);
        }

        // Head and shoulders: the Face position zoomed out a little, for what is worn around the neck (scarves,
        // necklaces) and for the Accessories tab, most of whose items sit on the head or neck. The Body position goes
        // all the way out to the whole figure.
        internal const float HeadAndShouldersBlend = 0.1f;
        public void ShowHeadAndShoulders(bool instant = false) => SetCamerasPosition(CameraPosition.Face, HeadAndShouldersBlend, instant);

        // A position at its own starting zoom (0 = close on the target, 1 = the whole-figure overview). The zoom is set
        // only when the position or its starting zoom changes, so the wheel's zoom stays while items of one kind are
        // picked.
        private void SetCamerasPosition(CameraPosition cameraPosition, float startBlend, bool instant)
        {
            bool positionChanged = cameraPosition != _currentCameraPosition || !Mathf.Approximately(startBlend, _currentStartBlend);
            _currentCameraPosition = cameraPosition;
            _currentStartBlend = startBlend;

            if (positionChanged)
                _currentBlend = startBlend;

            for (int i = 0; i < _rigs.Count; i++)
                _rigs[i].SetCameraPosition(cameraPosition, instant);
        }
        private float _currentStartBlend = 1f;

        // Close on a camera position: that position at its own zoom (blend 0), also when it is already the position but
        // the wheel has zoomed the view out. The freckle brush uses it when a touch-up tool goes on.
        public void ZoomIn(CameraPosition cameraPosition)
        {
            _currentCameraPosition = cameraPosition;
            _currentStartBlend = 0f;
            _currentBlend = 0f;
            for (int i = 0; i < _rigs.Count; i++)
                _rigs[i].SetCameraPosition(cameraPosition);
        }

        // Whether the view is already close on the face (the Face or Eyes position, zoomed out at most a third of the
        // way by the wheel).
        public bool IsCloseOnFace => (_currentCameraPosition == CameraPosition.Face || _currentCameraPosition == CameraPosition.Eyes) && _currentBlend <= 0.35f;

        public void LockCameras()
        {
            for (int i = 0; i < _rigs.Count; i++)
                _rigs[i].LockCamera();
        }

        public void UnlockCameras()
        {
            for (int i = 0; i < _rigs.Count; i++)
                _rigs[i].UnlockCamera();
        }

        // Returns true if scroll input actually moved _currentBlend this frame — Tick uses that to
        // pick ScrollZoomSmoothness instead of CategoryZoomSmoothness for this frame's catch-up.
        private bool HandleScrollZoom()
        {
            // Don't zoom the character out from under the user while they're scrolling a UI panel
            // (e.g. a category list) that happens to sit over the viewport.
            if (IsPointerOverBlockingUI())
                return false;

            float scroll;
#if ENABLE_LEGACY_INPUT_MANAGER
            scroll = Input.GetAxis("Mouse ScrollWheel");
#elif QFS_INPUT_SYSTEM
            // Mouse.current is null on devices without a mouse (touch-only, gamepad-only).
            var mouse = UnityEngine.InputSystem.Mouse.current;
            scroll = mouse != null ? mouse.scroll.ReadValue().y * LegacyMouseDeltaSensitivity : 0f;
#else
            scroll = 0f;
#endif

            if (Mathf.Abs(scroll) <= 0.01f)
                return false;

            float zoomRange = GetZoomRange();
            float blendPerNotch = zoomRange > 0.0001f ? ScrollZoomSpeed / Mathf.Sqrt(zoomRange) : ScrollZoomSpeed;
            blendPerNotch *= GetScrollSpeed();

            // The closer to fully zoomed in we already are, the slower zoom feels — a
            // percentage-of-remaining-distance falloff (same idea as map/orbit zoom controls),
            // floored so it's still possible to zoom back out from near blend 0.
            float zoomInSlowdown = Mathf.Max(_currentBlend, MinZoomInSlowdownFactor);

            _currentBlend -= scroll * blendPerNotch * zoomInSlowdown;
            _currentBlend = Mathf.Clamp01(_currentBlend);
            return true;
        }

        // The character viewport (CharacterRenderTextureInstance) is itself a raycastable UI Image —
        // it has to be, so mouse orbit/scroll can hit it — so a plain EventSystem.IsPointerOverGameObject()
        // check would block scroll-zoom while hovering the character too. Raycast instead and only
        // treat it as "over UI" if the topmost hit is something other than the viewport itself.
        private bool IsPointerOverBlockingUI()
        {
            if (EventSystem.current == null) return false;

            if (!TryReadPointer(out Vector2 pointerPosition)) return false;

            var pointerData = new PointerEventData(EventSystem.current) { position = pointerPosition };
            _raycastResultsBuffer.Clear();
            EventSystem.current.RaycastAll(pointerData, _raycastResultsBuffer);

            if (_raycastResultsBuffer.Count == 0) return false;

            var topHit = _raycastResultsBuffer[0].gameObject;
            if (topHit.GetComponentInParent<CharacterRenderTextureInstance>() != null)
                return false;

            return ExecuteEvents.GetEventHandler<IScrollHandler>(topHit) != null;
        }

        private static bool TryReadPointer(out Vector2 pointerPosition)
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            pointerPosition = Input.mousePosition;
            return true;
#elif QFS_INPUT_SYSTEM
            var mouse = UnityEngine.InputSystem.Mouse.current;
            pointerPosition = mouse != null ? mouse.position.ReadValue() : Vector2.zero;
            return mouse != null;
#else
            pointerPosition = Vector2.zero;
            return false;
#endif
        }

        // Reference distance for scroll sensitivity, taken from the first rig that has one (in
        // practice there's only ever one active character rig during editing). Falls back to a flat
        // 1 (i.e. ScrollZoomSpeed used as-is) before any rig has a current target yet.
        private float GetZoomRange()
        {
            for (int i = 0; i < _rigs.Count; i++)
            {
                float range = _rigs[i].GetZoomRange();
                if (range > 0.0001f) return range;
            }
            return 1f;
        }

        // Reference scroll speed, taken from the first rig that has a current target (in practice
        // there's only ever one active character rig during editing).
        private float GetScrollSpeed()
        {
            for (int i = 0; i < _rigs.Count; i++)
            {
                float? speed = _rigs[i].GetScrollSpeed();
                if (speed.HasValue) return speed.Value;
            }
            return 1f;
        }

        private void HandleOrbit()
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetMouseButton(1))
            {
                float mouseX = Input.GetAxis("Mouse X");
                ApplyOrbitDelta(mouseX);
            }
#elif QFS_INPUT_SYSTEM
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse != null && mouse.rightButton.isPressed)
            {
                float mouseX = mouse.delta.x.ReadValue() * LegacyMouseDeltaSensitivity;
                ApplyOrbitDelta(mouseX);
            }
#endif
        }

        internal void ApplyOrbitDelta(float mouseX)
        {
            _targetAngle += mouseX * DegreesPerMouseAxisUnit;
        }
    }
}
