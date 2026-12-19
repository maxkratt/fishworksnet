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
using FishNet.Connection;
using FishNet.Managing.Server;
using Steamworks;
using UnityEngine;
#endif

namespace Fishworks.NET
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
        /// Fake IP grants for this peer's server, raised by Steam's callback pump and applied by the server's incoming pass.
        /// </summary>
        internal readonly ConcurrentQueue<SteamNetworkingFakeIPResult_t> FakeIpResults = new();
        /// <summary>
        /// The server half, created when FishNet initializes this transport.
        /// </summary>
        /// <remarks>The client half reaches it to pair the host's own client in process.</remarks>
        internal SteamServerSocket ServerSocket { get; private set; }
        /// <summary>
        /// The client half, created when FishNet initializes this transport.
        /// </summary>
        /// <remarks>The server half reaches it to hand the host's own client its packets in process.</remarks>
        internal SteamClientSocket ClientSocket { get; private set; }
        /// <summary>
        /// The ServerManager whose kicks this transport listens for, or <see langword="null"/> while it listens to none.
        /// </summary>
        /// <remarks>Held so the same instance is unsubscribed from.</remarks>
        private ServerManager _kickingServerManager;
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
        /// The registration for fake IP grants on the user's interface, or <see langword="null"/> before either half first needed it.
        /// </summary>
        private Callback<SteamNetworkingFakeIPResult_t> _clientFakeIpResultCallback;
        /// <summary>
        /// The registration for fake IP grants on the game server interface, or <see langword="null"/> before a server first ran on it.
        /// </summary>
        private Callback<SteamNetworkingFakeIPResult_t> _gameServerFakeIpResultCallback;
        /// <summary>
        /// True while this transport has written simulated network conditions to Steam that it has not yet zeroed.
        /// </summary>
        /// <remarks>Steam keeps the values for the life of the process, so the transport zeroes them itself once it has set them.</remarks>
        private bool _hasAppliedSimulatedConditions;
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
        /// <summary>
        /// The bytes of an IPv6 address, which Steam's address type has to hold at full length for Steam to write into.
        /// </summary>
        private const int IPv6AddressBytes = 16;
        /// <summary>
        /// The IPv4 loopback address, 127.0.0.1.
        /// </summary>
        private const uint LoopbackIPv4 = 0x7F000001;
        /// <summary>
        /// The text that names the loopback address.
        /// </summary>
        private const string LocalhostText = "localhost";

        /// <inheritdoc/>
        public override void Initialize(NetworkManager networkManager, int transportIndex)
        {
            base.Initialize(networkManager, transportIndex);

            ServerSocket = new(this);
            ClientSocket = new(this);

            ApplySharing();
            StopListeningForKicks();

            /* FishNet tells a transport only to drop a client, so the kick reason is taken from FishNet's kick event, which it raises just
             * before the drop. Under a multiplexing transport the event names the multiplexer's ids rather than this transport's. */
            if (networkManager.TransportManager.Transport != this)
                return;

            _kickingServerManager = networkManager.ServerManager;
            _kickingServerManager.OnClientKick += OnClientKick;
        }

        /// <inheritdoc/>
        public override LocalConnectionState GetConnectionState(bool server)
        {
            // FishNet may ask before it has initialized the transport.
            if (ServerSocket is null)
                return LocalConnectionState.Stopped;

            return server ? ServerSocket.State : ClientSocket.State;
        }

        /// <inheritdoc/>
        public override RemoteConnectionState GetConnectionState(int connectionId) => ServerSocket?.GetConnectionState(connectionId) ?? RemoteConnectionState.Stopped;

        /// <summary>
        /// Gets a client's SteamID64, as Steam authenticated its link.
        /// </summary>
        /// <param name="connectionId">The client's connection id.</param>
        /// <returns>The SteamID64 as text, this peer's own for the host's client, or an empty string when the client is not connected to this server.</returns>
        public override string GetConnectionAddress(int connectionId) => ServerSocket?.GetConnectionAddress(connectionId) ?? string.Empty;

        /// <summary>
        /// Reports whether a client is the host's own, paired with this peer's server in process rather than over Steam.
        /// </summary>
        /// <param name="connectionId">The client.</param>
        /// <returns><see langword="true"/> only for the host's own client; every other client rides a Steam link.</returns>
        public override bool IsLocalTransport(int connectionId) => ServerSocket is not null && connectionId != ConnectionIdPool.UnsetId && connectionId == ServerSocket.LoopbackId;

        /// <summary>
        /// Starts the server listening, or the client connecting to <see cref="RemoteSteamId"/>.
        /// </summary>
        /// <param name="server">True for the server, false for the client.</param>
        /// <returns><see langword="true"/> when the start began; a client is still connecting when this returns.</returns>
        /// <remarks>
        /// Steam has to be initialized by the game first: <c>SteamAPI.Init</c>, or <c>GameServer.Init</c> for <see cref="GameServerEnabled"/>.
        /// A client started while this peer's server runs pairs with it in process and needs no Steam link.
        /// </remarks>
        public override bool StartConnection(bool server) => server ? ServerSocket.Start() : ClientSocket.Start();

        /// <summary>
        /// Stops the server or the client.
        /// </summary>
        /// <param name="server">True for the server, false for the client.</param>
        /// <returns><see langword="true"/> when that side was running.</returns>
        /// <remarks>
        /// Stopping the server drops every client, the host's own among them. The client hands Steam everything FishNet already sent it
        /// and closes with linger, so a reliable message sent before the stop still reaches the server.
        /// </remarks>
        public override bool StopConnection(bool server) => server ? ServerSocket.Stop() : ClientSocket.Stop();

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
        /// sending a client its last messages; the host's own client likewise reads what was sent to it first. The client reads why it was
        /// dropped from <see cref="LastDisconnectReason"/>, with FishNet's kick reason after a kick.
        /// </remarks>
        public override bool StopConnection(int connectionId, bool immediately) => ServerSocket.StopConnection(connectionId, immediately);

        /// <summary>
        /// Stops the client and the server, and drops this transport's Steam callback registrations.
        /// </summary>
        /// <remarks>Runs on its own when the component is destroyed. Makes no Steam call once Steam has shut down.</remarks>
        public override void Shutdown()
        {
            ClientSocket?.Stop();
            ServerSocket?.Stop();
            ServerSocket?.EndListenSocketRetirement();

            if (_hasAppliedSimulatedConditions)
            {
                ResetSimulatedConditions();
                _hasAppliedSimulatedConditions = false;
            }

            _clientStatusChangedCallback?.Dispose();
            _gameServerStatusChangedCallback?.Dispose();
            _relayNetworkStatusCallback?.Dispose();
            _clientFakeIpResultCallback?.Dispose();
            _gameServerFakeIpResultCallback?.Dispose();
            _clientStatusChangedCallback = null;
            _gameServerStatusChangedCallback = null;
            _relayNetworkStatusCallback = null;
            _clientFakeIpResultCallback = null;
            _gameServerFakeIpResultCallback = null;

            ServerStatusChanges.Clear();
            ClientStatusChanges.Clear();
            RelayNetworkStatuses.Clear();
            FakeIpResults.Clear();
        }

        /// <inheritdoc/>
        public override void SendToServer(byte channelId, ArraySegment<byte> segment) => ClientSocket.Send(channelId, segment);

        /// <inheritdoc/>
        public override void SendToClient(byte channelId, ArraySegment<byte> segment, int connectionId) => ServerSocket.Send(channelId, segment, connectionId);

        /// <inheritdoc/>
        public override void IterateIncoming(bool asServer)
        {
            if (asServer)
                ServerSocket.IterateIncoming();
            else
                ClientSocket.IterateIncoming();
        }

        /// <summary>
        /// Hands Steam everything FishNet sent this tick, in one call per side.
        /// </summary>
        /// <param name="asServer">True for the server's sends, false for the client's.</param>
        public override void IterateOutgoing(bool asServer)
        {
            if (asServer)
                ServerSocket.IterateOutgoing();
            else
                ClientSocket.IterateOutgoing();
        }

        /// <summary>
        /// Gets the share of packets lost on the way to this peer, from Steam's own measurement.
        /// </summary>
        /// <param name="asServer">True for the mean over every client's link, false for the client's link to its server.</param>
        /// <returns>The loss, from 0 to 1, or 0 with no link Steam has measured; the host's own client, paired in process, has none.</returns>
        /// <remarks>Steamworks.NET allocates about 80 bytes reading each link, so read it at a display's pace rather than every frame.</remarks>
        public override float GetPacketLoss(bool asServer) => asServer ? ServerSocket.GetPacketLoss() : ClientSocket.GetPacketLoss();

        /// <summary>
        /// Reads Steam's live status of a client's link, on the server.
        /// </summary>
        /// <param name="connectionId">The client's connection id, as FishNet's <c>NetworkConnection.ClientId</c>.</param>
        /// <param name="linkStatus">The status.</param>
        /// <returns><see langword="true"/> when the client rides a Steam link to this server and Steam reported it; the host's own client has none.</returns>
        /// <remarks>Steamworks.NET allocates for each read, about 80 bytes for the status and more for the link's description that <see cref="SteamLinkStatus.IsRelayed"/> comes from, so read it at a display's pace rather than every frame.</remarks>
        public bool TryGetLinkStatus(int connectionId, out SteamLinkStatus linkStatus) => ServerSocket.TryGetLinkStatus(connectionId, out linkStatus);

        /// <summary>
        /// Reads Steam's live status of this client's link to its server.
        /// </summary>
        /// <param name="linkStatus">The status.</param>
        /// <returns><see langword="true"/> when the client has a Steam link and Steam reported it; the host's own client has none.</returns>
        /// <remarks>Steamworks.NET allocates for each read, about 80 bytes for the status and more for the link's description that <see cref="SteamLinkStatus.IsRelayed"/> comes from, so read it at a display's pace rather than every frame.</remarks>
        public bool TryGetServerLinkStatus(out SteamLinkStatus linkStatus) => ClientSocket.TryGetLinkStatus(out linkStatus);

        /// <summary>
        /// Gets the SteamID64 of a client connected to this server, as Steam authenticated its link.
        /// </summary>
        /// <param name="connectionId">The client's connection id, as FishNet's <c>NetworkConnection.ClientId</c> when this is the only transport.</param>
        /// <param name="steamId">The SteamID64; this peer's own for the host's client.</param>
        /// <returns><see langword="true"/> when the client is connected to this server.</returns>
        public bool TryGetSteamId(int connectionId, out ulong steamId)
        {
            steamId = UnsetSteamId;

            return ServerSocket is not null && ServerSocket.TryGetSteamId(connectionId, out steamId);
        }

        /// <summary>
        /// Finds the client playing as a SteamID64 on this server.
        /// </summary>
        /// <param name="steamId">The SteamID64 to find; this peer's own finds the host's client.</param>
        /// <param name="connectionId">The client's connection id, as FishNet's <c>NetworkConnection.ClientId</c> when this is the only transport.</param>
        /// <returns><see langword="true"/> when a client with that SteamID64 is connected to this server.</returns>
        /// <remarks>A player linked twice at once, which Steam allows, is found by the newer link.</remarks>
        public bool TryGetConnectionId(ulong steamId, out int connectionId)
        {
            connectionId = ConnectionIdPool.UnsetId;

            return steamId != UnsetSteamId && ServerSocket is not null && ServerSocket.TryGetConnectionId(steamId, out connectionId);
        }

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
                NetworkManager.LogError($"Steam is not initialized: [{invalidOperationException.Message}]. Call SteamAPI.Init, or GameServer.Init for the game server interface, before starting Fishworks.NET.");

                return false;
            }

            if (steamNetworkingInterface == SteamNetworkingInterface.GameServer)
            {
                _gameServerStatusChangedCallback ??= steamNetworkingInterface.CreateStatusChangedCallback(OnGameServerStatusChanged);
                _gameServerFakeIpResultCallback ??= steamNetworkingInterface.CreateFakeIpResultCallback(OnGameServerFakeIpResult);
            }
            else
            {
                _clientStatusChangedCallback ??= steamNetworkingInterface.CreateStatusChangedCallback(OnClientStatusChanged);
                _clientFakeIpResultCallback ??= steamNetworkingInterface.CreateFakeIpResultCallback(OnClientFakeIpResult);
                _relayNetworkStatusCallback ??= Callback<SteamRelayNetworkStatus_t>.Create(OnRelayNetworkStatusChanged);
            }

            ApplySimulatedConditions(isStarting: true);

            return true;
        }

        /// <summary>
        /// Builds the per-connection Steam options from this component's settings.
        /// </summary>
        /// <returns>The options to pass when listening or connecting.</returns>
        /// <remarks>
        /// A listen socket passes its options on to every connection it accepts. Unauthenticated IP connections and symmetric connects
        /// are turned off explicitly, so a global setting elsewhere in the game cannot let an unidentified peer in. Steam's ICE is turned
        /// off for Steam ID links while <see cref="RelayOnlyEnabled"/> is on, and always for fake IP links, which would otherwise hand each side
        /// the other's real address. An IP address is dialled as given.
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

            if (_addressing is FishworksAddressing.FakeIp || (_relayOnlyEnabled && _addressing is FishworksAddressing.SteamId))
                options.Add(CreateInt32Option(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_P2P_Transport_ICE_Enable, Constants.k_nSteamNetworkingConfig_P2P_Transport_ICE_Enable_Disable));

            if (_sendRateMinimumBytesPerSecond is not UnsetSendSetting)
                options.Add(CreateInt32Option(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_SendRateMin, ToInt32Setting(_sendRateMinimumBytesPerSecond)));

            if (_sendRateMaximumBytesPerSecond is not UnsetSendSetting)
                options.Add(CreateInt32Option(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_SendRateMax, ToInt32Setting(_sendRateMaximumBytesPerSecond)));

            if (_sendBufferSizeBytes is not UnsetSendSetting)
                options.Add(CreateInt32Option(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_SendBufferSize, ToInt32Setting(_sendBufferSizeBytes)));

            return options.ToArray();
        }

        /// <summary>
        /// Gets the send buffer Steam gives each link opened with <see cref="CreateOptions"/>.
        /// </summary>
        /// <returns>The buffer, in bytes.</returns>
        internal int GetSendBufferBytes() => _sendBufferSizeBytes is UnsetSendSetting ? DefaultSendBufferBytes : ToInt32Setting(_sendBufferSizeBytes);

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
        /// Notes that FishNet's authentication refused a client, so the close that follows reads <see cref="DisconnectReason.Refused"/>.
        /// </summary>
        /// <param name="connectionId">The client's connection id.</param>
        internal void RecordRefusal(int connectionId) => ServerSocket?.RecordRefusal(connectionId);

        /// <summary>
        /// Logs why a link closed, which FishNet's state change does not carry.
        /// </summary>
        /// <param name="subject">The other end of the link, for the message, such as <c>Steam client [76561198012345678]</c>.</param>
        /// <param name="linkClose">Why it closed.</param>
        /// <param name="isLoopback">True when the link was the in-process pairing of the host's own client.</param>
        /// <param name="hasSteamConnection">True when the link had a Steam connection, whose end reason the message then names.</param>
        /// <remarks>Each close is logged once, by the side of this peer it happened to, whichever end chose it.</remarks>
        internal void LogClosed(string subject, LinkClose linkClose, bool isLoopback, bool hasSteamConnection)
        {
            string linkName = isLoopback ? "The in-process link" : "The link";
            string endReason = hasSteamConnection ? $", Steam end reason [{(ESteamNetConnectionEnd)linkClose.EndReason}]" : string.Empty;
            string message = $"{linkName} to {subject} closed: [{linkClose}] [{linkClose.Text}]{endReason}.";

            // A transport torn down with its NetworkManager has no FishNet log left to write to.
            if (NetworkManager != null)
                NetworkManager.Log(message);
            else
                Debug.Log(message);
        }

        /// <summary>
        /// Records why the client stopped, for <see cref="LastDisconnectReason"/>, and logs it.
        /// </summary>
        /// <param name="linkClose">Why the client stopped.</param>
        /// <param name="isLoopback">True when the client was paired in process with this peer's server.</param>
        /// <param name="hasSteamConnection">True when the client had a Steam connection to the server.</param>
        /// <remarks>Called once per stop, before FishNet hears the client has stopped.</remarks>
        internal void RecordClientDisconnect(LinkClose linkClose, bool isLoopback, bool hasSteamConnection)
        {
            LastDisconnectReason = linkClose.Reason;
            LastKickReason = linkClose.KickReason;
            LastDisconnectText = linkClose.Text;

            LogClosed("the server", linkClose, isLoopback, hasSteamConnection);
        }

        /// <summary>
        /// Clears why the client last stopped, while its new stop waits to learn why.
        /// </summary>
        internal void ClearClientDisconnect()
        {
            LastDisconnectReason = DisconnectReason.None;
            LastKickReason = KickReason.Unset;
            LastDisconnectText = string.Empty;
        }

        /// <summary>
        /// Gets the idle timeout to give a link, from <see cref="SetTimeout"/>, or Steam's own when that is zero.
        /// </summary>
        /// <param name="steamNetworkingInterface">The interface the link was opened on.</param>
        /// <param name="milliseconds">The timeout, in milliseconds.</param>
        /// <returns><see langword="true"/> when a timeout is known.</returns>
        /// <remarks>Steam's own value is read back rather than assumed, because the game may have changed it process wide.</remarks>
        internal bool TryGetIdleTimeoutMilliseconds(SteamNetworkingInterface steamNetworkingInterface, out int milliseconds)
        {
            if (_idleTimeoutSeconds > 0)
            {
                milliseconds = _idleTimeoutSeconds * 1000;

                return true;
            }

            return steamNetworkingInterface.TryGetGlobalConfigValue(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_TimeoutConnected, out milliseconds);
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

            // A link's description fails only for a handle Steam has just dropped, which then reads as not relayed.
            bool isRelayed = steamNetworkingInterface.GetConnectionInfo(steamConnection, out SteamNetConnectionInfo_t connectionInfo) && (connectionInfo.m_nFlags & Constants.k_nSteamNetworkConnectionInfoFlags_Relayed) != 0;

            linkStatus = new(in realTimeStatus, isRelayed);

            return true;
        }

        /// <summary>
        /// Reads an IP address, with or without a port, into Steam's form.
        /// </summary>
        /// <param name="text">The address, such as <c>203.0.113.7</c>, <c>203.0.113.7:27015</c> or <c>[::1]:27015</c>. <c>localhost</c> is the IPv4 loopback, and empty or <see langword="null"/> is every interface.</param>
        /// <param name="defaultPort">The port used when <paramref name="text"/> names none.</param>
        /// <param name="ipAddress">The address read.</param>
        /// <returns><see langword="true"/> when <paramref name="text"/> was an address. Host names are not looked up.</returns>
        internal static bool TryParseIpAddress(string text, ushort defaultPort, out SteamNetworkingIPAddr ipAddress)
        {
            // The embedded array has to exist at its full length for Steam to write the address into it.
            ipAddress = new() { m_ipv6 = new byte[IPv6AddressBytes] };

            if (string.Equals(text, LocalhostText, StringComparison.OrdinalIgnoreCase))
                ipAddress.SetIPv4(LoopbackIPv4, defaultPort);
            else if (!string.IsNullOrEmpty(text) && !ipAddress.ParseString(text))
                return false;

            if (ipAddress.m_port == 0)
                ipAddress.m_port = defaultPort;

            return true;
        }

        /// <summary>
        /// Gets this peer's own SteamID64, from the user's interface or else the game server's.
        /// </summary>
        /// <returns>The SteamID64, or <see cref="UnsetSteamId"/> while neither interface is up.</returns>
        internal static ulong GetOwnSteamId()
        {
            if (!SteamNetworkingInterface.Client.IsShutDown())
                return SteamUser.GetSteamID().m_SteamID;

            return SteamNetworkingInterface.GameServer.IsShutDown() ? UnsetSteamId : SteamGameServer.GetSteamID().m_SteamID;
        }

        /// <summary>
        /// Closes every link this transport holds before the component goes, and stops listening for FishNet's kicks.
        /// </summary>
        private void OnDestroy()
        {
            SharedSteamIds.SetNetworkManager(null);
            Shutdown();
            StopListeningForKicks();
        }

        /// <inheritdoc/>
        partial void ApplyIdleTimeout()
        {
            ServerSocket?.ApplyIdleTimeout();
            ClientSocket?.ApplyIdleTimeout();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Steam's fake packet values are global to an interface, never per connection, so they are written to both interfaces. The
        /// transport touches them only once the conditions have been turned on, and zeroes them again when they are turned off.
        /// </remarks>
        partial void ApplySimulatedConditions() => ApplySimulatedConditions(isStarting: false);

        /// <summary>
        /// Writes the simulated conditions to Steam when they are on, or zeroes them when they were on and no longer are.
        /// </summary>
        /// <param name="isStarting">True when the server or the client is about to start.</param>
        /// <remarks>
        /// The conditions are written only for a start or while the server or the client runs, so a setting changed on a stopped
        /// transport waits for the next start and never outlives <see cref="Shutdown"/>.
        /// </remarks>
        private void ApplySimulatedConditions(bool isStarting)
        {
            if (!_simulatedConditionsEnabled)
            {
                if (!_hasAppliedSimulatedConditions)
                    return;

                ResetSimulatedConditions();
                _hasAppliedSimulatedConditions = false;

                return;
            }

            bool isRunning = ServerSocket is { State: not LocalConnectionState.Stopped } || ClientSocket is { State: not LocalConnectionState.Stopped };

            if (!isStarting && !isRunning)
                return;

            if (!WriteSimulatedConditions(_simulatedLatencyMilliseconds, _simulatedJitterMilliseconds, _simulatedPacketLossChance, _simulatedOutOfOrderChance, _simulatedDuplicateChance))
                return;

            bool isTurningOn = !_hasAppliedSimulatedConditions;
            _hasAppliedSimulatedConditions = true;

            if (!isTurningOn)
                return;

            const string Message = "Simulated network conditions are on and apply to every Steam link in the process, including links other code owns.";

            // The setting can change before FishNet has initialized the transport, or after its NetworkManager is gone.
            if (NetworkManager != null)
                NetworkManager.LogWarning(Message);
            else
                Debug.LogWarning(Message);
        }

        /// <summary>
        /// Unsubscribes from the ServerManager this transport took kick reasons from, if any.
        /// </summary>
        private void StopListeningForKicks()
        {
            if (_kickingServerManager is null)
                return;

            _kickingServerManager.OnClientKick -= OnClientKick;
            _kickingServerManager = null;
        }

        /// <summary>
        /// Notes the reason FishNet is about to kick a client for, so the close that follows carries it.
        /// </summary>
        /// <param name="connection">The client, or <see langword="null"/> when FishNet kicked it by id.</param>
        /// <param name="clientId">The client's connection id.</param>
        /// <param name="kickReason">Why FishNet kicked it.</param>
        private void OnClientKick(NetworkConnection connection, int clientId, KickReason kickReason) => ServerSocket?.RecordKick(clientId, kickReason);

        /// <summary>
        /// Queues a status change on the user's interface for the side it concerns, or queues a client joining a server that has just
        /// stopped to be refused. Runs inside Steam's callback pump.
        /// </summary>
        /// <param name="statusChange">The change Steam reported.</param>
        private void OnClientStatusChanged(SteamNetConnectionStatusChangedCallback_t statusChange)
        {
            HSteamListenSocket listenSocket = statusChange.m_info.m_hListenSocket;

            // A server-only peer never drains the client's queues, so nothing is queued while the client is stopped.
            if (listenSocket == HSteamListenSocket.Invalid)
            {
                if (ClientSocket is { State: not LocalConnectionState.Stopped })
                    ClientStatusChanges.Enqueue(statusChange);
            }
            else if (ServerSocket is { IsListening: true } && ServerSocket.NetworkingInterface == SteamNetworkingInterface.Client && listenSocket == ServerSocket.ListenSocket)
            {
                ServerStatusChanges.Enqueue(statusChange);
            }
            else if (ServerSocket != null && ServerSocket.NetworkingInterface == SteamNetworkingInterface.Client && listenSocket != HSteamListenSocket.Invalid && listenSocket == ServerSocket.RetiringListenSocket)
            {
                ServerSocket.QueueLateClient(statusChange);
            }
        }

        /// <summary>
        /// Queues a status change on the game server interface for the server, or queues a client joining a server that has just
        /// stopped to be refused. Runs inside Steam's game server callback pump.
        /// </summary>
        /// <param name="statusChange">The change Steam reported.</param>
        private void OnGameServerStatusChanged(SteamNetConnectionStatusChangedCallback_t statusChange)
        {
            if (ServerSocket == null || ServerSocket.NetworkingInterface != SteamNetworkingInterface.GameServer)
                return;

            HSteamListenSocket listenSocket = statusChange.m_info.m_hListenSocket;

            if (ServerSocket.IsListening && listenSocket == ServerSocket.ListenSocket)
                ServerStatusChanges.Enqueue(statusChange);
            else if (listenSocket != HSteamListenSocket.Invalid && listenSocket == ServerSocket.RetiringListenSocket)
                ServerSocket.QueueLateClient(statusChange);
        }

        /// <summary>
        /// Queues a relay network status change on the user's interface for the client. Runs inside Steam's callback pump.
        /// </summary>
        /// <param name="relayNetworkStatus">The status Steam reported.</param>
        private void OnRelayNetworkStatusChanged(SteamRelayNetworkStatus_t relayNetworkStatus)
        {
            // Only a client waiting on the relay network reads these, and its start clears the queue first; the host's own client never dials.
            if (ClientSocket is { State: not LocalConnectionState.Stopped, IsLoopback: false })
                RelayNetworkStatuses.Enqueue(relayNetworkStatus);
        }

        /// <summary>
        /// Queues a fake IP grant on the user's interface for the server. Runs inside Steam's callback pump.
        /// </summary>
        /// <param name="fakeIpResult">Steam's answer.</param>
        private void OnClientFakeIpResult(SteamNetworkingFakeIPResult_t fakeIpResult)
        {
            if (ServerSocket is { State: not LocalConnectionState.Stopped } && ServerSocket.NetworkingInterface == SteamNetworkingInterface.Client)
                FakeIpResults.Enqueue(fakeIpResult);
        }

        /// <summary>
        /// Queues a fake IP grant on the game server interface for the server. Runs inside Steam's game server callback pump.
        /// </summary>
        /// <param name="fakeIpResult">Steam's answer.</param>
        private void OnGameServerFakeIpResult(SteamNetworkingFakeIPResult_t fakeIpResult)
        {
            if (ServerSocket is { State: not LocalConnectionState.Stopped } && ServerSocket.NetworkingInterface == SteamNetworkingInterface.GameServer)
                FakeIpResults.Enqueue(fakeIpResult);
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

        /// <summary>
        /// Writes the simulated network conditions to every Steam interface that is up.
        /// </summary>
        /// <param name="latencyMilliseconds">The delay added to every outgoing packet, in milliseconds.</param>
        /// <param name="jitterMilliseconds">The most extra delay added to an outgoing packet, in milliseconds.</param>
        /// <param name="packetLossChance">The chance an outgoing packet is lost, from 0 to 1.</param>
        /// <param name="outOfOrderChance">The chance an outgoing packet is sent out of order, from 0 to 1.</param>
        /// <param name="duplicateChance">The chance an outgoing packet is sent twice, from 0 to 1.</param>
        /// <returns>True when at least one Steam interface was up to take them.</returns>
        private static bool WriteSimulatedConditions(uint latencyMilliseconds, uint jitterMilliseconds, float packetLossChance, float outOfOrderChance, float duplicateChance)
        {
            SteamNetworkingInterface[] steamNetworkingInterfaces = { SteamNetworkingInterface.Client, SteamNetworkingInterface.GameServer };
            bool isWritten = false;

            foreach (SteamNetworkingInterface steamNetworkingInterface in steamNetworkingInterfaces)
            {
                if (steamNetworkingInterface.IsShutDown())
                    continue;

                isWritten = true;
                steamNetworkingInterface.SetGlobalInt32(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_FakePacketLag_Send, ToInt32Setting(latencyMilliseconds));
                steamNetworkingInterface.SetGlobalFloat(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_FakePacketJitter_Send_Avg, jitterMilliseconds / 2f);
                steamNetworkingInterface.SetGlobalFloat(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_FakePacketJitter_Send_Max, jitterMilliseconds);
                steamNetworkingInterface.SetGlobalFloat(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_FakePacketJitter_Send_Pct, jitterMilliseconds > 0 ? 100f : 0f);
                steamNetworkingInterface.SetGlobalFloat(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_FakePacketLoss_Send, packetLossChance * 100f);
                steamNetworkingInterface.SetGlobalFloat(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_FakePacketReorder_Send, outOfOrderChance * 100f);
                steamNetworkingInterface.SetGlobalInt32(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_FakePacketReorder_Time, SimulatedReorderDelayMilliseconds);
                steamNetworkingInterface.SetGlobalFloat(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_FakePacketDup_Send, duplicateChance * 100f);
            }

            return isWritten;
        }

        /// <summary>
        /// Returns the simulated network conditions to Steam's own defaults on every Steam interface that is up.
        /// </summary>
        /// <remarks>Steam's defaults are not all zero: its jitter ceiling, jitter share and reorder delay have values of their own.</remarks>
        private static void ResetSimulatedConditions()
        {
            SteamNetworkingInterface[] steamNetworkingInterfaces = { SteamNetworkingInterface.Client, SteamNetworkingInterface.GameServer };

            foreach (SteamNetworkingInterface steamNetworkingInterface in steamNetworkingInterfaces)
            {
                if (steamNetworkingInterface.IsShutDown())
                    continue;

                steamNetworkingInterface.ResetGlobal(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_FakePacketLag_Send, ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32);
                steamNetworkingInterface.ResetGlobal(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_FakePacketJitter_Send_Avg, ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Float);
                steamNetworkingInterface.ResetGlobal(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_FakePacketJitter_Send_Max, ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Float);
                steamNetworkingInterface.ResetGlobal(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_FakePacketJitter_Send_Pct, ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Float);
                steamNetworkingInterface.ResetGlobal(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_FakePacketLoss_Send, ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Float);
                steamNetworkingInterface.ResetGlobal(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_FakePacketReorder_Send, ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Float);
                steamNetworkingInterface.ResetGlobal(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_FakePacketReorder_Time, ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32);
                steamNetworkingInterface.ResetGlobal(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_FakePacketDup_Send, ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Float);
            }
        }

        /// <summary>
        /// Converts a send setting to the integer Steam takes, holding a value past its range at the largest it can carry.
        /// </summary>
        /// <param name="value">The setting.</param>
        /// <returns>The setting, at most <see cref="int.MaxValue"/>.</returns>
        private static int ToInt32Setting(uint value) => (int)Math.Min(value, int.MaxValue);
    }
#else
    public partial class FishworksTransport
    {
#if FISHWORKS_STEAMWORKS
        /// <summary>
        /// The error logged when a start is asked of a transport whose Steamworks.NET is compiled out.
        /// </summary>
        private const string SteamworksUnavailableText = "Steamworks.NET is compiled out for the current build target, or by DISABLESTEAMWORKS, so Fishworks.NET is too and cannot start. Switch to a Windows, macOS or Linux build target, or remove DISABLESTEAMWORKS.";
#else
        /// <summary>
        /// The error logged when a start is asked of a transport whose Steamworks.NET is not installed.
        /// </summary>
        private const string SteamworksUnavailableText = "Steamworks.NET is not installed, so Fishworks.NET is compiled out and cannot start. Add com.rlabrecque.steamworks.net to the project.";
#endif

        /// <inheritdoc/>
        public override LocalConnectionState GetConnectionState(bool server) => LocalConnectionState.Stopped;

        /// <inheritdoc/>
        public override RemoteConnectionState GetConnectionState(int connectionId) => RemoteConnectionState.Stopped;

        /// <inheritdoc/>
        public override string GetConnectionAddress(int connectionId) => string.Empty;

        /// <inheritdoc/>
        public override bool IsLocalTransport(int connectionId) => false;

        /// <summary>
        /// Gets a client's SteamID64, which there is none of without Steamworks.NET.
        /// </summary>
        /// <param name="connectionId">Ignored.</param>
        /// <param name="steamId">The unset SteamID.</param>
        /// <returns><see langword="false"/>.</returns>
        public bool TryGetSteamId(int connectionId, out ulong steamId)
        {
            steamId = UnsetSteamId;

            return false;
        }

        /// <summary>
        /// Finds the client playing as a SteamID64, which there is none of without Steamworks.NET.
        /// </summary>
        /// <param name="steamId">Ignored.</param>
        /// <param name="connectionId">The unset connection id.</param>
        /// <returns><see langword="false"/>.</returns>
        public bool TryGetConnectionId(ulong steamId, out int connectionId)
        {
            connectionId = ConnectionIdPool.UnsetId;

            return false;
        }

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
        /// Stops sharing SteamIDs when the component goes.
        /// </summary>
        private void OnDestroy() => SharedSteamIds.SetNetworkManager(null);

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
