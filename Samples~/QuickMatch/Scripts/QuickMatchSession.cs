using UnityEngine;

namespace Fishworks.NET.Samples.QuickMatch
{
    /// <summary>
    /// Carries the matched lobby from the menu scene to the game scene, and why the match ended back, with the names both scenes agree on.
    /// </summary>
    /// <remarks>
    /// It is static because no object in this sample outlives a scene load. It is reset as play starts, so nothing carries over from an
    /// earlier play session while domain reload is off.
    /// </remarks>
    public static class QuickMatchSession
    {
        /// <summary>
        /// The lobby the game scene plays from, or <see cref="UnsetLobbyId"/> outside a match.
        /// </summary>
        public static ulong LobbyId;
        /// <summary>
        /// Why the last match ended, as a sentence for the menu, or <see langword="null"/> when there was none.
        /// </summary>
        public static string EndReason;
        /// <summary>
        /// The value of <see cref="LobbyId"/> outside a match.
        /// </summary>
        public const ulong UnsetLobbyId = 0;
        /// <summary>
        /// The name of the menu scene.
        /// </summary>
        public const string MenuSceneName = "FishworksNetQuickMatch";
        /// <summary>
        /// The name of the game scene.
        /// </summary>
        public const string GameSceneName = "FishworksNetQuickMatchGame";
        /// <summary>
        /// The lobby data key of the SteamID that hosts the match.
        /// </summary>
        public const string HostKey = "host";

        /// <summary>
        /// Forgets the last play session's match.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSession()
        {
            LobbyId = UnsetLobbyId;
            EndReason = null;
        }
    }
}
