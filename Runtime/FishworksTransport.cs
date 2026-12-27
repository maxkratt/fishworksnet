using System;
using FishNet.Managing;
using FishNet.Managing.Server;
using FishNet.Transporting;
using UnityEngine;

namespace Fishworks.NET
{
    /// <summary>
    /// A FishNet transport over Steam Networking Sockets, through Steamworks.NET: by default a server listens by its SteamID over
    /// Valve's relay network, and clients connect to that SteamID. <see cref="Addressing"/> switches it to an IP address or a Steam fake IP.
    /// </summary>
    /// <remarks>
    /// Put it on the NetworkManager's GameObject. The game initializes Steam, pumps its callbacks and shuts it down; the transport never
    /// does, and makes no Steam call once Steam is down. Where Steamworks.NET is missing or compiled out for the build target, the
    /// component still loads, so scenes keep it, and starting logs why it cannot run.
    /// </remarks>
    [DisallowMultipleComponent]
    [AddComponentMenu("FishNet/Transport/Fishworks.NET")]
    [HelpURL("https://github.com/maxkratt/fishworksnet#settings")]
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
        /// Raised on the server with <see cref="FakeAddress"/> when Steam grants it, which can be seconds after the server starts, and with
        /// an empty string when the server stops.
        /// </summary>
        /// <remarks>Advertise the address from here, such as in a lobby or a server browser.</remarks>
        public event FakeAddressChangedHandler FakeAddressChanged;
        /// <summary>
        /// Handler for the <see cref="FakeAddressChanged"/> event.
        /// </summary>
        /// <param name="fakeAddress">The fake address, such as <c>169.254.12.34:27015</c>, or an empty string once it is gone.</param>
        public delegate void FakeAddressChangedHandler(string fakeAddress);
        /// <summary>
        /// Decides whether the server accepts a client asking to connect.
        /// </summary>
        /// <param name="steamId">The client's SteamID64, as Steam authenticated its link.</param>
        /// <returns><see langword="true"/> to accept the client; <see langword="false"/> refuses it before FishNet is told about it.</returns>
        public delegate bool ConnectingClientFilterHandler(ulong steamId);
        /// <summary>
        /// Asked on the server, before FishNet is told about a client, whether to accept it: a ban list, a friends-only server or an allow list.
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
        /// How a client reaches the server and how the server listens.
        /// </summary>
        /// <remarks>Applied at the next start of either side. Server and clients must agree.</remarks>
        public FishworksAddressing Addressing
        {
            get => _addressing;
            set => _addressing = value;
        }
        /// <summary>
        /// The server a client connects to when <see cref="Addressing"/> is <see cref="FishworksAddressing.IpAddress"/> or
        /// <see cref="FishworksAddressing.FakeIp"/>: <c>ip</c>, <c>ip:port</c>, <c>[ipv6]:port</c> or <c>localhost</c>.
        /// </summary>
        /// <remarks>
        /// Host names are not looked up. A port the text does not name is <see cref="GetPort"/>. Empty, or any value while this peer's
        /// server runs, joins this peer's own server. Applied at the next client start. <see cref="SetClientAddress"/> sets it from text.
        /// </remarks>
        public string RemoteAddress
        {
            get => _remoteAddress;
            set => _remoteAddress = value?.Trim() ?? string.Empty;
        }
        /// <summary>
        /// The local address an <see cref="FishworksAddressing.IpAddress"/> server listens on: <c>ip</c>, <c>[ipv6]</c> or <c>localhost</c>.
        /// </summary>
        /// <remarks>Empty listens on every interface. Applied at the next server start.</remarks>
        public string BindAddress
        {
            get => _bindAddress;
            set => _bindAddress = value?.Trim() ?? string.Empty;
        }
        /// <summary>
        /// True to carry <see cref="FishworksAddressing.SteamId"/> links over Valve's relay only, so no peer learns another's IP address.
        /// </summary>
        /// <remarks>
        /// Turns Steam's ICE off on the listen socket and on the client's link, so Steam shares no address and never tries a direct route.
        /// Off leaves the choice to Steam, which follows each player's own Steam setting and can then connect two players directly for
        /// a lower ping. A fake IP link always rides the relay, and an IP Address link never does. Applied to links opened after it is set; read
        /// <see cref="SteamLinkStatus.IsRelayed"/> to see what a link did.
        /// </remarks>
        public bool RelayOnlyEnabled
        {
            get => _relayOnlyEnabled;
            set => _relayOnlyEnabled = value;
        }
        /// <summary>
        /// The fake address Steam granted this <see cref="FishworksAddressing.FakeIp"/> server, such as <c>169.254.12.34:27015</c>, which
        /// clients set as their <see cref="RemoteAddress"/>.
        /// </summary>
        /// <remarks>Empty until Steam grants one, and again once the server stops. See <see cref="FakeAddressChanged"/>.</remarks>
        public string FakeAddress { get; private set; } = string.Empty;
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
        /// The send rate Steam never drops below on a link, in bytes per second, or <see cref="UnsetSendSetting"/> for Steam's 256 KiB a second.
        /// </summary>
        /// <remarks>
        /// A <see cref="FishworksAddressing.SteamId"/> link sends at this floor in both directions rather than climbing towards
        /// <see cref="SendRateMaximumBytesPerSecond"/>, so it sets how fast a scene load or other large reliable data leaves there; an
        /// address link climbs on its own. A higher floor on a listen server is paid per client from the host's upload. Applied to links
        /// opened after it is set.
        /// </remarks>
        public uint SendRateMinimumBytesPerSecond
        {
            get => _sendRateMinimumBytesPerSecond;
            set => _sendRateMinimumBytesPerSecond = value;
        }
        /// <summary>
        /// The send rate Steam never rises above on a link, in bytes per second, or <see cref="UnsetSendSetting"/> for Steam's 256 KiB a second.
        /// </summary>
        /// <remarks>Steam estimates each link's rate between the minimum and this. Applied to links opened after it is set.</remarks>
        public uint SendRateMaximumBytesPerSecond
        {
            get => _sendRateMaximumBytesPerSecond;
            set => _sendRateMaximumBytesPerSecond = value;
        }
        /// <summary>
        /// The most bytes Steam holds queued on a link before it refuses a send, or <see cref="UnsetSendSetting"/> for Steam's 512 KiB.
        /// </summary>
        /// <remarks>
        /// Reliable packets that would overfill it wait in the transport until Steam has room, so a larger buffer only lets a burst leave
        /// sooner; unreliable ones that would overfill it are dropped. Applied to links opened after it is set.
        /// </remarks>
        public uint SendBufferSizeBytes
        {
            get => _sendBufferSizeBytes;
            set => _sendBufferSizeBytes = value;
        }
        /// <summary>
        /// True to have the server tell every client the SteamID of every other client once FishNet authenticates it, read from <see cref="SharedSteamIds"/>.
        /// </summary>
        /// <remarks>
        /// Off registers and sends nothing; the server still reads each client's SteamID from <see cref="TryGetSteamId"/>. Set it the same
        /// on the server and every client, before starting. Turning it off forgets every client.
        /// </remarks>
        public bool ShareSteamIdsEnabled
        {
            get => _shareSteamIdsEnabled;
            set
            {
                _shareSteamIdsEnabled = value;

                ApplySharing();
            }
        }
        /// <summary>
        /// The SteamID of every client, as this peer knows it, while <see cref="ShareSteamIdsEnabled"/> is on; empty while it is off.
        /// </summary>
        public SharedSteamIds SharedSteamIds { get; } = new();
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
        /// The server sends it with the close, which FishNet's own kick does not. It travels when Fishworks.NET is the server's only transport;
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
        /// The value of a send setting that keeps Steam's own.
        /// </summary>
        public const uint UnsetSendSetting = 0;
        /// <summary>
        /// The send buffer Steam gives a link when <see cref="SendBufferSizeBytes"/> is <see cref="UnsetSendSetting"/>, in bytes.
        /// </summary>
        internal const int DefaultSendBufferBytes = 512 * 1024;
        /// <summary>
        /// How the server is reached and listens.
        /// </summary>
        [SerializeField]
        [Tooltip("How the server is reached. Steam ID goes through Valve's relay network by SteamID64; IP Address dials an IPv4 or IPv6 address directly; Fake IP reaches a game server by the fake address Steam granted it, so its real IP stays hidden.")]
        private FishworksAddressing _addressing = FishworksAddressing.SteamId;
        /// <summary>
        /// The SteamID64 of the server a client connects to.
        /// </summary>
        [SerializeField]
        [Tooltip("Steam ID only. The SteamID64 a client connects to, such as 76561198012345678. Zero, or any value while this peer runs a server, joins this peer's own server.")]
        private ulong _remoteSteamId = UnsetSteamId;
        /// <summary>
        /// The address a client connects to by IP address or fake IP.
        /// </summary>
        [SerializeField]
        [Tooltip("IP Address and Fake IP. The ip, ip:port, [ipv6]:port or localhost a client connects to. Host names are not looked up. Empty joins this peer's own server.")]
        private string _remoteAddress = string.Empty;
        /// <summary>
        /// The Steam virtual port by Steam ID, or the UDP port an IP address server listens on and clients dial.
        /// </summary>
        [SerializeField]
        [Tooltip("Steam's virtual port by Steam ID, or the UDP port an IP Address server listens on and clients dial. Server and clients must agree. Fake IP ignores it.")]
        private ushort _port = DefaultPort;
        /// <summary>
        /// The local address an IP address server listens on.
        /// </summary>
        [SerializeField]
        [Tooltip("IP Address servers only. The local IPv4 or IPv6 address, or localhost, to listen on. Empty listens on every interface.")]
        private string _bindAddress = string.Empty;
        /// <summary>
        /// True to carry Steam ID links over Valve's relay only.
        /// </summary>
        [SerializeField]
        [Tooltip("Steam ID only. Carry links over Valve's relay only, so no peer learns another's IP. Off lets Steam connect players directly for a lower ping.")]
        private bool _relayOnlyEnabled = true;
        /// <summary>
        /// The most clients the server holds at once, counting those still connecting.
        /// </summary>
        [SerializeField]
        [Tooltip("The most clients the server accepts at once. A full server refuses a client before FishNet is told about it.")]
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
        /// The send rate Steam never drops below on a link, in bytes per second.
        /// </summary>
        /// <remarks>
        /// Steam's 256 KiB a second, since a higher floor per client would oversubscribe a listen server's home upload when several
        /// clients join at once.
        /// </remarks>
        [SerializeField]
        [Tooltip("The rate Steam never sends slower than on a link. Steam ID links stay at it, so raise it when they carry large reliable data such as scene loads. Zero keeps Steam's default, 256 KiB/s.")]
        private uint _sendRateMinimumBytesPerSecond = 256 * 1024;
        /// <summary>
        /// The send rate Steam never rises above on a link, in bytes per second.
        /// </summary>
        /// <remarks>4 MiB a second rather than Steam's 256 KiB, so an address link on a good connection can carry a large burst quickly.</remarks>
        [SerializeField]
        [Tooltip("The rate Steam never sends faster than on a link. Zero keeps Steam's default, 256 KiB/s.")]
        private uint _sendRateMaximumBytesPerSecond = 4 * 1024 * 1024;
        /// <summary>
        /// The most bytes Steam holds queued on a link before it refuses a send.
        /// </summary>
        /// <remarks>2 MiB rather than Steam's 512 KiB, so a large burst can be handed to Steam in fewer ticks.</remarks>
        [SerializeField]
        [Tooltip("The data Steam may hold queued per link. Reliable packets past it wait in the transport; unreliable ones are dropped. Zero keeps Steam's default, 512 KiB.")]
        private uint _sendBufferSizeBytes = 2 * 1024 * 1024;
        /// <summary>
        /// True to run the server on Steam's game server interface rather than the logged-in user's.
        /// </summary>
        [SerializeField]
        [Tooltip("Run the server on Steam's game server interface, which needs GameServer.Init, rather than the logged-in user's. The client always uses the user's.")]
        private bool _gameServerEnabled;
        /// <summary>
        /// True to have the server tell every client the SteamID of every other client.
        /// </summary>
        [SerializeField]
        [Tooltip("Tells every client the SteamID of every other client once FishNet authenticates it, read from SharedSteamIds. Off registers and sends nothing; the server still reads each client's SteamID from TryGetSteamId. Set it the same on the server and every client.")]
        private bool _shareSteamIdsEnabled;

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
        /// Sets the most clients the server holds at once, counting those still connecting; a full server refuses a client before FishNet is told about it.
        /// </summary>
        /// <param name="value">The limit, at least 1.</param>
        /// <remarks>Applied to clients arriving after the call; clients already admitted stay.</remarks>
        public override void SetMaximumClients(int value) => _maximumClients = Math.Max(1, value);

