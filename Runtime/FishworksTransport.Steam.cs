// Matches Steamworks.NET's own platform check, so this compiles out wherever Steamworks.NET does, and not only when it is missing.
#if FISHWORKS_STEAMWORKS && !DISABLESTEAMWORKS && (UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || UNITY_ANDROID || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX)
#define FISHWORKS_STEAMWORKS_ENABLED
#endif
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using FishNet.Managing;
using FishNet.Transporting;
#if FISHWORKS_STEAMWORKS_ENABLED
using Steamworks;
#endif

namespace Fishworks
{
#if FISHWORKS_STEAMWORKS_ENABLED
    public partial class FishworksTransport
    {
        /// <summary>
        /// Status changes on connections to this peer's server, raised by Steam's callback pump and applied by the server's incoming pass.
        /// </summary>
        internal readonly ConcurrentQueue<SteamNetConnectionStatusChangedCallback_t> ServerStatusChanges = new();
        /// <summary>
        /// Status changes on this peer's client link, raised by Steam's callback pump and applied by the client's incoming pass.
        /// </summary>
        internal readonly ConcurrentQueue<SteamNetConnectionStatusChangedCallback_t> ClientStatusChanges = new();
        /// <summary>
        /// Relay network status changes on the user's interface, raised by Steam's callback pump and applied by the client's incoming pass.
        /// </summary>
        internal readonly ConcurrentQueue<SteamRelayNetworkStatus_t> RelayNetworkStatuses = new();
        /// <summary>
        /// The server half, created when FishNet initializes this transport.
        /// </summary>
        private SteamServerSocket _serverSocket;
        /// <summary>
        /// The client half, created when FishNet initializes this transport.
        /// </summary>
        private SteamClientSocket _clientSocket;
        /// <summary>
        /// The registration for status changes on the user's interface, or <see langword="null"/> before either half first needed it.
        /// </summary>
        /// <remarks>
        /// Held here rather than by a socket, because one registration serves both: a server on the user's interface and this peer's own
        /// client link both report through it, told apart by the listen socket each change names.
        /// </remarks>
        private Callback<SteamNetConnectionStatusChangedCallback_t> _clientStatusChangedCallback;
        /// <summary>
        /// The registration for status changes on the game server interface, or <see langword="null"/> before a server first ran on it.
        /// </summary>
        private Callback<SteamNetConnectionStatusChangedCallback_t> _gameServerStatusChangedCallback;
        /// <summary>
        /// The registration for relay network status changes on the user's interface, or <see langword="null"/> before the client first needed it.
        /// </summary>
        private Callback<SteamRelayNetworkStatus_t> _relayNetworkStatusCallback;
        /// <summary>
        /// The priority of each lane; lower runs first. Both lanes share one, so neither starves the other.
        /// </summary>
        private static readonly int[] LanePriorities = { 0, 0 };
        /// <summary>
        /// The share of the send rate each lane gets while both have data waiting.
        /// </summary>
        /// <remarks>
        /// A fixed three to one in favour of unreliable state, so a reliable burst such as a scene load still moves while state keeps
        /// flowing. Reliable messages are handed to Steam ahead of unreliable ones and wait in the transport while the send buffer is
        /// full, so the split only decides how the rate is shared while both lanes have data queued in Steam.
        /// </remarks>
        private static readonly ushort[] LaneWeights = { 1, 3 };

        /// <inheritdoc/>
        public override void Initialize(NetworkManager networkManager, int transportIndex)
        {
            base.Initialize(networkManager, transportIndex);

            _serverSocket = new(this);
            _clientSocket = new(this);
        }

        /// <inheritdoc/>
        public override LocalConnectionState GetConnectionState(bool server)
        {
            // FishNet may ask before it has initialized the transport.
            if (_serverSocket is null)
                return LocalConnectionState.Stopped;

            return server ? _serverSocket.State : _clientSocket.State;
        }

        /// <inheritdoc/>
        public override RemoteConnectionState GetConnectionState(int connectionId) => _serverSocket?.GetConnectionState(connectionId) ?? RemoteConnectionState.Stopped;

