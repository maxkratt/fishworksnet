// Matches Steamworks.NET's own platform check, so this compiles out wherever Steamworks.NET does, and not only when it is missing.
#if FISHWORKS_STEAMWORKS && !DISABLESTEAMWORKS && (UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || UNITY_ANDROID || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX)
#define FISHWORKS_STEAMWORKS_ENABLED
#endif
#if FISHWORKS_STEAMWORKS_ENABLED
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using FishNet.Managing;
using FishNet.Transporting;
using Steamworks;

namespace Fishworks
{
    /// <summary>
    /// The server half of <see cref="FishworksTransport"/>: a Steam listen socket reached by this peer's SteamID, and the clients it admitted.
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
        /// The interface the server was last started on, which every handle it holds belongs to.
        /// </summary>
        public SteamNetworkingInterface NetworkingInterface { get; private set; } = SteamNetworkingInterface.Client;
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
        /// The SteamID64 Steam authenticated for each admitted client, by its FishNet connection id.
        /// </summary>
        private readonly Dictionary<int, ulong> _steamIdsById = new();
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
        /// Clients accepted but not yet connected, which already hold a place against the maximum.
        /// </summary>
        private readonly HashSet<HSteamNetConnection> _joiningSteamConnections = new();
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
        /// The messages built this tick, handed to the server's interface at the next flush.
        /// </summary>
        private readonly SteamSendBatch _sendBatch = new();
        /// <summary>
        /// Gives out the FishNet connection ids clients are known by, holding a departed client's id back before reuse.
        /// </summary>
        private readonly ConnectionIdPool _idPool = new();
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
        /// The NetworkManager logs go through.
        /// </summary>
        private NetworkManager NetworkManager => _transport.NetworkManager;
        /// <summary>
        /// The interface the server runs on, as log lines name it.
        /// </summary>
        private string InterfaceName => NetworkingInterface == SteamNetworkingInterface.GameServer ? "game server" : "user";

        /// <summary>
        /// Creates a new instance.
        /// </summary>
        /// <param name="transport">The transport this socket belongs to.</param>
        public SteamServerSocket(FishworksTransport transport) => _transport = transport;

        /// <summary>
        /// Opens the listen socket and poll group on the interface <see cref="FishworksTransport.GameServerEnabled"/> picks.
        /// </summary>
        /// <returns><see langword="true"/> when the server started.</returns>
        public bool Start()
        {
            if (State is not LocalConnectionState.Stopped)
                return false;

            SteamNetworkingInterface steamNetworkingInterface = SteamNetworkingInterface.Get(_transport.GameServerEnabled);

            if (!_transport.TryPrepareSteam(steamNetworkingInterface))
                return false;

            SetState(LocalConnectionState.Starting);

            NetworkingInterface = steamNetworkingInterface;
            _sendBatch.NetworkingInterface = steamNetworkingInterface;
            _idPool.Reset();

            ListenSocket = steamNetworkingInterface.CreateListenSocketP2P(_transport.GetPort(), _transport.CreateOptions());
            _pollGroup = steamNetworkingInterface.CreatePollGroup();

            if (!IsListening || _pollGroup == HSteamNetPollGroup.Invalid)
            {
                NetworkManager.LogError($"Steam could not open a listen socket on the [{InterfaceName}] interface. The game server interface needs GameServer.Init first.");

                ReleaseListenSocket();
                SetState(LocalConnectionState.Stopped);

                return false;
            }

            SetState(LocalConnectionState.Started);
            NetworkManager.Log($"Fishworks server listening on virtual port [{_transport.GetPort()}] on the [{InterfaceName}] interface.");

            return true;
        }

        /// <summary>
        /// Drops every client, closes the listen socket and walks the state down.
        /// </summary>
        /// <returns><see langword="true"/> when the server was running.</returns>
        public bool Stop()
        {
            if (State is LocalConnectionState.Stopped or LocalConnectionState.Stopping)
                return false;

            SetState(LocalConnectionState.Stopping);

            List<int> connectionIds = new(_steamConnectionsById.Keys);

            foreach (int connectionId in connectionIds)
                DisconnectRemoteClient(connectionId, isLingering: false, isQueueReleased: false);

            ReleaseListenSocket();
            SetState(LocalConnectionState.Stopped);

            return true;
        }

