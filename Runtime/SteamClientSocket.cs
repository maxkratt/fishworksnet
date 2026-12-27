// Matches Steamworks.NET's own platform check, so this compiles out wherever Steamworks.NET does, and not only when it is missing.
#if FISHWORKS_STEAMWORKS && !DISABLESTEAMWORKS && (UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || UNITY_ANDROID || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX)
#define FISHWORKS_STEAMWORKS_ENABLED
#endif
#if FISHWORKS_STEAMWORKS_ENABLED
using System;
using System.Collections.Generic;
using System.Diagnostics;
using FishNet.Managing;
using FishNet.Transporting;
using Steamworks;

namespace Fishworks.NET
{
    /// <summary>
    /// The client half of <see cref="FishworksTransport"/>: one Steam link, over the user's interface, to the server that
    /// <see cref="FishworksTransport.Addressing"/> names by <see cref="FishworksTransport.RemoteSteamId"/> or
    /// <see cref="FishworksTransport.RemoteAddress"/>, or a pairing with this peer's own server in process.
    /// </summary>
    /// <remarks>
    /// Steam reports status changes from the game's callback pump, so they are queued and applied on FishNet's incoming pass. A link
    /// Steam closed is dropped one pass later, so the messages the server sent just before closing are still read.
    /// </remarks>
    internal sealed class SteamClientSocket
    {
        /// <summary>
        /// The client's local state, as FishNet was last told it.
        /// </summary>
        public LocalConnectionState State { get; private set; } = LocalConnectionState.Stopped;
        /// <summary>
        /// True while this client is the host's own, paired with this peer's server in process rather than over Steam.
        /// </summary>
        public bool IsLoopback { get; private set; }
        /// <summary>
        /// The transport this socket belongs to, which holds the settings it reads.
        /// </summary>
        private readonly FishworksTransport _transport;
        /// <summary>
        /// The messages built this tick, handed to the user's interface at the next flush.
        /// </summary>
        private readonly SteamSendBatch _sendBatch = new();
        /// <summary>
        /// The packets this peer's own server sent the host's client, handed to FishNet on the next incoming pass.
        /// </summary>
        private readonly LoopbackQueue _fromServer = new();
        /// <summary>
        /// Message pointers Steam fills on each receive.
        /// </summary>
        private readonly IntPtr[] _receivedMessagePointers = new IntPtr[SteamMessages.MaximumMessagesPerReceive];
        /// <summary>
        /// The buffer each received payload is copied into before FishNet reads it, grown to the longest message seen.
        /// </summary>
        private byte[] _receiveBuffer = new byte[FishworksTransport.ReliableMaximumTransmissionUnit];
        /// <summary>
        /// The client's link to the server, or <see cref="HSteamNetConnection.Invalid"/> while it has none.
        /// </summary>
        private HSteamNetConnection _steamConnection = HSteamNetConnection.Invalid;
        /// <summary>
        /// True while the client is starting but holds its dial until Steam's network config has settled.
        /// </summary>
        /// <remarks>
        /// Every addressing holds, IP address included, since a link by IP address checks certificates too.
        /// A process that dials straight after Steam starts knows only Steam's built-in certificate authorities, so it refuses a server
        /// whose certificate a newer one signed (<c>k_ESteamNetConnectionEnd_Remote_BadCert</c>, "CA key ... is not known to us").
        /// </remarks>
        private bool _isDialHeld;
        /// <summary>
        /// The <see cref="Stopwatch"/> timestamp at which a held dial gives up waiting for Steam's network config.
        /// </summary>
        private long _dialHoldDeadlineTimestamp;
        /// <summary>
        /// True when the server has closed the client's link and the drop is due on the next incoming pass.
        /// </summary>
        /// <remarks>
        /// Steam still hands over what arrived before a close until the connection is closed locally, and the host's own client still
        /// holds what its server sent before a kick. The drop waits a pass so those messages reach FishNet before it hears the link has gone.
        /// </remarks>
        private bool _isLinkDropDue;
        /// <summary>
        /// Why the server closed the link, while <see cref="_isLinkDropDue"/> is set.
        /// </summary>
        private LinkClose _linkDropClose;
        /// <summary>
        /// True while a message from the server is being handed to FishNet.
        /// </summary>
        private bool _isHandingOver;
        /// <summary>
        /// True while the client is stopping and keeps its link open briefly, to read the server's close if one is on its way.
        /// </summary>
        /// <remarks>
        /// A server stopping sends FishNet's disconnect message and then closes every link. FishNet stops the client on that message,
        /// which Steam hands over before it has taken the close behind it, so a stop made during a hand-over waits for the close to read
        /// the server's reason. See <see cref="PeerCloseWaitMilliseconds"/>.
        /// </remarks>
        private bool _isAwaitingPeerClose;
        /// <summary>
        /// The <see cref="Stopwatch"/> timestamp at which a stop waiting for the server's close takes it as this client leaving.
        /// </summary>
        private long _peerCloseDeadlineTimestamp;
        /// <summary>
        /// The packet loss <see cref="GetPacketLoss"/> last read from Steam.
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
        /// How long a read of the packet loss is kept before Steam is asked again, in <see cref="Stopwatch"/> ticks.
        /// </summary>
        private static readonly long PacketLossRefreshTicks = Stopwatch.Frequency / 2;
        /// <summary>
        /// How long a stop made while a message from the server is handed over waits for the server's close, in milliseconds.
        /// </summary>
        /// <remarks>
        /// The server sends its close straight after its last message, so it normally arrives within a frame or two. A close lost on the
        /// way and resent later than this reads as this client leaving.
        /// </remarks>
        private const int PeerCloseWaitMilliseconds = 500;
        /// <summary>
        /// How long a client waits for Steam's network config when <see cref="FishworksTransport.ConnectingTimeoutSeconds"/> keeps Steam's own value, in seconds.
        /// </summary>
        /// <remarks>Steam's own connect timeout, so the wait and the connect share one figure either way.</remarks>
        private const int DefaultConnectingTimeoutSeconds = 10;

