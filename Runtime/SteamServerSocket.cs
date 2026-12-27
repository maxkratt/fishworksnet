// Matches Steamworks.NET's own platform check, so this compiles out wherever Steamworks.NET does, and not only when it is missing.
#if FISHWORKS_STEAMWORKS && !DISABLESTEAMWORKS && (UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || UNITY_ANDROID || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX)
#define FISHWORKS_STEAMWORKS_ENABLED
#endif
#if FISHWORKS_STEAMWORKS_ENABLED
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using FishNet.Managing;
using FishNet.Managing.Server;
using FishNet.Transporting;
using Steamworks;

namespace Fishworks.NET
{
    /// <summary>
    /// The server half of <see cref="FishworksTransport"/>: a Steam listen socket reached as <see cref="FishworksTransport.Addressing"/>
    /// says, by this peer's SteamID, an IP address or a fake IP, the clients it admitted, and the host's own client paired in process.
    /// </summary>
    /// <remarks>
    /// Runs on the game server interface when <see cref="FishworksTransport.GameServerEnabled"/> is on, otherwise on the user's. Every
    /// admitted client is received through one poll group, so one call drains them all. Steam reports status changes from the game's
    /// callback pump, so they are queued and applied on FishNet's incoming pass. A client Steam closed is dropped one pass later, so the
    /// messages it sent just before closing are still read.
    /// </remarks>
    internal sealed class SteamServerSocket
    {
        /// <summary>
        /// The server's local state, as FishNet was last told it.
        /// </summary>
        public LocalConnectionState State { get; private set; } = LocalConnectionState.Stopped;
        /// <summary>
        /// The socket the server listens on, or <see cref="HSteamListenSocket.Invalid"/> while it is not running.
        /// </summary>
        public HSteamListenSocket ListenSocket { get; private set; } = HSteamListenSocket.Invalid;
        /// <summary>
        /// The listen socket of a server that has just stopped, kept open briefly so the closes it sent its clients go out, or
        /// <see cref="HSteamListenSocket.Invalid"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Steam destroys a listen socket's connections with it, before a close it was just given has left, so its clients would hear
        /// nothing and time out. A client that tries to join meanwhile is refused as the server having stopped. A server started again
        /// meanwhile closes the old socket at once, so a client it just closed may then read TimedOut or ConnectionProblem instead of
        /// ServerStopped.
        /// </para>
        /// <para>
        /// A client refused before it connected is sent nothing at all: Steam tells it why only in answer to its next connect request,
        /// which it repeats every half second, and ignores those requests once the listen socket has closed. So the socket stays open
        /// longer when such a client was refused shortly before the stop, or tries to join after it.
        /// </para>
        /// </remarks>
        public HSteamListenSocket RetiringListenSocket { get; private set; } = HSteamListenSocket.Invalid;
        /// <summary>
        /// The interface the server was last started on, which every handle it holds belongs to.
        /// </summary>
        public SteamNetworkingInterface NetworkingInterface { get; private set; } = SteamNetworkingInterface.Client;
        /// <summary>
        /// The connection id of the host's own client, or <see cref="ConnectionIdPool.UnsetId"/> while none is paired.
        /// </summary>
        public int LoopbackId { get; private set; } = ConnectionIdPool.UnsetId;
        /// <summary>
        /// True while the server has a listen socket open.
        /// </summary>
        public bool IsListening => ListenSocket != HSteamListenSocket.Invalid;
        /// <summary>
        /// The transport this socket belongs to, which holds the settings it reads.
        /// </summary>
        private readonly FishworksTransport _transport;
        /// <summary>
        /// The FishNet connection id of each admitted client, by the Steam connection carrying it.
        /// </summary>
        private readonly Dictionary<HSteamNetConnection, int> _idsBySteamConnection = new();
        /// <summary>
        /// The Steam connection carrying each admitted client, by its FishNet connection id.
        /// </summary>
        private readonly Dictionary<int, HSteamNetConnection> _steamConnectionsById = new();
        /// <summary>
        /// The SteamID64 of each admitted client, the host's own included, by its FishNet connection id.
        /// </summary>
        private readonly Dictionary<int, ulong> _steamIdsById = new();
        /// <summary>
        /// The FishNet connection id of each admitted client, the host's own included, by its SteamID64.
        /// </summary>
        /// <remarks>
        /// Kept in step with <see cref="_steamIdsById"/>. A SteamID64 held by two links at once, which Steam allows a player, maps to the newer.
        /// </remarks>
        private readonly Dictionary<ulong, int> _idsBySteamId = new();
        /// <summary>
        /// The reason FishNet gave for each client it is kicking, by connection id, held from its kick event until the drop that follows.
        /// </summary>
        private readonly Dictionary<int, KickReason> _kickReasonsById = new();
        /// <summary>
        /// The clients FishNet's authentication refused, held from the refusal until the drop that follows.
        /// </summary>
        private readonly HashSet<int> _refusedIds = new();
        /// <summary>
        /// Admitted clients whose links Steam has closed, and whose drop is due on the next incoming pass.
        /// </summary>
        /// <remarks>
        /// Steam still hands over what arrived before a close until the connection is closed locally. Each client stays mapped, with its
        /// handle open, for one pass, so the messages read in the pass that saw the close reach FishNet before it hears the client has
        /// gone. A list rather than a set, because a departure handler can drop another entry while the list is drained.
        /// </remarks>
        private readonly List<HSteamNetConnection> _departedSteamConnections = new();
        /// <summary>
        /// The SteamID64 of each client accepted but not yet connected, by its Steam connection; each already holds a place against the maximum.
        /// </summary>
        private readonly Dictionary<HSteamNetConnection, ulong> _joiningSteamIds = new();
        /// <summary>
        /// The links a flush found Steam refusing reliable data on, closed once the flush has finished.
        /// </summary>
        private readonly List<HSteamNetConnection> _refusedSteamConnections = new();
        /// <summary>
        /// The handles this server has closed and not yet seen Steam finish with, whose queued status changes are ignored.
        /// </summary>
        /// <remarks>An entry is dropped when Steam reports the handle gone, and every entry when the listen socket is released.</remarks>
        private readonly HashSet<HSteamNetConnection> _closedSteamConnections = new();
        /// <summary>
        /// The status changes of clients that tried to join through <see cref="RetiringListenSocket"/>, refused on the next incoming pass.
        /// </summary>
        private readonly Queue<SteamNetConnectionStatusChangedCallback_t> _lateClientChanges = new();
        /// <summary>
        /// The messages built this tick, handed to the server's interface at the next flush.
        /// </summary>
        private readonly SteamSendBatch _sendBatch = new();
        /// <summary>
        /// Gives out the FishNet connection ids clients are known by, holding a departed client's id back before reuse.
        /// </summary>
        private readonly ConnectionIdPool _idPool = new();
        /// <summary>
        /// The packets the host's own client sent, handed to FishNet on the next incoming pass.
        /// </summary>
        private readonly LoopbackQueue _fromHostClient = new();
        /// <summary>
        /// Message pointers Steam fills on each receive.
        /// </summary>
        private readonly IntPtr[] _receivedMessagePointers = new IntPtr[SteamMessages.MaximumMessagesPerReceive];
        /// <summary>
        /// The buffer each received payload is copied into before FishNet reads it, grown to the longest message seen.
        /// </summary>
        private byte[] _receiveBuffer = new byte[FishworksTransport.ReliableMaximumTransmissionUnit];
        /// <summary>
        /// The poll group every admitted client is received through, or <see cref="HSteamNetPollGroup.Invalid"/> while the server is not running.
        /// </summary>
        private HSteamNetPollGroup _pollGroup = HSteamNetPollGroup.Invalid;
        /// <summary>
        /// The <see cref="Stopwatch"/> timestamp at which <see cref="RetiringListenSocket"/> is closed.
        /// </summary>
        private long _listenSocketRetireTimestamp;
        /// <summary>
        /// The <see cref="Stopwatch"/> timestamp <see cref="RetiringListenSocket"/> is closed at when a client tries to join through it,
        /// which is the latest it is ever closed.
        /// </summary>
        private long _listenSocketRetireLatestTimestamp;
        /// <summary>
        /// The <see cref="Stopwatch"/> timestamp until which the listen socket stays open for Steam to answer the client last refused,
        /// or zero when none was refused through this listen socket.
        /// </summary>
        private long _refusalAnswerTimestamp;
        /// <summary>
        /// True while the host's own client is being unpaired, so a handler cannot unpair it again.
        /// </summary>
        private bool _isUnpairingLoopback;
        /// <summary>
        /// The mean packet loss <see cref="GetPacketLoss"/> last read from Steam.
        /// </summary>
        private float _packetLoss;
        /// <summary>
        /// The <see cref="Stopwatch"/> timestamp at which <see cref="_packetLoss"/> was last read, or zero when it has not been read.
        /// </summary>
        private long _packetLossTimestamp;
        /// <summary>
        /// The NetworkManager logs go through.
        /// </summary>
        private NetworkManager NetworkManager => _transport.NetworkManager;
        /// <summary>
        /// The interface the server runs on, as log lines name it.
        /// </summary>
        private string InterfaceName => NetworkingInterface == SteamNetworkingInterface.GameServer ? "game server" : "user";
        /// <summary>
        /// How long a read of the packet loss is kept before Steam is asked again, in <see cref="Stopwatch"/> ticks.
        /// </summary>
        private static readonly long PacketLossRefreshTicks = Stopwatch.Frequency / 2;
        /// <summary>
        /// The other end of the host's own link, as close logs name it.
        /// </summary>
        private const string HostClientSubject = "the host client";
        /// <summary>
        /// How long a stopped server keeps its listen socket open for the closes it sent to go out, in milliseconds.
        /// </summary>
        /// <remarks>Long enough for Steam to send a close again when the first is lost on the way.</remarks>
        private const int ListenSocketRetireMilliseconds = 1000;
        /// <summary>
        /// How long the listen socket stays open after a client is refused before it connected, in milliseconds, so Steam can tell it why.
        /// </summary>
        /// <remarks>
        /// Steam sends a refused client nothing until the client asks to connect again, which it does every half second, so this covers
        /// several of those requests or their answers being lost on the way.
        /// </remarks>
        private const int RefusalAnswerMilliseconds = 5000;
        /// <summary>
        /// The index of the one fake port the server asks Steam for.
        /// </summary>
        private const int FakePortIndex = 0;

