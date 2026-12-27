using System.Collections.Generic;
using FishNet.Managing;
using FishNet.Transporting;
using Steamworks;
using UnityEngine;
using UnityEngine.UI;

namespace Fishworks.NET.Samples.LobbyBrowser
{
    /// <summary>
    /// Lists public Steam lobbies by distance, with an estimated ping for each, and joins the one picked. The host starts its server,
    /// creates a public lobby and names itself the lobby's game server, and a player who enters the lobby connects to that SteamID.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The ping is estimated without contacting the host. The host publishes its Steam ping location as lobby data, and each searcher
    /// compares it with its own through <see cref="SteamNetworkingUtils.EstimatePingTimeFromLocalHost"/>.
    /// </para>
    /// <para>
    /// The panel is a canvas in the scene. This script listens to its buttons, and redraws it when FishNet or Steam reports a change.
    /// </para>
    /// </remarks>
    [HelpURL("https://github.com/maxkratt/fishworksnet/blob/master/Samples~/LobbyBrowser/README.md")]
    public class LobbyBrowserPanel : MonoBehaviour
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
        /// The most members a lobby this player creates holds, the host included, which Steam caps at 250.
        /// </summary>
        [SerializeField]
        [Tooltip("The most members a lobby this player creates holds, the host included.")]
        private int _maximumLobbyMembers = 8;
        /// <summary>
        /// The most lobbies one search returns.
        /// </summary>
        [SerializeField]
        [Tooltip("The most lobbies one search returns.")]
        private int _maximumSearchResults = 20;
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
        private GameObject _browseGroup;
        /// <summary>
        /// The part shown while hosting, joining or in a lobby.
        /// </summary>
        [SerializeField]
        [Tooltip("The part shown while hosting, joining or in a lobby.")]
        private GameObject _lobbyGroup;
        /// <summary>
        /// The line naming the lobby this player is in.
        /// </summary>
        [SerializeField]
        [Tooltip("The line naming the lobby this player is in.")]
        private Text _lobbyLabel;
        /// <summary>
        /// The field the name of a hosted lobby is entered in.
        /// </summary>
        [SerializeField]
        [Tooltip("Where the name of a hosted lobby is entered.")]
        private InputField _lobbyNameField;
        /// <summary>
        /// The button that hosts and creates a lobby.
        /// </summary>
        [SerializeField]
        [Tooltip("Hosts and creates a lobby.")]
        private Button _hostButton;
        /// <summary>
        /// The button that searches for lobbies.
        /// </summary>
        [SerializeField]
        [Tooltip("Searches for lobbies.")]
        private Button _searchButton;
        /// <summary>
        /// The button that leaves the lobby, and stops hosting.
        /// </summary>
        [SerializeField]
        [Tooltip("Leaves the lobby, and stops hosting.")]
        private Button _leaveButton;
        /// <summary>
        /// The distance tabs, in the order of <see cref="ELobbyDistanceFilter"/>.
        /// </summary>
        [SerializeField]
        [Tooltip("The distance tabs, in the order Close, Default, Far, Worldwide.")]
        private SampleTabs _distanceTabs;
        /// <summary>
        /// The lobbies found, hidden until a search finds one.
        /// </summary>
        [SerializeField]
        [Tooltip("The lobbies found, hidden until a search finds one.")]
        private SampleList _lobbyList;
        /// <summary>
        /// The NetworkManager's Fishworks.NET transport, or <see langword="null"/> when Steam is not up.
        /// </summary>
        private FishworksTransport _transport;
        /// <summary>
        /// The search under way. A new search replaces it, so only the newest is answered.
        /// </summary>
        private CallResult<LobbyMatchList_t> _lobbyMatchListCallResult;
        /// <summary>
        /// The callback that reports a lobby's game server being set, held so it is not collected.
        /// </summary>
        private Callback<LobbyGameCreated_t> _lobbyGameCreatedCallback;
        /// <summary>
        /// The callback that reports Steam's relay network becoming ready, held so it is not collected.
        /// </summary>
        private Callback<SteamRelayNetworkStatus_t> _relayNetworkStatusCallback;
        /// <summary>
        /// The lobby this player is in, or <see cref="CSteamID.Nil"/>.
        /// </summary>
        private CSteamID _lobbySteamId = CSteamID.Nil;
        /// <summary>
        /// True from hosting or joining until leaving.
        /// </summary>
        private bool _isInSession;
        /// <summary>
        /// True while the session is one this player hosts.
        /// </summary>
        private bool _isHost;
        /// <summary>
        /// True while the hosted lobby waits for this player's ping location, which Steam measures in the seconds after it starts.
        /// </summary>
        private bool _isPingLocationPending;
        /// <summary>
        /// Counts the sessions that ended, so an answer from Steam to a session the player has since left is told apart.
        /// </summary>
        private uint _leaveCount;
        /// <summary>
        /// The lobbies the last search found, the lowest ping first.
        /// </summary>
        private readonly List<LobbyListing> _lobbyListings = new();
        /// <summary>
        /// The lobby data key that marks a lobby as this sample's. Every developer testing on App ID 480 shares one lobby list, so a
        /// search asks only for lobbies that carry it.
        /// </summary>
        private const string SampleKey = "fishworks_net_sample";
        /// <summary>
        /// The lobby data value under <see cref="SampleKey"/>.
        /// </summary>
        private const string SampleValue = "lobby_browser";
        /// <summary>
        /// The lobby data key of the lobby's name.
        /// </summary>
        private const string NameKey = "name";
        /// <summary>
        /// The lobby data key of the host's ping location.
        /// </summary>
        private const string PingLocationKey = "ping_location";
        /// <summary>
        /// The size of the longest ping location Steam writes, its <c>k_cchMaxSteamNetworkingPingLocationString</c>.
        /// </summary>
        private const int MaximumPingLocationBytes = 1024;
        /// <summary>
        /// The ping of a lobby whose ping could not be estimated.
        /// </summary>
        private const int UnsetPingMilliseconds = -1;

