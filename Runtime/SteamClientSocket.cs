// Matches Steamworks.NET's own platform check, so this compiles out wherever Steamworks.NET does, and not only when it is missing.
#if FISHWORKS_STEAMWORKS && !DISABLESTEAMWORKS && (UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || UNITY_ANDROID || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX)
#define FISHWORKS_STEAMWORKS_ENABLED
#endif
#if FISHWORKS_STEAMWORKS_ENABLED
using System;
using System.Collections.Generic;
using FishNet.Managing;
using FishNet.Transporting;
using Steamworks;

namespace Fishworks
{
    /// <summary>
    /// The client half of <see cref="FishworksTransport"/>: one Steam link, over the user's interface, to the server whose SteamID
    /// <see cref="FishworksTransport.RemoteSteamId"/> names.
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
        /// The transport this socket belongs to, which holds the settings it reads.
        /// </summary>
        private readonly FishworksTransport _transport;
        /// <summary>
        /// The messages built this tick, handed to the user's interface at the next flush.
        /// </summary>
        private readonly SteamSendBatch _sendBatch = new();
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
        /// A process that dials straight after Steam starts knows only Steam's built-in certificate authorities, so it refuses a server
        /// whose certificate a newer one signed (<c>k_ESteamNetConnectionEnd_Remote_BadCert</c>, "CA key ... is not known to us").
        /// </remarks>
        private bool _isDialHeld;
        /// <summary>
        /// True when Steam has closed the client's link and the drop is due on the next incoming pass.
        /// </summary>
        /// <remarks>
        /// Steam still hands over what arrived before a close until the connection is closed locally. The drop waits a pass so the
        /// messages read in the pass that saw the close reach FishNet before it hears the link has gone.
        /// </remarks>
        private bool _isLinkDropDue;
        /// <summary>
        /// The NetworkManager logs go through.
        /// </summary>
        private NetworkManager NetworkManager => _transport.NetworkManager;

        /// <summary>
        /// Creates a new instance.
        /// </summary>
        /// <param name="transport">The transport this socket belongs to.</param>
        public SteamClientSocket(FishworksTransport transport) => _transport = transport;

        /// <summary>
        /// Starts connecting to the server <see cref="FishworksTransport.RemoteSteamId"/> names.
        /// </summary>
        /// <returns><see langword="true"/> when the start began; the link is still connecting when this returns.</returns>
        /// <remarks>Until Steam's network config has settled the dial is held, and <see cref="IterateIncoming"/> makes it once it has.</remarks>
        public bool Start()
        {
            if (State is not LocalConnectionState.Stopped)
                return false;

            if (_transport.RemoteSteamId == FishworksTransport.UnsetSteamId)
            {
                NetworkManager.LogError($"No server to join. Set [{nameof(FishworksTransport.RemoteSteamId)}], or call SetClientAddress, with the server's SteamID64.");

                return false;
            }

            if (!_transport.TryPrepareSteam(SteamNetworkingInterface.Client))
                return false;

            _isLinkDropDue = false;
            _transport.ClientStatusChanges.Clear();

            SetState(LocalConnectionState.Starting);

            // Cleared before the status is read, so a change raised after the read is still queued and not dropped.
            _transport.RelayNetworkStatuses.Clear();
            SteamNetworkingUtils.GetRelayNetworkStatus(out SteamRelayNetworkStatus_t relayNetworkStatus);

            if (IsNetworkConfigSettled(relayNetworkStatus.m_eAvailNetworkConfig))
                return Dial();

            _isDialHeld = true;
            NetworkManager.Log($"Waiting for Steam's network config before connecting to [{DescribeTarget()}].");

            return true;
        }

        /// <summary>
        /// Leaves the server and walks the state down.
        /// </summary>
        /// <returns><see langword="true"/> when the client was running.</returns>
        public bool Stop()
        {
            if (State is LocalConnectionState.Stopped or LocalConnectionState.Stopping)
                return false;

            SetState(LocalConnectionState.Stopping);

            _isDialHeld = false;
            CloseSteamConnection();

            SetState(LocalConnectionState.Stopped);

            return true;
        }

        /// <summary>
        /// Stages a packet for the server, to go out at the next flush.
        /// </summary>
        /// <param name="channelId">The channel FishNet asked for.</param>
        /// <param name="segment">The packet, which FishNet reuses once this returns.</param>
        public void Send(byte channelId, ArraySegment<byte> segment)
        {
            if (State is not LocalConnectionState.Started || _isLinkDropDue)
                return;

            // Allocating a message throws once Steam is down; the next incoming pass stops the client.
            if (SteamNetworkingInterface.Client.IsShutDown())
                return;

            _sendBatch.Stage(_steamConnection, segment, SteamMessages.ToChannel(channelId) is Channel.Reliable);
        }

