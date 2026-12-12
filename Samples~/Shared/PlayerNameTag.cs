using FishNet.Connection;
using FishNet.Object;
using UnityEngine;
using UnityEngine.UI;

namespace Fishworks.Samples
{
    /// <summary>
    /// Shows the Steam name of the player who owns this object above it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The owner's SteamID comes from <see cref="FishworksTransport.SharedSteamIds"/>, which the server fills from the link Steam
    /// authenticated, so a client cannot claim another player's name. Each peer turns the SteamID into a name through its own Steam.
    /// </para>
    /// <para>
    /// The tag is a uGUI text on an overlay canvas of its own, drawn under the sample panels and moved over the object each frame. A
    /// dedicated server makes none.
    /// </para>
    /// </remarks>
    public class PlayerNameTag : NetworkBehaviour
    {
        /// <summary>
        /// How far above the object's origin the name is shown, in metres.
        /// </summary>
        [SerializeField]
        [Tooltip("How far above the object's origin the name is shown, in metres.")]
        private float _height = 1.4f;
        /// <summary>
        /// The SteamIDs the transport shares, or <see langword="null"/> while this client has not started the object.
        /// </summary>
        private SharedSteamIds _sharedSteamIds;
        /// <summary>
        /// Reads the owner's name.
        /// </summary>
        private SteamProfiles _steamProfiles;
        /// <summary>
        /// The canvas the tag is drawn on.
        /// </summary>
        private Canvas _canvas;
        /// <summary>
        /// The text holding the name.
        /// </summary>
        private Text _nameLabel;
        /// <summary>
        /// The size of the tag, in pixels.
        /// </summary>
        private static readonly Vector2 NameSize = new(240f, 24f);
        /// <summary>
        /// The canvas's sort order, below the sample panels, which sit on 0.
        /// </summary>
        private const int TagSortingOrder = -10;

        /// <summary>
        /// Makes the tag and follows whatever changes the name on it.
        /// </summary>
        public override void OnStartClient()
        {
            base.OnStartClient();

            FishworksTransport transport = NetworkManager.TransportManager.GetTransport<FishworksTransport>();

            if (transport == null)
                return;

            MakeTag();

            _steamProfiles = new();
            _steamProfiles.ProfileChanged += OnProfileChanged;
            _sharedSteamIds = transport.SharedSteamIds;
            _sharedSteamIds.SteamIdChanged += OnSteamIdChanged;

            RefreshName();
        }

        /// <summary>
        /// Shows the new owner's name.
        /// </summary>
        /// <param name="previousOwner">The owner before.</param>
        public override void OnOwnershipClient(NetworkConnection previousOwner)
        {
            base.OnOwnershipClient(previousOwner);

            if (_sharedSteamIds is not null)
                RefreshName();
        }

        /// <summary>
        /// Removes the tag.
        /// </summary>
        public override void OnStopClient()
        {
            base.OnStopClient();

            RemoveTag();
        }

        /// <summary>
        /// Removes the tag of an object destroyed without being despawned, as a scene unload does.
        /// </summary>
        private void OnDestroy() => RemoveTag();

        /// <summary>
        /// Moves the tag over the object, and hides it while the object is behind the camera.
        /// </summary>
        private void LateUpdate()
        {
            if (_sharedSteamIds is null)
                return;

            Camera camera = Camera.main;
            Vector3 screenPoint = camera != null ? camera.WorldToScreenPoint(transform.position + (Vector3.up * _height)) : Vector3.zero;
            _canvas.enabled = screenPoint.z > 0f;

            // An overlay canvas lays its objects out in screen pixels.
            _nameLabel.rectTransform.position = new(screenPoint.x, screenPoint.y, 0f);
        }

        /// <summary>
        /// Shows the owner's name once the server has said who the owner is.
        /// </summary>
        /// <param name="clientId">The client that became known or left.</param>
        /// <param name="steamId">Its SteamID64.</param>
        private void OnSteamIdChanged(int clientId, ulong steamId)
        {
            if (clientId == OwnerId)
                RefreshName();
        }

        /// <summary>
        /// Shows the owner's name once Steam has sent it.
        /// </summary>
        /// <param name="steamId">The SteamID64 whose profile changed.</param>
        private void OnProfileChanged(ulong steamId)
        {
            if (_sharedSteamIds.TryGetSteamId(Owner, out ulong ownerSteamId) && ownerSteamId == steamId)
                RefreshName();
        }

        /// <summary>
        /// Writes the owner's name on the tag, or nothing while the owner's SteamID is unknown.
        /// </summary>
        private void RefreshName()
        {
            if (!_sharedSteamIds.TryGetSteamId(Owner, out ulong steamId))
            {
                _nameLabel.text = string.Empty;

                return;
            }

            string ownerName = _steamProfiles.GetName(steamId);
            _nameLabel.text = IsOwner ? $"{ownerName} (you)" : ownerName;
        }

        /// <summary>
        /// Makes the tag's canvas and text.
        /// </summary>
        private void MakeTag()
        {
            _canvas = new GameObject($"{name} Name Tag", typeof(Canvas)).GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = TagSortingOrder;

            _nameLabel = new GameObject("Name", typeof(Text), typeof(Shadow)).GetComponent<Text>();
            _nameLabel.rectTransform.SetParent(_canvas.transform, worldPositionStays: false);
            _nameLabel.rectTransform.sizeDelta = NameSize;
            _nameLabel.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _nameLabel.fontSize = 14;
            _nameLabel.fontStyle = FontStyle.Bold;
            _nameLabel.alignment = TextAnchor.MiddleCenter;
            _nameLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            _nameLabel.color = Color.white;
            _nameLabel.raycastTarget = false;
        }

        /// <summary>
        /// Stops following changes and destroys the tag, when there is one.
        /// </summary>
        private void RemoveTag()
        {
            if (_sharedSteamIds is null)
                return;

            _sharedSteamIds.SteamIdChanged -= OnSteamIdChanged;
            _sharedSteamIds = null;
            _steamProfiles.Dispose();

            if (_canvas != null)
                Destroy(_canvas.gameObject);
        }
    }
}
