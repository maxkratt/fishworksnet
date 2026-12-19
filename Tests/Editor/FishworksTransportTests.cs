using System.Collections.Generic;
using System.Text.RegularExpressions;
using FishNet.Transporting;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Fishworks.NET.Tests
{
    /// <summary>
    /// Covers the settings of a <see cref="FishworksTransport"/> that no NetworkManager has initialized.
    /// </summary>
    public class FishworksTransportTests
    {
        /// <summary>
        /// The object carrying <see cref="_transport"/>.
        /// </summary>
        private GameObject _gameObject;
        /// <summary>
        /// The transport under test.
        /// </summary>
        private FishworksTransport _transport;
        /// <summary>
        /// The addresses <see cref="FishworksTransport.FakeAddressChanged"/> was raised with, in order.
        /// </summary>
        private readonly List<string> _raisedFakeAddresses = new();
        /// <summary>
        /// A SteamID64 to set.
        /// </summary>
        private const ulong SteamId = 76561198012345678UL;

        /// <summary>
        /// Creates the transport.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _raisedFakeAddresses.Clear();
            _gameObject = new(nameof(FishworksTransportTests));
            _transport = _gameObject.AddComponent<FishworksTransport>();
        }

        /// <summary>
        /// Destroys the transport.
        /// </summary>
        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_gameObject);

        /// <summary>
        /// By Steam ID the client address is a SteamID64, and empty text clears it.
        /// </summary>
        [Test]
        public void SetClientAddress_BySteamId_SetsAndClearsTheRemoteSteamId()
        {
            _transport.SetClientAddress($" {SteamId} ");

            Assert.That(_transport.RemoteSteamId, Is.EqualTo(SteamId));
            Assert.That(_transport.GetClientAddress(), Is.EqualTo(SteamId.ToString()));

            _transport.SetClientAddress(string.Empty);

            Assert.That(_transport.RemoteSteamId, Is.EqualTo(FishworksTransport.UnsetSteamId));
        }

        /// <summary>
        /// By Steam ID, text that is no SteamID64 is logged and changes nothing.
        /// </summary>
        [Test]
        public void SetClientAddress_BySteamIdWithAnIpAddress_LogsAndKeepsTheOldOne()
        {
            _transport.RemoteSteamId = SteamId;
            LogAssert.Expect(LogType.Error, new Regex("is not a SteamID64"));

            _transport.SetClientAddress("127.0.0.1");

            Assert.That(_transport.RemoteSteamId, Is.EqualTo(SteamId));
        }

        /// <summary>
        /// By address, the client address is kept as text.
        /// </summary>
        /// <param name="fishworksAddressing">The addressing.</param>
        /// <param name="address">The address.</param>
        [TestCase(FishworksAddressing.IpAddress, "[2001:db8::7]:27015")]
        [TestCase(FishworksAddressing.FakeIp, "169.254.12.34:27015")]
        public void SetClientAddress_ByAddress_SetsTheRemoteAddress(FishworksAddressing fishworksAddressing, string address)
        {
            _transport.Addressing = fishworksAddressing;

            _transport.SetClientAddress($" {address} ");

            Assert.That(_transport.RemoteAddress, Is.EqualTo(address));
            Assert.That(_transport.GetClientAddress(), Is.EqualTo(address));
            Assert.That(_transport.RemoteSteamId, Is.EqualTo(FishworksTransport.UnsetSteamId));
        }

        /// <summary>
        /// Only an IP Address server takes a bind address.
        /// </summary>
        [Test]
        public void SetServerBindAddress_IsUsedByIpAddressOnly()
        {
            LogAssert.Expect(LogType.Warning, new Regex("is not used"));
            _transport.SetServerBindAddress("127.0.0.1", IPAddressType.IPv4);

            Assert.That(_transport.BindAddress, Is.Empty);

            _transport.Addressing = FishworksAddressing.IpAddress;
            _transport.SetServerBindAddress("127.0.0.1", IPAddressType.IPv4);

            Assert.That(_transport.GetServerBindAddress(IPAddressType.IPv4), Is.EqualTo("127.0.0.1"));
        }

        /// <summary>
        /// The limits are held in range, and a fractional timeout rounds up.
        /// </summary>
        [Test]
        public void Limits_AreHeldInRange()
        {
            _transport.SetMaximumClients(0);
            _transport.SetTimeout(2.1f, asServer: true);
            _transport.ConnectingTimeoutSeconds = -1;

            Assert.That(_transport.GetMaximumClients(), Is.EqualTo(1));
            Assert.That(_transport.GetTimeout(asServer: false), Is.EqualTo(3f));
            Assert.That(_transport.ConnectingTimeoutSeconds, Is.EqualTo(0));

            _transport.SetTimeout(-1f, asServer: true);

            Assert.That(_transport.GetTimeout(asServer: true), Is.EqualTo(0f));
        }

        /// <summary>
        /// Each channel reports its own packet limit to FishNet.
        /// </summary>
        [Test]
        public void GetMTU_DependsOnTheChannel()
        {
            Assert.That(_transport.GetMTU((byte)Channel.Reliable), Is.EqualTo(FishworksTransport.ReliableMaximumTransmissionUnit));
            Assert.That(_transport.GetMTU((byte)Channel.Unreliable), Is.EqualTo(FishworksTransport.UnreliableMaximumTransmissionUnit));
        }

        /// <summary>
        /// Simulated chances are held between 0 and 1.
        /// </summary>
        [Test]
        public void SimulatedChances_AreHeldInRange()
        {
            _transport.SimulatedPacketLossChance = 1.5f;
            _transport.SimulatedOutOfOrderChance = -0.5f;
            _transport.SimulatedDuplicateChance = 0.25f;

            Assert.That(_transport.SimulatedPacketLossChance, Is.EqualTo(1f));
            Assert.That(_transport.SimulatedOutOfOrderChance, Is.EqualTo(0f));
            Assert.That(_transport.SimulatedDuplicateChance, Is.EqualTo(0.25f));
        }

        /// <summary>
        /// A transport FishNet has not initialized answers as stopped, with no clients.
        /// </summary>
        [Test]
        public void UninitializedTransport_ReportsStopped()
        {
            Assert.That(_transport.GetConnectionState(server: true), Is.EqualTo(LocalConnectionState.Stopped));
            Assert.That(_transport.GetConnectionState(server: false), Is.EqualTo(LocalConnectionState.Stopped));
            Assert.That(_transport.GetConnectionState(connectionId: 0), Is.EqualTo(RemoteConnectionState.Stopped));
            Assert.That(_transport.GetConnectionAddress(connectionId: 0), Is.Empty);
            Assert.That(_transport.IsLocalTransport(connectionId: -1), Is.False);
            Assert.That(_transport.TryGetSteamId(connectionId: 0, out _), Is.False);
            Assert.That(_transport.LastDisconnectReason, Is.EqualTo(DisconnectReason.None));
        }

        /// <summary>
        /// The fake address is raised when it changes, and not when it is set again.
        /// </summary>
        [Test]
        public void SetFakeAddress_RaisesOnChangeOnly()
        {
            _transport.FakeAddressChanged += _raisedFakeAddresses.Add;

            _transport.SetFakeAddress("169.254.12.34:27015");
            _transport.SetFakeAddress("169.254.12.34:27015");
            _transport.SetFakeAddress(string.Empty);

            Assert.That(_raisedFakeAddresses, Is.EqualTo(new[] { "169.254.12.34:27015", string.Empty }));
        }

        /// <summary>
        /// The largest packet is kept per channel.
        /// </summary>
        [Test]
        public void RecordPacketSize_KeepsTheLargestPerChannel()
        {
            _transport.RecordPacketSize((byte)Channel.Reliable, payloadBytes: 500);
            _transport.RecordPacketSize((byte)Channel.Reliable, payloadBytes: 20);
            _transport.RecordPacketSize((byte)Channel.Unreliable, payloadBytes: 30);

            Assert.That(_transport.LargestReliablePacketBytes, Is.EqualTo(500u));
            Assert.That(_transport.LargestUnreliablePacketBytes, Is.EqualTo(30u));
        }

        /// <summary>
        /// Launch arguments set what they name and leave the addressing alone.
        /// </summary>
        [Test]
        public void ApplyCommandLineArguments_SetsWhatItNames()
        {
            _transport.ApplyCommandLineArguments(new[] { "Game.exe", "-port", "27016", $"--steamid={SteamId}", "-address", "127.0.0.1:5" });

            Assert.That(_transport.GetPort(), Is.EqualTo(27016));
            Assert.That(_transport.RemoteSteamId, Is.EqualTo(SteamId));
            Assert.That(_transport.RemoteAddress, Is.EqualTo("127.0.0.1:5"));
            Assert.That(_transport.Addressing, Is.EqualTo(FishworksAddressing.SteamId));
        }

        /// <summary>
        /// A launch argument that does not parse is logged and leaves its setting alone.
        /// </summary>
        [Test]
        public void ApplyCommandLineArguments_BadValues_AreLoggedAndIgnored()
        {
            LogAssert.Expect(LogType.Error, new Regex("is not a port"));
            LogAssert.Expect(LogType.Error, new Regex("is not a SteamID64"));
            LogAssert.Expect(LogType.Error, new Regex("is not an address"));

            _transport.ApplyCommandLineArguments(new[] { "Game.exe", "-port", "99999", "-steamid", "abc", "-address" });

            Assert.That(_transport.GetPort(), Is.EqualTo(FishworksTransport.DefaultPort));
            Assert.That(_transport.RemoteSteamId, Is.EqualTo(FishworksTransport.UnsetSteamId));
            Assert.That(_transport.RemoteAddress, Is.Empty);
        }
    }
}
