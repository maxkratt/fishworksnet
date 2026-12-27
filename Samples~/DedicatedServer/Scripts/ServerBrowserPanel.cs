using System;
using System.Collections.Generic;
using FishNet.Managing;
using FishNet.Transporting;
using Steamworks;
using UnityEngine;
using UnityEngine.UI;

namespace Fishworks.NET.Samples.DedicatedServer
{
    /// <summary>
    /// Lists this sample's dedicated servers from Steam's internet or LAN server list, with name, map, players and ping, and joins one by
    /// the fake address it published, or by the IP and port Steam lists for a server without one. An address of either kind can also be
    /// pasted.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The scene's <see cref="FishworksTransport"/> is on Fake IP with ticket authentication. A client on Fake IP or IP Address dials an
    /// address the same way, so it joins a real IP server without changing its Addressing.
    /// </para>
    /// <para>
    /// The panel is a canvas in the scene. This script listens to its buttons, and redraws it when FishNet or Steam reports a change.
    /// </para>
    /// </remarks>
    [HelpURL("https://github.com/maxkratt/fishworksnet/blob/master/Samples~/DedicatedServer/README.md")]
    public class ServerBrowserPanel : MonoBehaviour
    {
        /// <summary>
        /// Starts Steam for the scene.
        /// </summary>
        [SerializeField]
        [Tooltip("Starts Steam for the scene.")]
        private SteamBootstrap _steamBootstrap;
        /// <summary>
        /// The scene's NetworkManager, whose transport is on Fake IP or IP Address.
        /// </summary>
        [SerializeField]
        [Tooltip("The scene's NetworkManager, whose Fishworks.NET transport is on Fake IP or IP Address.")]
        private NetworkManager _networkManager;
        /// <summary>
        /// The status line under the title.
        /// </summary>
        [SerializeField]
        [Tooltip("The status line under the title.")]
        private Text _statusLabel;
        /// <summary>
        /// The part shown while browsing.
        /// </summary>
        [SerializeField]
        [Tooltip("The part shown while browsing.")]
        private GameObject _browseGroup;
        /// <summary>
        /// The part shown while joining or joined to a server.
        /// </summary>
        [SerializeField]
        [Tooltip("The part shown while joining or joined to a server.")]
        private GameObject _sessionGroup;
        /// <summary>
        /// The button that searches the internet list.
        /// </summary>
        [SerializeField]
        [Tooltip("Searches the internet list.")]
        private Button _refreshInternetButton;
        /// <summary>
        /// The button that searches the local network.
        /// </summary>
        [SerializeField]
        [Tooltip("Searches the local network.")]
        private Button _refreshLanButton;
        /// <summary>
        /// The servers found, hidden until a search finds one.
        /// </summary>
        [SerializeField]
        [Tooltip("The servers found, hidden until a search finds one.")]
        private SampleList _serverList;
        /// <summary>
        /// The field a server's address is pasted in.
        /// </summary>
        [SerializeField]
        [Tooltip("Where a server's address is pasted.")]
        private InputField _serverAddressField;
        /// <summary>
        /// The button that joins the address in <see cref="_serverAddressField"/>.
        /// </summary>
        [SerializeField]
        [Tooltip("Joins the address entered.")]
        private Button _joinAddressButton;
        /// <summary>
        /// The button that leaves the server.
        /// </summary>
        [SerializeField]
        [Tooltip("Leaves the server.")]
        private Button _leaveButton;
        /// <summary>
        /// The NetworkManager's Fishworks.NET transport, or <see langword="null"/> when Steam is not up.
        /// </summary>
        private FishworksTransport _transport;
        /// <summary>
        /// What Steam reports a search's servers to, held so it is not collected while a search runs.
        /// </summary>
        private ISteamMatchmakingServerListResponse _serverListResponse;
        /// <summary>
        /// The search under way or last finished, or <see cref="HServerListRequest.Invalid"/>.
        /// </summary>
        private HServerListRequest _serverListRequest = HServerListRequest.Invalid;
        /// <summary>
        /// True from joining until leaving.
        /// </summary>
        private bool _isInSession;
        /// <summary>
        /// The servers the search has found so far, in the order they answered.
        /// </summary>
        private readonly List<ServerListing> _serverListings = new();
        /// <summary>
        /// The filter key that keeps only servers carrying every game tag in its value.
        /// </summary>
        private const string GameTagsFilterKey = "gametagsand";

