using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace QFS
{
    // Pointer handling for one part of the hat style widget: press, drag, release, double-click, hover, and
    // hold-to-repeat that speeds up the longer it is held. Works with both the old Input Manager and the Input System,
    // since uGUI's event system sends the same events for either.
    internal partial class HatStyleControl : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler, IPointerClickHandler,
        IInitializePotentialDragHandler, IBeginDragHandler, IEndDragHandler, IPointerEnterHandler, IPointerExitHandler
    {
        public Action<PointerEventData> Pressed, Dragged, Released, DoubleClicked, Clicked;
        // Hold-to-repeat: called once on press, then again and again while held. The argument grows the longer the
        // press lasts (1, 2, 3...), so a long hold covers ground faster.
        public Action<int> Repeat;
        // Redraw hook: press, release and hover changes (kept apart from the callbacks above, which callers own).
        public Action StateChanged;
        public bool Interactable = true;

        public bool Held { get; private set; }
        public bool Hovered { get; private set; }

        // The control a press is held on right now, if any: while a drag begun on a hat control lasts, wherever the
        // cursor goes, the preview character keeps her eyes off it (PreviewIdleFace).
        internal static HatStyleControl Pressing { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Pressing = null;

        const float FirstDelay = 0.32f;
        const float SlowInterval = 0.09f, FastInterval = 0.02f, RampSeconds = 1.4f;

        private float _heldFor, _nextRepeat;

        public void OnInitializePotentialDrag(PointerEventData eventData) => eventData.useDragThreshold = false;

        // Implementing the drag interfaces keeps a drag that starts here from scrolling the panel behind it.
        public void OnBeginDrag(PointerEventData eventData) { }
        public void OnEndDrag(PointerEventData eventData) { }

        public void OnPointerDown(PointerEventData eventData)
        {
            ObserveInput(eventData, "press");
            if (!Interactable || eventData.button != PointerEventData.InputButton.Left) return;
            Held = true;
            Pressing = this;
            _heldFor = 0f;
            _nextRepeat = FirstDelay;
            StateChanged?.Invoke();
            Pressed?.Invoke(eventData);
            Repeat?.Invoke(1);
            ObserveInput(eventData, "handler-return");
        }

        public void OnDrag(PointerEventData eventData)
        {
            ObserveInput(eventData, "drag");
            if (!Held) return;
            Dragged?.Invoke(eventData);
            ObserveInput(eventData, "handler-return");
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            ObserveInput(eventData, "release");
            if (!Held) return;
            Held = false;
            if (Pressing == this) Pressing = null;
            StateChanged?.Invoke();
            Released?.Invoke(eventData);
            ObserveInput(eventData, "handler-return");
        }

        partial void ObserveInput(PointerEventData data, string phase);

        public void OnPointerClick(PointerEventData eventData)
        {
            if (!Interactable || eventData.button != PointerEventData.InputButton.Left) return;
            ObserveInput(eventData, "click");
            if (eventData.clickCount == 2) DoubleClicked?.Invoke(eventData);
            else Clicked?.Invoke(eventData);
            ObserveInput(eventData, "handler-return");
        }

        public void OnPointerEnter(PointerEventData eventData) { Hovered = true; StateChanged?.Invoke(); }
        public void OnPointerExit(PointerEventData eventData) { Hovered = false; StateChanged?.Invoke(); }

        private void Update()
        {
            if (!Held || Repeat == null) return;
            // Real time, so a paused game still repeats; a recorded run (fixed capture frame rate) uses its game clock.
            _heldFor += Time.captureFramerate > 0 ? Time.deltaTime : Time.unscaledDeltaTime;
            while (_heldFor >= _nextRepeat && Held)
            {
                float ramp = Mathf.Clamp01((_heldFor - FirstDelay) / RampSeconds);
                _nextRepeat += Mathf.Lerp(SlowInterval, FastInterval, ramp * ramp);
                Repeat(1 + Mathf.FloorToInt(Mathf.Max(0f, _heldFor - FirstDelay) / 0.9f));
            }
        }

        private void OnDisable()
        {
            if (Pressing == this) Pressing = null;
            if (Held)
            {
                Held = false;
                Released?.Invoke(null);
            }
            Hovered = false;
            StateChanged?.Invoke();
        }

        // The pointer in this control's local units.
        public Vector2 Local(PointerEventData eventData)
        {
            var rect = (RectTransform)transform;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, eventData.position, eventData.pressEventCamera ?? eventData.enterEventCamera, out var local);
            return local;
        }
    }
}
