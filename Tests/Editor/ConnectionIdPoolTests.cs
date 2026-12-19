using NUnit.Framework;

namespace Fishworks.NET.Tests
{
    /// <summary>
    /// Covers the order <see cref="ConnectionIdPool"/> gives connection ids out in.
    /// </summary>
    public class ConnectionIdPoolTests
    {
        /// <summary>
        /// An id just given back is held, so the next client gets a new one.
        /// </summary>
        [Test]
        public void Rent_AfterAReturn_DoesNotReuseTheIdAtOnce()
        {
            ConnectionIdPool connectionIdPool = new();
            int firstId = connectionIdPool.Rent();

            connectionIdPool.Return(firstId);

            Assert.That(firstId, Is.EqualTo(0));
            Assert.That(connectionIdPool.Rent(), Is.EqualTo(1));
        }

        /// <summary>
        /// A new server session counts from zero again.
        /// </summary>
        [Test]
        public void Reset_StartsOverFromZero()
        {
            ConnectionIdPool connectionIdPool = new();
            connectionIdPool.Return(connectionIdPool.Rent());
            connectionIdPool.Rent();

            connectionIdPool.Reset();

            Assert.That(connectionIdPool.Rent(), Is.EqualTo(0));
        }
    }
}
