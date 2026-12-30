using System;
using UnityEngine;
using Painter = QFS.HatStyleShapes.Painter;

namespace QFS
{
    // A small padlock beside a dice: open (a thin light outline) = the value is free; closed (filled white) = it stays as it
    // is when something rolls it (CreatorLocks). A click toggles it. Drawn in code like the hat and glasses glyphs, so any
    // slider can get one: Create it, place its Rect, and let Changed dim that row's dice.
    internal sealed class UILockToggle : MonoBehaviour
    {
        private HatStyleShapes _shapes;
        private HatStyleControl _control;
        private string _key;

        // After a click, with the new state.
        internal Action<bool> Changed;

        internal RectTransform Rect => _shapes.rectTransform;
        internal bool Locked => CreatorLocks.IsLocked(_key);

        internal static UILockToggle Create(Transform parent, string key)
        {
            var go = new GameObject("Lock", typeof(RectTransform), typeof(CanvasRenderer));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var toggle = go.AddComponent<UILockToggle>();
            toggle._key = key;
            toggle._shapes = go.AddComponent<HatStyleShapes>();
            toggle._shapes.color = Color.white;
            toggle._control = go.AddComponent<HatStyleControl>();
            toggle._control.StateChanged = toggle._shapes.SetVerticesDirty;
            toggle._control.Clicked = _ => toggle.Set(!toggle.Locked);
            toggle._shapes.Paint = toggle.Paint;
            return toggle;
        }

        internal void Set(bool locked)
        {
            CreatorLocks.Set(_key, locked);
            _shapes.SetVerticesDirty();
            Changed?.Invoke(locked);
        }

        // Redraw after the lock changed elsewhere.
        internal void Refresh() => _shapes.SetVerticesDirty();

        private void Paint(Painter p)
        {
            var r = _shapes.rectTransform.rect;
            if (_control.Hovered) p.Fill(Painter.RoundRect(r, r.width * .32f), new Color(1f, 1f, 1f, _control.Held ? .3f : .16f));
            bool locked = Locked;
            float half = Mathf.Min(r.width, r.height) * .29f;
            // The glyph's middle sits a little below its box's: the shackle's lift goes up.
            HatStyleGlyphs.Padlock(p, r.center + new Vector2(0f, -half * .15f), half, locked, new Color(1f, 1f, 1f, locked ? 1f : .7f));
        }
    }
}
