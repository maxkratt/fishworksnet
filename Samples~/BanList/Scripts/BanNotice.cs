using FishNet.Broadcast;

namespace Fishworks.NET.Samples.BanList
{
    /// <summary>
    /// Tells a player why the host is about to disconnect them.
    /// </summary>
    public struct BanNotice : IBroadcast
    {
        /// <summary>
        /// The reason, as a sentence shown to the player.
        /// </summary>
        public string Reason;
    }
}
