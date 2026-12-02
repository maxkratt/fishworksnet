using System;
using FishNet.Managing;
using FishNet.Transporting;
using UnityEngine;

namespace Fishworks
{
    /// <summary>
    /// A FishNet transport over Steam Networking Sockets, through Steamworks.NET: a server listens by its SteamID over Valve's relay
    /// network, and clients connect to that SteamID.
    /// </summary>
    /// <remarks>
    /// Put it on the NetworkManager's GameObject. The game initializes Steam, pumps its callbacks and shuts it down; the transport never
    /// does, and makes no Steam call once Steam is down. Where Steamworks.NET is missing or compiled out for the build target, the
    /// component still loads, so scenes keep it, and starting logs why it cannot run.
    /// </remarks>
    [DisallowMultipleComponent]
    [AddComponentMenu("FishNet/Transport/Fishworks")]
    public partial class FishworksTransport : Transport
    {
        /// <inheritdoc/>
        public override event Action<ClientConnectionStateArgs> OnClientConnectionState;
        /// <inheritdoc/>
        public override event Action<ServerConnectionStateArgs> OnServerConnectionState;
        /// <inheritdoc/>
        public override event Action<RemoteConnectionStateArgs> OnRemoteConnectionState;
        /// <inheritdoc/>
        public override event Action<ClientReceivedDataArgs> OnClientReceivedData;
        /// <inheritdoc/>
        public override event Action<ServerReceivedDataArgs> OnServerReceivedData;
        /// <summary>
        /// The SteamID64 of the server a client connects to, or <see cref="UnsetSteamId"/> while none is set.
        /// </summary>
        /// <remarks>Applied at the next client start. <see cref="SetClientAddress"/> sets it from text.</remarks>
        public ulong RemoteSteamId
        {
            get => _remoteSteamId;
            set => _remoteSteamId = value;
        }
        /// <summary>
        /// True to run the server on Steam's game server interface, initialized by <c>GameServer.Init</c>, rather than the logged-in
        /// user's, initialized by <c>SteamAPI.Init</c>.
        /// </summary>
        /// <remarks>Applied at the next server start. A dedicated server turns it on; a listen server may run on either. The client always runs on the user's interface.</remarks>
        public bool GameServerEnabled
        {
            get => _gameServerEnabled;
            set => _gameServerEnabled = value;
        }
        /// <summary>
        /// How long a link may spend connecting before Steam gives up, in seconds, or zero to keep Steam's own value of 10.
        /// </summary>
        /// <remarks>Applied to links opened after it is set.</remarks>
        public int ConnectingTimeoutSeconds
        {
            get => _connectingTimeoutSeconds;
            set => _connectingTimeoutSeconds = Math.Max(0, value);
        }
        /// <summary>
        /// The largest unreliable packet FishNet hands this transport, in bytes.
        /// </summary>
        /// <remarks>
        /// It fits one Steam packet, Valve's 1232-byte payload less its framing. Steam splits a longer unreliable message into fragments,
        /// and losing any one of them loses the whole message.
        /// </remarks>
        public const int UnreliableMaximumTransmissionUnit = 1200;
        /// <summary>
        /// The largest reliable packet FishNet hands this transport, in bytes; FishNet splits a larger one itself.
        /// </summary>
        /// <remarks>
        /// FishNet sizes every connection's send bundles from it, so a large value costs memory per client. Steam fragments reliable
        /// messages itself, so a larger one would only save FishNet's split header.
        /// </remarks>
        public const int ReliableMaximumTransmissionUnit = 16 * 1024;
        /// <summary>
        /// The SteamID64 that means no SteamID.
        /// </summary>
        public const ulong UnsetSteamId = 0;
        /// <summary>
        /// The virtual port used unless another is set.
        /// </summary>
        public const ushort DefaultPort = 27015;
        /// <summary>
        /// The SteamID64 of the server a client connects to.
        /// </summary>
        [SerializeField]
        [Tooltip("The SteamID64 of the server a client connects to, such as 76561198012345678.")]
        private ulong _remoteSteamId = UnsetSteamId;
        /// <summary>
        /// The Steam virtual port the server listens on and the client connects to.
        /// </summary>
        [SerializeField]
        [Tooltip("The Steam virtual port the server listens on and clients connect to. Server and clients must agree.")]
        private ushort _port = DefaultPort;
        /// <summary>
        /// The most clients the server holds at once, counting those still connecting.
        /// </summary>
        [SerializeField]
        [Tooltip("The most clients the server accepts at once. A full server refuses a client before FishNet hears of it.")]
        private int _maximumClients = 250;
        /// <summary>
        /// How long a link may spend connecting before Steam gives up, in seconds, or zero for Steam's own value.
        /// </summary>
        [SerializeField]
        [Tooltip("How long a link may spend connecting before Steam gives up, in seconds. Zero keeps Steam's value.")]
        private int _connectingTimeoutSeconds = 10;
        /// <summary>
        /// How long a link may go without hearing from the other side before it drops, in seconds, or zero for Steam's own value.
        /// </summary>
        [SerializeField]
        [Tooltip("How long a peer waits without hearing from the other side before the link drops, in seconds. Steam keeps links alive on its own thread, so a game hitch does not trip it. Zero keeps Steam's value.")]
        private int _idleTimeoutSeconds = 15;
        /// <summary>
        /// True to run the server on Steam's game server interface rather than the logged-in user's.
        /// </summary>
        [SerializeField]
        [Tooltip("Run the server on Steam's game server interface, which needs GameServer.Init, rather than the logged-in user's. The client always uses the user's.")]
        private bool _gameServerEnabled;

        /// <inheritdoc/>
        public override void HandleClientConnectionState(ClientConnectionStateArgs connectionStateArgs) => OnClientConnectionState?.Invoke(connectionStateArgs);