        /// <summary>
        /// Creates a new instance.
        /// </summary>
        /// <param name="transport">The transport this socket belongs to.</param>
        public SteamServerSocket(FishworksTransport transport)
        {
            _transport = transport;
            _sendBatch.Transport = transport;
        }

        /// <summary>
        /// Opens the listen socket for <see cref="FishworksTransport.Addressing"/> and a poll group, on the interface
        /// <see cref="FishworksTransport.GameServerEnabled"/> picks.
        /// </summary>
        /// <returns><see langword="true"/> when the server started.</returns>
        public bool Start()
        {
            if (State is not LocalConnectionState.Stopped)
                return false;

            // The new listen socket takes the same virtual port.
            EndListenSocketRetirement();

            SteamNetworkingInterface steamNetworkingInterface = SteamNetworkingInterface.Get(_transport.GameServerEnabled);

            if (!_transport.TryPrepareSteam(steamNetworkingInterface))
                return false;

            SetState(LocalConnectionState.Starting);

            NetworkingInterface = steamNetworkingInterface;
            _sendBatch.NetworkingInterface = steamNetworkingInterface;
            _sendBatch.SendBufferBytes = _transport.GetSendBufferBytes();
            _idPool.Reset();
            _packetLoss = 0f;
            _packetLossTimestamp = 0L;

            ListenSocket = CreateListenSocket(steamNetworkingInterface);
            _pollGroup = steamNetworkingInterface.CreatePollGroup();

            if (!IsListening || _pollGroup == HSteamNetPollGroup.Invalid)
            {
                NetworkManager.LogError($"Steam could not open a [{_transport.Addressing}] listen socket on the [{InterfaceName}] interface. The game server interface needs GameServer.Init first.");

                ReleaseListenSocket(isRetiring: false);
                SetState(LocalConnectionState.Stopped);
                _transport.SetFakeAddress(string.Empty);

                return false;
            }

            SetState(LocalConnectionState.Started);
            NetworkManager.Log($"Fishworks.NET server listening by [{_transport.Addressing}]{DescribeListenTarget()} on the [{InterfaceName}] interface.");

            if (steamNetworkingInterface == SteamNetworkingInterface.GameServer)
                LogGameServerIdentity();

            return true;
        }

        /// <summary>
        /// Drops every client, the host's own included, closes the listen socket and walks the state down.
        /// </summary>
        /// <returns><see langword="true"/> when the server was running.</returns>
        /// <remarks>The listen socket closes a moment later, on an incoming pass, so the clients' closes go out first. See <see cref="RetiringListenSocket"/>.</remarks>
        public bool Stop() => Stop(LinkClose.FromLocal(DisconnectReason.ServerStopped));

        /// <summary>
        /// Closes the listen socket a stopped server kept open, if there is one.
        /// </summary>
        /// <remarks>Called once its time is up, and early when the server starts again or the transport shuts down.</remarks>
        public void EndListenSocketRetirement()
        {
            if (RetiringListenSocket == HSteamListenSocket.Invalid)
                return;

            if (!NetworkingInterface.IsShutDown())
                NetworkingInterface.CloseListenSocket(RetiringListenSocket);

            RetiringListenSocket = HSteamListenSocket.Invalid;
        }

        /// <summary>
        /// Queues a client trying to join through the listen socket of a server that has stopped, to be refused on the next incoming pass.
        /// </summary>
        /// <param name="statusChange">The change Steam reported on <see cref="RetiringListenSocket"/>.</param>
        /// <remarks>Runs inside Steam's callback pump, which must only queue.</remarks>
        public void QueueLateClient(SteamNetConnectionStatusChangedCallback_t statusChange) => _lateClientChanges.Enqueue(statusChange);