        /// <summary>
        /// Listens to the buttons, the client and the server lists.
        /// </summary>
        private void Awake()
        {
            // The bootstrap wakes first, so Steam is up here or never will be.
            if (!_steamBootstrap.IsSteamInitialized)
            {
                _statusLabel.text = "Steam could not be started, so this peer cannot browse or join. The console says why.";
                _browseGroup.SetActive(false);
                _sessionGroup.SetActive(false);

                return;
            }

            _transport = _networkManager.TransportManager.GetTransport<FishworksTransport>();

            _refreshInternetButton.onClick.AddListener(RefreshInternet);
            _refreshLanButton.onClick.AddListener(RefreshLan);
            _joinAddressButton.onClick.AddListener(JoinEnteredAddress);
            _leaveButton.onClick.AddListener(OnLeaveClicked);

            _networkManager.ClientManager.OnClientConnectionState += OnClientConnectionState;
            _networkManager.ClientManager.OnAuthenticated += OnAuthenticated;
            _serverListResponse = new(OnServerResponded, OnServerFailedToRespond, OnRefreshComplete);

            _statusLabel.text = "Refresh to list dedicated servers, or paste an address.";
            RefreshGroups();
            RefreshServerList();
        }

        /// <summary>
        /// Stops listening, and ends the search.
        /// </summary>
        private void OnDestroy()
        {
            if (_transport == null)
                return;

            _networkManager.ClientManager.OnClientConnectionState -= OnClientConnectionState;
            _networkManager.ClientManager.OnAuthenticated -= OnAuthenticated;
            ReleaseSearch();
        }

        /// <summary>
        /// Asks Steam's master server for this sample's servers.
        /// </summary>
        private void RefreshInternet()
        {
            MatchMakingKeyValuePair_t[] filters = { new() { m_szKey = GameTagsFilterKey, m_szValue = DedicatedServerListing.SampleTag } };

            ClearSearch();
            _statusLabel.text = "Searching the internet list. Steam can take a minute or two to list a new server.";
            _serverListRequest = SteamMatchmakingServers.RequestInternetServerList(SteamUtils.GetAppID(), filters, (uint)filters.Length, _serverListResponse);
        }

        /// <summary>
        /// Asks the local network for servers of this App ID. A LAN search takes no filter, so <see cref="OnServerResponded"/> drops the
        /// servers that are not this sample's.
        /// </summary>
        private void RefreshLan()
        {
            ClearSearch();
            _statusLabel.text = "Searching the local network.";
            _serverListRequest = SteamMatchmakingServers.RequestLANServerList(SteamUtils.GetAppID(), _serverListResponse);
        }

        /// <summary>
        /// Ends the search and empties the list, ahead of a new search.
        /// </summary>
        private void ClearSearch()
        {
            ReleaseSearch();
            _serverListings.Clear();
            RefreshServerList();
        }

        /// <summary>
        /// Ends the search under way and frees it. Steam reports nothing more for it.
        /// </summary>
        private void ReleaseSearch()
        {
            // The bootstrap shuts Steam down before this object is destroyed on exit, which frees the search too.
            if (_serverListRequest == HServerListRequest.Invalid || !_steamBootstrap.IsSteamInitialized)
                return;

            SteamMatchmakingServers.ReleaseRequest(_serverListRequest);
            _serverListRequest = HServerListRequest.Invalid;
        }

