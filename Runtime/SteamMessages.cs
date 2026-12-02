// Matches Steamworks.NET's own platform check, so this compiles out wherever Steamworks.NET does, and not only when it is missing.
#if FISHWORKS_STEAMWORKS && !DISABLESTEAMWORKS && (UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || UNITY_ANDROID || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX)
#define FISHWORKS_STEAMWORKS_ENABLED
#endif
#if FISHWORKS_STEAMWORKS_ENABLED
using System;
using System.Runtime.InteropServices;
using FishNet.Transporting;
using Steamworks;

namespace Fishworks
{
    /// <summary>
    /// Reads Steam's native messages into FishNet payloads, and holds the layout and limits both sockets share.
    /// </summary>
    internal static class SteamMessages
    {
        /// <summary>
        /// Where <see cref="SteamNetworkingMessage_t.m_pData"/> sits in a native message.
        /// </summary>
        /// <remarks>
        /// Messages are read and written through these offsets rather than marshalled whole, because marshalling the struct boxes it and
        /// copies its identity array on every message.
        /// </remarks>
        internal static readonly int DataOffset = (int)Marshal.OffsetOf<SteamNetworkingMessage_t>(nameof(SteamNetworkingMessage_t.m_pData));
        /// <summary>
        /// Where <see cref="SteamNetworkingMessage_t.m_cbSize"/> sits in a native message.
        /// </summary>
        internal static readonly int SizeOffset = (int)Marshal.OffsetOf<SteamNetworkingMessage_t>(nameof(SteamNetworkingMessage_t.m_cbSize));
        /// <summary>
        /// Where <see cref="SteamNetworkingMessage_t.m_conn"/> sits in a native message.
        /// </summary>
        internal static readonly int ConnectionOffset = (int)Marshal.OffsetOf<SteamNetworkingMessage_t>(nameof(SteamNetworkingMessage_t.m_conn));
        /// <summary>
        /// Where <see cref="SteamNetworkingMessage_t.m_nFlags"/> sits in a native message.
        /// </summary>
        internal static readonly int FlagsOffset = (int)Marshal.OffsetOf<SteamNetworkingMessage_t>(nameof(SteamNetworkingMessage_t.m_nFlags));
        /// <summary>
        /// Where <see cref="SteamNetworkingMessage_t.m_idxLane"/> sits in a native message.
        /// </summary>
        internal static readonly int LaneOffset = (int)Marshal.OffsetOf<SteamNetworkingMessage_t>(nameof(SteamNetworkingMessage_t.m_idxLane));
        /// <summary>
        /// The most messages taken from Steam in one receive call; more wait for the next call in the same pass.
        /// </summary>
        internal const int MaximumMessagesPerReceive = 256;
        /// <summary>
        /// The reason code a connection this transport closes is closed with: Steam's first application-defined reason.
        /// </summary>
        internal const int ApplicationCloseReason = (int)ESteamNetConnectionEnd.k_ESteamNetConnectionEnd_App_Min;
        /// <summary>
        /// The lane reliable messages ride.
        /// </summary>
        internal const ushort ReliableLane = 0;
        /// <summary>
        /// The lane unreliable messages ride.
        /// </summary>
        internal const ushort UnreliableLane = 1;

        /// <summary>
        /// Copies a received message's payload into a reused buffer and releases the message back to Steam.
        /// </summary>
        /// <param name="messagePointer">The message Steam handed over.</param>
        /// <param name="receiveBuffer">The socket's receive buffer, grown here when the message is longer than it.</param>
        /// <param name="channel">The channel the message rode.</param>
        /// <returns>The payload, valid until the next message is read into the same buffer.</returns>
        /// <remarks>FishNet reads a payload before its received-data event returns, so one buffer serves every message of a socket.</remarks>
        internal static ArraySegment<byte> TakePayload(IntPtr messagePointer, ref byte[] receiveBuffer, out Channel channel)
        {
            int size = Marshal.ReadInt32(messagePointer, SizeOffset);

            // Steam reports the reliable bit on every received message, which is what makes a channel header unnecessary.
            channel = (Marshal.ReadInt32(messagePointer, FlagsOffset) & Constants.k_nSteamNetworkingSend_Reliable) != 0 ? Channel.Reliable : Channel.Unreliable;

            if (receiveBuffer.Length < size)
                receiveBuffer = new byte[size];

            // An empty message has no buffer to copy from.
            if (size > 0)
                Marshal.Copy(Marshal.ReadIntPtr(messagePointer, DataOffset), receiveBuffer, 0, size);

            SteamNetworkingMessage_t.Release(messagePointer);

            return new(receiveBuffer, 0, size);
        }

        /// <summary>
        /// Gets the channel FishNet asked for, treating an unknown channel as reliable as FishNet's own transports do.
        /// </summary>
        /// <param name="channelId">The channel id FishNet passed.</param>
        /// <returns>The channel.</returns>
        internal static Channel ToChannel(byte channelId) => channelId == (byte)Channel.Unreliable ? Channel.Unreliable : Channel.Reliable;
    }
}
#endif
