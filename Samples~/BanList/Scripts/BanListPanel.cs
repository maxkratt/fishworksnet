using System;
using System.Collections.Generic;
using System.IO;
using FishNet.Connection;
using FishNet.Managing;
using FishNet.Transporting;
using UnityEngine;
using UnityEngine.UI;

namespace Fishworks.NET.Samples.BanList
{
    /// <summary>
    /// Hosts, or joins a host by SteamID. The host can kick, ban or blacklist a player, and take a ban or a blacklist entry back.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A ban lasts until the host stops. The blacklist is a text file with a SteamID on each line, read again whenever hosting starts. Both
    /// are checked by <see cref="FishworksTransport.ConnectingClientFilter"/>, which refuses a client before FishNet is told about it.
    /// </para>
    /// <para>
    /// The panel is a canvas in the scene. This script listens to its buttons, and redraws it when FishNet, the transport or Steam
    /// reports a change.
    /// </para>
    /// </remarks>
    [HelpURL("https://github.com/maxkratt/fishworksnet/blob/master/Samples~/BanList/README.md")]
    public class BanListPanel : MonoBehaviour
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
        /// The other players, each with Kick, Ban and Blacklist, shown to a host.
        /// </summary>
        [SerializeField]
        [Tooltip("The other players, each with Kick, Ban and Blacklist. Shown to a host.")]
        private SampleList _playerList;
        /// <summary>
        /// The players banned until the host stops, each with Unban, shown to a host.
        /// </summary>
        [SerializeField]
        [Tooltip("The players banned until the host stops, each with Unban. Shown to a host.")]
        private SampleList _bannedList;
        /// <summary>
        /// The players in the blacklist file, each with Remove, shown to a host.
        /// </summary>
        [SerializeField]
        [Tooltip("The players in the blacklist file, each with Remove. Shown to a host.")]
        private SampleList _blacklist;
        /// <summary>
        /// The line under the lists that says where the blacklist file is, shown to a host.
        /// </summary>
        [SerializeField]
        [Tooltip("The line that says where the blacklist file is. Shown to a host.")]
        private Text _hintLabel;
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
        /// Why the host is disconnecting this player, or <see langword="null"/> when it has not said.
        /// </summary>
        private string _noticeReason;
        /// <summary>
        /// The full path of the blacklist file.
        /// </summary>
        private string _blacklistPath;
        /// <summary>
        /// The SteamIDs of the other players by client id, as last listed.
        /// </summary>
        private readonly List<KeyValuePair<int, ulong>> _otherPlayers = new();
        /// <summary>
        /// The SteamIDs banned until the host stops, in the order they were banned.
        /// </summary>
        private readonly List<ulong> _bannedSteamIds = new();
        /// <summary>
        /// The SteamIDs in the blacklist file, in its order.
        /// </summary>
        private readonly List<ulong> _blacklistedSteamIds = new();
        /// <summary>
        /// The blacklist file's name, under <see cref="Application.persistentDataPath"/>.
        /// </summary>
        private const string BlacklistFileName = "FishworksNetBanListBlacklist.txt";

        /// <summary>
        /// Sets the filter, and listens to the buttons and to everything the panel shows.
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
            _blacklistPath = Path.Combine(Application.persistentDataPath, BlacklistFileName);

            // Set before the server can start, so no client gets in unasked.
            _transport.ConnectingClientFilter = IsAllowed;

            _hostButton.onClick.AddListener(Host);
            _pasteButton.onClick.AddListener(PasteHostSteamId);
            _joinButton.onClick.AddListener(Join);
            _copySteamIdButton.onClick.AddListener(CopyOwnSteamId);
            _leaveButton.onClick.AddListener(Leave);

            _networkManager.ServerManager.OnServerConnectionState += OnServerConnectionState;
            _networkManager.ClientManager.OnClientConnectionState += OnClientConnectionState;
            _networkManager.ClientManager.OnAuthenticated += OnAuthenticated;
            _networkManager.ClientManager.RegisterBroadcast<BanNotice>(OnBanNotice);
            _transport.SharedSteamIds.SteamIdChanged += OnSteamIdChanged;
            _steamProfiles.ProfileChanged += OnProfileChanged;