        /// <summary>
        /// Refuses a client that tried to join through the listen socket of a server that has stopped.
        /// </summary>
        /// <param name="statusChange">The change Steam reported on <see cref="RetiringListenSocket"/>.</param>
        private void RefuseLateClient(SteamNetConnectionStatusChangedCallback_t statusChange)
        {
            if (statusChange.m_info.m_eState is not ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting || NetworkingInterface.IsShutDown())
                return;

            LinkClose linkClose = LinkClose.FromLocal(DisconnectReason.ServerStopped);

            NetworkingInterface.CloseConnection(statusChange.m_hConn, linkClose.EndReason, linkClose.Text, isLingering: false);
            _transport.LogClosed(DescribeSteamClient(statusChange.m_info.m_identityRemote.GetSteamID64()), linkClose, isLoopback: false, hasSteamConnection: true);

            // Steam tells this client why only when it asks again, so the socket stays open for the longest a stopped server keeps it.
            _listenSocketRetireTimestamp = _listenSocketRetireLatestTimestamp;
        }

        /// <summary>
        /// Disconnects one client, lingering until Steam has delivered what it already holds for it.
        /// </summary>
        /// <param name="connectionId">The client.</param>
        /// <param name="immediately">False also hands Steam the reliable messages still waiting for room in its send buffer first.</param>
        /// <returns><see langword="true"/> when the client was connected.</returns>
        /// <remarks>The client is told it was kicked, with FishNet's reason, when FishNet's kick event named it first, and disconnected otherwise.</remarks>
        public bool StopConnection(int connectionId, bool immediately)
        {
            LinkClose linkClose;

            if (_kickReasonsById.Remove(connectionId, out KickReason kickReason))
                linkClose = LinkClose.FromLocal(DisconnectReason.Kicked, kickReason);
            else if (_refusedIds.Remove(connectionId))
                linkClose = LinkClose.FromLocal(DisconnectReason.Refused);
            else
                linkClose = LinkClose.FromLocal(DisconnectReason.Disconnected);

            if (connectionId != ConnectionIdPool.UnsetId && connectionId == LoopbackId)
            {
                // As a remote close lingers, the host's own client still reads what was sent to it before it stops.
                _transport.ClientSocket.OnLoopbackKicked(linkClose);
                UnpairLoopbackClient(linkClose);

                return true;
            }

            return DisconnectRemoteClient(connectionId, linkClose, isLingering: true, isQueueReleased: !immediately);
        }

        /// <summary>
        /// Notes why FishNet is about to kick a client, so the close that follows carries the reason.
        /// </summary>
        /// <param name="connectionId">The client.</param>
        /// <param name="kickReason">Why FishNet is kicking it.</param>
        /// <remarks>FishNet raises its kick event just before it drops the client; a kick of a client already gone is not noted.</remarks>
        public void RecordKick(int connectionId, KickReason kickReason)
        {
            if (_steamIdsById.ContainsKey(connectionId))
                _kickReasonsById[connectionId] = kickReason;
        }

        /// <summary>
        /// Notes that FishNet's authentication refused a client, so the close that follows reads <see cref="DisconnectReason.Refused"/>.
        /// </summary>
        /// <param name="connectionId">The client.</param>
        /// <remarks>A client already gone is not noted.</remarks>
        public void RecordRefusal(int connectionId)
        {
            if (_steamIdsById.ContainsKey(connectionId))
                _refusedIds.Add(connectionId);
        }

        /// <summary>
        /// Stages a packet for one client, to go out at the next flush, or hands it to the host's own client in process.
        /// </summary>
        /// <param name="channelId">The channel FishNet asked for.</param>
        /// <param name="segment">The packet, which FishNet reuses once this returns.</param>
        /// <param name="connectionId">The client.</param>
        public void Send(byte channelId, ArraySegment<byte> segment, int connectionId)
        {
            _transport.RecordPacketSize(channelId, segment.Count);

            if (State is not LocalConnectionState.Started)
                return;

            Channel channel = SteamMessages.ToChannel(channelId);

            if (connectionId != ConnectionIdPool.UnsetId && connectionId == LoopbackId)
            {
                _transport.ClientSocket.EnqueueFromServer(segment, channel);

                return;
            }

            if (!_steamConnectionsById.TryGetValue(connectionId, out HSteamNetConnection steamConnection) || _departedSteamConnections.Contains(steamConnection))
                return;

            // Allocating a message throws once Steam is down; the next incoming pass stops the server.
            if (NetworkingInterface.IsShutDown())
                return;

            _sendBatch.Stage(steamConnection, segment, channel is Channel.Reliable);
        }

        /// <summary>
        /// Queues a packet the host's own client sent, for the next incoming pass.
        /// </summary>
        /// <param name="segment">The packet, which FishNet reuses once this returns.</param>
        /// <param name="channel">The channel it was sent on.</param>
        public void EnqueueFromHostClient(ArraySegment<byte> segment, Channel channel)
        {
            if (State is LocalConnectionState.Started && LoopbackId != ConnectionIdPool.UnsetId)
                _fromHostClient.Enqueue(segment, channel);
        }

        /// <summary>
        /// Drops departed clients, applies Steam's status changes, then hands FishNet every packet the host's own client and the remote
        /// clients sent.
        /// </summary>
        public void IterateIncoming()
        {
            // FishNet iterates the server every frame whatever its state, so a stopped server still gets here. Late clients are refused before the socket they came through closes.
            while (_lateClientChanges.Count > 0)
                RefuseLateClient(_lateClientChanges.Dequeue());

            if (RetiringListenSocket != HSteamListenSocket.Invalid && Stopwatch.GetTimestamp() >= _listenSocketRetireTimestamp)
                EndListenSocketRetirement();

            if (State is not LocalConnectionState.Started)
                return;

            // Taken off the end before each drop, so a departure handler that drops another entry leaves the drain intact.
            while (_departedSteamConnections.Count > 0)
            {
                int lastIndex = _departedSteamConnections.Count - 1;
                HSteamNetConnection departedSteamConnection = _departedSteamConnections[lastIndex];
                _departedSteamConnections.RemoveAt(lastIndex);

                DropDepartedClient(departedSteamConnection);
            }

            // A departure handler may have stopped the server.
            if (State is not LocalConnectionState.Started)
                return;

            SteamNetworkingInterface steamNetworkingInterface = NetworkingInterface;

            /* A game that shut Steam down while the server ran has taken every link with it, and Steamworks.NET throws on any further
             * call, so the server stops here, forgetting its handles, rather than receiving and sending into a dead interface. */
            if (steamNetworkingInterface.IsShutDown())
            {
                NetworkManager.LogWarning("Steam was shut down while the Fishworks.NET server was running, so the server stopped.");
                Stop(LinkClose.FromLocal(DisconnectReason.SteamShutDown));

                return;
            }

            // Applied before the status changes, which a grant has no bearing on, so the address is known as early as it can be.
            while (State is LocalConnectionState.Started && _transport.FakeIpResults.TryDequeue(out SteamNetworkingFakeIPResult_t fakeIpResult))
                ApplyFakeIpResult(fakeIpResult);

            while (State is LocalConnectionState.Started && _transport.ServerStatusChanges.TryDequeue(out SteamNetConnectionStatusChangedCallback_t statusChange))
                ApplyStatusChange(statusChange);

            // A handler may kick the host's own client or stop the server, which ends the walk.
            while (State is LocalConnectionState.Started && LoopbackId != ConnectionIdPool.UnsetId && _fromHostClient.TryDequeue(out ArraySegment<byte> segment, out Channel channel))
            {
                _transport.HandleServerReceivedDataArgs(new(segment, channel, LoopbackId, _transport.Index));
                LoopbackQueue.Release(segment);
            }

            if (State is LocalConnectionState.Started)
                ReceiveMessages(steamNetworkingInterface);
        }

