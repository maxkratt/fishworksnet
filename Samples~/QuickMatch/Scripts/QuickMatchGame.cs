using System.Collections.Generic;
using FishNet.Managing;
using FishNet.Transporting;
using Steamworks;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Fishworks.NET.Samples.QuickMatch
{
    /// <summary>
    /// Starts the match in the game scene. The lobby's host starts the server and names itself the lobby's game server, and every other
    /// member connects to it and leaves the lobby once it is in.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The host is the one named under <see cref="QuickMatchSession.HostKey"/>, not the lobby's owner, because Steam hands the lobby to
    /// another member when its owner leaves. Only members of the lobby get in, through
    /// <see cref="FishworksTransport.ConnectingClientFilter"/>. The host leaves the lobby once it is alone there, which closes it.
    /// </para>
    /// <para>
    /// The scene's NetworkManager has Dont Destroy On Load off, so it goes with this scene when the match ends, and each match starts with a
    /// fresh one.
    /// </para>
    /// </remarks>
    [HelpURL("https://github.com/maxkratt/fishworksnet/blob/master/Samples~/QuickMatch/README.md")]
    public class QuickMatchGame : MonoBehaviour
    {
        /// <summary>
        /// Adopts the Steam that the menu scene started.
        /// </summary>
        [SerializeField]
        [Tooltip("Adopts the Steam that the menu scene started.")]
        private SteamBootstrap _steamBootstrap;
        /// <summary>
        /// The scene's NetworkManager, with Dont Destroy On Load off.
        /// </summary>
        [SerializeField]
        [Tooltip("The scene's NetworkManager, with Dont Destroy On Load off.")]
        private NetworkManager _networkManager;
        /// <summary>
        /// The status line under the title.
        /// </summary>
        [SerializeField]
        [Tooltip("The status line under the title.")]
        private Text _statusLabel;
        /// <summary>
        /// The button that leaves the match.
        /// </summary>
        [SerializeField]
        [Tooltip("Leaves the match.")]
        private Button _leaveButton;
        /// <summary>
        /// The players in the match.
        /// </summary>
        [SerializeField]
        [Tooltip("The players in the match.")]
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
        /// The callback that reports a member entering or leaving, held so it is not collected.
        /// </summary>
        private Callback<LobbyChatUpdate_t> _lobbyChatUpdateCallback;
        /// <summary>
        /// The callback that reports the lobby's game server being set, held so it is not collected.
        /// </summary>
        private Callback<LobbyGameCreated_t> _lobbyGameCreatedCallback;
        /// <summary>
        /// The lobby this match came from, or <see cref="CSteamID.Nil"/> once this player has left it.
        /// </summary>
        private CSteamID _lobbySteamId = CSteamID.Nil;
        /// <summary>
        /// The SteamID64 of the match's host.
        /// </summary>
        private ulong _hostSteamId = FishworksTransport.UnsetSteamId;
        /// <summary>
        /// True when this player hosts the match.
        /// </summary>
        private bool _isHost;
        /// <summary>
        /// True from leaving the match on, since stopping the connections reports them stopped.
        /// </summary>
        private bool _isEnding;

        /// <summary>
        /// Sets the member check, and listens to the button and to everything the match depends on.
        /// </summary>
        private void Awake()
        {
            // The bootstrap wakes first, so Steam is up here or never will be.
            if (!_steamBootstrap.IsSteamInitialized)
            {
                _statusLabel.text = "Steam could not be started. The console says why.";
                _leaveButton.gameObject.SetActive(false);

                return;
            }

            _transport = _networkManager.TransportManager.GetTransport<FishworksTransport>();
            _steamProfiles = new();
            _lobbySteamId = new(QuickMatchSession.LobbyId);

            // Set before the server can start, so no client gets in unasked.
            _transport.ConnectingClientFilter = IsLobbyMember;

            _leaveButton.onClick.AddListener(OnLeaveClicked);

            _networkManager.ServerManager.OnServerConnectionState += OnServerConnectionState;
            _networkManager.ClientManager.OnClientConnectionState += OnClientConnectionState;
            _networkManager.ClientManager.OnAuthenticated += OnAuthenticated;
            _transport.SharedSteamIds.SteamIdChanged += OnSteamIdChanged;
            _steamProfiles.ProfileChanged += OnProfileChanged;
            _steamBootstrap.SteamShutdownStarted += OnSteamShutdownStarted;
            _lobbyChatUpdateCallback = Callback<LobbyChatUpdate_t>.Create(OnLobbyChatUpdate);
            _lobbyGameCreatedCallback = Callback<LobbyGameCreated_t>.Create(OnLobbyGameCreated);

            _statusLabel.text = "Starting the match.";
        }

        /// <summary>
        /// Hosts or joins, once the NetworkManager has woken.
        /// </summary>
        private void Start()
        {
            if (_steamProfiles is null)
                return;

            if (_lobbySteamId == CSteamID.Nil)
            {
                EndMatch("The game scene was opened without a match. Press Find Match here first.");

                return;
            }

            if (!ulong.TryParse(SteamMatchmaking.GetLobbyData(_lobbySteamId, QuickMatchSession.HostKey), out _hostSteamId))
            {
                EndMatch("The lobby named no host.");

                return;
            }

            _isHost = _hostSteamId == _steamBootstrap.OwnSteamId;
            RefreshPlayerList();

            if (_isHost)
                StartHost();
            else
                JoinHost();
        }

        /// <summary>
        /// Leaves the lobby, takes the member check off and stops listening.
        /// </summary>
        private void OnDestroy()
        {
            if (_steamProfiles is null)
                return;

            LeaveLobby();

            _transport.ConnectingClientFilter = null;
            _networkManager.ServerManager.OnServerConnectionState -= OnServerConnectionState;
            _networkManager.ClientManager.OnClientConnectionState -= OnClientConnectionState;
            _networkManager.ClientManager.OnAuthenticated -= OnAuthenticated;
            _transport.SharedSteamIds.SteamIdChanged -= OnSteamIdChanged;
            _steamBootstrap.SteamShutdownStarted -= OnSteamShutdownStarted;
            _steamProfiles.Dispose();
            _lobbyChatUpdateCallback.Dispose();
            _lobbyGameCreatedCallback.Dispose();
        }

        /// <summary>
        /// Starts the server. <see cref="OnServerConnectionState"/> goes on once it listens, so nobody can dial a server that is not up yet.
        /// </summary>
        private void StartHost()
        {
            _statusLabel.text = "Starting the server.";

            if (!_networkManager.ServerManager.StartConnection())
                EndMatch("Could not start hosting. The console says why.");
        }

        /// <summary>
        /// Connects to the lobby's game server if the host has named it already. Otherwise <see cref="OnLobbyGameCreated"/> follows.
        /// </summary>
        private void JoinHost()
        {
            // The host owns the lobby until it leaves, so another owner means it is gone.
            if (SteamMatchmaking.GetLobbyOwner(_lobbySteamId).m_SteamID != _hostSteamId)
            {
                EndMatch("The host left before the match started.");

                return;
            }

            if (SteamMatchmaking.GetLobbyGameServer(_lobbySteamId, out uint _, out ushort _, out CSteamID serverSteamId) && serverSteamId.m_SteamID == _hostSteamId)
                StartClient();
            else
                _statusLabel.text = "Waiting for the host's server.";
        }

        /// <summary>
        /// Connects to the host, unless this player already does.
        /// </summary>
        private void StartClient()
        {
            if (_transport.GetConnectionState(server: false) is not LocalConnectionState.Stopped)
                return;

            _statusLabel.text = "Connecting to the host.";
            _transport.RemoteSteamId = _hostSteamId;

            if (!_networkManager.ClientManager.StartConnection())
                EndMatch("Could not connect. The console says why.");
        }

        /// <summary>
        /// Leaves the lobby, stops this player's client and server, and loads the menu.
        /// </summary>
        /// <param name="reason">What the menu says, as a sentence.</param>
        private void EndMatch(string reason)
        {
            if (_isEnding)
                return;

            _isEnding = true;
            QuickMatchSession.EndReason = reason;

            LeaveLobby();
            _networkManager.ClientManager.StopConnection();

            if (_isHost)
                _networkManager.ServerManager.StopConnection(sendDisconnectMessage: true);

            SceneManager.LoadScene(QuickMatchSession.MenuSceneName);
        }

        /// <summary>
        /// Leaves the lobby, if this player has not yet.
        /// </summary>
        private void LeaveLobby()
        {
            if (_lobbySteamId == CSteamID.Nil)
                return;

            SteamMatchmaking.LeaveLobby(_lobbySteamId);
            _lobbySteamId = CSteamID.Nil;
        }

        /// <summary>
        /// Leaves the lobby once the host is its last member, which closes it.
        /// </summary>
        private void LeaveLobbyIfAlone()
        {
            if (_lobbySteamId != CSteamID.Nil && SteamMatchmaking.GetNumLobbyMembers(_lobbySteamId) == 1)
                LeaveLobby();
        }

        /// <summary>
        /// Says whether a SteamID may connect. The transport asks this about every client but the host's own.
        /// </summary>
        /// <param name="steamId">The client's SteamID64.</param>
        /// <returns><see langword="true"/> when it is a member of the lobby.</returns>
        /// <remarks>A member stays in the lobby until it is in the match, so it is always found here.</remarks>
        private bool IsLobbyMember(ulong steamId)
        {
            if (_lobbySteamId == CSteamID.Nil)
                return false;

            int memberCount = SteamMatchmaking.GetNumLobbyMembers(_lobbySteamId);

            for (int i = 0; i < memberCount; i++)
            {
                if (SteamMatchmaking.GetLobbyMemberByIndex(_lobbySteamId, i).m_SteamID == steamId)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Leaves at the player's request.
        /// </summary>
        private void OnLeaveClicked() => EndMatch("Left the match.");

        /// <summary>
        /// Starts the host's own client and names the lobby's game server once the server listens, or ends the match when it stops.
        /// </summary>
        /// <param name="serverConnectionStateArgs">The state change.</param>
        private void OnServerConnectionState(ServerConnectionStateArgs serverConnectionStateArgs)
        {
            if (serverConnectionStateArgs.ConnectionState is LocalConnectionState.Started)
            {
                _transport.RemoteSteamId = FishworksTransport.UnsetSteamId;
                _networkManager.ClientManager.StartConnection();
                _statusLabel.text = "Hosting the match.";

                // The server already listens, so members may dial it from here on.
                SteamMatchmaking.SetLobbyGameServer(_lobbySteamId, unGameServerIP: 0, unGameServerPort: 0, new(_hostSteamId));
                LeaveLobbyIfAlone();
            }
            else if (serverConnectionStateArgs.ConnectionState is LocalConnectionState.Stopped)
            {
                EndMatch("The server stopped.");
            }
        }

        /// <summary>
        /// Ends the match for a member whose client stopped or could not connect.
        /// </summary>
        /// <param name="clientConnectionStateArgs">The state change.</param>
        private void OnClientConnectionState(ClientConnectionStateArgs clientConnectionStateArgs)
        {
            if (!_isHost && clientConnectionStateArgs.ConnectionState is LocalConnectionState.Stopped)
                EndMatch(DescribeDisconnect(_transport.LastDisconnectReason));
        }

        /// <summary>
        /// Leaves the lobby once this member is in the match, so the host can close it.
        /// </summary>
        private void OnAuthenticated()
        {
            if (_isHost)
                return;

            _statusLabel.text = "In the match.";
            LeaveLobby();
        }

        /// <summary>
        /// Closes the lobby once the host is alone in it, and ends the match for a member that is not in yet when the host leaves.
        /// </summary>
        /// <param name="lobbyChatUpdate">Steam's notice.</param>
        private void OnLobbyChatUpdate(LobbyChatUpdate_t lobbyChatUpdate)
        {
            if (_lobbySteamId == CSteamID.Nil || lobbyChatUpdate.m_ulSteamIDLobby != _lobbySteamId.m_SteamID)
                return;

            if (_isHost)
            {
                // Until its server listens the host still needs the lobby to name it in, and checks again then.
                if (_networkManager.IsServerStarted)
                    LeaveLobbyIfAlone();
            }
            else if (lobbyChatUpdate.m_ulSteamIDUserChanged == _hostSteamId)
            {
                // The host stays until it is alone, so it is gone if it leaves while this member is still here.
                EndMatch("The host left before the match started.");
            }
        }

        /// <summary>
        /// Connects a member that loaded the game before the host named the lobby's game server.
        /// </summary>
        /// <param name="lobbyGameCreated">Steam's notice.</param>
        private void OnLobbyGameCreated(LobbyGameCreated_t lobbyGameCreated)
        {
            if (!_isHost && !_isEnding && lobbyGameCreated.m_ulSteamIDLobby == _lobbySteamId.m_SteamID && lobbyGameCreated.m_ulSteamIDGameServer == _hostSteamId)
                StartClient();
        }

        /// <summary>
        /// Leaves the lobby before Steam shuts down. The connections stop next, and must not load the menu.
        /// </summary>
        private void OnSteamShutdownStarted()
        {
            _isEnding = true;
            LeaveLobby();
        }

        /// <summary>
        /// Lists the players again as one joins or leaves.
        /// </summary>
        /// <param name="clientId">The player's client id.</param>
        /// <param name="steamId">The player's SteamID64.</param>
        private void OnSteamIdChanged(int clientId, ulong steamId) => RefreshPlayerList();

        /// <summary>
        /// Lists the players again once Steam has sent the name or avatar of one.
        /// </summary>
        /// <param name="steamId">The player's SteamID64.</param>
        private void OnProfileChanged(ulong steamId)
        {
            if (_transport.SharedSteamIds.TryGetClientId(steamId, out _))
                RefreshPlayerList();
        }

        /// <summary>
        /// Lists the players in the match.
        /// </summary>
        private void RefreshPlayerList()
        {
            IReadOnlyDictionary<int, ulong> steamIds = _transport.SharedSteamIds.SteamIds;
            int rowIndex = 0;

            _playerList.SetHeader($"PLAYERS {steamIds.Count}");
            _playerList.SetCount(steamIds.Count);

            foreach (ulong steamId in steamIds.Values)
            {
                SampleListRow row = _playerList.GetRow(rowIndex++);

                row.SetAvatar(_steamProfiles.GetAvatar(steamId));
                row.SetLabel(index: 0, _steamProfiles.GetName(steamId));
                row.SetBadge(DescribeRole(steamId));
            }
        }

        /// <summary>
        /// Gets the badge shown beside a player.
        /// </summary>
        /// <param name="steamId">The player's SteamID64.</param>
        /// <returns>The badge, or <see langword="null"/> for another member.</returns>
        private string DescribeRole(ulong steamId)
        {
            if (steamId == _steamBootstrap.OwnSteamId)
                return "YOU";

            return steamId == _hostSteamId ? "HOST" : null;
        }

        /// <summary>
        /// Says why this player's client stopped.
        /// </summary>
        /// <param name="disconnectReason">The reason the transport gave.</param>
        /// <returns>A sentence for the menu's status line.</returns>
        private static string DescribeDisconnect(DisconnectReason disconnectReason)
        {
            return disconnectReason switch
            {
                DisconnectReason.ServerStopped => "The host left the match.",
                DisconnectReason.Refused => "The host did not let you in.",
                DisconnectReason.ConnectingTimedOut => "The host did not answer.",
                _ => "Lost the connection to the host."
            };
        }
    }
}