        /// <summary>
        /// Sets the server a client connects to.
        /// </summary>
        /// <param name="address">
        /// The server's SteamID64, such as <c>76561198012345678</c>, when <see cref="Addressing"/> is <see cref="FishworksAddressing.SteamId"/>;
        /// otherwise its address, such as <c>203.0.113.7:27015</c> or <c>[2001:db8::7]:27015</c>. Empty clears it.
        /// </param>
        /// <remarks>
        /// By Steam ID, text that is not a SteamID64 is logged and leaves <see cref="RemoteSteamId"/> unchanged. By address the text is
        /// read when the client starts. Applied at the next client start.
        /// </remarks>
        public override void SetClientAddress(string address)
        {
            if (_addressing is not FishworksAddressing.SteamId)
                RemoteAddress = address;
            else if (string.IsNullOrWhiteSpace(address))
                _remoteSteamId = UnsetSteamId;
            else if (ulong.TryParse(address.Trim(), out ulong steamId))
                _remoteSteamId = steamId;
            else
                LogUnattached($"[{address}] is not a SteamID64, such as 76561198012345678. Set Addressing to IP Address or Fake IP to join by address.", isError: true);
        }

        /// <summary>
        /// Gets the server a client connects to.
        /// </summary>
        /// <returns>The server's SteamID64 as text by Steam ID, <c>0</c> while none is set, otherwise <see cref="RemoteAddress"/>.</returns>
        public override string GetClientAddress() => _addressing is FishworksAddressing.SteamId ? _remoteSteamId.ToString() : _remoteAddress;