        /// <summary>
        /// Hands Steam the tick's staged messages, and closes any link Steam refused reliable data on.
        /// </summary>
        public void IterateOutgoing()
        {
            if (State is LocalConnectionState.Started)
                FlushStagedMessages();
        }

        /// <summary>
        /// Gives every open link, admitted or still joining, the transport's current idle timeout.
        /// </summary>
        /// <remarks>Links opened later take it from the listen socket's options instead.</remarks>
        public void ApplyIdleTimeout()
        {
            if (!IsListening || NetworkingInterface.IsShutDown() || !_transport.TryGetIdleTimeoutMilliseconds(NetworkingInterface, out int timeoutMilliseconds))
                return;

            foreach (HSteamNetConnection steamConnection in _steamConnectionsById.Values)
            {
                if (!_departedSteamConnections.Contains(steamConnection))
                    ApplyIdleTimeout(steamConnection, timeoutMilliseconds);
            }

            foreach (HSteamNetConnection steamConnection in _joiningSteamIds.Keys)
                ApplyIdleTimeout(steamConnection, timeoutMilliseconds);
        }

        /// <summary>
        /// Gets whether a client is connected to this server.
        /// </summary>
        /// <param name="connectionId">The client.</param>
        /// <returns><see cref="RemoteConnectionState.Started"/> while the client is admitted, otherwise <see cref="RemoteConnectionState.Stopped"/>.</returns>
        public RemoteConnectionState GetConnectionState(int connectionId) => _steamIdsById.ContainsKey(connectionId) ? RemoteConnectionState.Started : RemoteConnectionState.Stopped;

        /// <summary>
        /// Gets a client's SteamID64, as Steam authenticated its link, or this peer's own for the host's client.
        /// </summary>
        /// <param name="connectionId">The client.</param>
        /// <returns>The SteamID64 as text, or an empty string when the client is not connected.</returns>
        public string GetConnectionAddress(int connectionId) => _steamIdsById.TryGetValue(connectionId, out ulong steamId) ? steamId.ToString() : string.Empty;

        /// <summary>
        /// Gets the SteamID64 of a connected client, as Steam authenticated its link.
        /// </summary>
        /// <param name="connectionId">The client.</param>
        /// <param name="steamId">The SteamID64, this peer's own for the host's client.</param>
        /// <returns><see langword="true"/> when the client is connected to this server.</returns>
        public bool TryGetSteamId(int connectionId, out ulong steamId) => _steamIdsById.TryGetValue(connectionId, out steamId);

        /// <summary>
        /// Gets the connection id of the client playing as a SteamID64.
        /// </summary>
        /// <param name="steamId">The SteamID64, this peer's own for the host's client.</param>
        /// <param name="connectionId">The client's connection id.</param>
        /// <returns><see langword="true"/> when a client with that SteamID64 is connected to this server.</returns>
        /// <remarks>When several links share the SteamID64, such as a player rejoining before the old link has died, this is the most recently recorded one, or another still connected once that one leaves.</remarks>
        public bool TryGetConnectionId(ulong steamId, out int connectionId) => _idsBySteamId.TryGetValue(steamId, out connectionId);

        /// <summary>
        /// Reads Steam's live status of a client's link.
        /// </summary>
        /// <param name="connectionId">The client.</param>
        /// <param name="linkStatus">The status.</param>
        /// <returns><see langword="true"/> when the client rides a Steam link and Steam reported it; the host's own client has none.</returns>
        public bool TryGetLinkStatus(int connectionId, out SteamLinkStatus linkStatus)
        {
            linkStatus = default;

            if (!_steamConnectionsById.TryGetValue(connectionId, out HSteamNetConnection steamConnection) || !FishworksTransport.TryReadLinkStatus(NetworkingInterface, steamConnection, out linkStatus))
                return false;

            linkStatus = linkStatus.WithQueuedReliableBytes(_sendBatch.GetQueuedReliableBytes(steamConnection));

            return true;
        }

        /// <summary>
        /// Gets the mean share of packets lost on the way from the clients, over every link Steam has measured.
        /// </summary>
        /// <returns>The loss, from 0 to 1, or 0 with no measured link.</returns>
        /// <remarks>Steam is asked at most twice a second; a read in between returns the last answer.</remarks>
        public float GetPacketLoss()
        {
            long timestamp = Stopwatch.GetTimestamp();

            if (_packetLossTimestamp != 0L && timestamp - _packetLossTimestamp < PacketLossRefreshTicks)
                return _packetLoss;

            float packetLossSum = 0f;
            int measuredLinkCount = 0;

            if (!NetworkingInterface.IsShutDown())
            {
                foreach (HSteamNetConnection steamConnection in _steamConnectionsById.Values)
                {
                    if (steamConnection == HSteamNetConnection.Invalid || NetworkingInterface.GetConnectionRealTimeStatus(steamConnection, out SteamNetConnectionRealTimeStatus_t realTimeStatus) is not EResult.k_EResultOK || realTimeStatus.m_flConnectionQualityLocal < 0f)
                        continue;

                    packetLossSum += 1f - realTimeStatus.m_flConnectionQualityLocal;
                    measuredLinkCount++;
                }
            }

            _packetLoss = measuredLinkCount == 0 ? 0f : packetLossSum / measuredLinkCount;
            _packetLossTimestamp = timestamp;

            return _packetLoss;
        }

        /// <summary>
        /// Registers the host's own client as a client of this server.
        /// </summary>
        /// <param name="steamId">This peer's SteamID64, which the host's client is known by.</param>
        /// <returns><see langword="true"/> when the host's client was given a connection id.</returns>
        /// <remarks>The host's client takes a place against the maximum like any other, but is never refused for it.</remarks>
        public bool TryPairLoopbackClient(ulong steamId)
        {
            if (State is not LocalConnectionState.Started || LoopbackId != ConnectionIdPool.UnsetId)
                return false;

            int connectionId = _idPool.Rent();

            if (connectionId == ConnectionIdPool.UnsetId)
                return false;

            LoopbackId = connectionId;
            RecordSteamId(connectionId, steamId);

            _transport.HandleRemoteConnectionState(new(RemoteConnectionState.Started, connectionId, _transport.Index));

            return true;
        }

