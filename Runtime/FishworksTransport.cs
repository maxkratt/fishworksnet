using System;
using FishNet.Managing;
using FishNet.Managing.Server;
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
        /// Decides whether the server accepts a client asking to connect.
        /// </summary>
        /// <param name="steamId">The client's SteamID64, as Steam authenticated its link.</param>
        /// <returns><see langword="true"/> to accept the client; <see langword="false"/> refuses it before FishNet hears of it.</returns>
        public delegate bool ConnectingClientFilterHandler(ulong steamId);
        /// <summary>
        /// Asked on the server, before FishNet hears of a client, whether to accept it: a ban list, a friends-only server or an allow list.
        /// </summary>
        /// <remarks>
        /// <see langword="null"/> accepts every client the server has room for; a full server refuses before the filter is asked. The host's
        /// own client is never asked. A filter that throws refuses the client. A refused client's
        /// <see cref="LastDisconnectReason"/> reads <see cref="DisconnectReason.Refused"/>.
        /// </remarks>
        public ConnectingClientFilterHandler ConnectingClientFilter;
        /// <summary>
        /// The SteamID64 of the server a client connects to, or <see cref="UnsetSteamId"/> while none is set.
        /// </summary>
        /// <remarks>
        /// Applied at the next client start. <see cref="SetClientAddress"/> sets it from text. A client started while this peer's server
        /// runs joins that server in process, whatever this names, and so does one started with this unset or set to this peer's own
        /// SteamID while the server runs.
        /// </remarks>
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
        /// <remarks>
        /// Applied to links opened after it is set. A client that has to wait for Steam's network config before it can dial gives up
        /// after the same time, with <see cref="DisconnectReason.ConnectingTimedOut"/>.
        /// </remarks>
        public int ConnectingTimeoutSeconds
        {
            get => _connectingTimeoutSeconds;
            set => _connectingTimeoutSeconds = Math.Max(0, value);
        }
        /// <summary>
        /// Why the client last stopped, as this side decided or as the server sent it, or <see cref="DisconnectReason.None"/> before it first stopped.
        /// </summary>
        /// <remarks>
        /// <para>Set before FishNet hears the client has stopped, so a handler of that state change can read it.</para>
        /// <para>
        /// A stopping server sends FishNet's disconnect message ahead of its close, and FishNet stops the client on that message before
        /// Steam has the close. So a stop made while a message from the server is handed over waits up to 500 milliseconds for the
        /// server's close: FishNet hears Stopping at once, while this reads <see cref="DisconnectReason.None"/>, and hears Stopped once
        /// the reason is known. A close that has not arrived by then, or a client that stops itself from a message handler, reads
        /// <see cref="DisconnectReason.ClientStopped"/>; such a client's close reaches the server up to that long later.
        /// </para>
        /// </remarks>
        public DisconnectReason LastDisconnectReason { get; private set; }
        /// <summary>
        /// FishNet's kick reason when <see cref="LastDisconnectReason"/> is <see cref="DisconnectReason.Kicked"/>, otherwise <see cref="KickReason.Unset"/>.
        /// </summary>
        /// <remarks>
        /// The server sends it with the close, which FishNet's own kick does not. It travels when Fishworks is the server's only transport;
        /// under a multiplexing transport a kick reads as <see cref="DisconnectReason.Disconnected"/>.
        /// </remarks>
        public KickReason LastKickReason { get; private set; }
        /// <summary>
        /// The text that came with <see cref="LastDisconnectReason"/>: the one the closing side sent, or Steam's own for a link Steam ended.
        /// </summary>
        public string LastDisconnectText { get; private set; } = string.Empty;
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
        /// <remarks>
        /// Steam keeps links alive on its own thread, so a game hitch does not trip it. Applied at once to every open link, the server's
        /// and the client's, and to every link opened after.
        /// </remarks>
        public override void SetTimeout(float value, bool asServer)
        {
            _idleTimeoutSeconds = Math.Max(0, (int)Math.Ceiling(value));

            ApplyIdleTimeout();
        }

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
        /// Hands the idle timeout to every open link, once it has changed.
        /// </summary>
        /// <remarks>Without Steamworks.NET there are no links, so the call compiles away.</remarks>
        partial void ApplyIdleTimeout();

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