            _statusLabel.text = "Host, or paste a host's SteamID and join.";
            _hintLabel.text = $"Blacklist file: {_blacklistPath}";
            RefreshGroups();
            RefreshLists();
        }

        /// <summary>
        /// Takes the filter off and stops listening.
        /// </summary>
        private void OnDestroy()
        {
            if (_steamProfiles is null)
                return;

            _transport.ConnectingClientFilter = null;
            _networkManager.ServerManager.OnServerConnectionState -= OnServerConnectionState;
            _networkManager.ClientManager.OnClientConnectionState -= OnClientConnectionState;
            _networkManager.ClientManager.OnAuthenticated -= OnAuthenticated;
            _networkManager.ClientManager.UnregisterBroadcast<BanNotice>(OnBanNotice);
            _transport.SharedSteamIds.SteamIdChanged -= OnSteamIdChanged;
            _steamProfiles.Dispose();
        }

        /// <summary>
        /// Starts a server with nobody banned and the blacklist as its file has it, and this player's own client, which joins it in process.
        /// </summary>
        private void Host()
        {
            _isHost = true;
            _bannedSteamIds.Clear();
            ReadBlacklist();

            if (!_networkManager.ServerManager.StartConnection())
            {
                _statusLabel.text = "Could not start hosting. The console says why.";

                return;
            }

            _transport.RemoteSteamId = FishworksTransport.UnsetSteamId;
            _networkManager.ClientManager.StartConnection();
            _statusLabel.text = "Hosting. Share your SteamID with the other player.";
            RefreshLists();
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
            _noticeReason = null;
            _statusLabel.text = $"Connecting to {hostSteamId}.";
            _transport.RemoteSteamId = hostSteamId;
            RefreshLists();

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
        /// Says whether a SteamID may connect. The transport asks this about every client but the host's own.
        /// </summary>
        /// <param name="steamId">The client's SteamID64.</param>
        /// <returns><see langword="true"/> unless it is banned or blacklisted.</returns>
        private bool IsAllowed(ulong steamId) => !_bannedSteamIds.Contains(steamId) && !_blacklistedSteamIds.Contains(steamId);

        /// <summary>
        /// Drops a player, who may join again.
        /// </summary>
        /// <param name="clientId">The player's client id.</param>
        private void Kick(int clientId) => Disconnect(clientId, "The host kicked you.");

        /// <summary>
        /// Drops a player and keeps them out until the host stops.
        /// </summary>
        /// <param name="clientId">The player's client id.</param>
        /// <param name="steamId">The player's SteamID64.</param>
        private void Ban(int clientId, ulong steamId)
        {
            if (!_bannedSteamIds.Contains(steamId))
                _bannedSteamIds.Add(steamId);

            Disconnect(clientId, "The host banned you until it stops hosting.");
            RefreshLists();
        }

        /// <summary>
        /// Drops a player and writes them to the blacklist file.
        /// </summary>
        /// <param name="clientId">The player's client id.</param>
        /// <param name="steamId">The player's SteamID64.</param>
        private void Blacklist(int clientId, ulong steamId)
        {
            if (!_blacklistedSteamIds.Contains(steamId))
            {
                _blacklistedSteamIds.Add(steamId);
                WriteBlacklist();
            }

            Disconnect(clientId, "The host blacklisted you.");
            RefreshLists();
        }

        /// <summary>
        /// Lets a banned player join again.
        /// </summary>
        /// <param name="steamId">The player's SteamID64.</param>
        private void Unban(ulong steamId)
        {
            _bannedSteamIds.Remove(steamId);
            RefreshLists();
        }

        /// <summary>
        /// Takes a player out of the blacklist file.
        /// </summary>
        /// <param name="steamId">The player's SteamID64.</param>
        private void RemoveFromBlacklist(ulong steamId)
        {
            _blacklistedSteamIds.Remove(steamId);
            WriteBlacklist();
            RefreshLists();
        }

        /// <summary>
        /// Tells a player why, then disconnects them.
        /// </summary>
        /// <param name="clientId">The player's client id.</param>
        /// <param name="reason">The reason, as a sentence.</param>
        /// <remarks><c>ServerManager.Kick</c> closes the link at once, before FishNet has sent the notice.</remarks>
        private void Disconnect(int clientId, string reason)
        {
            if (!_networkManager.ServerManager.Clients.TryGetValue(clientId, out NetworkConnection networkConnection) || networkConnection.Disconnecting)
                return;

            _networkManager.ServerManager.Broadcast(networkConnection, new BanNotice { Reason = reason });
            networkConnection.Disconnect(immediately: false);
        }

        /// <summary>
        /// Reads the blacklist from its file, skipping lines that are not a SteamID.
        /// </summary>
        private void ReadBlacklist()
        {
            _blacklistedSteamIds.Clear();

            if (!File.Exists(_blacklistPath))
                return;

            try
            {
                foreach (string line in File.ReadAllLines(_blacklistPath))
                {
                    if (ulong.TryParse(line.Trim(), out ulong steamId) && steamId != FishworksTransport.UnsetSteamId && !_blacklistedSteamIds.Contains(steamId))
                        _blacklistedSteamIds.Add(steamId);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Debug.LogError($"The blacklist at [{_blacklistPath}] could not be read: [{exception.Message}].");
            }
        }

        /// <summary>
        /// Writes the blacklist to its file.
        /// </summary>
        private void WriteBlacklist()
        {
            List<string> lines = new(_blacklistedSteamIds.Count);

            foreach (ulong steamId in _blacklistedSteamIds)
                lines.Add(steamId.ToString());

            try
            {
                File.WriteAllLines(_blacklistPath, lines);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Debug.LogError($"The blacklist at [{_blacklistPath}] could not be written: [{exception.Message}].");
            }
        }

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
                    _statusLabel.text = _noticeReason ?? DescribeDisconnect(_transport.LastDisconnectReason);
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
        /// Keeps the host's reason, to show once the link closes.
        /// </summary>
        /// <param name="banNotice">The notice.</param>
        /// <param name="channel">The channel it came on.</param>
        private void OnBanNotice(BanNotice banNotice, Channel channel) => _noticeReason = banNotice.Reason;

        /// <summary>
        /// Redraws the lists as a player joins or leaves.
        /// </summary>
        /// <param name="clientId">The player's client id.</param>
        /// <param name="steamId">The player's SteamID64.</param>
        private void OnSteamIdChanged(int clientId, ulong steamId) => RefreshLists();

        /// <summary>
        /// Redraws the lists once Steam has sent a listed player's name or avatar.
        /// </summary>
        /// <param name="steamId">The player's SteamID64.</param>
        private void OnProfileChanged(ulong steamId)
        {
            if (!IsAllowed(steamId) || _transport.SharedSteamIds.TryGetClientId(steamId, out _))
                RefreshLists();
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
            _hintLabel.gameObject.SetActive(isServerActive);
            _leaveButtonLabel.text = isServerActive ? "Stop hosting" : "Leave";
        }

        /// <summary>
        /// Fills the host's three lists, or empties them, which hides them, for a player who joined.
        /// </summary>
        private void RefreshLists()
        {
            if (!_isHost)
            {
                _playerList.SetCount(0);
                _bannedList.SetCount(0);
                _blacklist.SetCount(0);

                return;
            }

            RefreshPlayerList();

            _bannedList.SetHeader($"BANNED UNTIL YOU STOP {_bannedSteamIds.Count}");
            _bannedList.SetCount(_bannedSteamIds.Count);

            for (int i = 0; i < _bannedSteamIds.Count; i++)
            {
                ulong steamId = _bannedSteamIds[i];
                SampleListRow row = _bannedList.GetRow(i);

                FillProfile(row, steamId);
                row.SetButton("Unban", () => Unban(steamId));
            }

            _blacklist.SetHeader($"BLACKLIST {_blacklistedSteamIds.Count}");
            _blacklist.SetCount(_blacklistedSteamIds.Count);

            for (int i = 0; i < _blacklistedSteamIds.Count; i++)
            {
                ulong steamId = _blacklistedSteamIds[i];
                SampleListRow row = _blacklist.GetRow(i);

                FillProfile(row, steamId);
                row.SetButton("Remove", () => RemoveFromBlacklist(steamId));
            }
        }

        /// <summary>
        /// Lists every player but the host, with the buttons that remove them.
        /// </summary>
        private void RefreshPlayerList()
        {
            _otherPlayers.Clear();

            foreach (KeyValuePair<int, ulong> steamIdByClientId in _transport.SharedSteamIds.SteamIds)
            {
                if (steamIdByClientId.Value != _steamBootstrap.OwnSteamId)
                    _otherPlayers.Add(steamIdByClientId);
            }

            _playerList.SetHeader($"OTHER PLAYERS {_otherPlayers.Count}");
            _playerList.SetCount(_otherPlayers.Count);

            for (int i = 0; i < _otherPlayers.Count; i++)
            {
                int clientId = _otherPlayers[i].Key;
                ulong steamId = _otherPlayers[i].Value;
                SampleListRow row = _playerList.GetRow(i);

                FillProfile(row, steamId);
                row.SetButton("Kick", () => Kick(clientId));
                row.SetButton(index: 1, "Ban", () => Ban(clientId, steamId));
                row.SetButton(index: 2, "Blacklist", () => Blacklist(clientId, steamId));
            }
        }

        /// <summary>
        /// Shows a player's avatar and name on a row.
        /// </summary>
        /// <param name="row">The row.</param>
        /// <param name="steamId">The player's SteamID64.</param>
        private void FillProfile(SampleListRow row, ulong steamId)
        {
            row.SetAvatar(_steamProfiles.GetAvatar(steamId));
            row.SetLabel(index: 0, _steamProfiles.GetName(steamId));
            row.SetBadge(text: null);
        }

        /// <summary>
        /// Says why this player's client stopped, when the host sent no notice.
        /// </summary>
        /// <param name="disconnectReason">The reason the transport gave.</param>
        /// <returns>A sentence for the status line.</returns>
        private static string DescribeDisconnect(DisconnectReason disconnectReason)
        {
            return disconnectReason switch
            {
                DisconnectReason.ClientStopped => "Left.",
                DisconnectReason.ServerStopped => "The host stopped.",
                DisconnectReason.ServerFull => "The host is full.",
                DisconnectReason.Refused => "The host refused you. You may be banned or blacklisted there.",
                DisconnectReason.ConnectingTimedOut => "No host answered at that SteamID.",
                _ => "Lost the connection to the host."
            };
        }
    }
}