        /// <summary>
        /// Forgets the host's own client and tells FishNet it left.
        /// </summary>
        /// <param name="linkClose">Why it left, for the log.</param>
        public void UnpairLoopbackClient(LinkClose linkClose)
        {
            // A disconnect handler can reach this again, and must find the client still paired only once.
            if (LoopbackId == ConnectionIdPool.UnsetId || _isUnpairingLoopback)
                return;

            _isUnpairingLoopback = true;

            int connectionId = LoopbackId;

            _transport.LogClosed(HostClientSubject, linkClose, isLoopback: true, hasSteamConnection: false);

            try
            {
                // The id stays set while FishNet's handlers run, so the host's client still reads as local to them.
                _transport.HandleRemoteConnectionState(new(RemoteConnectionState.Stopped, connectionId, _transport.Index));
            }
            finally
            {
                LoopbackId = ConnectionIdPool.UnsetId;
                _fromHostClient.Clear();
                ForgetSteamId(connectionId);
                _kickReasonsById.Remove(connectionId);
                _refusedIds.Remove(connectionId);
                _idPool.Return(connectionId);
                _isUnpairingLoopback = false;
            }
        }

        /// <summary>
        /// Opens the listen socket for <see cref="FishworksTransport.Addressing"/>.
        /// </summary>
        /// <param name="steamNetworkingInterface">The interface to open it on.</param>
        /// <returns>The socket, or <see cref="HSteamListenSocket.Invalid"/> when Steam refused or the bind address could not be read.</returns>
        private HSteamListenSocket CreateListenSocket(SteamNetworkingInterface steamNetworkingInterface)
        {
            SteamNetworkingConfigValue_t[] options = _transport.CreateOptions();

            switch (_transport.Addressing)
            {
                case FishworksAddressing.IpAddress:
                {
                    if (!TryCreateBindAddress(out SteamNetworkingIPAddr localAddress))
                        return HSteamListenSocket.Invalid;

                    return steamNetworkingInterface.CreateListenSocketIP(ref localAddress, options);
                }
                case FishworksAddressing.FakeIp:
                    RequestFakeIp(steamNetworkingInterface);

                    return steamNetworkingInterface.CreateListenSocketP2PFakeIP(FakePortIndex, options);
                case FishworksAddressing.SteamId:
                default:
                    return steamNetworkingInterface.CreateListenSocketP2P(_transport.GetPort(), options);
            }
        }

        /// <summary>
        /// Builds the address an <see cref="FishworksAddressing.IpAddress"/> server binds, from <see cref="FishworksTransport.BindAddress"/> and the port.
        /// </summary>
        /// <param name="localAddress">The address to bind.</param>
        /// <returns><see langword="true"/> when the bind address could be read.</returns>
        /// <remarks>The server always listens on the transport's port, even when the bind address names a port of its own.</remarks>
        private bool TryCreateBindAddress(out SteamNetworkingIPAddr localAddress)
        {
            string bindAddress = _transport.BindAddress;
            ushort port = _transport.GetPort();

            if (!FishworksTransport.TryParseIpAddress(bindAddress, port, out localAddress))
            {
                NetworkManager.LogError($"Steam could not read the bind address [{bindAddress}]. Use an IPv4 or IPv6 address, or localhost; host names are not looked up.");

                return false;
            }

            localAddress.m_port = port;

            return true;
        }

        /// <summary>
        /// Asks Steam for a fake address, or adopts the one this process was already granted.
        /// </summary>
        /// <param name="steamNetworkingInterface">The interface the server runs on.</param>
        /// <remarks>
        /// Steam grants one fake address per interface for the life of the process and refuses a second request, so a restarted server
        /// reads the earlier grant instead. Either way the result is only queued, so the incoming pass applies it once the server is started.
        /// </remarks>
        private void RequestFakeIp(SteamNetworkingInterface steamNetworkingInterface)
        {
            if (steamNetworkingInterface.BeginAsyncRequestFakeIP(portCount: 1))
            {
                NetworkManager.Log($"Steam accepted the fake address request on the [{InterfaceName}] interface; the grant follows.");

                return;
            }

            steamNetworkingInterface.GetFakeIP(FakePortIndex, out SteamNetworkingFakeIPResult_t fakeIpResult);

            if (fakeIpResult.m_eResult is EResult.k_EResultOK)
                _transport.FakeIpResults.Enqueue(fakeIpResult);
            else if (fakeIpResult.m_eResult is EResult.k_EResultBusy)
                NetworkManager.Log($"Steam is still granting the fake address requested on the [{InterfaceName}] interface; the grant follows.");
            else
                NetworkManager.LogError($"Steam refused the fake address request on the [{InterfaceName}] interface, and holds no earlier grant: [{fakeIpResult.m_eResult}]. Clients cannot reach this server by one.");
        }

        /// <summary>
        /// Records and logs the fake address Steam granted this server.
        /// </summary>
        /// <param name="fakeIpResult">Steam's answer.</param>
        private void ApplyFakeIpResult(SteamNetworkingFakeIPResult_t fakeIpResult)
        {
            if (fakeIpResult.m_eResult is not EResult.k_EResultOK)
            {
                NetworkManager.LogError($"Steam did not grant a fake address: [{fakeIpResult.m_eResult}]. Clients cannot reach this server by one.");

                return;
            }

            uint ip = fakeIpResult.m_unIP;
            string fakeAddress = $"{ip >> 24}.{(ip >> 16) & 0xFF}.{(ip >> 8) & 0xFF}.{ip & 0xFF}:{fakeIpResult.m_unPorts[FakePortIndex]}";

            NetworkManager.Log($"Steam granted this server the fake address [{fakeAddress}].");
            _transport.SetFakeAddress(fakeAddress);
        }

        /// <summary>
        /// Names what the server listens on, for the start log.
        /// </summary>
        /// <returns>The target as a suffix, such as <c> on virtual port [27015]</c>, or an empty string when there is none to name.</returns>
        private string DescribeListenTarget()
        {
            return _transport.Addressing switch
            {
                FishworksAddressing.IpAddress => $" on [{(string.IsNullOrEmpty(_transport.BindAddress) ? "every interface" : _transport.BindAddress)}] port [{_transport.GetPort()}]",
                FishworksAddressing.FakeIp => ", the fake address following once Steam grants it",
                _ => $" on virtual port [{_transport.GetPort()}]"
            };
        }

        /// <summary>
        /// Logs the SteamID clients reach a server on the game server interface by, or warns while it is not logged on to Steam.
        /// </summary>
        /// <remarks>A game server that is not logged on has no SteamID yet, and a client cannot connect to it by one until it is.</remarks>
        private void LogGameServerIdentity()
        {
            if (SteamGameServer.BLoggedOn())
                NetworkManager.Log($"The game server's SteamID is [{SteamGameServer.GetSteamID().m_SteamID}].");
            else
                NetworkManager.LogWarning("The game server is not logged on to Steam yet, so it has no SteamID. Wait for GameServer to log on before clients connect by Steam ID.");
        }

