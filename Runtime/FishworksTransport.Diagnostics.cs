using FishNet.Transporting;

namespace Fishworks.NET
{
    public partial class FishworksTransport
    {
        /// <summary>
        /// The reliable sends Steam has refused, each of which closed its link with <see cref="DisconnectReason.SendRefused"/>.
        /// </summary>
        /// <remarks>Accumulates for the lifetime of the component and is never reset.</remarks>
        public uint RefusedReliableSendCount { get; internal set; }
        /// <summary>
        /// The unreliable sends Steam has refused, each of which was dropped.
        /// </summary>
        /// <remarks>Accumulates for the lifetime of the component and is never reset.</remarks>
        public uint RefusedUnreliableSendCount { get; internal set; }
        /// <summary>
        /// The largest reliable packet FishNet has handed to this transport, in bytes.
        /// </summary>
        /// <remarks>Accumulates for the lifetime of the component and is never reset.</remarks>
        public uint LargestReliablePacketBytes { get; private set; }
        /// <summary>
        /// The largest unreliable packet FishNet has handed to this transport, in bytes.
        /// </summary>
        /// <remarks>Accumulates for the lifetime of the component and is never reset.</remarks>
        public uint LargestUnreliablePacketBytes { get; private set; }

        /// <summary>
        /// Raises the largest packet size seen on a channel when a packet exceeds it.
        /// </summary>
        /// <param name="channelId">The channel the packet was sent on.</param>
        /// <param name="payloadBytes">The length of the packet's payload, in bytes.</param>
        internal void RecordPacketSize(byte channelId, int payloadBytes)
        {
            uint packetBytes = (uint)payloadBytes;

            if (channelId == (byte)Channel.Reliable)
            {
                if (packetBytes > LargestReliablePacketBytes)
                    LargestReliablePacketBytes = packetBytes;
            }
            else if (packetBytes > LargestUnreliablePacketBytes)
            {
                LargestUnreliablePacketBytes = packetBytes;
            }
        }
    }
}