        /// <summary>
        /// Creates a new instance.
        /// </summary>
        /// <param name="transport">The transport this socket belongs to.</param>
        public SteamClientSocket(FishworksTransport transport)
        {
            _transport = transport;
            _sendBatch.Transport = transport;
        }

        /// <summary>
        /// Joins this peer's own server in process when it runs one, otherwise starts connecting to the server
        /// <see cref="FishworksTransport.RemoteSteamId"/> or <see cref="FishworksTransport.RemoteAddress"/> names.
        /// </summary>
        /// <returns><see langword="true"/> when the start began; the link is still connecting when this returns.</returns>
        /// <remarks>
        /// The dial is held until Steam's network config has settled, and <see cref="IterateIncoming"/> makes it once it has.
        /// </remarks>
        public bool Start()
        {
            // A restart cuts short a stop still waiting for the server's close.
            if (_isAwaitingPeerClose)
                EndPeerCloseWait(isForced: true);

            if (State is not LocalConnectionState.Stopped)
                return false;

            _isLinkDropDue = false;
            _packetLoss = 0f;
            _packetLossTimestamp = 0L;
            _fromServer.Clear();

            // A peer running its own server only ever joins that server, so a target left from an earlier join is ignored rather than dialled.
            if (_transport.ServerSocket.State is LocalConnectionState.Started)
            {
                if (!IsTargetingSelf())
                    NetworkManager.LogWarning($"Ignoring the target [{DescribeTarget()}] because this peer is running a server, whose own client joins it. Stop the server first to join another.");

                return StartLoopback();
            }

            if (IsTargetingSelf())
            {
                string remoteName = _transport.Addressing is FishworksAddressing.SteamId ? nameof(FishworksTransport.RemoteSteamId) : nameof(FishworksTransport.RemoteAddress);
                string remoteKind = _transport.Addressing is FishworksAddressing.SteamId ? "SteamID64" : "address";

                NetworkManager.LogError($"No server to join. Set [{remoteName}], or call SetClientAddress, with the server's {remoteKind}, or start this peer's server first.");

                return false;
            }

            if (!_transport.TryPrepareSteam(SteamNetworkingInterface.Client))
                return false;

            _transport.ClientStatusChanges.Clear();

            SetState(LocalConnectionState.Starting);

            // Cleared before the status is read, so a change raised after the read is still queued and not dropped.
            _transport.RelayNetworkStatuses.Clear();
            SteamNetworkingUtils.GetRelayNetworkStatus(out SteamRelayNetworkStatus_t relayNetworkStatus);

            // Every addressing waits, IP address included: the config carries the certificate authorities that sign the server's certificate.
            if (IsNetworkConfigSettled(relayNetworkStatus.m_eAvailNetworkConfig))
                return Dial();

            _isDialHeld = true;
            _dialHoldDeadlineTimestamp = Stopwatch.GetTimestamp() + GetConnectingTimeoutSeconds() * Stopwatch.Frequency;
            NetworkManager.Log($"Waiting for Steam's network config before connecting to [{DescribeTarget()}].");

            return true;
        }