        /// <summary>
        /// Drops every client, the host's own included, closes the listen socket and walks the state down.
        /// </summary>
        /// <param name="linkClose">Why the server is stopping, as every client is told.</param>
        /// <returns><see langword="true"/> when the server was running.</returns>
        private bool Stop(LinkClose linkClose)
        {
            if (State is LocalConnectionState.Stopped or LocalConnectionState.Stopping)
                return false;

            SetState(LocalConnectionState.Stopping);

            // The host's own client loses its server with it, as it would over a link, whether or not it had finished pairing.
            UnpairLoopbackClient(linkClose);
            _transport.ClientSocket.OnLoopbackServerStopped(linkClose);

            List<int> connectionIds = new(_steamConnectionsById.Keys);

            foreach (int connectionId in connectionIds)
                DisconnectRemoteClient(connectionId, linkClose, isLingering: false, isQueueReleased: false);

            // Closing the listen socket would close the joining clients too, but without a reason they could read.
            bool isSteamShutDown = NetworkingInterface.IsShutDown();

            foreach (KeyValuePair<HSteamNetConnection, ulong> joiningSteamId in _joiningSteamIds)
            {
                if (!isSteamShutDown)
                    CloseSteamConnection(joiningSteamId.Key, linkClose, isLingering: false);

                _transport.LogClosed(DescribeSteamClient(joiningSteamId.Value), linkClose, isLoopback: false, hasSteamConnection: true);
            }

            // A joining client has not connected either, so it too hears of this close only when it next asks.
            if (_joiningSteamIds.Count > 0)
                HoldListenSocketForRefusal();

            ReleaseListenSocket(isRetiring: true);
            SetState(LocalConnectionState.Stopped);

            // Raised after the server has stopped, and again with the same address once a restarted server is granted it.
            _transport.SetFakeAddress(string.Empty);

            return true;
        }

        /// <summary>
        /// Hands the staged messages to Steam, and closes any link Steam refused reliable data on.
        /// </summary>
        /// <remarks>A reliable message Steam refuses closes its link, because the peers can no longer agree.</remarks>
        private void FlushStagedMessages()
        {
            _sendBatch.Flush();

            List<SteamSendBatch.RefusedSend> refusedSends = _sendBatch.RefusedReliableSends;

            if (refusedSends.Count == 0)
                return;

            foreach (SteamSendBatch.RefusedSend refusedSend in refusedSends)
            {
                HSteamNetConnection steamConnection = refusedSend.SteamConnection;

                // A link this socket closed after staging, or Steam closed and is due to drop, refuses its leftovers; that is not news.
                bool isLinkOpen = _idsBySteamConnection.ContainsKey(steamConnection) && !_departedSteamConnections.Contains(steamConnection);

                if (!isLinkOpen || _refusedSteamConnections.Contains(steamConnection))
                    continue;

                _transport.RefusedReliableSendCount++;
                _refusedSteamConnections.Add(steamConnection);

                NetworkManager.LogError($"Steam refused a reliable message of [{refusedSend.PayloadBytes}] bytes: [{refusedSend.Result}]. The link is closed, because the peers can no longer agree. Raise [{nameof(FishworksTransport.SendBufferSizeBytes)}] above [{_sendBatch.SendBufferBytes}] bytes if the message was larger than that.");
            }

            refusedSends.Clear();

            // Closed only now, since a close flushes again; taken off the end, since that flush can add to the list.
            while (_refusedSteamConnections.Count > 0)
            {
                int lastIndex = _refusedSteamConnections.Count - 1;
                HSteamNetConnection refusedSteamConnection = _refusedSteamConnections[lastIndex];
                _refusedSteamConnections.RemoveAt(lastIndex);

                if (_idsBySteamConnection.TryGetValue(refusedSteamConnection, out int connectionId))
                    DisconnectRemoteClient(connectionId, LinkClose.FromLocal(DisconnectReason.SendRefused), isLingering: false, isQueueReleased: false);
            }
        }

        /// <summary>
        /// Drains every admitted client's messages from the poll group and hands each to FishNet.
        /// </summary>
        /// <param name="steamNetworkingInterface">The interface the server runs on.</param>
        /// <remarks>
        /// Each message is handed over after Steam's receive call has returned, so a handler that kicks a client or stops the server
        /// cannot break Steam's walk; what is left of a dropped client is released unread.
        /// </remarks>
        private void ReceiveMessages(SteamNetworkingInterface steamNetworkingInterface)
        {
            int messageCount;

            do
            {
                messageCount = steamNetworkingInterface.ReceiveMessagesOnPollGroup(_pollGroup, _receivedMessagePointers, SteamMessages.MaximumMessagesPerReceive);

                for (int i = 0; i < messageCount; i++)
                {
                    IntPtr messagePointer = _receivedMessagePointers[i];
                    HSteamNetConnection steamConnection = new((uint)Marshal.ReadInt32(messagePointer, SteamMessages.ConnectionOffset));

                    if (!_idsBySteamConnection.TryGetValue(steamConnection, out int connectionId))
                    {
                        SteamNetworkingMessage_t.Release(messagePointer);

                        continue;
                    }

                    ArraySegment<byte> payload = SteamMessages.TakePayload(messagePointer, ref _receiveBuffer, out Channel channel);
                    _transport.HandleServerReceivedDataArgs(new(payload, channel, connectionId, _transport.Index));
                }
            }
            // A handler that stopped the server has destroyed the poll group.
            while (messageCount == SteamMessages.MaximumMessagesPerReceive && _pollGroup != HSteamNetPollGroup.Invalid);
        }

        /// <summary>
        /// Accepts, admits or drops a client as Steam reported it.
        /// </summary>
        /// <param name="statusChange">The change Steam reported.</param>
        private void ApplyStatusChange(SteamNetConnectionStatusChangedCallback_t statusChange)
        {
            HSteamNetConnection steamConnection = statusChange.m_hConn;

            // A change queued before this server closed the handle describes a link that is already gone.
            if (_closedSteamConnections.Contains(steamConnection))
            {
                if (statusChange.m_info.m_eState is ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_None)
                    _closedSteamConnections.Remove(steamConnection);

                return;
            }

            ulong steamId = statusChange.m_info.m_identityRemote.GetSteamID64();

            switch (statusChange.m_info.m_eState)
            {
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting:
                    AcceptOrRefuse(steamConnection, steamId);
                    break;
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected:
                    _joiningSteamIds.Remove(steamConnection);

                    if (!TryAdmitClient(steamConnection, steamId))
                        Refuse(steamConnection, steamId, LinkClose.FromLocal(DisconnectReason.Refused, text: "The server has no connection id to give the client."));

                    break;
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer:
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally:
                {
                    // A client still joining that drops has not finished connecting, which tells a connect timeout from an idle one.
                    bool isJoining = _joiningSteamIds.Remove(steamConnection);
                    _transport.LogClosed(DescribeSteamClient(steamId), LinkClose.FromSteam(statusChange.m_info, isJoining), isLoopback: false, hasSteamConnection: true);

                    // Steam keeps a closed connection's handle until it is closed locally too; an admitted client keeps it one pass longer.
                    if (!_idsBySteamConnection.ContainsKey(steamConnection))
                        ReleaseSteamConnection(steamConnection);
                    else if (!_departedSteamConnections.Contains(steamConnection))
                        _departedSteamConnections.Add(steamConnection);

                    break;
                }
            }
        }