        /// <summary>
        /// Sets <see cref="BindAddress"/> when <see cref="Addressing"/> is <see cref="FishworksAddressing.IpAddress"/>; the other addressings listen by identity.
        /// </summary>
        /// <param name="address">The address; by Steam ID or Fake IP it is logged and not used unless it is empty.</param>
        /// <param name="addressType">Ignored: the transport listens on one address, so the IPv4 and IPv6 values are the same field.</param>
        public override void SetServerBindAddress(string address, IPAddressType addressType)
        {
            if (_addressing is FishworksAddressing.IpAddress)
                BindAddress = address;
            else if (!string.IsNullOrEmpty(address))
                LogUnattached($"The bind address [{address}] is not used: only an IP Address server listens on a local address.", isError: false);
        }

        /// <summary>
        /// Gets the server's bind address.
        /// </summary>
        /// <param name="addressType">Ignored.</param>
        /// <returns><see cref="BindAddress"/> by IP address, otherwise an empty string, because the other addressings listen by identity.</returns>
        public override string GetServerBindAddress(IPAddressType addressType) => _addressing is FishworksAddressing.IpAddress ? _bindAddress : string.Empty;

        /// <summary>
        /// Sets the Steam virtual port by Steam ID, or the UDP port by IP Address, that the server listens on and the client connects to; both sides have to agree on it.
        /// </summary>
        /// <param name="port">The port.</param>
        /// <remarks>Fake IP ignores it. Applied at the next start of either side.</remarks>
        public override void SetPort(ushort port) => _port = port;