        /// <summary>
        /// Drops a link Steam closed during the previous pass, makes a held dial once Steam's network config has settled, applies the
        /// client's Steam status changes, then hands FishNet every message the server sent.
        /// </summary>
        public void IterateIncoming()
        {
            if (State is LocalConnectionState.Stopped or LocalConnectionState.Stopping)
                return;

            if (_isLinkDropDue)
            {
                Stop();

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

            while (_transport.ClientStatusChanges.TryDequeue(out SteamNetConnectionStatusChangedCallback_t statusChange))
                ApplyStatusChange(statusChange);

            if (_steamConnection == HSteamNetConnection.Invalid)
                return;

            // As on the server, a Steam shut down under a live link has dropped it.
            if (SteamNetworkingInterface.Client.IsShutDown())
            {
                NetworkManager.LogWarning("Steam was shut down while the Fishworks client was connected, so the client stopped.");
                Stop();

                return;
            }

            ReceiveMessages();
        }

        /// <summary>
        /// Hands Steam the tick's staged messages, and closes the link if Steam refused reliable data on it.
        /// </summary>
        /// <remarks>A reliable message Steam refuses closes the link, because the peers can no longer agree.</remarks>
        public void IterateOutgoing()
        {
            if (State is not LocalConnectionState.Started)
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

                NetworkManager.LogError($"Steam refused a reliable message of [{refusedSend.PayloadBytes}] bytes: [{refusedSend.Result}]. The link is closed, because the peers can no longer agree.");
            }

            refusedSends.Clear();

            if (isLinkRefused)
                Stop();
        }

        /// <summary>
        /// Reads Steam's live status of the client's link to the server.
        /// </summary>
        /// <param name="linkStatus">The status.</param>
        /// <returns><see langword="true"/> when the client has a link and Steam reported it.</returns>
        public bool TryGetLinkStatus(out SteamLinkStatus linkStatus) => FishworksTransport.TryReadLinkStatus(SteamNetworkingInterface.Client, _steamConnection, out linkStatus);

        /// <summary>
        /// Gets the share of packets lost on the way from the server.
        /// </summary>
        /// <returns>The loss, from 0 to 1, or 0 while Steam has not measured the link.</returns>
        public float GetPacketLoss() => TryGetLinkStatus(out SteamLinkStatus linkStatus) ? linkStatus.LocalPacketLoss : 0f;

        /// <summary>
        /// Opens the client's Steam link, or walks the client back down when Steam refuses.
        /// </summary>
        /// <returns><see langword="true"/> when Steam took the dial; the link is still connecting when this returns.</returns>
        private bool Dial()
        {
            SteamNetworkingIdentity serverIdentity = new();
            serverIdentity.SetSteamID64(_transport.RemoteSteamId);

            SteamNetworkingConfigValue_t[] options = _transport.CreateOptions();
            _steamConnection = SteamNetworkingSockets.ConnectP2P(ref serverIdentity, _transport.GetPort(), options.Length, options);

            if (_steamConnection != HSteamNetConnection.Invalid)
            {
                if (!_transport.TryConfigureLanes(SteamNetworkingInterface.Client, _steamConnection))
                    _sendBatch.MarkSharedLane(_steamConnection);

                return true;
            }

            NetworkManager.LogError($"Steam refused to connect to [{DescribeTarget()}].");
            SetState(LocalConnectionState.Stopped);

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
                    _transport.HandleClientReceivedDataArgs(new(payload, channel, _transport.Index));
                }
            }
            // A handler that stopped the client has closed the link.
            while (messageCount == SteamMessages.MaximumMessagesPerReceive && _steamConnection != HSteamNetConnection.Invalid);
        }

        /// <summary>
        /// Walks the client up, or marks its link for dropping, as Steam reported it.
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
                    _transport.LogClosed(statusChange.m_info, "The link to the server");
                    _isLinkDropDue = true;

                    break;
            }
        }

        /// <summary>
        /// Closes the client's Steam link, if it has one, after handing Steam whatever FishNet sent last.
        /// </summary>
        private void CloseSteamConnection()
        {
            if (_steamConnection != HSteamNetConnection.Invalid && !SteamNetworkingInterface.Client.IsShutDown())
            {
                _sendBatch.ReleaseAllQueuedReliableSends(_steamConnection);
                _sendBatch.Flush();

                SteamNetworkingInterface.Client.CloseConnection(_steamConnection, SteamMessages.ApplicationCloseReason, "Disconnected by the client.", isLingering: false);
            }

            _sendBatch.Discard(_steamConnection);
            _sendBatch.Clear();

            _steamConnection = HSteamNetConnection.Invalid;
            _isLinkDropDue = false;
        }

        /// <summary>
        /// Describes where the client is connecting, for a log.
        /// </summary>
        /// <returns>The target.</returns>
        private string DescribeTarget() => $"SteamID {_transport.RemoteSteamId} on virtual port {_transport.GetPort()}";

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