        /// <summary>
        /// Gets a client's SteamID64, as Steam authenticated its link.
        /// </summary>
        /// <param name="connectionId">The client's connection id.</param>
        /// <returns>The SteamID64 as text, or an empty string when the client is not connected to this server.</returns>
        public override string GetConnectionAddress(int connectionId) => _serverSocket?.GetConnectionAddress(connectionId) ?? string.Empty;

        /// <summary>
        /// Starts the server listening, or the client connecting to <see cref="RemoteSteamId"/>.
        /// </summary>
        /// <param name="server">True for the server, false for the client.</param>
        /// <returns><see langword="true"/> when the start began; a client is still connecting when this returns.</returns>
        /// <remarks>Steam has to be initialized by the game first: <c>SteamAPI.Init</c>, or <c>GameServer.Init</c> for <see cref="GameServerEnabled"/>.</remarks>
        public override bool StartConnection(bool server) => server ? _serverSocket.Start() : _clientSocket.Start();

        /// <inheritdoc/>
        public override bool StopConnection(bool server) => server ? _serverSocket.Stop() : _clientSocket.Stop();

        /// <summary>
        /// Disconnects a remote client.
        /// </summary>
        /// <param name="connectionId">The client.</param>
        /// <param name="immediately">
        /// True to close once what was already handed to Steam has gone. False also hands Steam the reliable messages still waiting for
        /// room in its send buffer first.
        /// </param>
        /// <returns><see langword="true"/> when the client was connected.</returns>
        /// <remarks>
        /// Every close lingers until Steam has delivered what it holds, because FishNet always passes <see langword="true"/>, even after
        /// sending a client its last messages.
        /// </remarks>
        public override bool StopConnection(int connectionId, bool immediately) => _serverSocket.StopConnection(connectionId, immediately);

        /// <summary>
        /// Stops the client and the server, and drops this transport's Steam callback registrations.
        /// </summary>
        /// <remarks>Runs on its own when the component is destroyed. Makes no Steam call once Steam has shut down.</remarks>
        public override void Shutdown()
        {
            _clientSocket?.Stop();
            _serverSocket?.Stop();

            _clientStatusChangedCallback?.Dispose();
            _gameServerStatusChangedCallback?.Dispose();
            _relayNetworkStatusCallback?.Dispose();
            _clientStatusChangedCallback = null;
            _gameServerStatusChangedCallback = null;
            _relayNetworkStatusCallback = null;

            ServerStatusChanges.Clear();
            ClientStatusChanges.Clear();
            RelayNetworkStatuses.Clear();
        }

        /// <inheritdoc/>
        public override void SendToServer(byte channelId, ArraySegment<byte> segment) => _clientSocket.Send(channelId, segment);

        /// <inheritdoc/>
        public override void SendToClient(byte channelId, ArraySegment<byte> segment, int connectionId) => _serverSocket.Send(channelId, segment, connectionId);

        /// <inheritdoc/>
        public override void IterateIncoming(bool asServer)
        {
            if (asServer)
                _serverSocket.IterateIncoming();
            else
                _clientSocket.IterateIncoming();
        }

        /// <summary>
        /// Hands Steam everything FishNet sent this tick, in one call per side.
        /// </summary>
        /// <param name="asServer">True for the server's sends, false for the client's.</param>
        public override void IterateOutgoing(bool asServer)
        {
            if (asServer)
                _serverSocket.IterateOutgoing();
            else
                _clientSocket.IterateOutgoing();
        }

        /// <summary>
        /// Gets the share of packets lost on the way to this peer, from Steam's own measurement.
        /// </summary>
        /// <param name="asServer">True for the mean over every client's link, false for the client's link to its server.</param>
        /// <returns>The loss, from 0 to 1, or 0 with no link Steam has measured.</returns>
        /// <remarks>Steamworks.NET allocates about 80 bytes reading each link, so read it at a display's pace rather than every frame.</remarks>
        public override float GetPacketLoss(bool asServer) => asServer ? _serverSocket.GetPacketLoss() : _clientSocket.GetPacketLoss();