        /// <inheritdoc/>
        public override ushort GetPort() => _port;

        /// <summary>
        /// Starts or stops <see cref="SharedSteamIds"/> to match <see cref="ShareSteamIdsEnabled"/>, once a NetworkManager has initialized this transport.
        /// </summary>
        private void ApplySharing() => SharedSteamIds.SetNetworkManager(_shareSteamIdsEnabled ? NetworkManager : null);

        /// <summary>
        /// Hands the idle timeout to every open link, once it has changed.
        /// </summary>
        /// <remarks>Without Steamworks.NET there are no links, so the call compiles away.</remarks>
        partial void ApplyIdleTimeout();

        /// <summary>
        /// Records <see cref="FakeAddress"/> and raises <see cref="FakeAddressChanged"/> when it changes.
        /// </summary>
        /// <param name="fakeAddress">The fake address, or an empty string to clear it.</param>
        internal void SetFakeAddress(string fakeAddress)
        {
            if (fakeAddress == FakeAddress)
                return;

            FakeAddress = fakeAddress;

            try
            {
                FakeAddressChanged?.Invoke(fakeAddress);
            }
            catch (Exception exception)
            {
                LogUnattached($"A {nameof(FakeAddressChanged)} handler threw for the fake address [{fakeAddress}]: [{exception}].", isError: true);
            }
        }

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
