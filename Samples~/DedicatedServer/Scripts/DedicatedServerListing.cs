using FishNet.Connection;
using FishNet.Managing;
using FishNet.Transporting;
using Steamworks;
using UnityEngine;
using UnityEngine.UI;

namespace Fishworks.NET.Samples.DedicatedServer
{
    /// <summary>
    /// Starts a dedicated server on a Steam game server and lists it in Steam's server browser, reachable by a fake IP or by its real IP,
    /// whichever the scene's <see cref="FishworksTransport"/> is set to.
    /// </summary>
    /// <remarks>
    /// <para>
    /// On Fake IP, the server listens behind Valve's relay and its real address stays hidden. Steam grants the fake address once the
    /// server starts, so it goes into the game tags, and a browsing client reads it from the server's entry.
    /// </para>
    /// <para>
    /// On IP Address, clients dial the server's UDP port directly, so the port must be open or forwarded, and the address is public. Steam's
    /// server list already gives the server's IP and game port, so the transport's port must match the bootstrap's game port.
    /// </para>
    /// <para>
    /// The panel is a canvas in the scene, which a headless server never draws. This script redraws it when FishNet or Steam reports a change.
    /// </para>
    /// </remarks>
    [HelpURL("https://github.com/maxkratt/fishworksnet/blob/master/Samples~/DedicatedServer/README.md")]
    public class DedicatedServerListing : MonoBehaviour
    {
        /// <summary>
        /// The game tag this sample's servers carry, which the browser filters to.
        /// </summary>
        public const string SampleTag = "fishworks_net_dedicated_server";
        /// <summary>
        /// The prefix of the game tag that holds a Fake IP server's address. A listing without one is reached at the IP and port Steam lists.
        /// </summary>
        public const string FakeAddressTagPrefix = "fake=";
        /// <summary>
        /// Starts the Steam game server for the scene, with its Game Server option on.
        /// </summary>
        [SerializeField]
        [Tooltip("Starts the Steam game server for the scene, with its Game Server option on.")]
        private SteamBootstrap _steamBootstrap;
        /// <summary>
        /// The scene's NetworkManager, whose transport is on Fake IP or IP Address with its Game Server option on.
        /// </summary>
        [SerializeField]
        [Tooltip("The scene's NetworkManager, whose Fishworks.NET transport is on Fake IP or IP Address, with its Game Server option on.")]
        private NetworkManager _networkManager;
        /// <summary>
        /// The name the server is listed under.
        /// </summary>
        [SerializeField]
        [Tooltip("The name the server is listed under.")]
        private string _serverName = "Fishworks.NET dedicated server";
        /// <summary>
        /// The map the server lists.
        /// </summary>
        [SerializeField]
        [Tooltip("The map the server lists.")]
        private string _mapName = "Arena";
        /// <summary>
        /// The most players the server lists and accepts.
        /// </summary>
        [SerializeField]
        [Tooltip("The most players the server lists and accepts.")]
        private int _maximumPlayers = 16;
        /// <summary>
        /// The line under the title, naming the server and its map.
        /// </summary>
        [SerializeField]
        [Tooltip("The line under the title, naming the server and its map.")]
        private Text _statusLabel;
        /// <summary>
        /// The server's SteamID, address and player count, one row each. The address row's button copies the address.
        /// </summary>
        [SerializeField]
        [Tooltip("The server's SteamID, address and player count, one row each. The address row's button copies the address.")]
        private SampleList _detailList;
        /// <summary>
        /// The NetworkManager's Fishworks.NET transport.
        /// </summary>
        private FishworksTransport _transport;
        /// <summary>
        /// The address players reach the server at, or an empty string until Steam has told it.
        /// </summary>
        private string _address = string.Empty;
        /// <summary>
        /// The index of the row showing the game server's SteamID.
        /// </summary>
        private const int SteamIdRow = 0;
        /// <summary>
        /// The index of the row showing the server's address.
        /// </summary>
        private const int AddressRow = 1;
        /// <summary>
        /// The index of the row showing the player count.
        /// </summary>
        private const int PlayersRow = 2;
        /// <summary>
        /// How many rows the panel has.
        /// </summary>
        private const int RowCount = 3;

