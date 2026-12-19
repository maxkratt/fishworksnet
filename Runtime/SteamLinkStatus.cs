// Matches Steamworks.NET's own platform check, so this compiles out wherever Steamworks.NET does, and not only when it is missing.
#if FISHWORKS_STEAMWORKS && !DISABLESTEAMWORKS && (UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || UNITY_ANDROID || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX)
#define FISHWORKS_STEAMWORKS_ENABLED
#endif
#if FISHWORKS_STEAMWORKS_ENABLED
using Steamworks;
#endif

namespace Fishworks.NET
{
    /// <summary>
    /// Steam's live view of one link: its ping, its quality each way, its rates and what is still queued on it.
    /// </summary>
    /// <remarks>
    /// Read through <see cref="FishworksTransport.TryGetLinkStatus"/> or <see cref="FishworksTransport.TryGetServerLinkStatus"/>. Steam
    /// measures these itself, beside FishNet's own round trip time.
    /// </remarks>
    public readonly struct SteamLinkStatus
    {
        /// <summary>
        /// Steam's current estimate of the round trip time, in milliseconds.
        /// </summary>
        public readonly int PingMilliseconds;
        /// <summary>
        /// The share of packets this side received intact, from 0 to 1, or a negative value while Steam has no measurement.
        /// </summary>
        public readonly float LocalQuality;
        /// <summary>
        /// The share of packets the other side received intact, from 0 to 1, or a negative value while Steam has no measurement.
        /// </summary>
        public readonly float RemoteQuality;
        /// <summary>
        /// The bytes a second currently sent.
        /// </summary>
        public readonly float OutBytesPerSecond;
        /// <summary>
        /// The bytes a second currently received.
        /// </summary>
        public readonly float InBytesPerSecond;
        /// <summary>
        /// The send rate Steam has estimated the link can carry, in bytes a second.
        /// </summary>
        public readonly uint SendRateBytesPerSecond;
        /// <summary>
        /// The reliable bytes queued in Steam and not yet sent.
        /// </summary>
        /// <remarks>A figure that keeps growing means the link cannot keep up, and reliable messages will soon wait in the transport.</remarks>
        public readonly uint PendingReliableBytes;
        /// <summary>
        /// The unreliable bytes queued in Steam and not yet sent.
        /// </summary>
        public readonly uint PendingUnreliableBytes;
        /// <summary>
        /// The reliable bytes sent and not yet acknowledged.
        /// </summary>
        public readonly uint SentUnacknowledgedReliableBytes;
        /// <summary>
        /// The reliable bytes the transport is holding back until Steam has room, which <see cref="PendingReliableBytes"/> does not include.
        /// </summary>
        public readonly uint QueuedReliableBytes;
        /// <summary>
        /// True when Steam carries the link over Valve's relay network, so neither side learned the other's IP address.
        /// </summary>
        /// <remarks>
        /// Read from the link's description each time the status is read, so a link that starts on the relay and later moves to a direct
        /// route reads false from then on. False also for an IP Address link, which is never relayed, and for a link whose description
        /// Steam could not read.
        /// </remarks>
        public readonly bool IsRelayed;
        /// <summary>
        /// The share of packets lost on the way to this side, from 0 to 1, or 0 while Steam has no measurement.
        /// </summary>
        public float LocalPacketLoss => LocalQuality < 0f ? 0f : 1f - LocalQuality;

        /// <summary>
        /// Creates a copy of a status with the reliable bytes the transport is holding back.
        /// </summary>
        /// <param name="source">The status to copy.</param>
        /// <param name="queuedReliableBytes">The reliable bytes the transport is holding back until Steam has room.</param>
        private SteamLinkStatus(in SteamLinkStatus source, uint queuedReliableBytes)
        {
            PingMilliseconds = source.PingMilliseconds;
            LocalQuality = source.LocalQuality;
            RemoteQuality = source.RemoteQuality;
            OutBytesPerSecond = source.OutBytesPerSecond;
            InBytesPerSecond = source.InBytesPerSecond;
            SendRateBytesPerSecond = source.SendRateBytesPerSecond;
            PendingReliableBytes = source.PendingReliableBytes;
            PendingUnreliableBytes = source.PendingUnreliableBytes;
            SentUnacknowledgedReliableBytes = source.SentUnacknowledgedReliableBytes;
            QueuedReliableBytes = queuedReliableBytes;
            IsRelayed = source.IsRelayed;
        }

        /// <summary>
        /// Creates a copy of this status with the reliable bytes the transport is holding back.
        /// </summary>
        /// <param name="queuedReliableBytes">The reliable bytes the transport is holding back until Steam has room.</param>
        /// <returns>The copy.</returns>
        internal SteamLinkStatus WithQueuedReliableBytes(uint queuedReliableBytes) => new(in this, queuedReliableBytes);
#if FISHWORKS_STEAMWORKS_ENABLED

        /// <summary>
        /// Creates a new instance from Steam's own status.
        /// </summary>
        /// <param name="realTimeStatus">The status Steam reported.</param>
        /// <param name="isRelayed">True when Steam's description of the link flags it as relayed.</param>
        internal SteamLinkStatus(in SteamNetConnectionRealTimeStatus_t realTimeStatus, bool isRelayed)
        {
            PingMilliseconds = realTimeStatus.m_nPing;
            LocalQuality = realTimeStatus.m_flConnectionQualityLocal;
            RemoteQuality = realTimeStatus.m_flConnectionQualityRemote;
            OutBytesPerSecond = realTimeStatus.m_flOutBytesPerSec;
            InBytesPerSecond = realTimeStatus.m_flInBytesPerSec;
            SendRateBytesPerSecond = (uint)realTimeStatus.m_nSendRateBytesPerSecond;
            PendingReliableBytes = (uint)realTimeStatus.m_cbPendingReliable;
            PendingUnreliableBytes = (uint)realTimeStatus.m_cbPendingUnreliable;
            SentUnacknowledgedReliableBytes = (uint)realTimeStatus.m_cbSentUnackedReliable;
            QueuedReliableBytes = 0;
            IsRelayed = isRelayed;
        }
#endif
    }
}
