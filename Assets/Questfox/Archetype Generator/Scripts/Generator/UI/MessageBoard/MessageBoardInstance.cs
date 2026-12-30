using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace QFS
{
    [RequireComponent(typeof(CanvasGroup))]
    public class MessageBoardInstance : MonoBehaviour
    {
        [SerializeField] private TMP_Text _messageText;
        [SerializeField] private AnimationCurve _transparencyOverTime;
        [SerializeField] private int _maxTime;

        private float _timer;
        private CanvasGroup _canvasGroup;

        private void Start()
        {
            _canvasGroup = GetComponent<CanvasGroup>();
        }

        public void Populate(string message)
        {
            _messageText.text = message;
            _timer = 0f;
        }

        private void Update()
        {
            _canvasGroup.alpha = _transparencyOverTime.Evaluate(_timer / ((float)_maxTime));

            if (_timer > _maxTime)
                Destroy(this.gameObject);
            
            _timer += Time.deltaTime;
        }
    }
}
