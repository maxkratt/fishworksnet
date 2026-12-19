// Matches Steamworks.NET's own platform check, so this compiles out wherever Steamworks.NET does, and not only when it is missing.
#if FISHWORKS_STEAMWORKS && !DISABLESTEAMWORKS && (UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || UNITY_ANDROID || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX)
#define FISHWORKS_STEAMWORKS_ENABLED
#endif
#if FISHWORKS_STEAMWORKS_ENABLED
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Steamworks;

namespace Fishworks.NET
{
    /// <summary>
    /// One socket's Steam-owned messages built this tick, and the interface they are sent through.
    /// </summary>
    /// <remarks>
    /// Outbound packets are copied into Steam-owned messages as FishNet sends them and handed to Steam in one call when FishNet iterates
    /// outgoing, after the tick's sends; that call is the only one able to pick a lane, and lanes are what keep unreliable state from
    /// queueing behind a reliable burst. Steam refuses a message that would overfill a connection's send buffer, and a refused reliable
    /// message would leave the peers disagreeing, so reliable messages wait here while Steam's queue is full. FishNet splits every packet
    /// to <see cref="FishworksTransport.GetMTU"/> itself, so no message nears Steam's 512 KiB limit.
    /// </remarks>
    internal sealed class SteamSendBatch
    {
        /// <summary>
        /// The interface the socket's connections were opened on, which allocates and sends its messages.
        /// </summary>
        /// <remarks>A handle opened on one interface is unknown to the other, which is why each socket has a batch of its own.</remarks>
        public SteamNetworkingInterface NetworkingInterface = SteamNetworkingInterface.Client;
        /// <summary>
        /// The transport that owns the socket, whose diagnostics count the sends Steam refuses.
        /// </summary>
        public FishworksTransport Transport;
        /// <summary>
        /// The reliable messages the last <see cref="Flush"/> saw Steam refuse, for the socket to close their links; the socket clears it.
        /// </summary>
        public readonly List<RefusedSend> RefusedReliableSends = new();
        /// <summary>
        /// The send buffer Steam gives every connection of the socket, in bytes, which queued reliable messages are measured against.
        /// </summary>
        /// <remarks>Set by the socket from <see cref="FishworksTransport.GetSendBufferBytes"/> before it opens a link.</remarks>
        public int SendBufferBytes = FishworksTransport.DefaultSendBufferBytes;
        /// <summary>
        /// The reliable messages each connection has waiting, in order, released at a flush as far as its send buffer has room.
        /// </summary>
        /// <remarks>An entry lives until its connection closes, so a link that sends reliably allocates its queue once.</remarks>
        private readonly Dictionary<HSteamNetConnection, Queue<StagedSend>> _queuedReliableSends = new();
        /// <summary>
        /// The unreliable messages built this tick, which go at the next flush whether or not Steam has room for them.
        /// </summary>
        private readonly List<StagedSend> _unreliableSends = new();
        /// <summary>
        /// The messages the next call to Steam hands over, reliable first; what each one was is kept because Steam owns and may free the
        /// message itself once it is sent.
        /// </summary>
        private readonly List<StagedSend> _sends = new();
        /// <summary>
        /// The connections whose lanes Steam refused to configure, whose unreliable messages go on the reliable lane.
        /// </summary>
        /// <remarks>Only lane zero exists on such a connection, so a message addressed to lane one would be refused and dropped.</remarks>
        private readonly HashSet<HSteamNetConnection> _sharedLaneConnections = new();
        /// <summary>
        /// The room each connection's send buffer had when Steam was last asked, less every byte handed to Steam on it since, in bytes.
        /// </summary>
        /// <remarks>
        /// Steam only drains a buffer, so the estimate can only be short of the real room, never over it. Asking Steam allocates in
        /// Steamworks.NET's marshalling, so it is asked only when the next queued reliable message no longer fits the estimate.
        /// </remarks>
        private readonly Dictionary<HSteamNetConnection, int> _sendRoomEstimates = new();
        /// <summary>
        /// The connections the current flush saw Steam refuse a message on, whose later messages in the same call Steam may not have tried.
        /// </summary>
        private readonly HashSet<HSteamNetConnection> _refusedConnections = new();
        /// <summary>
        /// The messages handed to Steam in one call, grown to the largest tick seen.
        /// </summary>
        private IntPtr[] _messagePointers = new IntPtr[SteamMessages.MaximumMessagesPerReceive];
        /// <summary>
        /// Steam's result for each message in <see cref="_messagePointers"/>: a message number, a negated <see cref="EResult"/>, or zero for one
        /// it did not try.
        /// </summary>
        private long[] _results = new long[SteamMessages.MaximumMessagesPerReceive];
        /// <summary>
        /// The bytes Steam's framing adds to each message in its queue, at most, counted when measuring a message against the room left.
        /// </summary>
        private const int HeaderAllowanceBytes = 16;

