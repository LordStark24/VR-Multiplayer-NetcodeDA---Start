using TMPro;
using UnityEngine;

namespace QFS
{
    internal class EmotionRangeRow : MonoBehaviour
    {
        [SerializeField] private TMP_Text _label;
        [SerializeField] private RangedSlider _slider;

        private string _blendShapeName;

        public void Populate(string blendShapeName, string label, float min, float max, RangedFloat current)
        {
            _blendShapeName = blendShapeName;

            if (_label != null)
                _label.text = label;

            _slider.Limits = new RangedFloat(min, max);
            _slider.SetValue(current);
            _slider.OnValueChanged.AddListener(OnValueChanged);
        }

        private void OnDestroy()
        {
            if (_slider != null)
                _slider.OnValueChanged.RemoveListener(OnValueChanged);
        }

        private void OnValueChanged(RangedFloat value) { }
    }
}
