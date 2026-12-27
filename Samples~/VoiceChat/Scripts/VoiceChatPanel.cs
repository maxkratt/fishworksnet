using System.Collections.Generic;
using FishNet.Managing;
using FishNet.Managing.Server;
using FishNet.Transporting;
using UnityEngine;
using UnityEngine.UI;

namespace Fishworks.NET.Samples.VoiceChat
{
    /// <summary>
    /// Hosts, or joins a host by SteamID, and lists the players. Each player's <see cref="VoiceChatPlayer"/> carries their voice.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The scene's NetworkManager carries the Fishworks.NET transport with <see cref="FishworksTransport.ShareSteamIdsEnabled"/> on, a
    /// <see cref="SteamTicketAuthenticator"/>, and a PlayerSpawner that spawns a talking capsule for each player once it is authenticated.
    /// </para>
    /// <para>
    /// The panel is a canvas in the scene. This script listens to its buttons, and redraws it when FishNet, the transport or Steam
    /// reports a change.
    /// </para>
    /// </remarks>
    [HelpURL("https://github.com/maxkratt/fishworksnet/blob/master/Samples~/VoiceChat/README.md")]
    public class VoiceChatPanel : MonoBehaviour
    {
        /// <summary>
        /// Starts Steam for the scene.
        /// </summary>
        [SerializeField]
        [Tooltip("Starts Steam for the scene.")]
        private SteamBootstrap _steamBootstrap;
        /// <summary>
        /// The scene's NetworkManager.
        /// </summary>
        [SerializeField]
        [Tooltip("The scene's NetworkManager.")]
        private NetworkManager _networkManager;
        /// <summary>
        /// The status line under the title.
        /// </summary>
        [SerializeField]
        [Tooltip("The status line under the title.")]
        private Text _statusLabel;
        /// <summary>
        /// The part shown before hosting or joining.
        /// </summary>
        [SerializeField]
        [Tooltip("The part shown before hosting or joining.")]
        private GameObject _startGroup;
        /// <summary>
        /// The part shown while hosting, joining or joined.
        /// </summary>
        [SerializeField]
        [Tooltip("The part shown while hosting, joining or joined.")]
        private GameObject _sessionGroup;
        /// <summary>
        /// The button that hosts.
        /// </summary>
        [SerializeField]
        [Tooltip("Hosts.")]
        private Button _hostButton;
        /// <summary>
        /// The field the host's SteamID is entered in.
        /// </summary>
        [SerializeField]
        [Tooltip("Where the host's SteamID is entered.")]
        private InputField _hostSteamIdField;
        /// <summary>
        /// The button that pastes the clipboard into <see cref="_hostSteamIdField"/>.
        /// </summary>
        [SerializeField]
        [Tooltip("Pastes the clipboard into the SteamID field.")]
        private Button _pasteButton;
        /// <summary>
        /// The button that joins the SteamID entered.
        /// </summary>
        [SerializeField]
        [Tooltip("Joins the SteamID entered.")]
        private Button _joinButton;
        /// <summary>
        /// The button that copies this player's SteamID, shown to a host.
        /// </summary>
        [SerializeField]
        [Tooltip("Copies this player's SteamID. Shown to a host.")]
        private Button _copySteamIdButton;
        /// <summary>
        /// The button that stops hosting, or leaves.
        /// </summary>
        [SerializeField]
        [Tooltip("Stops hosting, or leaves.")]
        private Button _leaveButton;
        /// <summary>
        /// The label of <see cref="_leaveButton"/>.
        /// </summary>
        [SerializeField]
        [Tooltip("The leave button's label.")]
        private Text _leaveButtonLabel;
        /// <summary>
        /// The list of players.
        /// </summary>
        [SerializeField]
        [Tooltip("The list of players.")]
        private SampleList _playerList;
        /// <summary>
        /// The NetworkManager's Fishworks.NET transport.
        /// </summary>
        private FishworksTransport _transport;
        /// <summary>
        /// Reads players' names and avatars, or <see langword="null"/> when Steam is not up.
        /// </summary>
        private SteamProfiles _steamProfiles;
        /// <summary>
        /// True from pressing Host until pressing Join.
        /// </summary>
        private bool _isHost;