        /// <summary>
        /// Leaves the server, or unpairs from this peer's own, and walks the state down.
        /// </summary>
        /// <returns><see langword="true"/> when the client was running.</returns>
        /// <remarks>
        /// A link the server already closed reports the server's reason, even before its status change has been applied, rather than
        /// reading as this client leaving. A stop made while a message from the server is handed over, as FishNet's is on the server's
        /// disconnect message, raises Stopping at once but waits for the server's close before it reports Stopped; a second stop ends
        /// that wait at once.
        /// </remarks>
        public bool Stop()
        {
            if (_isAwaitingPeerClose)
            {
                EndPeerCloseWait(isForced: true);

                return true;
            }

            if (State is LocalConnectionState.Stopped or LocalConnectionState.Stopping)
                return false;

            if (_isLinkDropDue)
                return Stop(_linkDropClose);

            if (TryReadPeerClose(out LinkClose peerClose))
                return Stop(peerClose);

            if (_isHandingOver && State is LocalConnectionState.Started)
            {
                BeginPeerCloseWait();

                return true;
            }

            // FishNet stops the host's own client from inside the server's Stopping event, before the server unpairs it.
            if (IsLoopback && _transport.ServerSocket.State is LocalConnectionState.Stopping or LocalConnectionState.Stopped)
                return Stop(LinkClose.FromLocal(DisconnectReason.ServerStopped));

            return Stop(LinkClose.FromLocal(DisconnectReason.ClientStopped));
        }

        /// <summary>
        /// Stages a packet for the server, to go out at the next flush, or hands it to this peer's own server in process.
        /// </summary>
        /// <param name="channelId">The channel FishNet asked for.</param>
        /// <param name="segment">The packet, which FishNet reuses once this returns.</param>
        public void Send(byte channelId, ArraySegment<byte> segment)
        {
            _transport.RecordPacketSize(channelId, segment.Count);

            if (State is not LocalConnectionState.Started || _isLinkDropDue)
                return;

            Channel channel = SteamMessages.ToChannel(channelId);

            if (IsLoopback)
            {
                _transport.ServerSocket.EnqueueFromHostClient(segment, channel);

                return;
            }

            // Allocating a message throws once Steam is down; the next incoming pass stops the client.
            if (SteamNetworkingInterface.Client.IsShutDown())
                return;

            _sendBatch.Stage(_steamConnection, segment, channel is Channel.Reliable);
        }

        /// <summary>
        /// Queues a packet this peer's own server sent its host client, for the next incoming pass.
        /// </summary>
        /// <param name="segment">The packet, which FishNet reuses once this returns.</param>
        /// <param name="channel">The channel it was sent on.</param>
        public void EnqueueFromServer(ArraySegment<byte> segment, Channel channel)
        {
            if (IsLoopback && State is LocalConnectionState.Started)
                _fromServer.Enqueue(segment, channel);
        }

        /// <summary>
        /// Drops a link the server closed during the previous pass, makes a held dial once Steam's network config has settled or gives
        /// up on it, applies the client's Steam status changes, then hands FishNet every message the server sent. A stop waiting for the
        /// server's close ends once the close arrives or the wait runs out.
        /// </summary>
        public void IterateIncoming()
        {
            // FishNet iterates the client every frame whatever its state, so a stopping client still gets here.
            if (_isAwaitingPeerClose)
            {
                EndPeerCloseWait(isForced: false);

                return;
            }

            if (State is LocalConnectionState.Stopped or LocalConnectionState.Stopping)
                return;

            if (IsLoopback)
            {
                IterateLoopbackIncoming();

                return;
            }

            if (_isLinkDropDue)
            {
                Stop(_linkDropClose);

                return;
            }

            while (_transport.RelayNetworkStatuses.TryDequeue(out SteamRelayNetworkStatus_t relayNetworkStatus))
            {
                if (!_isDialHeld || !IsNetworkConfigSettled(relayNetworkStatus.m_eAvailNetworkConfig))
                    continue;

                _isDialHeld = false;

                if (!Dial())
                    return;
            }

            /* Steam raises nothing when its network config never arrives, so a held dial gives up once the connecting timeout has passed.
             * This compares two numbers each pass while the dial is held, the only time it can be. */
            if (_isDialHeld && Stopwatch.GetTimestamp() >= _dialHoldDeadlineTimestamp)
            {
                Stop(LinkClose.FromLocal(DisconnectReason.ConnectingTimedOut, text: $"Steam's network config did not arrive within {GetConnectingTimeoutSeconds()} seconds."));

                return;
            }

            while (_transport.ClientStatusChanges.TryDequeue(out SteamNetConnectionStatusChangedCallback_t statusChange))
                ApplyStatusChange(statusChange);

            if (_steamConnection == HSteamNetConnection.Invalid)
                return;

            // As on the server, a Steam shut down under a live link has dropped it.
            if (SteamNetworkingInterface.Client.IsShutDown())
            {
                NetworkManager.LogWarning("Steam was shut down while the Fishworks.NET client was connected, so the client stopped.");
                Stop(LinkClose.FromLocal(DisconnectReason.SteamShutDown));

                return;
            }

            ReceiveMessages();
        }