        /// <summary>
        /// Joins the address entered.
        /// </summary>
        private void JoinEnteredAddress()
        {
            string address = _serverAddressField.text.Trim();

            if (address.Length == 0)
                _statusLabel.text = "There is no address to join.";
            else
                Join(address);
        }

        /// <summary>
        /// Connects to a server.
        /// </summary>
        /// <param name="address">The server's fake address, or its IP and port.</param>
        private void Join(string address)
        {
            ReleaseSearch();

            _isInSession = true;
            _transport.RemoteAddress = address;
            _statusLabel.text = $"Connecting to {address}.";
            RefreshGroups();

            if (!_networkManager.ClientManager.StartConnection())
                Leave("Could not connect. The console says why.");
        }

        /// <summary>
        /// Stops this player's client and returns to the browser.
        /// </summary>
        /// <param name="statusText">What the status line says afterwards.</param>
        private void Leave(string statusText)
        {
            // Cleared before stopping, which would otherwise come back here through the connection state.
            _isInSession = false;

            _networkManager.ClientManager.StopConnection();
            _statusLabel.text = statusText;
            RefreshGroups();
        }

        /// <summary>
        /// Leaves at the player's request.
        /// </summary>
        private void OnLeaveClicked() => Leave("Left the server.");

        /// <summary>
        /// Says when this player's client has connected, and returns to the browser when it stops.
        /// </summary>
        /// <param name="clientConnectionStateArgs">The state change.</param>
        private void OnClientConnectionState(ClientConnectionStateArgs clientConnectionStateArgs)
        {
            if (!_isInSession)
                return;

            if (clientConnectionStateArgs.ConnectionState is LocalConnectionState.Started)
                _statusLabel.text = "Connected. Waiting for Steam to approve this player.";
            else if (clientConnectionStateArgs.ConnectionState is LocalConnectionState.Stopped)
                Leave(DescribeDisconnect(_transport.LastDisconnectReason));
        }

        /// <summary>
        /// Says so once Steam approved this player's ticket and the server let the player in.
        /// </summary>
        private void OnAuthenticated() => _statusLabel.text = "Joined the server.";

        /// <summary>
        /// Lists a server that answered the search, when it is one of this sample's.
        /// </summary>
        /// <param name="serverListRequest">The search.</param>
        /// <param name="serverIndex">The server's index in the search.</param>
        private void OnServerResponded(HServerListRequest serverListRequest, int serverIndex)
        {
            gameserveritem_t gameServerItem = SteamMatchmakingServers.GetServerDetails(serverListRequest, serverIndex);

            if (!TryGetAddress(gameServerItem, out string address))
                return;

            _serverListings.Add(new(gameServerItem, address));
            RefreshServerList();
        }

        /// <summary>
        /// Leaves out a server that did not answer.
        /// </summary>
        /// <param name="serverListRequest">The search.</param>
        /// <param name="serverIndex">The server's index in the search.</param>
        private void OnServerFailedToRespond(HServerListRequest serverListRequest, int serverIndex) { }

        /// <summary>
        /// Says how the search ended.
        /// </summary>
        /// <param name="serverListRequest">The search.</param>
        /// <param name="matchMakingServerResponse">Steam's verdict on the search as a whole.</param>
        private void OnRefreshComplete(HServerListRequest serverListRequest, EMatchMakingServerResponse matchMakingServerResponse)
        {
            if (_serverListings.Count > 0)
                _statusLabel.text = "Pick a server to join.";
            else if (matchMakingServerResponse is EMatchMakingServerResponse.eServerFailedToRespond)
                _statusLabel.text = "No server answered. Try again.";
            else
                _statusLabel.text = "No servers found.";
        }

        /// <summary>
        /// Shows the part of the panel that fits the session's state.
        /// </summary>
        private void RefreshGroups()
        {
            _browseGroup.SetActive(!_isInSession);
            _sessionGroup.SetActive(_isInSession);
        }

