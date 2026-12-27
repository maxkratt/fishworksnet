using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Fishworks.NET.Samples
{
    /// <summary>
    /// A framed list with a header line and a scroll view of rows, copied from a hidden template row. It grows with its rows up to its
    /// visible row count, then scrolls.
    /// </summary>
    [HelpURL("https://github.com/maxkratt/fishworksnet/blob/master/Samples~/Shared/README.md")]
    public class SampleList : MonoBehaviour
    {
        /// <summary>
        /// The text of the header line.
        /// </summary>
        [SerializeField]
        [Tooltip("The text of the header line.")]
        private Text _headerLabel;
        /// <summary>
        /// The scroll view, sized to the rows up to <see cref="_visibleRowCount"/>.
        /// </summary>
        [SerializeField]
        [Tooltip("The scroll view, sized to the rows up to the visible row count.")]
        private LayoutElement _viewport;
        /// <summary>
        /// The object rows are added under.
        /// </summary>
        [SerializeField]
        [Tooltip("Where rows are added.")]
        private RectTransform _content;
        /// <summary>
        /// The inactive row copied for each entry, whose layout element says how tall a row is.
        /// </summary>
        [SerializeField]
        [Tooltip("An inactive row copied for each entry. Its Layout Element's preferred height is the height of a row.")]
        private SampleListRow _rowTemplate;
        /// <summary>
        /// The most rows shown before the list scrolls.
        /// </summary>
        [SerializeField]
        [Tooltip("Most rows shown before the list scrolls.")]
        private int _visibleRowCount = 6;
        /// <summary>
        /// True to hide the whole list, frame and header included, while it has no rows.
        /// </summary>
        [SerializeField]
        [Tooltip("Hides the whole list, frame and header included, while it has no rows.")]
        private bool _isHiddenWhenEmpty = true;
        /// <summary>
        /// The rows made so far, which are hidden rather than destroyed when the list shrinks.
        /// </summary>
        private readonly List<SampleListRow> _rows = new();

        /// <summary>
        /// Sets the header line's text.
        /// </summary>
        /// <param name="text">The text.</param>
        public void SetHeader(string text) => _headerLabel.text = text;

        /// <summary>
        /// Shows this many rows, copying the template for any the list does not have yet. Fill them with <see cref="GetRow"/>.
        /// </summary>
        /// <param name="count">How many rows to show.</param>
        public void SetCount(int count)
        {
            while (_rows.Count < count)
                _rows.Add(Instantiate(_rowTemplate, _content));

            for (int i = 0; i < _rows.Count; i++)
                _rows[i].gameObject.SetActive(i < count);

            _viewport.preferredHeight = _rowTemplate.GetComponent<LayoutElement>().preferredHeight * Mathf.Min(count, _visibleRowCount);
            gameObject.SetActive(count > 0 || !_isHiddenWhenEmpty);
        }

        /// <summary>
        /// Gets a row.
        /// </summary>
        /// <param name="index">Its index, below the count last passed to <see cref="SetCount"/>.</param>
        /// <returns>The row.</returns>
        public SampleListRow GetRow(int index) => _rows[index];
    }
}