        /// <summary>
        /// Hands Steam the tick's staged messages, and closes the link if Steam refused reliable data on it.
        /// </summary>
        /// <remarks>A reliable message Steam refuses closes the link, because the peers can no longer agree. The host's own client sends nothing through Steam.</remarks>
        public void IterateOutgoing()
        {
            if (State is not LocalConnectionState.Started || IsLoopback)
                return;

            _sendBatch.Flush();

            List<SteamSendBatch.RefusedSend> refusedSends = _sendBatch.RefusedReliableSends;

            if (refusedSends.Count == 0)
                return;

            bool isLinkRefused = false;

            foreach (SteamSendBatch.RefusedSend refusedSend in refusedSends)
            {
                // A link Steam closed and is due to drop refuses its leftovers; that is not news.
                if (isLinkRefused || refusedSend.SteamConnection != _steamConnection || _isLinkDropDue)
                    continue;

                isLinkRefused = true;
                _transport.RefusedReliableSendCount++;

                NetworkManager.LogError($"Steam refused a reliable message of [{refusedSend.PayloadBytes}] bytes: [{refusedSend.Result}]. The link is closed, because the peers can no longer agree. Raise [{nameof(FishworksTransport.SendBufferSizeBytes)}] above [{_sendBatch.SendBufferBytes}] bytes if the message was larger than that.");
            }

            refusedSends.Clear();

            if (isLinkRefused)
                Stop(LinkClose.FromLocal(DisconnectReason.SendRefused));
        }

        /// <summary>
        /// Gives the client's open link the transport's current idle timeout.
        /// </summary>
        /// <remarks>A link opened later takes it from the connect options instead.</remarks>
        public void ApplyIdleTimeout()
        {
            SteamNetworkingInterface steamNetworkingInterface = SteamNetworkingInterface.Client;

            if (_steamConnection == HSteamNetConnection.Invalid || steamNetworkingInterface.IsShutDown() || !_transport.TryGetIdleTimeoutMilliseconds(steamNetworkingInterface, out int timeoutMilliseconds))
                return;

            if (!steamNetworkingInterface.SetConnectionConfigValue(_steamConnection, ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_TimeoutConnected, timeoutMilliseconds))
                NetworkManager.LogWarning($"Steam did not take the idle timeout of [{timeoutMilliseconds}] milliseconds on the link to the server.");
        }

        /// <summary>
        /// Reads Steam's live status of the client's link to the server.
        /// </summary>
        /// <param name="linkStatus">The status.</param>
        /// <returns><see langword="true"/> when the client has a Steam link and Steam reported it.</returns>
        public bool TryGetLinkStatus(out SteamLinkStatus linkStatus)
        {
            if (!FishworksTransport.TryReadLinkStatus(SteamNetworkingInterface.Client, _steamConnection, out linkStatus))
                return false;

            linkStatus = linkStatus.WithQueuedReliableBytes(_sendBatch.GetQueuedReliableBytes(_steamConnection));

            return true;
        }