        /// <summary>
        /// Accepts a client asking to connect, unless it has no SteamID, the server is full or <see cref="FishworksTransport.ConnectingClientFilter"/> refuses it.
        /// </summary>
        /// <param name="steamConnection">The Steam connection asking.</param>
        /// <param name="steamId">Who it is, as Steam authenticated it, or 0 when its identity is not a SteamID.</param>
        private void AcceptOrRefuse(HSteamNetConnection steamConnection, ulong steamId)
        {
            if (steamId == 0)
            {
                Refuse(steamConnection, steamId, LinkClose.FromLocal(DisconnectReason.Refused, text: "The client has no SteamID."));

                return;
            }

            // The host's own client takes one place, and so does each client accepted but still connecting.
            int heldPlaceCount = _steamConnectionsById.Count + _joiningSteamIds.Count + (LoopbackId != ConnectionIdPool.UnsetId ? 1 : 0);

            if (heldPlaceCount >= _transport.GetMaximumClients())
            {
                Refuse(steamConnection, steamId, LinkClose.FromLocal(DisconnectReason.ServerFull));

                return;
            }

            if (!IsAcceptedByFilter(steamId))
            {
                Refuse(steamConnection, steamId, LinkClose.FromLocal(DisconnectReason.Refused));

                return;
            }

            EResult result = NetworkingInterface.AcceptConnection(steamConnection);

            if (result is not EResult.k_EResultOK)
            {
                NetworkManager.LogError($"Steam could not accept a client: [{result}].");
                Refuse(steamConnection, steamId, LinkClose.FromLocal(DisconnectReason.ConnectionProblem, text: "The server could not accept the client."));

                return;
            }

            _joiningSteamIds[steamConnection] = steamId;

            if (!_transport.TryConfigureLanes(NetworkingInterface, steamConnection))
                _sendBatch.MarkSharedLane(steamConnection);
        }

        /// <summary>
        /// Asks <see cref="FishworksTransport.ConnectingClientFilter"/>, if one is set, about a client; one that throws refuses it.
        /// </summary>
        /// <param name="steamId">The client's SteamID64.</param>
        /// <returns><see langword="true"/> when the client may join.</returns>
        private bool IsAcceptedByFilter(ulong steamId)
        {
            FishworksTransport.ConnectingClientFilterHandler connectingClientFilter = _transport.ConnectingClientFilter;

            if (connectingClientFilter is null)
                return true;

            try
            {
                return connectingClientFilter(steamId);
            }
            catch (Exception exception)
            {
                NetworkManager.LogError($"The connecting client filter threw for Steam client [{steamId}], so it was refused: [{exception}].");

                return false;
            }
        }

        /// <summary>
        /// Closes a client's link before FishNet has heard of it, and logs why.
        /// </summary>
        /// <param name="steamConnection">The client's Steam connection.</param>
        /// <param name="steamId">The client's SteamID64.</param>
        /// <param name="linkClose">Why it is refused, as the client is told.</param>
        private void Refuse(HSteamNetConnection steamConnection, ulong steamId, LinkClose linkClose)
        {
            CloseSteamConnection(steamConnection, linkClose, isLingering: false);
            HoldListenSocketForRefusal();

            _transport.LogClosed(DescribeSteamClient(steamId), linkClose, isLoopback: false, hasSteamConnection: true);
        }

        /// <summary>
        /// Notes that a client was just closed before it connected, so a server stopped soon after keeps its listen socket open until
        /// Steam has had the time to tell that client why.
        /// </summary>
        /// <remarks>See <see cref="RetiringListenSocket"/>.</remarks>
        private void HoldListenSocketForRefusal() => _refusalAnswerTimestamp = Stopwatch.GetTimestamp() + RefusalAnswerMilliseconds * Stopwatch.Frequency / 1000;

        /// <summary>
        /// Closes a client's Steam handle with a reason it can read, and remembers it, so a status change queued for it is not acted on after.
        /// </summary>
        /// <param name="steamConnection">The handle to close.</param>
        /// <param name="linkClose">Why it is closed.</param>
        /// <param name="isLingering">True to keep the Steam connection open until what Steam holds for it is delivered.</param>
        private void CloseSteamConnection(HSteamNetConnection steamConnection, LinkClose linkClose, bool isLingering)
        {
            _closedSteamConnections.Add(steamConnection);
            NetworkingInterface.CloseConnection(steamConnection, linkClose.EndReason, linkClose.Text, isLingering);
        }

        /// <summary>
        /// Closes the handle of a link Steam has already closed, which nobody reads a reason from, and remembers it.
        /// </summary>
        /// <param name="steamConnection">The handle to release.</param>
        private void ReleaseSteamConnection(HSteamNetConnection steamConnection)
        {
            _closedSteamConnections.Add(steamConnection);
            NetworkingInterface.CloseConnection(steamConnection, LinkClose.ReleaseEndReason, debug: null, isLingering: false);
        }

        /// <summary>
        /// Gives one link the idle timeout, logging when Steam refuses it.
        /// </summary>
        /// <param name="steamConnection">The link.</param>
        /// <param name="timeoutMilliseconds">The timeout, in milliseconds.</param>
        private void ApplyIdleTimeout(HSteamNetConnection steamConnection, int timeoutMilliseconds)
        {
            if (!NetworkingInterface.SetConnectionConfigValue(steamConnection, ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_TimeoutConnected, timeoutMilliseconds))
                NetworkManager.LogWarning($"Steam did not take the idle timeout of [{timeoutMilliseconds}] milliseconds on a client's link.");
        }

        /// <summary>
        /// Registers a connected client with FishNet and starts receiving its messages.
        /// </summary>
        /// <param name="steamConnection">The Steam connection carrying it.</param>
        /// <param name="steamId">Who it is, as Steam authenticated it.</param>
        /// <returns><see langword="true"/> when the client was given a connection id.</returns>
        /// <remarks>Every map is filled before FishNet is told about the client, because FishNet may send to it from inside that call.</remarks>
        private bool TryAdmitClient(HSteamNetConnection steamConnection, ulong steamId)
        {
            int connectionId = _idPool.Rent();

            if (connectionId == ConnectionIdPool.UnsetId)
                return false;

            _idsBySteamConnection[steamConnection] = connectionId;
            _steamConnectionsById[connectionId] = steamConnection;
            RecordSteamId(connectionId, steamId);

            // Messages that arrived before admission move into the group with the connection, so none are lost.
            NetworkingInterface.SetConnectionPollGroup(steamConnection, _pollGroup);

            _transport.HandleRemoteConnectionState(new(RemoteConnectionState.Started, connectionId, _transport.Index));

            return true;
        }