        /// <summary>
        /// Reads Steam's live status of a client's link, on the server.
        /// </summary>
        /// <param name="connectionId">The client's connection id, as FishNet's <c>NetworkConnection.ClientId</c>.</param>
        /// <param name="linkStatus">The status.</param>
        /// <returns><see langword="true"/> when the client is connected to this server and Steam reported its link.</returns>
        /// <remarks>Steamworks.NET allocates about 80 bytes for each read, so read it at a display's pace rather than every frame.</remarks>
        public bool TryGetLinkStatus(int connectionId, out SteamLinkStatus linkStatus) => _serverSocket.TryGetLinkStatus(connectionId, out linkStatus);

        /// <summary>
        /// Reads Steam's live status of this client's link to its server.
        /// </summary>
        /// <param name="linkStatus">The status.</param>
        /// <returns><see langword="true"/> when the client has a Steam link and Steam reported it.</returns>
        /// <remarks>Steamworks.NET allocates about 80 bytes for each read, so read it at a display's pace rather than every frame.</remarks>
        public bool TryGetServerLinkStatus(out SteamLinkStatus linkStatus) => _clientSocket.TryGetLinkStatus(out linkStatus);

        /// <summary>
        /// Checks an interface is initialized, registers for its callbacks, and starts relay discovery.
        /// </summary>
        /// <param name="steamNetworkingInterface">The interface the side starting runs on.</param>
        /// <returns><see langword="true"/> when Steam is ready to listen or connect.</returns>
        internal bool TryPrepareSteam(SteamNetworkingInterface steamNetworkingInterface)
        {
            try
            {
                // Throws when the game has not initialized Steam; the transport never does that itself.
                steamNetworkingInterface.InitRelayNetworkAccess();
            }
            catch (InvalidOperationException invalidOperationException)
            {
                NetworkManager.LogError($"Steam is not initialized: [{invalidOperationException.Message}]. Call SteamAPI.Init, or GameServer.Init for the game server interface, before starting Fishworks.");

                return false;
            }

            if (steamNetworkingInterface == SteamNetworkingInterface.GameServer)
            {
                _gameServerStatusChangedCallback ??= steamNetworkingInterface.CreateStatusChangedCallback(OnGameServerStatusChanged);
            }
            else
            {
                _clientStatusChangedCallback ??= steamNetworkingInterface.CreateStatusChangedCallback(OnClientStatusChanged);
                _relayNetworkStatusCallback ??= Callback<SteamRelayNetworkStatus_t>.Create(OnRelayNetworkStatusChanged);
            }

            return true;
        }

        /// <summary>
        /// Builds the per-connection Steam options from this component's settings.
        /// </summary>
        /// <returns>The options to pass when listening or connecting.</returns>
        /// <remarks>
        /// A listen socket passes its options on to every connection it accepts. Unauthenticated IP connections and symmetric connects
        /// are turned off explicitly, so a global setting elsewhere in the game cannot let an unidentified peer in.
        /// </remarks>
        internal SteamNetworkingConfigValue_t[] CreateOptions()
        {
            List<SteamNetworkingConfigValue_t> options = new()
            {
                CreateInt32Option(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_IP_AllowWithoutAuth, value: 0),
                CreateInt32Option(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_SymmetricConnect, value: 0)
            };

            if (_connectingTimeoutSeconds > 0)
                options.Add(CreateInt32Option(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_TimeoutInitial, _connectingTimeoutSeconds * 1000));

            if (_idleTimeoutSeconds > 0)
                options.Add(CreateInt32Option(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_TimeoutConnected, _idleTimeoutSeconds * 1000));

            return options.ToArray();
        }