        /// <summary>
        /// Gets the identity of the server this client is linked to over Steam.
        /// </summary>
        /// <param name="identity">The server's identity, as Steam reports it; a SteamID for a Steam ID link, an address otherwise.</param>
        /// <returns><see langword="true"/> when the client has a Steam link to read it from; a client paired in process has none.</returns>
        internal bool TryGetServerIdentity(out SteamNetworkingIdentity identity)
        {
            identity = default;

            if (_steamConnection == HSteamNetConnection.Invalid || SteamNetworkingInterface.Client.IsShutDown() || !SteamNetworkingInterface.Client.GetConnectionInfo(_steamConnection, out SteamNetConnectionInfo_t connectionInfo))
                return false;

            identity = connectionInfo.m_identityRemote;

            return true;
        }

        /// <summary>
        /// Gets the share of packets lost on the way from the server.
        /// </summary>
        /// <returns>The loss, from 0 to 1, or 0 while Steam has not measured the link.</returns>
        /// <remarks>Steam is asked at most twice a second; a read in between returns the last answer.</remarks>
        public float GetPacketLoss()
        {
            long timestamp = Stopwatch.GetTimestamp();

            if (_packetLossTimestamp != 0L && timestamp - _packetLossTimestamp < PacketLossRefreshTicks)
                return _packetLoss;

            SteamNetworkingInterface steamNetworkingInterface = SteamNetworkingInterface.Client;
            float localQuality = -1f;

            if (_steamConnection != HSteamNetConnection.Invalid && !steamNetworkingInterface.IsShutDown() && steamNetworkingInterface.GetConnectionRealTimeStatus(_steamConnection, out SteamNetConnectionRealTimeStatus_t realTimeStatus) is EResult.k_EResultOK)
                localQuality = realTimeStatus.m_flConnectionQualityLocal;

            _packetLoss = localQuality < 0f ? 0f : 1f - localQuality;
            _packetLossTimestamp = timestamp;

            return _packetLoss;
        }

        /// <summary>
        /// Called by this peer's server as it stops: the host's own client loses its server with it.
        /// </summary>
        /// <param name="linkClose">Why the server stopped.</param>
        /// <remarks>The server has already unpaired this client, so only this side is left to walk down, at once, as FishNet expects of a server stop.</remarks>
        public void OnLoopbackServerStopped(LinkClose linkClose)
        {
            if (IsLoopback)
                Stop(linkClose);
        }

        /// <summary>
        /// Called by this peer's server as it drops the host's own client: the client hands FishNet what the server sent it first, then
        /// stops on its next incoming pass. The server has already unpaired it.
        /// </summary>
        /// <param name="linkClose">Why the server dropped it.</param>
        public void OnLoopbackKicked(LinkClose linkClose)
        {
            if (!IsLoopback)
                return;

            _isLinkDropDue = true;
            _linkDropClose = linkClose;
        }

        /// <summary>
        /// Records why the client is stopping, ends its link or pairing, and walks the state down.
        /// </summary>
        /// <param name="linkClose">Why the client is stopping.</param>
        /// <returns><see langword="true"/> when the client was running.</returns>
        private bool Stop(LinkClose linkClose)
        {
            if (State is LocalConnectionState.Stopped or LocalConnectionState.Stopping)
                return false;

            // Recorded first, so a handler of FishNet's state change reads why.
            _transport.RecordClientDisconnect(linkClose, isLoopback: IsLoopback, hasSteamConnection: _steamConnection != HSteamNetConnection.Invalid);

            SetState(LocalConnectionState.Stopping);

            _isDialHeld = false;

            if (IsLoopback)
                ReleaseLoopback(linkClose);
            else
                CloseSteamConnection(linkClose);

            SetState(LocalConnectionState.Stopped);

            return true;
        }

        /// <summary>
        /// Walks the client to Stopping and keeps its link open, so the next incoming passes can read the server's close if one is on its way.
        /// </summary>
        /// <remarks>
        /// What FishNet already sent goes to Steam now, as it would on any stop. Nothing more is received: Steam releases what is left
        /// unread when the link closes.
        /// </remarks>
        private void BeginPeerCloseWait()
        {
            // Set before FishNet is told about the stop, so a handler that restarts or stops the client again ends the wait first.
            _isAwaitingPeerClose = true;
            _peerCloseDeadlineTimestamp = Stopwatch.GetTimestamp() + PeerCloseWaitMilliseconds * Stopwatch.Frequency / 1000;
            _isDialHeld = false;

            _transport.ClearClientDisconnect();

            if (!SteamNetworkingInterface.Client.IsShutDown())
                _sendBatch.Flush();

            SetState(LocalConnectionState.Stopping);
        }