        /// <summary>
        /// Lists the servers found, with a Join button beside each.
        /// </summary>
        private void RefreshServerList()
        {
            _serverList.SetHeader(_serverListings.Count == 1 ? "1 SERVER FOUND" : $"{_serverListings.Count} SERVERS FOUND");
            _serverList.SetCount(_serverListings.Count);

            for (int i = 0; i < _serverListings.Count; i++)
            {
                ServerListing serverListing = _serverListings[i];
                SampleListRow row = _serverList.GetRow(i);

                row.SetLabel(index: 0, serverListing.Name);
                row.SetLabel(index: 1, serverListing.MapName);
                row.SetLabel(index: 2, $"{serverListing.PlayerCount} / {serverListing.MaximumPlayers}");
                row.SetLabel(index: 3, $"{serverListing.PingMilliseconds} ms");
                row.SetButton("Join", () => Join(serverListing.Address));
            }
        }

        /// <summary>
        /// Finds whether a listed server is one of this sample's, and the address to dial it at: the fake address in its game tags, or the
        /// IP and game port Steam lists for a server that published none.
        /// </summary>
        /// <param name="gameServerItem">The server's entry.</param>
        /// <param name="address">The address, or <see langword="null"/> when the server is not one of this sample's.</param>
        /// <returns><see langword="true"/> when the server carries this sample's tag.</returns>
        private static bool TryGetAddress(gameserveritem_t gameServerItem, out string address)
        {
            address = null;
            string[] gameTags = gameServerItem.GetGameTags().Split(',');

            if (Array.IndexOf(gameTags, DedicatedServerListing.SampleTag) < 0)
                return false;

            address = gameServerItem.m_NetAdr.GetConnectionAddressString();

            foreach (string gameTag in gameTags)
            {
                if (gameTag.StartsWith(DedicatedServerListing.FakeAddressTagPrefix, StringComparison.Ordinal))
                    address = gameTag.Substring(DedicatedServerListing.FakeAddressTagPrefix.Length);
            }

            return true;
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
                // FishNet's own disconnect message stops the client too, and a server that exits at once may send nothing after it.
                DisconnectReason.ServerStopped or DisconnectReason.ClientStopped => "The server stopped.",
                DisconnectReason.ServerFull => "The server is full.",
                DisconnectReason.Refused => "The server refused you.",
                DisconnectReason.ConnectingTimedOut => "No server answered at that address.",
                _ => "Lost the connection to the server."
            };
        }

        /// <summary>
        /// One server a search found, as it was when it answered.
        /// </summary>
        private readonly struct ServerListing
        {
            /// <summary>
            /// The name the server is listed under.
            /// </summary>
            public readonly string Name;
            /// <summary>
            /// The map the server lists.
            /// </summary>
            public readonly string MapName;
            /// <summary>
            /// The address to dial it at.
            /// </summary>
            public readonly string Address;
            /// <summary>
            /// How many players the server holds.
            /// </summary>
            public readonly int PlayerCount;
            /// <summary>
            /// The most players the server can hold.
            /// </summary>
            public readonly int MaximumPlayers;
            /// <summary>
            /// The ping to the server's query port, in milliseconds.
            /// </summary>
            public readonly int PingMilliseconds;

            /// <summary>
            /// Reads a server's entry.
            /// </summary>
            /// <param name="gameServerItem">The entry.</param>
            /// <param name="address">The address to dial the server at.</param>
            public ServerListing(gameserveritem_t gameServerItem, string address)
            {
                Name = gameServerItem.GetServerName();
                MapName = gameServerItem.GetMap();
                Address = address;
                PlayerCount = gameServerItem.m_nPlayers;
                MaximumPlayers = gameServerItem.m_nMaxPlayers;
                PingMilliseconds = gameServerItem.m_nPing;
            }
        }
    }
}
