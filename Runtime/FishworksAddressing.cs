using UnityEngine;

namespace Fishworks.NET
{
    /// <summary>
    /// How a client reaches the server, and how the server listens.
    /// </summary>
    public enum FishworksAddressing : byte
    {
        /// <summary>
        /// By the server's SteamID64, through Valve's relay network. The default for player-hosted games.
        /// </summary>
        [InspectorName("Steam ID")]
        SteamId = 0,
        /// <summary>
        /// By an IPv4 or IPv6 address and UDP port, dialled directly.
        /// </summary>
        [InspectorName("IP Address")]
        IpAddress = 1,
        /// <summary>
        /// By a fake IP address Steam grants a game server, so its real address stays hidden behind Valve's relay.
        /// </summary>
        [InspectorName("Fake IP")]
        FakeIp = 2
    }
}
