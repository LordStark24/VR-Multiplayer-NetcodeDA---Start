using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    [RequireComponent(typeof(Image))]
    internal class UIGradient : BaseMeshEffect
    {
        [SerializeField] private bool horizontal = true;
        [SerializeField] private Color topColor = Color.white;
        [SerializeField] private Color bottomColor = Color.black;

        public Color TopColor
        {
            get => topColor;
            set
            {
                topColor = value;
                SetDirty();
            }
        }

        public Color BottomColor
        {
            get => bottomColor;
            set
            {
                bottomColor = value;
                SetDirty();
            }
        }

        public void SetTopColor(Color color)
        {
            topColor = color;
            SetDirty();
        }

        public void SetBottomColor(Color color)
        {
            bottomColor = color;
            SetDirty();
        }

        private void SetDirty()
        {
            if (graphic != null)
                graphic.SetVerticesDirty();
        }

        public override void ModifyMesh(VertexHelper vh)
        {
            if (!IsActive() || vh.currentVertCount == 0)
                return;

            UIVertex vertex = new UIVertex();

            float topX = float.MinValue;
            float bottomX = float.MaxValue;
            float topY = float.MinValue;
            float bottomY = float.MaxValue;

            // Find vertical bounds
            for (int i = 0; i < vh.currentVertCount; i++)
            {
                vh.PopulateUIVertex(ref vertex, i);
                float x = vertex.position.x;
                float y = vertex.position.y;

                if (x > topX) topX = x;
                if (x < bottomX) bottomX = x;
                if (y > topY) topY = y;
                if (y < bottomY) bottomY = y;
            }
            
            float width = topX - bottomX;
            float height = topY - bottomY;
            if (Mathf.Approximately(height, 0f) || Mathf.Approximately(width, 0f))
                return;

            // Apply gradient
            for (int i = 0; i < vh.currentVertCount; i++)
            {
                vh.PopulateUIVertex(ref vertex, i);

                if (horizontal)
                {
                    float t = (vertex.position.x - bottomX) / width;
                    vertex.color *= Color.Lerp(bottomColor, topColor, t);
                }
                else
                {
                    float t = (vertex.position.y - bottomY) / height;
                    vertex.color *= Color.Lerp(bottomColor, topColor, t);
                }

                vh.SetUIVertex(vertex, i);
            }
        }

#if UNITY_EDITOR
        protected override void OnValidate()
        {
            base.OnValidate();
            SetDirty();
        }
#endif
    }
}