        /// <summary>
        /// Records that a connection has only the reliable lane, so its unreliable messages are staged on that lane.
        /// </summary>
        /// <param name="steamConnection">The connection whose lanes could not be configured.</param>
        public void MarkSharedLane(HSteamNetConnection steamConnection) => _sharedLaneConnections.Add(steamConnection);

        /// <summary>
        /// Copies a FishNet packet into one Steam-owned message addressed to a connection, to go out at the next flush, queued behind the
        /// connection's earlier reliable messages when it is reliable.
        /// </summary>
        /// <param name="steamConnection">The connection to send on.</param>
        /// <param name="segment">The packet, which FishNet reuses once this returns.</param>
        /// <param name="isReliable">True to send on the reliable lane.</param>
        public void Stage(HSteamNetConnection steamConnection, ArraySegment<byte> segment, bool isReliable)
        {
            int count = segment.Count;
            IntPtr messagePointer = NetworkingInterface.AllocateMessage(count);

            // An empty message has no buffer to copy into.
            if (count > 0)
                Marshal.Copy(segment.Array!, segment.Offset, Marshal.ReadIntPtr(messagePointer, SteamMessages.DataOffset), count);

            Marshal.WriteInt32(messagePointer, SteamMessages.ConnectionOffset, (int)steamConnection.m_HSteamNetConnection);
            Marshal.WriteInt32(messagePointer, SteamMessages.FlagsOffset, isReliable ? Constants.k_nSteamNetworkingSend_ReliableNoNagle : Constants.k_nSteamNetworkingSend_UnreliableNoNagle);
            Marshal.WriteInt16(messagePointer, SteamMessages.LaneOffset, (short)(isReliable || _sharedLaneConnections.Contains(steamConnection) ? SteamMessages.ReliableLane : SteamMessages.UnreliableLane));

            StagedSend stagedSend = new(messagePointer, steamConnection, isReliable, count);

            if (!isReliable)
            {
                _unreliableSends.Add(stagedSend);

                return;
            }

            if (!_queuedReliableSends.TryGetValue(steamConnection, out Queue<StagedSend> queuedReliableSends))
            {
                queuedReliableSends = new();
                _queuedReliableSends.Add(steamConnection, queuedReliableSends);
            }

            queuedReliableSends.Enqueue(stagedSend);
        }

        /// <summary>
        /// Gets the payload bytes of the reliable messages a connection has waiting for Steam to have room.
        /// </summary>
        /// <param name="steamConnection">The connection.</param>
        /// <returns>The queued payload bytes, or zero when the connection has none.</returns>
        public uint GetQueuedReliableBytes(HSteamNetConnection steamConnection)
        {
            if (!_queuedReliableSends.TryGetValue(steamConnection, out Queue<StagedSend> queuedReliableSends))
                return 0;

            uint queuedBytes = 0;

            foreach (StagedSend stagedSend in queuedReliableSends)
                queuedBytes += (uint)stagedSend.PayloadBytes;

            return queuedBytes;
        }

