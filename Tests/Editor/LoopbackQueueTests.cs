using System;
using FishNet.Transporting;
using NUnit.Framework;

namespace Fishworks.NET.Tests
{
    /// <summary>
    /// Covers the in-process queue between a host's own client and its server.
    /// </summary>
    public class LoopbackQueueTests
    {
        /// <summary>
        /// Packets come out in order, on their channel, and unchanged by the sender reusing its array.
        /// </summary>
        [Test]
        public void TryDequeue_ReturnsCopiesInOrder()
        {
            LoopbackQueue loopbackQueue = new();
            byte[] sendBuffer = { 9, 1, 2, 9 };

            loopbackQueue.Enqueue(new(sendBuffer, offset: 1, count: 2), Channel.Reliable);
            sendBuffer[1] = 7;
            loopbackQueue.Enqueue(new(sendBuffer, offset: 1, count: 1), Channel.Unreliable);

            AssertNext(loopbackQueue, Channel.Reliable, 1, 2);
            AssertNext(loopbackQueue, Channel.Unreliable, 7);
            Assert.That(loopbackQueue.TryDequeue(out _, out _), Is.False);
        }

        /// <summary>
        /// An empty packet is still delivered.
        /// </summary>
        [Test]
        public void TryDequeue_EmptyPacket_IsDelivered()
        {
            LoopbackQueue loopbackQueue = new();

            loopbackQueue.Enqueue(new(Array.Empty<byte>()), Channel.Reliable);

            AssertNext(loopbackQueue, Channel.Reliable);
        }

        /// <summary>
        /// Clearing drops every waiting packet.
        /// </summary>
        [Test]
        public void Clear_DropsWaitingPackets()
        {
            LoopbackQueue loopbackQueue = new();
            loopbackQueue.Enqueue(new(new byte[] { 1 }), Channel.Reliable);

            loopbackQueue.Clear();

            Assert.That(loopbackQueue.TryDequeue(out _, out _), Is.False);
        }

        /// <summary>
        /// Takes the oldest packet and checks it.
        /// </summary>
        /// <param name="loopbackQueue">The queue.</param>
        /// <param name="expectedChannel">The channel the packet was sent on.</param>
        /// <param name="expectedBytes">What the packet holds.</param>
        private static void AssertNext(LoopbackQueue loopbackQueue, Channel expectedChannel, params byte[] expectedBytes)
        {
            Assert.That(loopbackQueue.TryDequeue(out ArraySegment<byte> segment, out Channel channel), Is.True);
            Assert.That(channel, Is.EqualTo(expectedChannel));
            Assert.That(segment.AsSpan().ToArray(), Is.EqualTo(expectedBytes));

            LoopbackQueue.Release(segment);
        }
    }
}
