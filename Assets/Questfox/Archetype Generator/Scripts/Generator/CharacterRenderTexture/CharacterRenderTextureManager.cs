using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class CharacterRenderTextureManager : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private CharacterRenderTextureInstance _instancePrefab;
        [SerializeField] private RectTransform _arrchetypeParent;
        [SerializeField] private RectTransform _npcParent;
        [SerializeField] private GridLayoutGroup _grid;
        [SerializeField] private RectMask2D _rectMask2D;
        [SerializeField] private Vector3 _totalOffsetForNPCMode;
        [SerializeField] private float _zoomOffsetForNPCMode;

        private List<GeneratorManager> _generators;
        private int _count;
        private int _rowCount;
        private int _columnCount;

        private List<CharacterRenderTextureInstance> _instances = new();

        private float _settleTime = 0.5f;
        private int _lastWidth;
        private int _lastHeight;
        private float _lastChangeTime;
        private bool _waitingForSettle;

        private void Start()
        {
            _lastWidth = Screen.width;
            _lastHeight = Screen.height;
        }

        private void Update()
        {
            if (Screen.width != _lastWidth || Screen.height != _lastHeight)
            {
                _lastWidth = Screen.width;
                _lastHeight = Screen.height;

                _lastChangeTime = Time.unscaledTime;
                _waitingForSettle = true;
            }

            if (_waitingForSettle &&
                Time.unscaledTime - _lastChangeTime >= _settleTime)
            {
                _waitingForSettle = false;
                RefreshCameras();
            }
        }

        public void RefreshCameras() => RefreshCameras(_generators, _count, true);

        public void RefreshCameras(List<GeneratorManager> generators, int count) => RefreshCameras(generators, count, false);

        public void RefreshCameras(List<GeneratorManager> generators, int count, bool force)
        {
            if (!force && _instances.Count > 0 && generators == _generators && count == _count)
                return;

            for (int i = _arrchetypeParent.childCount - 1; i >= 0; i--)
                Destroy(_arrchetypeParent.GetChild(i).gameObject);

            for (int i = _npcParent.childCount - 1; i >= 0; i--)
                Destroy(_npcParent.GetChild(i).gameObject);

            _generators = generators;
            _count = count;

            _rowCount = _count > 3 ? 2 : 1;
            _rowCount = Mathf.Min(_rowCount, 2);

            _columnCount = Mathf.CeilToInt(_count / (float)_rowCount);

            SetupGrid(_columnCount, _rowCount);

            _instances.Clear();
            for (int i = 0; i < count; i++)
                _instances.Add(Instantiate(_instancePrefab, _count == 1 ? _npcParent : _arrchetypeParent));

            for (int i = 0; i < Mathf.Min(generators.Count,count); i++)
                AddCharacter(generators[i], i);
        }

        public void AddCharacter(GeneratorManager generator, int idx)
        {
            int row = 0, column = 0;
            for (int i = 0; i < idx; i++)
            {
                column++;
                if (column > _columnCount)
                {
                    column = 0;
                    row++;
                }
            }

            var instance = _instances[idx];

            Vector2 cellSize = _count == 1 ? new Vector2(Screen.width, Screen.height) : _grid.cellSize;
            generator.Camera.TotalOffset = _count == 1 ? _totalOffsetForNPCMode : Vector3.zero;
            generator.Camera.ZoomOffset = _count == 1 ? _zoomOffsetForNPCMode : 0;
            instance.Populate(generator, cellSize, row, column, _rowCount, _columnCount);
        }

        void SetupGrid(int columns, int rows)
        {
            _grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            _grid.constraintCount = columns;

            _rectMask2D.enabled = true;

            _grid.padding.left   = 0;
            _grid.padding.top    = 0;

            float spacingX = _grid.spacing.x;
            float spacingY = _grid.spacing.y;

            float availableWidth = _arrchetypeParent.rect.width - spacingX * (columns - 1);
            float availableHeight = _arrchetypeParent.rect.height - spacingY * (rows - 1);

            float cellWidth = availableWidth / columns;
            float cellHeight = availableHeight / rows;

            _grid.cellSize = new Vector2(cellWidth, cellHeight);
        }
    }
}