        /// <summary>
        /// Gives a connection its reliable and unreliable lanes, so unreliable state never waits behind a reliable burst.
        /// </summary>
        /// <param name="steamNetworkingInterface">The interface the connection was opened on.</param>
        /// <param name="steamConnection">The connection to configure.</param>
        /// <returns><see langword="true"/> when both lanes exist; false when the connection's unreliable messages must share the reliable lane.</returns>
        /// <remarks>Done once, before any traffic.</remarks>
        internal bool TryConfigureLanes(SteamNetworkingInterface steamNetworkingInterface, HSteamNetConnection steamConnection)
        {
            EResult result = steamNetworkingInterface.ConfigureConnectionLanes(steamConnection, LanePriorities, LaneWeights);

            if (result is EResult.k_EResultOK)
                return true;

            NetworkManager.LogError($"Steam could not configure lanes: [{result}]. Unreliable messages will share the reliable lane.");

            return false;
        }

        /// <summary>
        /// Logs why Steam closed a link, which FishNet's state change does not carry.
        /// </summary>
        /// <param name="connectionInfo">Steam's description of the closed link.</param>
        /// <param name="subject">What the link was, for the message.</param>
        internal void LogClosed(SteamNetConnectionInfo_t connectionInfo, string subject)
        {
            NetworkManager.Log($"{subject} closed: [{(ESteamNetConnectionEnd)connectionInfo.m_eEndReason}] [{connectionInfo.m_szEndDebug}].");
        }

        /// <summary>
        /// Reads Steam's live status of one link.
        /// </summary>
        /// <param name="steamNetworkingInterface">The interface the link was opened on.</param>
        /// <param name="steamConnection">The link, or <see cref="HSteamNetConnection.Invalid"/> for none.</param>
        /// <param name="linkStatus">The status, when Steam reported one.</param>
        /// <returns><see langword="true"/> when Steam reported the link's status.</returns>
        internal static bool TryReadLinkStatus(SteamNetworkingInterface steamNetworkingInterface, HSteamNetConnection steamConnection, out SteamLinkStatus linkStatus)
        {
            linkStatus = default;

            if (steamConnection == HSteamNetConnection.Invalid || steamNetworkingInterface.IsShutDown())
                return false;

            if (steamNetworkingInterface.GetConnectionRealTimeStatus(steamConnection, out SteamNetConnectionRealTimeStatus_t realTimeStatus) is not EResult.k_EResultOK)
                return false;

            linkStatus = new(in realTimeStatus);

            return true;
        }

        /// <summary>
        /// Closes every link this transport holds before the component goes.
        /// </summary>
        private void OnDestroy() => Shutdown();

        /// <summary>
        /// Queues a status change on the user's interface for the side it concerns. Runs inside Steam's callback pump.
        /// </summary>
        /// <param name="statusChange">The change Steam reported.</param>
        private void OnClientStatusChanged(SteamNetConnectionStatusChangedCallback_t statusChange)
        {
            HSteamListenSocket listenSocket = statusChange.m_info.m_hListenSocket;

            // A server-only peer never drains the client's queues, so nothing is queued while the client is stopped.
            if (listenSocket == HSteamListenSocket.Invalid)
            {
                if (_clientSocket is { State: not LocalConnectionState.Stopped })
                    ClientStatusChanges.Enqueue(statusChange);
            }
            else if (_serverSocket is { IsListening: true } && _serverSocket.NetworkingInterface == SteamNetworkingInterface.Client && listenSocket == _serverSocket.ListenSocket)
                ServerStatusChanges.Enqueue(statusChange);
        }

        /// <summary>
        /// Queues a status change on the game server interface for the server. Runs inside Steam's game server callback pump.
        /// </summary>
        /// <param name="statusChange">The change Steam reported.</param>
        private void OnGameServerStatusChanged(SteamNetConnectionStatusChangedCallback_t statusChange)
        {
            if (_serverSocket is { IsListening: true } && _serverSocket.NetworkingInterface == SteamNetworkingInterface.GameServer && statusChange.m_info.m_hListenSocket == _serverSocket.ListenSocket)
                ServerStatusChanges.Enqueue(statusChange);
        }