        /// <summary>
        /// Listens to the buttons and to everything the panel shows.
        /// </summary>
        private void Awake()
        {
            // The bootstrap wakes first, so Steam is up here or never will be.
            if (!_steamBootstrap.IsSteamInitialized)
            {
                _statusLabel.text = "Steam could not be started, so this peer cannot host or join. The console says why.";
                _browseGroup.SetActive(false);
                _lobbyGroup.SetActive(false);

                return;
            }

            _transport = _networkManager.TransportManager.GetTransport<FishworksTransport>();

            _hostButton.onClick.AddListener(Host);
            _searchButton.onClick.AddListener(Search);
            _leaveButton.onClick.AddListener(OnLeaveClicked);

            _networkManager.ServerManager.OnServerConnectionState += OnServerConnectionState;
            _networkManager.ClientManager.OnClientConnectionState += OnClientConnectionState;
            _steamBootstrap.SteamShutdownStarted += OnSteamShutdownStarted;
            _lobbyMatchListCallResult = CallResult<LobbyMatchList_t>.Create(OnLobbyMatchList);
            _lobbyGameCreatedCallback = Callback<LobbyGameCreated_t>.Create(OnLobbyGameCreated);
            _relayNetworkStatusCallback = Callback<SteamRelayNetworkStatus_t>.Create(OnRelayNetworkStatusChanged);

            _lobbyNameField.text = $"{SteamFriends.GetPersonaName()}'s lobby";
            _distanceTabs.Selected = (int)ELobbyDistanceFilter.k_ELobbyDistanceFilterDefault;
            _statusLabel.text = "Search for lobbies, or host one.";
            RefreshGroups();
            RefreshLobbyList();
        }

        /// <summary>
        /// Stops listening.
        /// </summary>
        private void OnDestroy()
        {
            if (_transport == null)
                return;

            // A lobby Steam is still opening is left as it answers.
            _leaveCount++;

            _networkManager.ServerManager.OnServerConnectionState -= OnServerConnectionState;
            _networkManager.ClientManager.OnClientConnectionState -= OnClientConnectionState;
            _steamBootstrap.SteamShutdownStarted -= OnSteamShutdownStarted;
            _lobbyMatchListCallResult.Dispose();
            _lobbyGameCreatedCallback.Dispose();
            _relayNetworkStatusCallback.Dispose();
        }

        /// <summary>
        /// Starts a server. <see cref="OnServerConnectionState"/> goes on once it listens, so nobody can dial a server that is not up yet.
        /// </summary>
        private void Host()
        {
            _isInSession = true;
            _isHost = true;
            _lobbyMatchListCallResult.Cancel();
            _statusLabel.text = "Starting the server.";
            RefreshGroups();

            if (!_networkManager.ServerManager.StartConnection())
                Leave("Could not start hosting. The console says why.");
        }