        /// <summary>
        /// Finishes a stop that waited for the server's close: with the server's reason once Steam reports the close, otherwise as this
        /// client leaving once the wait has run out or is cut short.
        /// </summary>
        /// <param name="isForced">True to finish now even with no close yet, for a restart, a second stop or a shut down.</param>
        /// <remarks>This compares two numbers and reads the link's status each pass while the wait lasts, the only time it can.</remarks>
        private void EndPeerCloseWait(bool isForced)
        {
            LinkClose linkClose;

            if (TryReadPeerClose(out LinkClose peerClose))
                linkClose = peerClose;
            else if (isForced || SteamNetworkingInterface.Client.IsShutDown() || Stopwatch.GetTimestamp() >= _peerCloseDeadlineTimestamp)
                linkClose = LinkClose.FromLocal(DisconnectReason.ClientStopped);
            else
                return;

            _isAwaitingPeerClose = false;

            _transport.RecordClientDisconnect(linkClose, isLoopback: false, hasSteamConnection: _steamConnection != HSteamNetConnection.Invalid);
            CloseSteamConnection(linkClose);

            SetState(LocalConnectionState.Stopped);
        }

        /// <summary>
        /// Starts as the host's own client, to be paired with this peer's server on the next incoming pass.
        /// </summary>
        /// <returns><see langword="true"/>.</returns>
        private bool StartLoopback()
        {
            IsLoopback = true;

            // Started on the next incoming pass, as a link would be, and only then paired, so FishNet sees the client start before the server admits it.
            SetState(LocalConnectionState.Starting);

            return true;
        }

        /// <summary>
        /// Pairs the host's own client once it is starting, then hands FishNet what the server sent it and stops it after a drop.
        /// </summary>
        private void IterateLoopbackIncoming()
        {
            if (State is LocalConnectionState.Starting)
            {
                SteamServerSocket serverSocket = _transport.ServerSocket;

                if (serverSocket.State is not LocalConnectionState.Started)
                {
                    Stop(LinkClose.FromLocal(DisconnectReason.ServerStopped));

                    return;
                }

                SetState(LocalConnectionState.Started);

                // A handler of the Started state may have stopped this client, which must not leave it paired.
                if (!IsLoopback || State is not LocalConnectionState.Started)
                    return;

                if (!serverSocket.TryPairLoopbackClient(FishworksTransport.GetOwnSteamId()))
                    Stop(LinkClose.FromLocal(DisconnectReason.Refused, text: "The server has no connection id to give its own client."));

                return;
            }

            // A handler may stop this client, which ends the walk.
            while (IsLoopback && State is LocalConnectionState.Started && _fromServer.TryDequeue(out ArraySegment<byte> segment, out Channel channel))
            {
                _transport.HandleClientReceivedDataArgs(new(segment, channel, _transport.Index));
                LoopbackQueue.Release(segment);
            }

            if (_isLinkDropDue)
                Stop(_linkDropClose);
        }

        /// <summary>
        /// Ends the in-process pairing, telling this peer's server its own client left unless it already knows.
        /// </summary>
        /// <param name="linkClose">Why the client left, for the server's log.</param>
        private void ReleaseLoopback(LinkClose linkClose)
        {
            IsLoopback = false;
            _isLinkDropDue = false;
            _fromServer.Clear();

            _transport.ServerSocket.UnpairLoopbackClient(linkClose);
        }

        /// <summary>
        /// Opens the client's Steam link, or walks the client back down when Steam refuses.
        /// </summary>
        /// <returns><see langword="true"/> when Steam took the dial; the link is still connecting when this returns.</returns>
        private bool Dial()
        {
            SteamNetworkingConfigValue_t[] options = _transport.CreateOptions();
            _sendBatch.SendBufferBytes = _transport.GetSendBufferBytes();

            if (_transport.Addressing is FishworksAddressing.SteamId)
            {
                SteamNetworkingIdentity serverIdentity = new();
                serverIdentity.SetSteamID64(_transport.RemoteSteamId);

                _steamConnection = SteamNetworkingSockets.ConnectP2P(ref serverIdentity, _transport.GetPort(), options.Length, options);
            }
            else
            {
                string remoteAddress = _transport.RemoteAddress;

                if (!FishworksTransport.TryParseIpAddress(remoteAddress, _transport.GetPort(), out SteamNetworkingIPAddr serverIpAddress))
                {
                    NetworkManager.LogError($"[{remoteAddress}] is not an IP address, such as 203.0.113.7, 203.0.113.7:27015 or [::1]:27015. Host names are not looked up.");
                    Stop(LinkClose.FromLocal(DisconnectReason.ConnectionProblem, text: "The server address could not be read."));

                    return false;
                }

                _steamConnection = SteamNetworkingInterface.Client.ConnectByIPAddress(ref serverIpAddress, options);
            }

            if (_steamConnection != HSteamNetConnection.Invalid)
            {
                if (!_transport.TryConfigureLanes(SteamNetworkingInterface.Client, _steamConnection))
                    _sendBatch.MarkSharedLane(_steamConnection);

                return true;
            }

            NetworkManager.LogError($"Steam refused to connect to [{DescribeTarget()}].");
            Stop(LinkClose.FromLocal(DisconnectReason.ConnectionProblem, text: "Steam refused to open the link."));

            return false;
        }