        /// <summary>
        /// Moves every reliable message a connection has waiting into the next flush, whether or not Steam has room for them.
        /// </summary>
        /// <param name="steamConnection">The connection.</param>
        /// <remarks>For a lingering close, which drains Steam's queue anyway; any Steam refuses die with the link.</remarks>
        public void ReleaseAllQueuedReliableSends(HSteamNetConnection steamConnection)
        {
            _sendRoomEstimates.Remove(steamConnection);

            if (_queuedReliableSends.TryGetValue(steamConnection, out Queue<StagedSend> queuedReliableSends))
                ReleaseQueuedReliableSends(queuedReliableSends, budgetBytes: int.MaxValue);
        }

        /// <summary>
        /// Hands the staged messages to Steam in one call, the reliable ones as far as each link's send buffer has room, and records in
        /// <see cref="RefusedReliableSends"/> every reliable message Steam refused.
        /// </summary>
        /// <remarks>
        /// Steam owns each message from this call on, sent or not. Reliable messages that would overfill a link's buffer stay queued for a
        /// later flush, in order, because Steam refuses them and a lost reliable packet would leave the two peers disagreeing for the rest
        /// of the session. The room is read from Steam's live status, which Steamworks.NET allocates about 80 bytes to marshal, only when
        /// a link's next reliable message does not fit what is left of its last reading. A refused unreliable message is dropped, as
        /// unreliable data may be. With Steam shut down the staged messages can be neither sent nor released, so they are dropped with it.
        /// </remarks>
        public void Flush()
        {
            SteamNetworkingInterface steamNetworkingInterface = NetworkingInterface;

            if (steamNetworkingInterface.IsShutDown())
            {
                Clear();

                return;
            }

            // Reliable first, so this tick's unreliable state cannot take the room the reliable messages were measured against.
            foreach (KeyValuePair<HSteamNetConnection, Queue<StagedSend>> queuedReliableSends in _queuedReliableSends)
            {
                if (queuedReliableSends.Value.Count > 0)
                    ReleaseQueuedReliableSends(queuedReliableSends.Key, queuedReliableSends.Value);
            }

            // Steam counts unreliable bytes against the same buffer. A plain loop, as AddRange from a list allocates a copy of it.
            for (int i = 0; i < _unreliableSends.Count; i++)
            {
                StagedSend stagedSend = _unreliableSends[i];
                _sends.Add(stagedSend);

                if (_sendRoomEstimates.TryGetValue(stagedSend.SteamConnection, out int roomBytes))
                    _sendRoomEstimates[stagedSend.SteamConnection] = roomBytes - stagedSend.PayloadBytes - HeaderAllowanceBytes;
            }

            _unreliableSends.Clear();

            int messageCount = _sends.Count;

            if (messageCount == 0)
                return;

            if (_messagePointers.Length < messageCount)
            {
                _messagePointers = new IntPtr[messageCount];
                _results = new long[messageCount];
            }

            for (int i = 0; i < messageCount; i++)
                _messagePointers[i] = _sends[i].MessagePointer;

            steamNetworkingInterface.SendMessages(messageCount, _messagePointers, _results);

            for (int i = 0; i < messageCount; i++)
            {
                if (_results[i] > 0)
                    continue;

                StagedSend stagedSend = _sends[i];

                // Since Steamworks.NET 2025.165.0, Steam drops the rest of a connection's messages untried once it refuses one of them.
                if (_results[i] == 0)
                {
                    if (!stagedSend.IsReliable && _refusedConnections.Contains(stagedSend.SteamConnection))
                        Transport.RefusedUnreliableSendCount++;

                    continue;
                }

                EResult result = (EResult)(-_results[i]);

                // The peer has already closed this link and Steam's report of it is on its way, so the message has no one to reach.
                if (result is EResult.k_EResultNoConnection)
                    continue;

                _refusedConnections.Add(stagedSend.SteamConnection);

                if (!stagedSend.IsReliable)
                {
                    Transport.RefusedUnreliableSendCount++;

                    continue;
                }

                RefusedReliableSends.Add(new(stagedSend.SteamConnection, stagedSend.PayloadBytes, result));
            }

            _refusedConnections.Clear();
            _sends.Clear();
        }

