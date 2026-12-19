// Matches Steamworks.NET's own platform check, so this compiles out wherever Steamworks.NET does, and not only when it is missing.
#if FISHWORKS_STEAMWORKS && !DISABLESTEAMWORKS && (UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || UNITY_ANDROID || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX)
#define FISHWORKS_STEAMWORKS_ENABLED
#endif
#if FISHWORKS_STEAMWORKS_ENABLED
using NUnit.Framework;
using Steamworks;
using UnityEngine;

namespace Fishworks.NET.Tests
{
    /// <summary>
    /// Covers the per-link Steam options a <see cref="FishworksTransport"/> builds from its settings.
    /// </summary>
    public class SteamOptionsTests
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
        /// Creates the transport.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _gameObject = new(nameof(SteamOptionsTests));
            _transport = _gameObject.AddComponent<FishworksTransport>();
        }

        /// <summary>
        /// Destroys the transport.
        /// </summary>
        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_gameObject);

        /// <summary>
        /// Steam may not look for a direct route on a fake IP link, nor on a Steam ID link while Relay Only is on.
        /// </summary>
        /// <param name="fishworksAddressing">The addressing to build options for.</param>
        /// <param name="isRelayOnly">The Relay Only setting.</param>
        /// <param name="isDirectRouteDisabled">True when the options must turn Steam's ICE off.</param>
        [TestCase(FishworksAddressing.SteamId, true, true)]
        [TestCase(FishworksAddressing.SteamId, false, false)]
        [TestCase(FishworksAddressing.FakeIp, true, true)]
        [TestCase(FishworksAddressing.FakeIp, false, true)]
        public void CreateOptions_TurnsDirectRoutesOff(FishworksAddressing fishworksAddressing, bool isRelayOnly, bool isDirectRouteDisabled)
        {
            _transport.Addressing = fishworksAddressing;
            _transport.RelayOnlyEnabled = isRelayOnly;

            bool isDisabled = false;

            foreach (SteamNetworkingConfigValue_t option in _transport.CreateOptions())
            {
                if (option.m_eValue is ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_P2P_Transport_ICE_Enable)
                    isDisabled = option.m_val.m_int32 == Constants.k_nSteamNetworkingConfig_P2P_Transport_ICE_Enable_Disable;
            }

            Assert.That(isDisabled, Is.EqualTo(isDirectRouteDisabled));
        }
    }
}
#endif