        /// <summary>
        /// Drains the server's messages from the link and hands each to FishNet.
        /// </summary>
        /// <remarks>
        /// Each message is handed over after Steam's receive call has returned, so a handler that stops the client cannot break Steam's
        /// walk; what is left then is released unread.
        /// </remarks>
        private void ReceiveMessages()
        {
            int messageCount;

            do
            {
                messageCount = SteamNetworkingInterface.Client.ReceiveMessagesOnConnection(_steamConnection, _receivedMessagePointers, SteamMessages.MaximumMessagesPerReceive);

                /* Steam delivers messages only on a connected link, but its Connected status change is raised from the game's callback
                 * pump, which can run after this receive. Left starting, the client would drop what the server sent. */
                if (messageCount > 0 && State is LocalConnectionState.Starting)
                    SetState(LocalConnectionState.Started);

                for (int i = 0; i < messageCount; i++)
                {
                    IntPtr messagePointer = _receivedMessagePointers[i];

                    if (State is not LocalConnectionState.Started)
                    {
                        SteamNetworkingMessage_t.Release(messagePointer);

                        continue;
                    }

                    ArraySegment<byte> payload = SteamMessages.TakePayload(messagePointer, ref _receiveBuffer, out Channel channel);

                    // Marked so a stop FishNet makes on the message, such as on the server's disconnect message, waits for the server's close.
                    _isHandingOver = true;

                    try
                    {
                        _transport.HandleClientReceivedDataArgs(new(payload, channel, _transport.Index));
                    }
                    finally
                    {
                        _isHandingOver = false;
                    }
                }
            }
            // A handler that stopped the client has closed the link, or is waiting for the server's close; what is left stays unread.
            while (messageCount == SteamMessages.MaximumMessagesPerReceive && State is LocalConnectionState.Started);
        }

        /// <summary>
        /// Walks the client up, or marks its link for dropping with the reason, as Steam reported it.
        /// </summary>
        /// <param name="statusChange">The change Steam reported.</param>
        private void ApplyStatusChange(SteamNetConnectionStatusChangedCallback_t statusChange)
        {
            // A change for a link this client has since closed or replaced.
            if (statusChange.m_hConn != _steamConnection)
                return;

            switch (statusChange.m_info.m_eState)
            {
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected:
                    if (State is LocalConnectionState.Starting)
                        SetState(LocalConnectionState.Started);

                    break;
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer:
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally:
                    _linkDropClose = LinkClose.FromSteam(statusChange.m_info, isConnecting: State is LocalConnectionState.Starting);
                    _isLinkDropDue = true;

                    break;
            }
        }

        /// <summary>
        /// Reads whether Steam has already closed the client's link, and why, before its status change has been applied.
        /// </summary>
        /// <param name="linkClose">Why Steam closed it.</param>
        /// <returns><see langword="true"/> when the link exists and Steam reports it closed.</returns>
        /// <remarks>
        /// FishNet stops its client on the server's disconnect message, which can arrive in the same pass as the close behind it; the
        /// close's reason is still the server's.
        /// </remarks>
        private bool TryReadPeerClose(out LinkClose linkClose)
        {
            linkClose = default;

            if (IsLoopback || _steamConnection == HSteamNetConnection.Invalid || SteamNetworkingInterface.Client.IsShutDown())
                return false;

            if (!SteamNetworkingInterface.Client.GetConnectionInfo(_steamConnection, out SteamNetConnectionInfo_t connectionInfo))
                return false;

            if (connectionInfo.m_eState is not (ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer or ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally))
                return false;

            linkClose = LinkClose.FromSteam(connectionInfo, isConnecting: State is LocalConnectionState.Starting);

            return true;
        }