        /// <summary>
        /// Releases the reliable messages a closed connection had waiting, which Steam will never take.
        /// </summary>
        /// <param name="steamConnection">The closed connection.</param>
        /// <remarks>Steam frees a message once it is handed over, so only one never handed over is released here; with Steam shut down none can be.</remarks>
        public void Discard(HSteamNetConnection steamConnection)
        {
            _sharedLaneConnections.Remove(steamConnection);
            _sendRoomEstimates.Remove(steamConnection);

            if (!_queuedReliableSends.Remove(steamConnection, out Queue<StagedSend> queuedReliableSends) || NetworkingInterface.IsShutDown())
                return;

            while (queuedReliableSends.TryDequeue(out StagedSend stagedSend))
                SteamNetworkingMessage_t.Release(stagedSend.MessagePointer);
        }

        /// <summary>
        /// Forgets every staged message without handing any to Steam.
        /// </summary>
        /// <remarks>For a Steam that has shut down, which took the messages with it, and for a socket that has stopped.</remarks>
        public void Clear()
        {
            _sends.Clear();
            _unreliableSends.Clear();
            _queuedReliableSends.Clear();
            _sharedLaneConnections.Clear();
            _sendRoomEstimates.Clear();
            RefusedReliableSends.Clear();
        }

        /// <summary>
        /// Moves a connection's queued reliable messages into the next send, oldest first, while they fit in the room its send buffer has
        /// left, and keeps what room remains as the connection's estimate.
        /// </summary>
        /// <param name="steamConnection">The connection.</param>
        /// <param name="queuedReliableSends">The connection's queued reliable messages, of which there is at least one.</param>
        private void ReleaseQueuedReliableSends(HSteamNetConnection steamConnection, Queue<StagedSend> queuedReliableSends)
        {
            int headCostBytes = queuedReliableSends.Peek().PayloadBytes + HeaderAllowanceBytes;

            if (!_sendRoomEstimates.TryGetValue(steamConnection, out int budgetBytes) || headCostBytes > budgetBytes)
                budgetBytes = GetSendBudgetBytes(steamConnection);

            budgetBytes = ReleaseQueuedReliableSends(queuedReliableSends, budgetBytes);

            // A connection Steam could not report on is closed, and its close discards it; nothing is kept for it in the meantime.
            if (budgetBytes < SendBufferBytes)
                _sendRoomEstimates[steamConnection] = budgetBytes;
            else
                _sendRoomEstimates.Remove(steamConnection);
        }

        /// <summary>
        /// Moves a connection's queued reliable messages into the next send, oldest first, while they fit in the room left.
        /// </summary>
        /// <param name="queuedReliableSends">The connection's queued reliable messages.</param>
        /// <param name="budgetBytes">The room left in the connection's send buffer, in bytes; <see cref="int.MaxValue"/> moves them all.</param>
        /// <returns>The room left once the moved messages are counted, in bytes.</returns>
        /// <remarks>
        /// One message larger than the whole buffer would never fit, so it goes once Steam's queue is empty, and Steam's refusal reports
        /// it rather than the link waiting forever.
        /// </remarks>
        private int ReleaseQueuedReliableSends(Queue<StagedSend> queuedReliableSends, int budgetBytes)
        {
            bool isBufferEmpty = budgetBytes >= SendBufferBytes;

            while (queuedReliableSends.Count > 0)
            {
                StagedSend stagedSend = queuedReliableSends.Peek();
                int costBytes = stagedSend.PayloadBytes + HeaderAllowanceBytes;

                if (costBytes > budgetBytes && !isBufferEmpty)
                    break;

                queuedReliableSends.Dequeue();
                _sends.Add(stagedSend);

                budgetBytes -= costBytes;
                isBufferEmpty = false;
            }

            return budgetBytes;
        }

