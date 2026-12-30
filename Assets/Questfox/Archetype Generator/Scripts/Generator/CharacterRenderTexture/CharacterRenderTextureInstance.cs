using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class CharacterRenderTextureInstance : MonoBehaviour
    {
        [SerializeField] private RawImage _rawImage;
        [SerializeField] private RectMask2D _rectMask2D;
        [SerializeField] private CameraRig _camera;
        [SerializeField] private GeneratorManager _generator;
        [SerializeField] private GameObject _loadingSpinner;
        [SerializeField] private CharacterRecipeRightClickTrigger _rightClickTrigger;
        
        [Header("Render Texture")]
        [SerializeField] private float _resolutionMultiplier = 2;
        [SerializeField] private int _textureDepth = 24;

        private int _row, _column, _rowCount, _columnCount;
        private static bool _alphaErrorReported;

        public void UpdateLoadingSpinner(bool value)
        {
            if (_loadingSpinner != null)
                _loadingSpinner.SetActive(value);
            _rawImage.enabled = !value;
        }

        public void Populate(GeneratorManager generator, Vector2 cellSize, int row, int column, int rowCount, int columnCount)
        {
            // When we only have one character, we dont need a mask
            _rectMask2D.enabled = rowCount != 1 || columnCount != 1;

            _generator = generator;
            _rightClickTrigger.SetGenerator(_generator);
            _rightClickTrigger.SetView(_rawImage);
            _rightClickTrigger.SetIsArchetypeCandidateGrid(rowCount != 1 || columnCount != 1);
            _rightClickTrigger.enabled = true;
            _camera = generator.Camera;
            if (!CharacterRenderPipeline.HasPreviewAlpha)
            {
                _camera.Camera.enabled = false;
                _rawImage.enabled = false;
                if (!_alphaErrorReported)
                {
                    _alphaErrorReported = true;
                    Debug.LogError("Archetype Generator live previews are hidden: the active HDRP asset's color buffer has no alpha channel. "
                        + "Set Rendering > Color Buffer Format to R16G16B16A16 on the HDRP asset to show them.");
                }
                return;
            }
            _row = row;
            _column = column;
            _rowCount = rowCount;
            _columnCount = columnCount;

            _generator.OnLoading += UpdateLoadingSpinner;
            UpdateLoadingSpinner(_generator.Loading);
    
            int width  = Mathf.RoundToInt(cellSize.x * _resolutionMultiplier);
            int height = Mathf.RoundToInt(cellSize.y * _resolutionMultiplier);

            var previousRT = _camera.Camera.targetTexture;

            RenderTexture rt = new RenderTexture(
                width,
                height,
                _textureDepth,
                RenderTextureFormat.ARGB32
            );

            rt.Create();

            _camera.Camera.targetTexture = rt;

            _camera.Camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.Camera.backgroundColor = new Color(0, 0, 0, 0);
            CharacterRenderPipeline.Configure(_camera.Camera, CharacterCapturePolicy.Transparent);
            _camera.Camera.enabled = true;
#if UNITY_WEBGL && !UNITY_EDITOR
            SkinDetailWarmup.Schedule(_camera.Camera);
#endif

            _rawImage.texture = rt;
            _rawImage.color = Color.white;

            if (previousRT != null)
            {
                previousRT.Release();
                Destroy(previousRT);
            }
        }

        private void OnDestroy()
        {
            if(_generator != null)
                _generator.OnLoading -= UpdateLoadingSpinner;
        }
    }
}