        /// <summary>
        /// Listens to the buttons, and to everything the panel shows.
        /// </summary>
        private void Awake()
        {
            // The bootstrap wakes first, so Steam is up here or never will be.
            if (!_steamBootstrap.IsSteamInitialized)
            {
                _statusLabel.text = "Steam could not be started, so this peer cannot host or join. The console says why.";
                _startGroup.SetActive(false);
                _sessionGroup.SetActive(false);

                return;
            }

            _transport = _networkManager.TransportManager.GetTransport<FishworksTransport>();
            _steamProfiles = new();

            _hostButton.onClick.AddListener(Host);
            _pasteButton.onClick.AddListener(PasteHostSteamId);
            _joinButton.onClick.AddListener(Join);
            _copySteamIdButton.onClick.AddListener(CopyOwnSteamId);
            _leaveButton.onClick.AddListener(Leave);

            _networkManager.ServerManager.OnServerConnectionState += OnServerConnectionState;
            _networkManager.ClientManager.OnClientConnectionState += OnClientConnectionState;
            _networkManager.ClientManager.OnAuthenticated += OnAuthenticated;
            _transport.SharedSteamIds.SteamIdChanged += OnSteamIdChanged;
            _steamProfiles.ProfileChanged += OnProfileChanged;

            _statusLabel.text = "Host, or paste a host's SteamID and join.";
            RefreshGroups();
            RefreshPlayerList();
        }

        /// <summary>
        /// Stops listening.
        /// </summary>
        private void OnDestroy()
        {
            if (_steamProfiles is null)
                return;

            _networkManager.ServerManager.OnServerConnectionState -= OnServerConnectionState;
            _networkManager.ClientManager.OnClientConnectionState -= OnClientConnectionState;
            _networkManager.ClientManager.OnAuthenticated -= OnAuthenticated;
            _transport.SharedSteamIds.SteamIdChanged -= OnSteamIdChanged;
            _steamProfiles.Dispose();
        }

        /// <summary>
        /// Starts a server and this player's own client, which joins it in process.
        /// </summary>
        private void Host()
        {
            _isHost = true;

            if (!_networkManager.ServerManager.StartConnection())
            {
                _statusLabel.text = "Could not start hosting. The console says why.";

                return;
            }

            _transport.RemoteSteamId = FishworksTransport.UnsetSteamId;
            _networkManager.ClientManager.StartConnection();
            _statusLabel.text = "Hosting. Share your SteamID with the other player.";
        }

        /// <summary>
        /// Connects to the SteamID entered.
        /// </summary>
        private void Join()
        {
            if (!ulong.TryParse(_hostSteamIdField.text.Trim(), out ulong hostSteamId) || hostSteamId == FishworksTransport.UnsetSteamId)
            {
                _statusLabel.text = "That is not a SteamID.";

                return;
            }

            _isHost = false;
            _statusLabel.text = $"Connecting to {hostSteamId}.";
            _transport.RemoteSteamId = hostSteamId;

            if (!_networkManager.ClientManager.StartConnection())
                _statusLabel.text = "Could not connect. The console says why.";
        }

        /// <summary>
        /// Stops this player's client, and the server when hosting.
        /// </summary>
        private void Leave()
        {
            _networkManager.ClientManager.StopConnection();

            if (_isHost)
                _networkManager.ServerManager.StopConnection(sendDisconnectMessage: true);
        }

        /// <summary>
        /// Pastes the clipboard into the SteamID field.
        /// </summary>
        private void PasteHostSteamId() => _hostSteamIdField.text = GUIUtility.systemCopyBuffer.Trim();

        /// <summary>
        /// Copies this player's SteamID to the clipboard.
        /// </summary>
        private void CopyOwnSteamId() => GUIUtility.systemCopyBuffer = _steamBootstrap.OwnSteamId.ToString();

        /// <summary>
        /// Drops a player. Its client reads <see cref="DisconnectReason.Kicked"/>.
        /// </summary>
        /// <param name="clientId">The player's client id.</param>
        private void Kick(int clientId) => _networkManager.ServerManager.Kick(clientId, KickReason.Unset);

        /// <summary>
        /// Redraws the panel as the server starts or stops.
        /// </summary>
        /// <param name="serverConnectionStateArgs">The state change.</param>
        private void OnServerConnectionState(ServerConnectionStateArgs serverConnectionStateArgs)
        {
            if (serverConnectionStateArgs.ConnectionState is LocalConnectionState.Stopped)
                _statusLabel.text = "Stopped hosting.";

            RefreshGroups();
        }