        /// <summary>
        /// Disconnects one client, lingering until Steam has delivered what it already holds for it.
        /// </summary>
        /// <param name="connectionId">The client.</param>
        /// <param name="immediately">False also hands Steam the reliable messages still waiting for room in its send buffer first.</param>
        /// <returns><see langword="true"/> when the client was connected.</returns>
        public bool StopConnection(int connectionId, bool immediately) => DisconnectRemoteClient(connectionId, isLingering: true, isQueueReleased: !immediately);

        /// <summary>
        /// Stages a packet for one client, to go out at the next flush.
        /// </summary>
        /// <param name="channelId">The channel FishNet asked for.</param>
        /// <param name="segment">The packet, which FishNet reuses once this returns.</param>
        /// <param name="connectionId">The client.</param>
        public void Send(byte channelId, ArraySegment<byte> segment, int connectionId)
        {
            if (State is not LocalConnectionState.Started || !_steamConnectionsById.TryGetValue(connectionId, out HSteamNetConnection steamConnection) || _departedSteamConnections.Contains(steamConnection))
                return;

            // Allocating a message throws once Steam is down; the next incoming pass stops the server.
            if (NetworkingInterface.IsShutDown())
                return;

            _sendBatch.Stage(steamConnection, segment, SteamMessages.ToChannel(channelId) is Channel.Reliable);
        }

        /// <summary>
        /// Drops departed clients, applies Steam's status changes, then hands FishNet every message the clients sent.
        /// </summary>
        public void IterateIncoming()
        {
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
                NetworkManager.LogWarning("Steam was shut down while the Fishworks server was running, so the server stopped.");
                Stop();

                return;
            }

            while (State is LocalConnectionState.Started && _transport.ServerStatusChanges.TryDequeue(out SteamNetConnectionStatusChangedCallback_t statusChange))
                ApplyStatusChange(statusChange);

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
        /// Gets whether a client is connected to this server.
        /// </summary>
        /// <param name="connectionId">The client.</param>
        /// <returns><see cref="RemoteConnectionState.Started"/> while the client is admitted, otherwise <see cref="RemoteConnectionState.Stopped"/>.</returns>
        public RemoteConnectionState GetConnectionState(int connectionId) => _steamIdsById.ContainsKey(connectionId) ? RemoteConnectionState.Started : RemoteConnectionState.Stopped;

        /// <summary>
        /// Gets a client's SteamID64, as Steam authenticated its link.
        /// </summary>
        /// <param name="connectionId">The client.</param>
        /// <returns>The SteamID64 as text, or an empty string when the client is not connected.</returns>
        public string GetConnectionAddress(int connectionId) => _steamIdsById.TryGetValue(connectionId, out ulong steamId) ? steamId.ToString() : string.Empty;

        /// <summary>
        /// Reads Steam's live status of a client's link.
        /// </summary>
        /// <param name="connectionId">The client.</param>
        /// <param name="linkStatus">The status.</param>
        /// <returns><see langword="true"/> when the client is connected and Steam reported its link.</returns>
        public bool TryGetLinkStatus(int connectionId, out SteamLinkStatus linkStatus)
        {
            linkStatus = default;

            return _steamConnectionsById.TryGetValue(connectionId, out HSteamNetConnection steamConnection) && FishworksTransport.TryReadLinkStatus(NetworkingInterface, steamConnection, out linkStatus);
        }

        /// <summary>
        /// Gets the mean share of packets lost on the way from the clients, over every link Steam has measured.
        /// </summary>
        /// <returns>The loss, from 0 to 1, or 0 with no measured link.</returns>
        public float GetPacketLoss()
        {
            float packetLossSum = 0f;
            int measuredLinkCount = 0;

            foreach (HSteamNetConnection steamConnection in _steamConnectionsById.Values)
            {
                if (!FishworksTransport.TryReadLinkStatus(NetworkingInterface, steamConnection, out SteamLinkStatus linkStatus) || linkStatus.LocalQuality < 0f)
                    continue;

                packetLossSum += linkStatus.LocalPacketLoss;
                measuredLinkCount++;
            }

            return measuredLinkCount == 0 ? 0f : packetLossSum / measuredLinkCount;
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

                _refusedSteamConnections.Add(steamConnection);

                NetworkManager.LogError($"Steam refused a reliable message of [{refusedSend.PayloadBytes}] bytes: [{refusedSend.Result}]. The link is closed, because the peers can no longer agree.");
            }