        /// <summary>
        /// Measures the room left in a connection's send buffer.
        /// </summary>
        /// <param name="steamConnection">The connection.</param>
        /// <returns>
        /// The bytes Steam will still queue before it refuses a send, or <see cref="int.MaxValue"/> for a connection Steam cannot report
        /// on, which is closed and refuses whatever is sent; the socket reports that where it reports refusals.
        /// </returns>
        /// <remarks>
        /// Steam refuses a send that would take its unsent bytes past the buffer. Reliable bytes sent but not yet acknowledged are counted
        /// as well, which can only make the transport wait longer than it has to, never let a send through that Steam refuses.
        /// </remarks>
        private int GetSendBudgetBytes(HSteamNetConnection steamConnection)
        {
            if (NetworkingInterface.GetConnectionRealTimeStatus(steamConnection, out SteamNetConnectionRealTimeStatus_t realTimeStatus) is not EResult.k_EResultOK)
                return int.MaxValue;

            return SendBufferBytes - realTimeStatus.m_cbPendingReliable - realTimeStatus.m_cbPendingUnreliable - realTimeStatus.m_cbSentUnackedReliable;
        }

        /// <summary>
        /// A reliable message Steam refused.
        /// </summary>
        public readonly struct RefusedSend
        {
            /// <summary>
            /// The connection the message was addressed to.
            /// </summary>
            public readonly HSteamNetConnection SteamConnection;
            /// <summary>
            /// The length of the message's payload, in bytes.
            /// </summary>
            public readonly int PayloadBytes;
            /// <summary>
            /// Why Steam refused it.
            /// </summary>
            public readonly EResult Result;

            /// <summary>
            /// Creates a new instance.
            /// </summary>
            /// <param name="steamConnection">The connection the message was addressed to.</param>
            /// <param name="payloadBytes">The length of the message's payload, in bytes.</param>
            /// <param name="result">Why Steam refused it.</param>
            public RefusedSend(HSteamNetConnection steamConnection, int payloadBytes, EResult result)
            {
                SteamConnection = steamConnection;
                PayloadBytes = payloadBytes;
                Result = result;
            }
        }

        /// <summary>
        /// What a staged message was, kept because Steam owns the message itself once it is sent.
        /// </summary>
        private readonly struct StagedSend
        {
            /// <summary>
            /// The Steam-owned message, which this batch releases if it never hands it over.
            /// </summary>
            public readonly IntPtr MessagePointer;
            /// <summary>
            /// The connection the message was addressed to.
            /// </summary>
            public readonly HSteamNetConnection SteamConnection;
            /// <summary>
            /// True when the message rode the reliable channel.
            /// </summary>
            public readonly bool IsReliable;
            /// <summary>
            /// The length of the message's payload, in bytes.
            /// </summary>
            public readonly int PayloadBytes;

            /// <summary>
            /// Creates a new instance.
            /// </summary>
            /// <param name="messagePointer">The Steam-owned message.</param>
            /// <param name="steamConnection">The connection the message was addressed to.</param>
            /// <param name="isReliable">True when the message rode the reliable channel.</param>
            /// <param name="payloadBytes">The length of the message's payload, in bytes.</param>
            public StagedSend(IntPtr messagePointer, HSteamNetConnection steamConnection, bool isReliable, int payloadBytes)
            {
                MessagePointer = messagePointer;
                SteamConnection = steamConnection;
                IsReliable = isReliable;
                PayloadBytes = payloadBytes;
            }
        }
    }
}
#endif
