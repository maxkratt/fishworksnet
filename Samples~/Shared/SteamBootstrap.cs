using System;
using FishNet.Managing;
using Steamworks;
using UnityEngine;

namespace Fishworks.Samples
{
    /// <summary>
    /// Owns Steam for a sample scene: it initializes the user's Steam, pumps its callbacks, and shuts it down after FishNet as the
    /// application exits. <see cref="FishworksTransport"/> never initializes Steam itself, so a game does this, with this component or its
    /// own code.
    /// </summary>
    /// <remarks>
    /// Its <c>Awake</c> runs before every ordinary component's, so Steam is up before any other sample component calls it. Steam outlives a
    /// scene load, so the next scene's bootstrap adopts the running Steam rather than initializing it again. Steam needs
    /// <c>steam_appid.txt</c> in the project folder in the editor, and beside the executable in a build started outside Steam.
    /// </remarks>
    [DefaultExecutionOrder(-1000)]
    [DisallowMultipleComponent]
    public class SteamBootstrap : MonoBehaviour
    {
        /// <summary>
        /// Raised as the application exits, before FishNet stops and Steam shuts down.
        /// </summary>
        /// <remarks>It is the last moment to make Steam calls, such as leaving a lobby.</remarks>
        public event SteamShutdownStartedHandler SteamShutdownStarted;
        /// <summary>
        /// Handler for the <see cref="SteamShutdownStarted"/> event.
        /// </summary>
        public delegate void SteamShutdownStartedHandler();
        /// <summary>
        /// True while Steam is up for this scene, initialized here or adopted from an earlier scene.
        /// </summary>
        public bool IsSteamInitialized { get; private set; }
        /// <summary>
        /// The local user's SteamID64, or <see cref="FishworksTransport.UnsetSteamId"/> while Steam is not up.
        /// </summary>
        public ulong OwnSteamId { get; private set; } = FishworksTransport.UnsetSteamId;
        /// <summary>
        /// The App ID value that skips the relaunch check.
        /// </summary>
        public const uint UnsetAppId = 0;
        /// <summary>
        /// The game's Steam App ID, with which a build started outside Steam is relaunched through it, or <see cref="UnsetAppId"/> to skip
        /// that.
        /// </summary>
        /// <remarks>Steam never relaunches while <c>steam_appid.txt</c> sits beside the executable, so this matters only in a shipped build, which leaves that file out.</remarks>
        [SerializeField]
        [Tooltip("Steam App ID. A build started outside Steam quits and is relaunched through Steam, unless steam_appid.txt sits beside it. 0 skips this.")]
        private uint _appId = UnsetAppId;

        /// <summary>
        /// Initializes Steam, or adopts the one an earlier scene initialized, and starts relay discovery.
        /// </summary>
        private void Awake()
        {
            IsSteamInitialized = TryInitializeSteam();
            enabled = IsSteamInitialized;
        }

        /// <summary>
        /// Pumps Steam's callbacks, which is where the transport's connection state changes arrive from.
        /// </summary>
        private void Update()
        {
            // Something else may have shut Steam down, and Steamworks.NET throws on every pump after that.
            if (IsSteamAvailable())
                SteamAPI.RunCallbacks();
        }

        /// <summary>
        /// Stops FishNet, then shuts Steam down as the application exits.
        /// </summary>
        /// <remarks>FishNet goes first so its connections close while Steam can still send the close.</remarks>
        private void OnApplicationQuit()
        {
            if (!IsSteamInitialized)
                return;

            SteamShutdownStarted?.Invoke();

            foreach (NetworkManager networkManager in NetworkManager.Instances)
            {
                networkManager.ClientManager.StopConnection();
                networkManager.ServerManager.StopConnection(sendDisconnectMessage: true);
            }

            SteamAPI.Shutdown();
            IsSteamInitialized = false;
        }

        /// <summary>
        /// Initializes the user's Steam, unless an earlier scene already did.
        /// </summary>
        /// <returns><see langword="true"/> when Steam is up.</returns>
        private bool TryInitializeSteam()
        {
            if (_appId is not UnsetAppId && SteamAPI.RestartAppIfNecessary(new(_appId)))
            {
                Debug.Log($"[{nameof(SteamBootstrap)}] was started outside Steam, so it quits while Steam relaunches it.");
                Application.Quit();

                return false;
            }

            if (!IsSteamAvailable() && !SteamAPI.Init())
            {
                Debug.LogError($"[{nameof(SteamBootstrap)}] could not initialize Steam. Steam must be running, and steam_appid.txt must be in the project folder, or beside the executable in a build.");

                return false;
            }

            OwnSteamId = SteamUser.GetSteamID().m_SteamID;

            // Started now, so the first connection does not wait on relay discovery.
            SteamNetworkingUtils.InitRelayNetworkAccess();
            Debug.Log($"[{nameof(SteamBootstrap)}] Steam is up as [{SteamFriends.GetPersonaName()}] with SteamID [{OwnSteamId}].");

            return true;
        }

        /// <summary>
        /// Checks whether Steam calls can be made.
        /// </summary>
        /// <returns><see langword="true"/> when Steam is initialized and not shut down.</returns>
        private static bool IsSteamAvailable()
        {
            try
            {
                InteropHelp.TestIfAvailableClient();

                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }
}