        /// <inheritdoc/>
        public override void HandleServerConnectionState(ServerConnectionStateArgs connectionStateArgs) => OnServerConnectionState?.Invoke(connectionStateArgs);

        /// <inheritdoc/>
        public override void HandleRemoteConnectionState(RemoteConnectionStateArgs connectionStateArgs) => OnRemoteConnectionState?.Invoke(connectionStateArgs);

        /// <inheritdoc/>
        public override void HandleClientReceivedDataArgs(ClientReceivedDataArgs receivedDataArgs) => OnClientReceivedData?.Invoke(receivedDataArgs);

        /// <inheritdoc/>
        public override void HandleServerReceivedDataArgs(ServerReceivedDataArgs receivedDataArgs) => OnServerReceivedData?.Invoke(receivedDataArgs);

        /// <summary>
        /// Gets the largest packet FishNet may hand this transport on a channel.
        /// </summary>
        /// <param name="channel">The channel.</param>
        /// <returns><see cref="UnreliableMaximumTransmissionUnit"/> or <see cref="ReliableMaximumTransmissionUnit"/>, in bytes.</returns>
        public override int GetMTU(byte channel) => channel == (byte)Channel.Unreliable ? UnreliableMaximumTransmissionUnit : ReliableMaximumTransmissionUnit;

        /// <summary>
        /// Gets how long a link may go without hearing from the other side before it drops.
        /// </summary>
        /// <param name="asServer">Ignored: server and client share one value.</param>
        /// <returns>The timeout, in seconds, or zero while Steam's own value of 10 applies.</returns>
        public override float GetTimeout(bool asServer) => _idleTimeoutSeconds;

        /// <summary>
        /// Sets how long a link may go without hearing from the other side before it drops, for server and client alike.
        /// </summary>
        /// <param name="value">The timeout, in seconds, rounded up to a whole second; zero keeps Steam's own value.</param>
        /// <param name="asServer">Ignored: server and client share one value.</param>
        /// <remarks>Steam keeps links alive on its own thread, so a game hitch does not trip it. Applied to links opened after the call.</remarks>
        public override void SetTimeout(float value, bool asServer) => _idleTimeoutSeconds = Math.Max(0, (int)Math.Ceiling(value));

        /// <inheritdoc/>
        public override int GetMaximumClients() => _maximumClients;

        /// <summary>
        /// Sets the most clients the server holds at once, counting those still connecting; a full server refuses a client before FishNet hears of it.
        /// </summary>
        /// <param name="value">The limit, at least 1.</param>
        /// <remarks>Applied to clients arriving after the call; clients already admitted stay.</remarks>
        public override void SetMaximumClients(int value) => _maximumClients = Math.Max(1, value);

        /// <summary>
        /// Sets the server a client connects to.
        /// </summary>
        /// <param name="address">The server's SteamID64, such as <c>76561198012345678</c>; empty clears it.</param>
        /// <remarks>Text that is not a SteamID64 is logged and leaves <see cref="RemoteSteamId"/> unchanged. Applied at the next client start.</remarks>
        public override void SetClientAddress(string address)
        {
            if (string.IsNullOrWhiteSpace(address))
                _remoteSteamId = UnsetSteamId;
            else if (ulong.TryParse(address.Trim(), out ulong steamId))
                _remoteSteamId = steamId;
            else
                LogUnattached($"[{address}] is not a SteamID64, such as 76561198012345678.", isError: true);
        }

        /// <summary>
        /// Gets the server a client connects to.
        /// </summary>
        /// <returns>The server's SteamID64 as text, <c>0</c> while none is set.</returns>
        public override string GetClientAddress() => _remoteSteamId.ToString();

        /// <summary>
        /// Takes no bind address: a Steam ID server listens by its identity, not on a local address.
        /// </summary>
        /// <param name="address">The address, which is logged and not used unless it is empty.</param>
        /// <param name="addressType">Ignored.</param>
        public override void SetServerBindAddress(string address, IPAddressType addressType)
        {
            if (!string.IsNullOrEmpty(address))
                LogUnattached($"The bind address [{address}] is not used: a Steam ID server listens by its identity, not on a local address.", isError: false);
        }

        /// <summary>
        /// Gets the server's bind address, which a Steam ID server does not have.
        /// </summary>
        /// <param name="addressType">Ignored.</param>
        /// <returns>An empty string.</returns>
        public override string GetServerBindAddress(IPAddressType addressType) => string.Empty;

        /// <summary>
        /// Sets the Steam virtual port the server listens on and the client connects to; both sides have to agree on it.
        /// </summary>
        /// <param name="port">The virtual port.</param>
        /// <remarks>Applied at the next start of either side.</remarks>
        public override void SetPort(ushort port) => _port = port;

        /// <inheritdoc/>
        public override ushort GetPort() => _port;

        /// <summary>
        /// Reports whether a client is carried in process rather than over a network.
        /// </summary>
        /// <param name="connectionId">The client.</param>
        /// <returns><see langword="false"/>: every client rides a Steam link, so FishNet keeps its checks on for all of them.</returns>
        public override bool IsLocalTransport(int connectionId) => false;

        /// <summary>
        /// Logs a message, to FishNet's log once a NetworkManager initialized this transport and to Unity's console before then.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="isError">True for an error, false for a warning.</param>
        private void LogUnattached(string message, bool isError)
        {
            if (NetworkManager != null)
            {
                if (isError)
                    NetworkManager.LogError(message);
                else
                    NetworkManager.LogWarning(message);
            }
            else if (isError)
            {
                Debug.LogError(message);
            }
            else
            {
                Debug.LogWarning(message);
            }
        }
    }
}
