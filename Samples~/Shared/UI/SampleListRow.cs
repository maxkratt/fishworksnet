using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Fishworks.NET.Samples
{
    /// <summary>
    /// One row of a <see cref="SampleList"/>: an avatar, one or more labels, a badge and one or more buttons.
    /// </summary>
    [HelpURL("https://github.com/maxkratt/fishworksnet/blob/master/Samples~/Shared/README.md")]
    public class SampleListRow : MonoBehaviour
    {
        /// <summary>
        /// The image showing the avatar.
        /// </summary>
        [SerializeField]
        [Tooltip("The avatar.")]
        private RawImage _avatar;
        /// <summary>
        /// The row's texts, the name first.
        /// </summary>
        [SerializeField]
        [Tooltip("The row's texts, the name first.")]
        private Text[] _labels = Array.Empty<Text>();
        /// <summary>
        /// A short tag such as YOU, hidden while unset.
        /// </summary>
        [SerializeField]
        [Tooltip("A short tag such as YOU, hidden while unset.")]
        private Text _badge;
        /// <summary>
        /// The row's button, hidden while it has nothing to do.
        /// </summary>
        [SerializeField]
        [Tooltip("The row's button, hidden while it has nothing to do.")]
        private Button _button;
        /// <summary>
        /// The label of <see cref="_button"/>, or <see langword="null"/> when the button shows an icon.
        /// </summary>
        [SerializeField]
        [Tooltip("The button's label. Leave empty for a button that shows an icon.")]
        private Text _buttonLabel;
        /// <summary>
        /// The buttons after <see cref="_button"/>, such as Ban beside Kick, each hidden while it has nothing to do.
        /// </summary>
        [SerializeField]
        [Tooltip("Buttons after the first, such as Ban beside Kick, each hidden while it has nothing to do.")]
        private Button[] _moreButtons = Array.Empty<Button>();
        /// <summary>
        /// The label of each of <see cref="_moreButtons"/>, in the same order.
        /// </summary>
        [SerializeField]
        [Tooltip("The label of each of the more buttons, in the same order.")]
        private Text[] _moreButtonLabels = Array.Empty<Text>();
        /// <summary>
        /// The colour of the avatar's square until Steam sends the picture.
        /// </summary>
        [SerializeField]
        [Tooltip("The colour of the avatar's square until Steam sends the picture.")]
        private Color _emptyAvatarColor = new(0.1647f, 0.2784f, 0.3686f, 1f);

        /// <summary>
        /// Sets the text of one of the row's labels.
        /// </summary>
        /// <param name="index">The label's index, the name being 0.</param>
        /// <param name="text">The text.</param>
        public void SetLabel(int index, string text) => _labels[index].text = text;

        /// <summary>
        /// Sets the avatar.
        /// </summary>
        /// <param name="texture">The avatar, or <see langword="null"/> for an empty square.</param>
        public void SetAvatar(Texture texture)
        {
            _avatar.texture = texture;
            _avatar.color = texture != null ? Color.white : _emptyAvatarColor;
        }

        /// <summary>
        /// Shows or hides the badge.
        /// </summary>
        /// <param name="text">The badge's text, or <see langword="null"/> to hide it.</param>
        public void SetBadge(string text)
        {
            _badge.text = text;
            _badge.gameObject.SetActive(text is not null);
        }

        /// <summary>
        /// Shows or hides the row's first button.
        /// </summary>
        /// <param name="text">The button's label, or <see langword="null"/> for a button that shows an icon.</param>
        /// <param name="clicked">What a click does, replacing what it did before, or <see langword="null"/> to hide the button.</param>
        public void SetButton(string text, UnityAction clicked) => SetButton(_button, _buttonLabel, text, clicked);

        /// <summary>
        /// Shows or hides one of the row's buttons.
        /// </summary>
        /// <param name="index">The button's index, the first being 0.</param>
        /// <param name="text">The button's label.</param>
        /// <param name="clicked">What a click does, replacing what it did before, or <see langword="null"/> to hide the button.</param>
        public void SetButton(int index, string text, UnityAction clicked)
        {
            if (index == 0)
                SetButton(text, clicked);
            else
                SetButton(_moreButtons[index - 1], _moreButtonLabels[index - 1], text, clicked);
        }

        /// <summary>
        /// Shows or hides a button.
        /// </summary>
        /// <param name="button">The button.</param>
        /// <param name="label">The button's label, or <see langword="null"/> when the button shows an icon.</param>
        /// <param name="text">The label's text.</param>
        /// <param name="clicked">What a click does, replacing what it did before, or <see langword="null"/> to hide the button.</param>
        private static void SetButton(Button button, Text label, string text, UnityAction clicked)
        {
            button.onClick.RemoveAllListeners();
            button.gameObject.SetActive(clicked is not null);

            if (label != null)
                label.text = text;

            if (clicked is not null)
                button.onClick.AddListener(clicked);
        }
    }
}
