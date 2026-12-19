using System;
using System.Buffers;
using System.Collections.Generic;
using FishNet.Transporting;

namespace Fishworks.NET
{
    /// <summary>
    /// Carries packets one way between the host's own client and its server in process, never touching Steam.
    /// </summary>
    /// <remarks>Each packet is copied into a pooled array, because FishNet reuses the array it sent from once the send returns.</remarks>
    internal sealed class LoopbackQueue
    {
        /// <summary>
        /// The packets waiting, oldest first.
        /// </summary>
        private readonly Queue<Packet> _packets = new();

        /// <summary>
        /// Copies a packet in, to be handed over on the receiving side's next incoming pass.
        /// </summary>
        /// <param name="segment">The packet, which FishNet reuses once this returns.</param>
        /// <param name="channel">The channel it was sent on.</param>
        public void Enqueue(ArraySegment<byte> segment, Channel channel)
        {
            // An empty packet still needs an array to stand for it.
            byte[] bytes = ArrayPool<byte>.Shared.Rent(Math.Max(segment.Count, 1));
            Buffer.BlockCopy(segment.Array, segment.Offset, bytes, 0, segment.Count);

            _packets.Enqueue(new(bytes, segment.Count, channel));
        }

        /// <summary>
        /// Takes the oldest packet; the caller hands it to FishNet and then calls <see cref="Release"/>.
        /// </summary>
        /// <param name="segment">The packet.</param>
        /// <param name="channel">The channel it was sent on.</param>
        /// <returns><see langword="true"/> when a packet was waiting.</returns>
        public bool TryDequeue(out ArraySegment<byte> segment, out Channel channel)
        {
            if (_packets.Count == 0)
            {
                segment = default;
                channel = default;

                return false;
            }

            Packet packet = _packets.Dequeue();
            segment = new(packet.Bytes, 0, packet.Count);
            channel = packet.Channel;

            return true;
        }

        /// <summary>
        /// Returns every waiting packet's array to the pool unread.
        /// </summary>
        public void Clear()
        {
            while (_packets.Count > 0)
                ArrayPool<byte>.Shared.Return(_packets.Dequeue().Bytes);
        }

        /// <summary>
        /// Returns a dequeued packet's array to the pool, once FishNet has read it.
        /// </summary>
        /// <param name="segment">The packet <see cref="TryDequeue"/> gave out.</param>
        public static void Release(ArraySegment<byte> segment) => ArrayPool<byte>.Shared.Return(segment.Array);

        /// <summary>
        /// One packet waiting in the queue.
        /// </summary>
        private readonly struct Packet
        {
            /// <summary>
            /// The pooled array holding the packet, which may be longer than it.
            /// </summary>
            public readonly byte[] Bytes;
            /// <summary>
            /// The packet's length, in bytes.
            /// </summary>
            public readonly int Count;
            /// <summary>
            /// The channel the packet was sent on.
            /// </summary>
            public readonly Channel Channel;

            /// <summary>
            /// Creates a new instance.
            /// </summary>
            /// <param name="bytes">The pooled array holding the packet.</param>
            /// <param name="count">The packet's length, in bytes.</param>
            /// <param name="channel">The channel the packet was sent on.</param>
            public Packet(byte[] bytes, int count, Channel channel)
            {
                Bytes = bytes;
                Count = count;
                Channel = channel;
            }
        }
    }
}