        /// <summary>
        /// Checks the scene's settings, and listens to everything the panel shows and the listing carries.
        /// </summary>
        private void Awake()
        {
            // The bootstrap wakes first, so the game server is up here or never will be.
            if (!_steamBootstrap.IsSteamInitialized)
            {
                ShowFailure("The Steam game server could not be started. The console says why.");

                return;
            }

            _transport = _networkManager.TransportManager.GetTransport<FishworksTransport>();

            if (!_steamBootstrap.GameServerEnabled || !_transport.GameServerEnabled)
            {
                ShowFailure("Turn on Game Server on both the Steam Bootstrap and the Fishworks.NET transport.");

                return;
            }

            // An anonymous game server gets a new SteamID each run, so players are given an address instead.
            if (_transport.Addressing is FishworksAddressing.SteamId)
            {
                ShowFailure("Set the Fishworks.NET transport's Addressing to Fake IP or IP Address.");

                return;
            }

            if (_transport.Addressing is FishworksAddressing.IpAddress && _transport.GetPort() != _steamBootstrap.GameServerPort)
                Debug.LogWarning($"[{nameof(DedicatedServerListing)}] listens on port [{_transport.GetPort()}] but tells Steam its game port is [{_steamBootstrap.GameServerPort}], so browsers dial the wrong port. Set them the same.");

            _transport.SetMaximumClients(_maximumPlayers);

            _networkManager.ServerManager.OnServerConnectionState += OnServerConnectionState;
            _networkManager.ServerManager.OnRemoteConnectionState += OnRemoteConnectionState;
            _steamBootstrap.GameServerLoggedOn += OnGameServerLoggedOn;
            _transport.FakeAddressChanged += OnFakeAddressChanged;

            ShowDetails();

            // A game server an earlier scene started is logged on already, and raises nothing more.
            if (_steamBootstrap.OwnSteamId is not FishworksTransport.UnsetSteamId)
                OnGameServerLoggedOn();
        }

        /// <summary>
        /// Starts the server, unless FishNet already has, as it does in a headless build.
        /// </summary>
        private void Start()
        {
            if (enabled && _transport.GetConnectionState(server: true) is LocalConnectionState.Stopped && !_networkManager.ServerManager.StartConnection())
                ShowFailure("The server could not be started. The console says why.");
        }

        /// <summary>
        /// Stops listening.
        /// </summary>
        private void OnDestroy()
        {
            if (_transport == null)
                return;

            _networkManager.ServerManager.OnServerConnectionState -= OnServerConnectionState;
            _networkManager.ServerManager.OnRemoteConnectionState -= OnRemoteConnectionState;
            _steamBootstrap.GameServerLoggedOn -= OnGameServerLoggedOn;
            _transport.FakeAddressChanged -= OnFakeAddressChanged;
        }

        /// <summary>
        /// Fills the panel with what is known before Steam and FishNet report anything.
        /// </summary>
        private void ShowDetails()
        {
            bool isFakeIp = _transport.Addressing is FishworksAddressing.FakeIp;

            _statusLabel.text = $"{_serverName} on {_mapName}, by {(isFakeIp ? "fake IP" : "IP address")}";
            _detailList.SetHeader("SERVER");
            _detailList.SetCount(RowCount);

            // The rows share one template, whose copy button only the address row uses.
            SampleListRow steamIdRow = _detailList.GetRow(SteamIdRow);
            steamIdRow.SetLabel(index: 0, "Game server SteamID");
            steamIdRow.SetLabel(index: 1, "Logging on");
            steamIdRow.SetButton(text: null, clicked: null);

            SampleListRow playersRow = _detailList.GetRow(PlayersRow);
            playersRow.SetLabel(index: 0, "Players");
            playersRow.SetButton(text: null, clicked: null);

            _detailList.GetRow(AddressRow).SetLabel(index: 0, isFakeIp ? "Fake address" : "Public address");
            SetAddress(string.Empty);
            SetPlayerCount(playerCount: 0);
        }

        /// <summary>
        /// Logs why the server could not be started, and shows it in place of the details.
        /// </summary>
        /// <param name="text">The reason.</param>
        private void ShowFailure(string text)
        {
            Debug.LogError($"[{nameof(DedicatedServerListing)}] {text}");
            ShowStopped(text);
            enabled = false;
        }

