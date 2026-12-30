using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal sealed class UISkinDetailTab : MonoBehaviour
    {
        [SerializeField] private Button _button;
        [SerializeField] private TMP_Text _label;
        [SerializeField] private TMP_Text _selectedLabel;
        [SerializeField] private GameObject _selectedMarker;

        public Button Button => _button;

        public void Populate(string title)
        {
            _label.text = title;
            _selectedLabel.text = title;
        }

        public void SetSelected(bool selected) => _selectedMarker.SetActive(selected);
    }
}