        /// <summary>
        /// Redraws the panel as this player's client connects or stops, and says why it stopped.
        /// </summary>
        /// <param name="clientConnectionStateArgs">The state change.</param>
        private void OnClientConnectionState(ClientConnectionStateArgs clientConnectionStateArgs)
        {
            // A host's status is about its server.
            if (!_isHost)
            {
                if (clientConnectionStateArgs.ConnectionState is LocalConnectionState.Started)
                    _statusLabel.text = "Connected. Waiting for Steam to approve this player.";
                else if (clientConnectionStateArgs.ConnectionState is LocalConnectionState.Stopped)
                    _statusLabel.text = DescribeDisconnect(_transport.LastDisconnectReason);
            }

            RefreshGroups();
        }

        /// <summary>
        /// Says so once Steam approved this player's ticket and the host let the player in.
        /// </summary>
        private void OnAuthenticated()
        {
            if (!_isHost)
                _statusLabel.text = "Joined the host.";
        }

        /// <summary>
        /// Redraws the list as a player joins or leaves.
        /// </summary>
        /// <param name="clientId">The player's client id.</param>
        /// <param name="steamId">The player's SteamID64.</param>
        private void OnSteamIdChanged(int clientId, ulong steamId) => RefreshPlayerList();

        /// <summary>
        /// Redraws the list once Steam has sent a player's name or avatar.
        /// </summary>
        /// <param name="steamId">The player's SteamID64.</param>
        private void OnProfileChanged(ulong steamId)
        {
            if (_transport.SharedSteamIds.TryGetClientId(steamId, out _))
                RefreshPlayerList();
        }

        /// <summary>
        /// Shows the part of the panel that fits the connection's state.
        /// </summary>
        private void RefreshGroups()
        {
            bool isServerActive = _transport.GetConnectionState(server: true) is not LocalConnectionState.Stopped;
            bool isInSession = isServerActive || _transport.GetConnectionState(server: false) is not LocalConnectionState.Stopped;

            _startGroup.SetActive(!isInSession);
            _sessionGroup.SetActive(isInSession);
            _copySteamIdButton.gameObject.SetActive(isServerActive);
            _leaveButtonLabel.text = isServerActive ? "Stop hosting" : "Leave";
        }

        /// <summary>
        /// Lists every player the transport shares a SteamID for, with a Kick button beside the others on the host.
        /// </summary>
        private void RefreshPlayerList()
        {
            IReadOnlyDictionary<int, ulong> steamIdsByClientId = _transport.SharedSteamIds.SteamIds;
            int rowIndex = 0;

            _playerList.SetHeader($"PLAYERS {steamIdsByClientId.Count}");
            _playerList.SetCount(steamIdsByClientId.Count);

            foreach (KeyValuePair<int, ulong> steamIdByClientId in steamIdsByClientId)
            {
                int clientId = steamIdByClientId.Key;
                ulong steamId = steamIdByClientId.Value;
                bool isSelf = steamId == _steamBootstrap.OwnSteamId;
                SampleListRow row = _playerList.GetRow(rowIndex++);

                row.SetAvatar(_steamProfiles.GetAvatar(steamId));
                row.SetLabel(index: 0, _steamProfiles.GetName(steamId));
                row.SetBadge(isSelf ? "YOU" : null);

                if (_isHost && !isSelf)
                    row.SetButton("Kick", () => Kick(clientId));
                else
                    row.SetButton("Kick", clicked: null);
            }
        }

        /// <summary>
        /// Says why this player's client stopped.
        /// </summary>
        /// <param name="disconnectReason">The reason the transport gave.</param>
        /// <returns>A sentence for the status line.</returns>
        private static string DescribeDisconnect(DisconnectReason disconnectReason)
        {
            return disconnectReason switch
            {
                DisconnectReason.ClientStopped => "Left.",
                DisconnectReason.ServerStopped => "The host stopped.",
                DisconnectReason.Kicked => "The host kicked you.",
                DisconnectReason.ServerFull => "The host is full.",
                DisconnectReason.Refused => "The host refused you.",
                DisconnectReason.ConnectingTimedOut => "No host answered at that SteamID.",
                _ => "Lost the connection to the host."
            };
        }
    }
}