        /// <summary>
        /// Closes the client's Steam link, if it has one.
        /// </summary>
        /// <param name="linkClose">Why the client is stopping.</param>
        /// <remarks>
        /// A close this client chooses hands Steam everything FishNet already sent and lingers until Steam has delivered it, so a reliable
        /// message sent before the stop still reaches the server, which hears the close only after it. The handle is released at once
        /// either way, so a rejoin opens a new link straight away. A link the server or Steam already closed is only released.
        /// </remarks>
        private void CloseSteamConnection(LinkClose linkClose)
        {
            SteamNetworkingInterface steamNetworkingInterface = SteamNetworkingInterface.Client;

            if (_steamConnection != HSteamNetConnection.Invalid && !steamNetworkingInterface.IsShutDown())
            {
                if (linkClose.IsLocal)
                {
                    _sendBatch.ReleaseAllQueuedReliableSends(_steamConnection);
                    _sendBatch.Flush();

                    steamNetworkingInterface.CloseConnection(_steamConnection, linkClose.EndReason, linkClose.Text, isLingering: true);
                }
                else
                {
                    steamNetworkingInterface.CloseConnection(_steamConnection, LinkClose.ReleaseEndReason, debug: null, isLingering: false);
                }
            }

            _sendBatch.Discard(_steamConnection);
            _sendBatch.Clear();

            _steamConnection = HSteamNetConnection.Invalid;
            _isLinkDropDue = false;
        }

        /// <summary>
        /// Checks whether the client is aimed at this peer: no SteamID, or no address for the other addressings, set, or this peer's own SteamID.
        /// </summary>
        /// <returns><see langword="true"/> when only this peer's own server could be joined.</returns>
        private bool IsTargetingSelf()
        {
            if (_transport.Addressing is not FishworksAddressing.SteamId)
                return string.IsNullOrWhiteSpace(_transport.RemoteAddress);

            ulong remoteSteamId = _transport.RemoteSteamId;

            return remoteSteamId == FishworksTransport.UnsetSteamId || remoteSteamId == FishworksTransport.GetOwnSteamId();
        }

        /// <summary>
        /// Gets how long a link may spend connecting, from the transport's setting or Steam's own value.
        /// </summary>
        /// <returns>The timeout, in seconds.</returns>
        private int GetConnectingTimeoutSeconds()
        {
            int connectingTimeoutSeconds = _transport.ConnectingTimeoutSeconds;

            return connectingTimeoutSeconds > 0 ? connectingTimeoutSeconds : DefaultConnectingTimeoutSeconds;
        }

        /// <summary>
        /// Describes where the client is connecting, for a log.
        /// </summary>
        /// <returns>The target.</returns>
        private string DescribeTarget() => _transport.Addressing is FishworksAddressing.SteamId ? $"SteamID {_transport.RemoteSteamId} on virtual port {_transport.GetPort()}" : $"{_transport.Addressing} {_transport.RemoteAddress}";

        /// <summary>
        /// Records the client's local state and tells FishNet, unless it is already in that state.
        /// </summary>
        /// <param name="state">The new state.</param>
        private void SetState(LocalConnectionState state)
        {
            if (State == state)
                return;

            State = state;
            _transport.HandleClientConnectionState(new(state, _transport.Index));
        }

        /// <summary>
        /// Checks whether Steam has finished trying to fetch its network config, whether or not it succeeded.
        /// </summary>
        /// <param name="networkConfigAvailability">The network config's availability.</param>
        /// <returns><see langword="true"/> when a dial no longer gains anything by waiting.</returns>
        /// <remarks>A fetch that failed dials anyway, so Steam reports why the link could not open rather than the client waiting forever.</remarks>
        private static bool IsNetworkConfigSettled(ESteamNetworkingAvailability networkConfigAvailability)
        {
            return networkConfigAvailability is ESteamNetworkingAvailability.k_ESteamNetworkingAvailability_Current or ESteamNetworkingAvailability.k_ESteamNetworkingAvailability_Failed or ESteamNetworkingAvailability.k_ESteamNetworkingAvailability_CannotTry or ESteamNetworkingAvailability.k_ESteamNetworkingAvailability_Previously;
        }
    }
}
#endif
