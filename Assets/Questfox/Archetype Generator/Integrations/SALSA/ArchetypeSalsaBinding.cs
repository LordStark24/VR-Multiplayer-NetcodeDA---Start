#if QFS_SALSA
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterFaceCapture))]
    [AddComponentMenu("Archetype Generator/SALSA Face Binding")]
    public sealed class ArchetypeSalsaBinding : MonoBehaviour
    {
        [SerializeField, HideInInspector] private List<string> _declared = new List<string>();
        private CharacterFaceCapture _capture;

        private void OnEnable()
        {
            _capture = GetComponent<CharacterFaceCapture>();
            foreach (var viseme in ArchetypeSalsa.Visemes)
            {
                string shape = FaceCaptureShapes.NameOf(viseme);
                if (_capture.IsExternallyDriven(shape)) continue;
                _capture.SetExternallyDriven(shape, true);
                if (!_declared.Contains(shape)) _declared.Add(shape);
            }
            _capture.FaceRenderersChanged += Configure;
            Configure();
        }

        private void OnDisable()
        {
            if (_capture == null) return;
            _capture.FaceRenderersChanged -= Configure;
            foreach (string shape in _declared) _capture.SetExternallyDriven(shape, false);
            _declared.Clear();
        }

        private void Configure()
        {
            if (_capture.FaceRenderers.Count > 0) ArchetypeSalsa.Configure(gameObject, _capture.FaceRenderers);
        }
    }
}
#endif