            refusedSends.Clear();

            // Closed only now, since a close flushes again; taken off the end, since that flush can add to the list.
            while (_refusedSteamConnections.Count > 0)
            {
                int lastIndex = _refusedSteamConnections.Count - 1;
                HSteamNetConnection refusedSteamConnection = _refusedSteamConnections[lastIndex];
                _refusedSteamConnections.RemoveAt(lastIndex);

                if (_idsBySteamConnection.TryGetValue(refusedSteamConnection, out int connectionId))
                    DisconnectRemoteClient(connectionId, isLingering: false, isQueueReleased: false);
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

            switch (statusChange.m_info.m_eState)
            {
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting:
                    AcceptOrRefuse(steamConnection);
                    break;
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected:
                    _joiningSteamConnections.Remove(steamConnection);

                    if (!TryAdmitClient(steamConnection, statusChange.m_info.m_identityRemote.GetSteamID64()))
                        CloseSteamConnection(steamConnection, "Refused by the server.", isLingering: false);

                    break;
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer:
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally:
                    _joiningSteamConnections.Remove(steamConnection);
                    _transport.LogClosed(statusChange.m_info, $"Steam client [{statusChange.m_info.m_identityRemote.GetSteamID64()}]");

                    // Steam keeps a closed connection's handle until it is closed locally too; an admitted client keeps it one pass longer.
                    if (!_idsBySteamConnection.ContainsKey(steamConnection))
                        CloseSteamConnection(steamConnection, debug: null, isLingering: false);
                    else if (!_departedSteamConnections.Contains(steamConnection))
                        _departedSteamConnections.Add(steamConnection);

                    break;
            }
        }

        /// <summary>
        /// Accepts a client asking to connect, unless the server is full.
        /// </summary>
        /// <param name="steamConnection">The Steam connection asking.</param>
        private void AcceptOrRefuse(HSteamNetConnection steamConnection)
        {
            // Each client accepted but still connecting takes a place as well.
            if (_steamConnectionsById.Count + _joiningSteamConnections.Count >= _transport.GetMaximumClients())
            {
                CloseSteamConnection(steamConnection, "The server is full.", isLingering: false);

                return;
            }

            EResult result = NetworkingInterface.AcceptConnection(steamConnection);

            if (result is not EResult.k_EResultOK)
            {
                NetworkManager.LogError($"Steam could not accept a client: [{result}].");
                CloseSteamConnection(steamConnection, "The server could not accept the client.", isLingering: false);

                return;
            }

            _joiningSteamConnections.Add(steamConnection);

            if (!_transport.TryConfigureLanes(NetworkingInterface, steamConnection))
                _sendBatch.MarkSharedLane(steamConnection);
        }

        /// <summary>
        /// Closes a client's Steam handle and remembers it, so a status change queued for it is not acted on after.
        /// </summary>
        /// <param name="steamConnection">The handle to close.</param>
        /// <param name="debug">The reason Steam passes on to the peer, or <see langword="null"/> for none.</param>
        /// <param name="isLingering">True to keep the Steam connection open until what Steam holds for it is delivered.</param>
        private void CloseSteamConnection(HSteamNetConnection steamConnection, string debug, bool isLingering)
        {
            _closedSteamConnections.Add(steamConnection);
            NetworkingInterface.CloseConnection(steamConnection, SteamMessages.ApplicationCloseReason, debug, isLingering);
        }