        /// <summary>
        /// Asks Steam for a public lobby. <see cref="OnLobbyCreated"/> goes on with the answer.
        /// </summary>
        private void CreateLobby()
        {
            uint leaveCount = _leaveCount;

            _statusLabel.text = "Creating the lobby.";

            // Each request has its own call result, so the answer to one the player has since left is still heard, and that lobby left.
            CallResult<LobbyCreated_t> lobbyCreatedCallResult = CallResult<LobbyCreated_t>.Create((lobbyCreated, isIoFailure) => OnLobbyCreated(lobbyCreated, isIoFailure, leaveCount));
            lobbyCreatedCallResult.Set(SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypePublic, _maximumLobbyMembers));
        }

        /// <summary>
        /// Asks Steam for this sample's lobbies within the distance picked. <see cref="OnLobbyMatchList"/> goes on with the answer.
        /// </summary>
        /// <remarks>Steam forgets the filters after each request, so every search adds them again.</remarks>
        private void Search()
        {
            _statusLabel.text = "Searching.";

            SteamMatchmaking.AddRequestLobbyListStringFilter(SampleKey, SampleValue, ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListDistanceFilter((ELobbyDistanceFilter)_distanceTabs.Selected);
            SteamMatchmaking.AddRequestLobbyListResultCountFilter(_maximumSearchResults);
            _lobbyMatchListCallResult.Set(SteamMatchmaking.RequestLobbyList());
        }

        /// <summary>
        /// Asks Steam to enter a lobby. <see cref="OnLobbyEntered"/> goes on with the answer.
        /// </summary>
        /// <param name="lobbySteamId">The lobby.</param>
        private void JoinLobby(CSteamID lobbySteamId)
        {
            uint leaveCount = _leaveCount;

            _isInSession = true;
            _lobbyMatchListCallResult.Cancel();
            _statusLabel.text = $"Entering lobby {lobbySteamId}.";
            RefreshGroups();

            CallResult<LobbyEnter_t> lobbyEnterCallResult = CallResult<LobbyEnter_t>.Create((lobbyEnter, isIoFailure) => OnLobbyEntered(lobbyEnter, isIoFailure, leaveCount));
            lobbyEnterCallResult.Set(SteamMatchmaking.JoinLobby(lobbySteamId));
        }

        /// <summary>
        /// Connects to the lobby's game server, unless this player already does.
        /// </summary>
        /// <param name="serverSteamId">The game server's SteamID64.</param>
        private void StartClient(ulong serverSteamId)
        {
            if (_transport.GetConnectionState(server: false) is not LocalConnectionState.Stopped)
                return;

            _statusLabel.text = $"Connecting to the host {serverSteamId}.";
            _transport.RemoteSteamId = serverSteamId;

            if (!_networkManager.ClientManager.StartConnection())
                Leave("Could not connect. The console says why.");
        }

        /// <summary>
        /// Leaves the lobby and stops this player's client, and the server when hosting.
        /// </summary>
        /// <param name="statusText">What the status line says afterwards.</param>
        private void Leave(string statusText)
        {
            bool isHosting = _isHost;

            LeaveLobby();

            // Cleared before stopping, which would otherwise come back here through the connection states.
            _leaveCount++;
            _isInSession = false;
            _isHost = false;
            _isPingLocationPending = false;

            _networkManager.ClientManager.StopConnection();

            if (isHosting)
                _networkManager.ServerManager.StopConnection(sendDisconnectMessage: true);

            _statusLabel.text = statusText;
            RefreshGroups();
        }

        /// <summary>
        /// Leaves the lobby this player is in, if any.
        /// </summary>
        private void LeaveLobby()
        {
            if (_lobbySteamId == CSteamID.Nil)
                return;

            SteamMatchmaking.LeaveLobby(_lobbySteamId);
            _lobbySteamId = CSteamID.Nil;
        }

        /// <summary>
        /// Writes this player's ping location to the hosted lobby, or leaves it pending while Steam has not measured it yet.
        /// </summary>
        private void PublishPingLocation()
        {
            // Steam returns the measurement's age in seconds, which is negative while there is none.
            _isPingLocationPending = SteamNetworkingUtils.GetLocalPingLocation(out SteamNetworkPingLocation_t pingLocation) < 0f;

            if (_isPingLocationPending)
                return;

            SteamNetworkingUtils.ConvertPingLocationToString(ref pingLocation, out string pingLocationText, MaximumPingLocationBytes);
            SteamMatchmaking.SetLobbyData(_lobbySteamId, PingLocationKey, pingLocationText);
        }

        /// <summary>
        /// Leaves at the player's request.
        /// </summary>
        private void OnLeaveClicked() => Leave("Left the lobby.");

        /// <summary>
        /// Starts this player's own client and creates the lobby once the server listens, or leaves when it stops.
        /// </summary>
        /// <param name="serverConnectionStateArgs">The state change.</param>
        private void OnServerConnectionState(ServerConnectionStateArgs serverConnectionStateArgs)
        {
            if (!_isHost)
                return;

            if (serverConnectionStateArgs.ConnectionState is LocalConnectionState.Started)
            {
                _transport.RemoteSteamId = FishworksTransport.UnsetSteamId;
                _networkManager.ClientManager.StartConnection();
                CreateLobby();
            }
            else if (serverConnectionStateArgs.ConnectionState is LocalConnectionState.Stopped)
            {
                Leave("The server stopped.");
            }
        }

        /// <summary>
        /// Leaves the lobby when a member's client stops: the server went with the host, even though Steam hands the lobby on.
        /// </summary>
        /// <param name="clientConnectionStateArgs">The state change.</param>
        private void OnClientConnectionState(ClientConnectionStateArgs clientConnectionStateArgs)
        {
            // A host's status is about its server and lobby.
            if (!_isInSession || _isHost)
                return;

            if (clientConnectionStateArgs.ConnectionState is LocalConnectionState.Started)
                _statusLabel.text = "Connected to the host.";
            else if (clientConnectionStateArgs.ConnectionState is LocalConnectionState.Stopped)
                Leave(DescribeDisconnect(_transport.LastDisconnectReason));
        }

        /// <summary>
        /// Leaves the lobby before Steam shuts down, so a search stops finding it at once.
        /// </summary>
        private void OnSteamShutdownStarted() => LeaveLobby();

        /// <summary>
        /// Lists the lobbies a search found, or says that it found none or failed.
        /// </summary>
        /// <param name="lobbyMatchList">Steam's answer.</param>
        /// <param name="isIoFailure">True when Steam could not answer.</param>
        private void OnLobbyMatchList(LobbyMatchList_t lobbyMatchList, bool isIoFailure)
        {
            int lobbyCount = isIoFailure ? 0 : (int)lobbyMatchList.m_nLobbiesMatching;

            _lobbyListings.Clear();

            for (int i = 0; i < lobbyCount; i++)
                _lobbyListings.Add(new(SteamMatchmaking.GetLobbyByIndex(i)));

            if (isIoFailure)
                _statusLabel.text = "The search failed. Try again.";
            else
                _statusLabel.text = lobbyCount == 0 ? "No lobbies found at that distance." : "Pick a lobby to join.";

            RefreshLobbyList();
        }

        /// <summary>
        /// Fills the lobby this player asked for and names this player its game server, or says why Steam refused it.
        /// </summary>
        /// <param name="lobbyCreated">Steam's answer.</param>
        /// <param name="isIoFailure">True when Steam could not answer.</param>
        /// <param name="leaveCount">The value of <see cref="_leaveCount"/> when the lobby was asked for.</param>
        private void OnLobbyCreated(LobbyCreated_t lobbyCreated, bool isIoFailure, uint leaveCount)
        {
            EResult result = isIoFailure ? EResult.k_EResultIOFailure : lobbyCreated.m_eResult;
            CSteamID createdLobbySteamId = new(lobbyCreated.m_ulSteamIDLobby);

            if (leaveCount != _leaveCount)
            {
                if (result is EResult.k_EResultOK)
                    SteamMatchmaking.LeaveLobby(createdLobbySteamId);

                return;
            }

            if (result is not EResult.k_EResultOK)
            {
                _statusLabel.text = $"Steam refused the lobby: {result}. The server is still up.";

                return;
            }

            _lobbySteamId = createdLobbySteamId;
            _statusLabel.text = "Hosting. Players can find this lobby with Search.";

            SteamMatchmaking.SetLobbyData(_lobbySteamId, NameKey, _lobbyNameField.text);
            SteamMatchmaking.SetLobbyData(_lobbySteamId, SampleKey, SampleValue);
            PublishPingLocation();

            // The server already listens, so members may dial it from here on.
            SteamMatchmaking.SetLobbyGameServer(_lobbySteamId, unGameServerIP: 0, unGameServerPort: 0, new(_steamBootstrap.OwnSteamId));

            RefreshGroups();
        }

        /// <summary>
        /// Connects to the game server of the lobby this player entered, or says why Steam refused the player.
        /// </summary>
        /// <param name="lobbyEnter">Steam's answer.</param>
        /// <param name="isIoFailure">True when Steam could not answer.</param>
        /// <param name="leaveCount">The value of <see cref="_leaveCount"/> when the lobby was asked for.</param>
        private void OnLobbyEntered(LobbyEnter_t lobbyEnter, bool isIoFailure, uint leaveCount)
        {
            EChatRoomEnterResponse response = isIoFailure ? EChatRoomEnterResponse.k_EChatRoomEnterResponseError : (EChatRoomEnterResponse)lobbyEnter.m_EChatRoomEnterResponse;
            CSteamID enteredLobbySteamId = new(lobbyEnter.m_ulSteamIDLobby);

            if (leaveCount != _leaveCount)
            {
                if (response is EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
                    SteamMatchmaking.LeaveLobby(enteredLobbySteamId);

                return;
            }

            if (response is not EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
            {
                Leave(DescribeRefusedEntry(response));

                return;
            }

            _lobbySteamId = enteredLobbySteamId;
            RefreshGroups();

            // A game server set before this player entered raised no notice for them, so it is read here. Otherwise OnLobbyGameCreated follows.
            if (!SteamMatchmaking.GetLobbyGameServer(_lobbySteamId, out uint _, out ushort _, out CSteamID serverSteamId))
            {
                _statusLabel.text = "Waiting for the host's server.";

                return;
            }

            // The host owned this lobby, so another owner means Steam handed the lobby on after the host left.
            if (serverSteamId != SteamMatchmaking.GetLobbyOwner(_lobbySteamId))
            {
                Leave("The host of that lobby has left.");

                return;
            }

            StartClient(serverSteamId.m_SteamID);
        }

        /// <summary>
        /// Connects a member who entered the lobby before its host named the game server.
        /// </summary>
        /// <param name="lobbyGameCreated">Steam's notice.</param>
        private void OnLobbyGameCreated(LobbyGameCreated_t lobbyGameCreated)
        {
            if (!_isHost && lobbyGameCreated.m_ulSteamIDLobby == _lobbySteamId.m_SteamID)
                StartClient(lobbyGameCreated.m_ulSteamIDGameServer);
        }

        /// <summary>
        /// Does what had to wait for Steam to measure this player's ping location: publishes it to the hosted lobby, and estimates the
        /// pings of the lobbies listed.
        /// </summary>
        /// <param name="relayNetworkStatus">Steam's notice.</param>
        private void OnRelayNetworkStatusChanged(SteamRelayNetworkStatus_t relayNetworkStatus)
        {
            if (_isPingLocationPending)
                PublishPingLocation();

            RefreshLobbyList();
        }

        /// <summary>
        /// Shows the parts of the panel that fit the session's state.
        /// </summary>
        private void RefreshGroups()
        {
            bool isInLobby = _lobbySteamId != CSteamID.Nil;

            _browseGroup.SetActive(!_isInSession);
            _lobbyGroup.SetActive(_isInSession);
            _lobbyLabel.gameObject.SetActive(isInLobby);

            if (isInLobby)
                _lobbyLabel.text = _isHost ? $"Hosting lobby {_lobbySteamId}." : $"In lobby {_lobbySteamId}.";
        }

        /// <summary>
        /// Lists the lobbies the last search found by their estimated ping, with a Join button beside each.
        /// </summary>
        private void RefreshLobbyList()
        {
            foreach (LobbyListing lobbyListing in _lobbyListings)
                lobbyListing.PingMilliseconds = EstimatePingMilliseconds(lobbyListing.PingLocationText);

            _lobbyListings.Sort(LobbyListing.CompareByPing);
            _lobbyList.SetHeader(_lobbyListings.Count == 1 ? "1 LOBBY FOUND" : $"{_lobbyListings.Count} LOBBIES FOUND");
            _lobbyList.SetCount(_lobbyListings.Count);

            for (int i = 0; i < _lobbyListings.Count; i++)
            {
                LobbyListing lobbyListing = _lobbyListings[i];
                SampleListRow row = _lobbyList.GetRow(i);

                row.SetLabel(index: 0, lobbyListing.Name);
                row.SetLabel(index: 1, $"{lobbyListing.MemberCount} / {lobbyListing.MemberLimit}");
                row.SetLabel(index: 2, lobbyListing.PingMilliseconds is UnsetPingMilliseconds ? "? ms" : $"{lobbyListing.PingMilliseconds} ms");
                row.SetButton("Join", () => JoinLobby(lobbyListing.LobbySteamId));
            }
        }

        /// <summary>
        /// Estimates the ping to a host from the ping location it published.
        /// </summary>
        /// <param name="pingLocationText">The ping location, or an empty string when the host has published none.</param>
        /// <returns>The ping in milliseconds, or <see cref="UnsetPingMilliseconds"/> when either side's location is not known.</returns>
        private static int EstimatePingMilliseconds(string pingLocationText)
        {
            if (!SteamNetworkingUtils.ParsePingLocationString(pingLocationText, out SteamNetworkPingLocation_t pingLocation))
                return UnsetPingMilliseconds;

            int pingMilliseconds = SteamNetworkingUtils.EstimatePingTimeFromLocalHost(ref pingLocation);

            return pingMilliseconds < 0 ? UnsetPingMilliseconds : pingMilliseconds;
        }

        /// <summary>
        /// Says why Steam did not let this player into a lobby.
        /// </summary>
        /// <param name="response">Steam's response.</param>
        /// <returns>A sentence for the status line.</returns>
        private static string DescribeRefusedEntry(EChatRoomEnterResponse response)
        {
            return response switch
            {
                EChatRoomEnterResponse.k_EChatRoomEnterResponseDoesntExist => "That lobby no longer exists.",
                EChatRoomEnterResponse.k_EChatRoomEnterResponseNotAllowed => "That lobby does not let you in.",
                EChatRoomEnterResponse.k_EChatRoomEnterResponseFull => "That lobby is full.",
                _ => $"Could not enter the lobby: {response}."
            };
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
                DisconnectReason.ServerStopped => "The host left.",
                DisconnectReason.ServerFull => "The host is full.",
                DisconnectReason.ConnectingTimedOut => "The host did not answer.",
                _ => "Lost the connection to the host."
            };
        }

        /// <summary>
        /// One lobby a search found, as it was when the search was answered.
        /// </summary>
        private sealed class LobbyListing
        {
            /// <summary>
            /// The estimated ping to the host, or <see cref="UnsetPingMilliseconds"/>.
            /// </summary>
            public int PingMilliseconds = UnsetPingMilliseconds;
            /// <summary>
            /// The lobby.
            /// </summary>
            public readonly CSteamID LobbySteamId;
            /// <summary>
            /// The name its host gave it.
            /// </summary>
            public readonly string Name;
            /// <summary>
            /// The ping location its host published, or an empty string.
            /// </summary>
            public readonly string PingLocationText;
            /// <summary>
            /// How many members it holds.
            /// </summary>
            public readonly int MemberCount;
            /// <summary>
            /// The most members it can hold.
            /// </summary>
            public readonly int MemberLimit;

            /// <summary>
            /// Reads a lobby that a search returned.
            /// </summary>
            /// <param name="lobbySteamId">The lobby.</param>
            public LobbyListing(CSteamID lobbySteamId)
            {
                LobbySteamId = lobbySteamId;
                Name = SteamMatchmaking.GetLobbyData(lobbySteamId, NameKey);
                PingLocationText = SteamMatchmaking.GetLobbyData(lobbySteamId, PingLocationKey);
                MemberCount = SteamMatchmaking.GetNumLobbyMembers(lobbySteamId);
                MemberLimit = SteamMatchmaking.GetLobbyMemberLimit(lobbySteamId);
            }

            /// <summary>
            /// Orders two lobbies by ping, the lowest first.
            /// </summary>
            /// <param name="left">The first lobby.</param>
            /// <param name="right">The second lobby.</param>
            /// <returns>A negative number when <paramref name="left"/> comes first, a positive one when <paramref name="right"/> does, otherwise zero.</returns>
            /// <remarks>The unset ping wraps to the largest unsigned value, so it sorts last.</remarks>
            public static int CompareByPing(LobbyListing left, LobbyListing right) => ((uint)left.PingMilliseconds).CompareTo((uint)right.PingMilliseconds);
        }
    }
}