        /// <summary>
        /// Queues a relay network status change on the user's interface for the client. Runs inside Steam's callback pump.
        /// </summary>
        /// <param name="relayNetworkStatus">The status Steam reported.</param>
        private void OnRelayNetworkStatusChanged(SteamRelayNetworkStatus_t relayNetworkStatus)
        {
            // Only a client waiting on the relay network reads these, and its start clears the queue first.
            if (_clientSocket is { State: not LocalConnectionState.Stopped })
                RelayNetworkStatuses.Enqueue(relayNetworkStatus);
        }

        /// <summary>
        /// Builds one integer Steam option.
        /// </summary>
        /// <param name="configValue">The option to set.</param>
        /// <param name="value">Its value.</param>
        /// <returns>The option.</returns>
        private static SteamNetworkingConfigValue_t CreateInt32Option(ESteamNetworkingConfigValue configValue, int value)
        {
            return new()
            {
                m_eValue = configValue,
                m_eDataType = ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32,
                m_val = new() { m_int32 = value }
            };
        }
    }
#else
    public partial class FishworksTransport
    {
#if FISHWORKS_STEAMWORKS
        /// <summary>
        /// The error logged when a start is asked of a transport whose Steamworks.NET is compiled out.
        /// </summary>
        private const string SteamworksUnavailableText = "Steamworks.NET is compiled out for the current build target, or by DISABLESTEAMWORKS, so Fishworks is too and cannot start. Switch to a Windows, macOS or Linux build target, or remove DISABLESTEAMWORKS.";
#else
        /// <summary>
        /// The error logged when a start is asked of a transport whose Steamworks.NET is not installed.
        /// </summary>
        private const string SteamworksUnavailableText = "Steamworks.NET is not installed, so Fishworks is compiled out and cannot start. Add com.rlabrecque.steamworks.net to the project.";
#endif

        /// <inheritdoc/>
        public override LocalConnectionState GetConnectionState(bool server) => LocalConnectionState.Stopped;

        /// <inheritdoc/>
        public override RemoteConnectionState GetConnectionState(int connectionId) => RemoteConnectionState.Stopped;

        /// <inheritdoc/>
        public override string GetConnectionAddress(int connectionId) => string.Empty;

        /// <summary>
        /// Logs why the transport cannot start without Steamworks.NET.
        /// </summary>
        /// <param name="server">Ignored.</param>
        /// <returns><see langword="false"/>.</returns>
        public override bool StartConnection(bool server)
        {
            NetworkManager.LogError(SteamworksUnavailableText);

            return false;
        }

        /// <inheritdoc/>
        public override bool StopConnection(bool server) => false;

        /// <inheritdoc/>
        public override bool StopConnection(int connectionId, bool immediately) => false;

        /// <inheritdoc/>
        public override void Shutdown()
        {
        }

        /// <inheritdoc/>
        public override void SendToServer(byte channelId, ArraySegment<byte> segment)
        {
        }

        /// <inheritdoc/>
        public override void SendToClient(byte channelId, ArraySegment<byte> segment, int connectionId)
        {
        }

        /// <inheritdoc/>
        public override void IterateIncoming(bool asServer)
        {
        }

        /// <inheritdoc/>
        public override void IterateOutgoing(bool asServer)
        {
        }

        /// <summary>
        /// Reads Steam's live status of a client's link, which there is none of without Steamworks.NET.
        /// </summary>
        /// <param name="connectionId">Ignored.</param>
        /// <param name="linkStatus">The default status.</param>
        /// <returns><see langword="false"/>.</returns>
        public bool TryGetLinkStatus(int connectionId, out SteamLinkStatus linkStatus)
        {
            linkStatus = default;

            return false;
        }

        /// <summary>
        /// Reads Steam's live status of this client's link, which there is none of without Steamworks.NET.
        /// </summary>
        /// <param name="linkStatus">The default status.</param>
        /// <returns><see langword="false"/>.</returns>
        public bool TryGetServerLinkStatus(out SteamLinkStatus linkStatus)
        {
            linkStatus = default;

            return false;
        }
    }
#endif
}