        /// <summary>
        /// Registers a connected client with FishNet and starts receiving its messages.
        /// </summary>
        /// <param name="steamConnection">The Steam connection carrying it.</param>
        /// <param name="steamId">Who it is, as Steam authenticated it.</param>
        /// <returns><see langword="true"/> when the client was given a connection id.</returns>
        /// <remarks>Every map is filled before FishNet hears of the client, because FishNet may send to it from inside that call.</remarks>
        private bool TryAdmitClient(HSteamNetConnection steamConnection, ulong steamId)
        {
            int connectionId = _idPool.Rent();

            if (connectionId == ConnectionIdPool.UnsetId)
            {
                NetworkManager.LogWarning($"Steam client [{steamId}] was refused: the server has no connection id to give it.");

                return false;
            }

            _idsBySteamConnection[steamConnection] = connectionId;
            _steamConnectionsById[connectionId] = steamConnection;
            _steamIdsById[connectionId] = steamId;

            // Messages that arrived before admission move into the group with the connection, so none are lost.
            NetworkingInterface.SetConnectionPollGroup(steamConnection, _pollGroup);

            _transport.HandleRemoteConnectionState(new(RemoteConnectionState.Started, connectionId, _transport.Index));

            return true;
        }

        /// <summary>
        /// Closes one client's link and tells FishNet it is gone.
        /// </summary>
        /// <param name="connectionId">The client.</param>
        /// <param name="isLingering">True to keep the Steam connection open until what Steam holds for it is delivered.</param>
        /// <param name="isQueueReleased">True to hand Steam the reliable messages still waiting for room first.</param>
        /// <returns><see langword="true"/> when the client was connected.</returns>
        private bool DisconnectRemoteClient(int connectionId, bool isLingering, bool isQueueReleased)
        {
            if (!_steamConnectionsById.Remove(connectionId, out HSteamNetConnection steamConnection))
                return false;

            _idsBySteamConnection.Remove(steamConnection);
            _steamIdsById.Remove(connectionId);
            _departedSteamConnections.Remove(steamConnection);

            SteamNetworkingInterface steamNetworkingInterface = NetworkingInterface;

            if (!steamNetworkingInterface.IsShutDown())
            {
                if (isQueueReleased)
                    _sendBatch.ReleaseAllQueuedReliableSends(steamConnection);

                // FishNet sends a client its last messages in the same tick it drops it, so they reach Steam before the close.
                FlushStagedMessages();
                CloseSteamConnection(steamConnection, "Disconnected by the server.", isLingering);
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
        /// <remarks>Steam may have shut down in the pass between, which took the handle with it, so only FishNet is told then.</remarks>
        private void DropDepartedClient(HSteamNetConnection steamConnection)
        {
            SteamNetworkingInterface steamNetworkingInterface = NetworkingInterface;

            if (!steamNetworkingInterface.IsShutDown())
                CloseSteamConnection(steamConnection, debug: null, isLingering: false);

            _sendBatch.Discard(steamConnection);

            if (!_idsBySteamConnection.Remove(steamConnection, out int connectionId))
                return;

            _steamConnectionsById.Remove(connectionId);
            _steamIdsById.Remove(connectionId);

            _transport.HandleRemoteConnectionState(new(RemoteConnectionState.Stopped, connectionId, _transport.Index));
            _idPool.Return(connectionId);
        }

        /// <summary>
        /// Closes the listen socket and poll group, which closes any client still connecting, and forgets every client.
        /// </summary>
        /// <remarks>With Steam shut down the handles died with it, so they are only forgotten.</remarks>
        private void ReleaseListenSocket()
        {
            SteamNetworkingInterface steamNetworkingInterface = NetworkingInterface;

            if (!steamNetworkingInterface.IsShutDown())
            {
                if (IsListening)
                    steamNetworkingInterface.CloseListenSocket(ListenSocket);

                if (_pollGroup != HSteamNetPollGroup.Invalid)
                    steamNetworkingInterface.DestroyPollGroup(_pollGroup);
            }

            ListenSocket = HSteamListenSocket.Invalid;
            _pollGroup = HSteamNetPollGroup.Invalid;

            _idsBySteamConnection.Clear();
            _steamConnectionsById.Clear();
            _steamIdsById.Clear();
            _departedSteamConnections.Clear();
            _joiningSteamConnections.Clear();
            _refusedSteamConnections.Clear();
            _closedSteamConnections.Clear();
            _sendBatch.Clear();
            _transport.ServerStatusChanges.Clear();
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
    }
}
#endif