        /// <summary>
        /// Replaces the details with a line saying why there are none.
        /// </summary>
        /// <param name="text">The line.</param>
        private void ShowStopped(string text)
        {
            _statusLabel.text = text;
            _detailList.SetCount(0);
        }

        /// <summary>
        /// Shows the server's address, with a copy button once there is one.
        /// </summary>
        /// <param name="address">The address, or an empty string while there is none.</param>
        private void SetAddress(string address)
        {
            _address = address;
            SampleListRow addressRow = _detailList.GetRow(AddressRow);

            if (_address.Length == 0)
            {
                addressRow.SetLabel(index: 1, "Waiting for Steam");
                addressRow.SetButton(text: null, clicked: null);
            }
            else
            {
                addressRow.SetLabel(index: 1, _address);
                addressRow.SetButton(text: null, CopyAddress);
            }
        }

        /// <summary>
        /// Shows how many players are connected.
        /// </summary>
        /// <param name="playerCount">The player count.</param>
        private void SetPlayerCount(int playerCount) => _detailList.GetRow(PlayersRow).SetLabel(index: 1, $"{playerCount} / {_maximumPlayers}");

        /// <summary>
        /// Copies the server's address to the clipboard.
        /// </summary>
        private void CopyAddress() => GUIUtility.systemCopyBuffer = _address;

        /// <summary>
        /// Lists the server in Steam's server browser once it listens, and takes it out again once it has stopped.
        /// </summary>
        /// <param name="serverConnectionStateArgs">The state change.</param>
        private void OnServerConnectionState(ServerConnectionStateArgs serverConnectionStateArgs)
        {
            if (serverConnectionStateArgs.ConnectionState is LocalConnectionState.Started)
            {
                SteamGameServer.SetServerName(_serverName);
                SteamGameServer.SetMapName(_mapName);
                SteamGameServer.SetMaxPlayerCount(_maximumPlayers);
                SteamGameServer.SetGameTags(SampleTag);
                SteamGameServer.SetAdvertiseServerActive(true);
            }
            else if (serverConnectionStateArgs.ConnectionState is LocalConnectionState.Stopped)
            {
                SteamGameServer.SetAdvertiseServerActive(false);
                ShowStopped("The server stopped.");
            }
        }

        /// <summary>
        /// Shows the player count as a player joins or leaves.
        /// </summary>
        /// <param name="networkConnection">The player's connection.</param>
        /// <param name="remoteConnectionStateArgs">The state change.</param>
        private void OnRemoteConnectionState(NetworkConnection networkConnection, RemoteConnectionStateArgs remoteConnectionStateArgs)
        {
            int playerCount = _networkManager.ServerManager.Clients.Count;

            // FishNet reports a player who left before it takes them out of its clients.
            if (remoteConnectionStateArgs.ConnectionState is RemoteConnectionState.Stopped)
                playerCount--;

            SetPlayerCount(playerCount);
        }

        /// <summary>
        /// Shows what the server has once it has logged on to Steam: its SteamID, and by IP Address the public IP Steam sees it at.
        /// </summary>
        /// <remarks>Behind a router, players reach that IP only once the port is forwarded to this machine.</remarks>
        private void OnGameServerLoggedOn()
        {
            _detailList.GetRow(SteamIdRow).SetLabel(index: 1, _steamBootstrap.OwnSteamId.ToString());

            if (_transport.Addressing is FishworksAddressing.IpAddress)
                SetAddress($"{SteamGameServer.GetPublicIP()}:{_transport.GetPort()}");
        }

        /// <summary>
        /// Shows the fake address, and lists it in the game tags. Steam grants a new one to every process, so it is published rather than
        /// configured.
        /// </summary>
        /// <param name="fakeAddress">The fake address, or an empty string once the server has stopped.</param>
        private void OnFakeAddressChanged(string fakeAddress)
        {
            if (fakeAddress.Length == 0)
                return;

            SetAddress(fakeAddress);
            SteamGameServer.SetGameTags($"{SampleTag},{FakeAddressTagPrefix}{fakeAddress}");
            Debug.Log($"[{nameof(DedicatedServerListing)}] lists [{_serverName}] at the fake address [{fakeAddress}].");
        }
    }
}