        /// <summary>
        /// Closes one client's link and tells FishNet it is gone.
        /// </summary>
        /// <param name="connectionId">The client.</param>
        /// <param name="linkClose">Why it is closed, as the client is told.</param>
        /// <param name="isLingering">True to keep the Steam connection open until what Steam holds for it is delivered.</param>
        /// <param name="isQueueReleased">True to hand Steam the reliable messages still waiting for room first.</param>
        /// <returns><see langword="true"/> when the client was connected.</returns>
        /// <remarks>A client whose link Steam already closed was logged then, and only its handle is released here.</remarks>
        private bool DisconnectRemoteClient(int connectionId, LinkClose linkClose, bool isLingering, bool isQueueReleased)
        {
            if (!_steamConnectionsById.Remove(connectionId, out HSteamNetConnection steamConnection))
                return false;

            _idsBySteamConnection.Remove(steamConnection);
            _steamIdsById.TryGetValue(connectionId, out ulong steamId);
            ForgetSteamId(connectionId);
            _kickReasonsById.Remove(connectionId);
            _refusedIds.Remove(connectionId);

            bool isDeparted = _departedSteamConnections.Remove(steamConnection);

            if (!isDeparted)
                _transport.LogClosed(DescribeSteamClient(steamId), linkClose, isLoopback: false, hasSteamConnection: true);

            SteamNetworkingInterface steamNetworkingInterface = NetworkingInterface;

            if (isDeparted && !steamNetworkingInterface.IsShutDown())
            {
                ReleaseSteamConnection(steamConnection);
            }
            else if (!steamNetworkingInterface.IsShutDown())
            {
                if (isQueueReleased)
                    _sendBatch.ReleaseAllQueuedReliableSends(steamConnection);

                // FishNet sends a client its last messages in the same tick it drops it, so they reach Steam before the close.
                FlushStagedMessages();
                CloseSteamConnection(steamConnection, linkClose, isLingering);
            }

            _sendBatch.Discard(steamConnection);

            _transport.HandleRemoteConnectionState(new(RemoteConnectionState.Stopped, connectionId, _transport.Index));
            _idPool.Return(connectionId);

            return true;
        }

        /// <summary>
        /// Closes the handle of a client whose link Steam closed during the previous pass, and tells FishNet it is gone.
        /// </summary>
        /// <param name="steamConnection">The departed client's Steam connection.</param>
        /// <remarks>
        /// The close was logged when Steam reported it. Steam may have shut down in the pass between, which took the handle with it, so
        /// only FishNet is told then.
        /// </remarks>
        private void DropDepartedClient(HSteamNetConnection steamConnection)
        {
            SteamNetworkingInterface steamNetworkingInterface = NetworkingInterface;

            if (!steamNetworkingInterface.IsShutDown())
                ReleaseSteamConnection(steamConnection);

            _sendBatch.Discard(steamConnection);

            if (!_idsBySteamConnection.Remove(steamConnection, out int connectionId))
                return;

            _steamConnectionsById.Remove(connectionId);
            ForgetSteamId(connectionId);
            _kickReasonsById.Remove(connectionId);
            _refusedIds.Remove(connectionId);

            _transport.HandleRemoteConnectionState(new(RemoteConnectionState.Stopped, connectionId, _transport.Index));
            _idPool.Return(connectionId);
        }

        /// <summary>
        /// Closes the listen socket, or keeps it as <see cref="RetiringListenSocket"/>, closes the poll group, and forgets every client.
        /// </summary>
        /// <param name="isRetiring">
        /// True to keep the listen socket open briefly, so the closes just sent to its clients go out and a client just refused is told why.
        /// </param>
        /// <remarks>With Steam shut down the handles died with it, so they are only forgotten.</remarks>
        private void ReleaseListenSocket(bool isRetiring)
        {
            SteamNetworkingInterface steamNetworkingInterface = NetworkingInterface;

            if (!steamNetworkingInterface.IsShutDown())
            {
                if (IsListening && isRetiring)
                {
                    long timestamp = Stopwatch.GetTimestamp();

                    RetiringListenSocket = ListenSocket;
                    _listenSocketRetireTimestamp = Math.Max(timestamp + ListenSocketRetireMilliseconds * Stopwatch.Frequency / 1000, _refusalAnswerTimestamp);
                    _listenSocketRetireLatestTimestamp = timestamp + RefusalAnswerMilliseconds * Stopwatch.Frequency / 1000;
                }
                else if (IsListening)
                {
                    steamNetworkingInterface.CloseListenSocket(ListenSocket);
                }

                if (_pollGroup != HSteamNetPollGroup.Invalid)
                    steamNetworkingInterface.DestroyPollGroup(_pollGroup);
            }

            ListenSocket = HSteamListenSocket.Invalid;
            _pollGroup = HSteamNetPollGroup.Invalid;
            _refusalAnswerTimestamp = 0;

            _idsBySteamConnection.Clear();
            _steamConnectionsById.Clear();
            _steamIdsById.Clear();
            _idsBySteamId.Clear();
            _kickReasonsById.Clear();
            _refusedIds.Clear();
            _departedSteamConnections.Clear();
            _joiningSteamIds.Clear();
            _refusedSteamConnections.Clear();
            _closedSteamConnections.Clear();
            _sendBatch.Clear();
            _fromHostClient.Clear();
            _transport.ServerStatusChanges.Clear();
            _transport.FakeIpResults.Clear();
        }

        /// <summary>
        /// Records a client's SteamID64 in both lookups.
        /// </summary>
        /// <param name="connectionId">The client.</param>
        /// <param name="steamId">Its SteamID64.</param>
        private void RecordSteamId(int connectionId, ulong steamId)
        {
            _steamIdsById[connectionId] = steamId;
            _idsBySteamId[steamId] = connectionId;
        }

        /// <summary>
        /// Forgets a client's SteamID64 in both lookups, leaving the reverse one alone when another link of the same player holds it.
        /// </summary>
        /// <param name="connectionId">The client.</param>
        /// <remarks>When the reverse lookup pointed at this client and another link of the same SteamID64 is still connected, it is pointed at that one instead.</remarks>
        private void ForgetSteamId(int connectionId)
        {
            if (!_steamIdsById.Remove(connectionId, out ulong steamId) || !_idsBySteamId.TryGetValue(steamId, out int recordedConnectionId) || recordedConnectionId != connectionId)
                return;

            _idsBySteamId.Remove(steamId);

            foreach (KeyValuePair<int, ulong> steamIdById in _steamIdsById)
            {
                if (steamIdById.Value != steamId)
                    continue;

                _idsBySteamId[steamId] = steamIdById.Key;

                break;
            }
        }

        /// <summary>
        /// Records the server's local state and tells FishNet, unless it is already in that state.
        /// </summary>
        /// <param name="state">The new state.</param>
        private void SetState(LocalConnectionState state)
        {
            if (State == state)
                return;

            State = state;
            _transport.HandleServerConnectionState(new(state, _transport.Index));
        }

        /// <summary>
        /// Names a remote client for a close log.
        /// </summary>
        /// <param name="steamId">The client's SteamID64.</param>
        /// <returns>The name, such as <c>Steam client [76561198012345678]</c>.</returns>
        private static string DescribeSteamClient(ulong steamId) => $"Steam client [{steamId}]";
    }
}
#endif
