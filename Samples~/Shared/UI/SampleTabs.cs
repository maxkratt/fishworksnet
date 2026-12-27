using System;
using UnityEngine;
using UnityEngine.UI;

namespace Fishworks.NET.Samples
{
    /// <summary>
    /// A row of toggles in one toggle group, drawn as tabs: one is always picked, and its label changes colour.
    /// </summary>
    [HelpURL("https://github.com/maxkratt/fishworksnet/blob/master/Samples~/Shared/README.md")]
    public class SampleTabs : MonoBehaviour
    {
        /// <summary>
        /// The index of the picked tab.
        /// </summary>
        public int Selected
        {
            get => _selected;
            set
            {
                _selected = value;

                for (int i = 0; i < _toggles.Length; i++)
                    _toggles[i].SetIsOnWithoutNotify(i == value);

                RefreshLabels();
            }
        }
        /// <summary>
        /// One toggle per tab, in order.
        /// </summary>
        [SerializeField]
        [Tooltip("One toggle per tab, in order.")]
        private Toggle[] _toggles = Array.Empty<Toggle>();
        /// <summary>
        /// The label of each tab, in the order of <see cref="_toggles"/>.
        /// </summary>
        [SerializeField]
        [Tooltip("The label of each tab, in the same order.")]
        private Text[] _labels = Array.Empty<Text>();
        /// <summary>
        /// The colour of the labels of the tabs that are not picked.
        /// </summary>
        [SerializeField]
        [Tooltip("The label colour of the tabs that are not picked.")]
        private Color _labelColor = new(0.7216f, 0.7686f, 0.8118f, 1f);
        /// <summary>
        /// The colour of the picked tab's label.
        /// </summary>
        [SerializeField]
        [Tooltip("The label colour of the picked tab.")]
        private Color _selectedLabelColor = Color.white;
        /// <summary>
        /// The index of the picked tab, behind <see cref="Selected"/>.
        /// </summary>
        private int _selected;

        /// <summary>
        /// Listens to the toggles.
        /// </summary>
        private void Awake()
        {
            for (int i = 0; i < _toggles.Length; i++)
            {
                int index = i;
                _toggles[i].onValueChanged.AddListener(isOn => OnToggleChanged(index, isOn));
            }
        }

        /// <summary>
        /// Picks the tab whose toggle turned on. The toggle group turns the others off.
        /// </summary>
        /// <param name="index">The tab's index.</param>
        /// <param name="isOn">True when its toggle turned on.</param>
        private void OnToggleChanged(int index, bool isOn)
        {
            if (!isOn)
                return;

            _selected = index;
            RefreshLabels();
        }

        /// <summary>
        /// Colours the labels.
        /// </summary>
        private void RefreshLabels()
        {
            for (int i = 0; i < _labels.Length; i++)
                _labels[i].color = i == _selected ? _selectedLabelColor : _labelColor;
        }
    }
}
