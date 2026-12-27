using System;
using System.IO;
using FishNet.Managing;
using Steamworks;
using UnityEngine;

namespace Fishworks.NET.Samples
{
    /// <summary>
    /// Owns Steam for a sample scene: it initializes the user's Steam, or a Steam game server, pumps its callbacks, and shuts it down after
    /// FishNet as the application exits. <see cref="FishworksTransport"/> never initializes Steam itself, so a game does this, with this
    /// component or its own code.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Its <c>Awake</c> runs before every ordinary component's, so Steam is up before any other sample component calls it. Steam outlives a
    /// scene load, so the next scene's bootstrap adopts the running Steam rather than initializing it again. Steam needs
    /// <c>steam_appid.txt</c> in the project folder in the editor, and beside the executable in a build started outside Steam.
    /// </para>
    /// <para>
    /// A game server needs no Steam client running, so a headless build can serve. It logs on anonymously, or with the login token in the
    /// file that the <c>-gameservertokenfile</c> launch argument names. The transport's <see cref="FishworksTransport.GameServerEnabled"/>
    /// must be on too.
    /// </para>
    /// </remarks>
    [DefaultExecutionOrder(-1000)]
    [DisallowMultipleComponent]
    [HelpURL("https://github.com/maxkratt/fishworksnet#steam")]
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
        /// Raised each time the game server has logged on to Steam, with its SteamID in <see cref="OwnSteamId"/>.
        /// </summary>
        /// <remarks>Steam raises it again when the server logs back on after losing its connection to Steam.</remarks>
        public event GameServerLoggedOnHandler GameServerLoggedOn;
        /// <summary>
        /// Handler for the <see cref="GameServerLoggedOn"/> event.
        /// </summary>
        public delegate void GameServerLoggedOnHandler();
        /// <summary>
        /// True while Steam is up for this scene, initialized here or adopted from an earlier scene.
        /// </summary>
        /// <remarks>For a game server this is true from initialization, and its logon completes a moment later.</remarks>
        public bool IsSteamInitialized { get; private set; }
        /// <summary>
        /// The local user's SteamID64, or the game server's once it has logged on, or <see cref="FishworksTransport.UnsetSteamId"/> while
        /// there is none.
        /// </summary>
        public ulong OwnSteamId { get; private set; } = FishworksTransport.UnsetSteamId;
        /// <summary>
        /// True when this bootstrap runs a Steam game server rather than the user's Steam.
        /// </summary>
        public bool GameServerEnabled => _gameServerEnabled;
        /// <summary>
        /// The game port the game server reports to Steam, which Steam's server list gives browsing clients beside the server's IP.
        /// </summary>
        public ushort GameServerPort => _gameServerPort;
        /// <summary>
        /// The launch argument that names a file holding the game server login token.
        /// </summary>
        /// <remarks>The token is a secret, so it is read from a file: a launch argument shows in the process list, and a scene is committed and shipped.</remarks>
        public const string GameServerTokenFileArgument = "-gameservertokenfile";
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
        /// True to initialize a Steam game server instead of the user's Steam, as a dedicated server does. Such a peer can only serve.
        /// </summary>
        [SerializeField]
        [Tooltip("Initialize a Steam game server instead of the user's Steam, as a dedicated server does. Such a peer can only serve. Turn on the transport's Game Server option too.")]
        private bool _gameServerEnabled;
        /// <summary>
        /// The game port the game server reports to Steam.
        /// </summary>
        [SerializeField]
        [Tooltip("Game port the game server reports to Steam.")]
        private ushort _gameServerPort = 27015;
        /// <summary>
        /// The UDP port Steam's server browser queries the game server on.
        /// </summary>
        [SerializeField]
        [Tooltip("UDP port Steam's server browser queries the game server on.")]
        private ushort _gameServerQueryPort = 27016;
        /// <summary>
        /// The game's folder name, which Steam's server browser matches servers by.
        /// </summary>
        [SerializeField]
        [Tooltip("The game's folder name, which Steam's server browser matches servers by. spacewar for App ID 480.")]
        private string _gameServerModDirectory = "spacewar";
        /// <summary>
        /// The game's description, shown in Steam's server browser.
        /// </summary>
        [SerializeField]
        [Tooltip("The game's description, shown in Steam's server browser.")]
        private string _gameServerDescription = "Fishworks.NET sample";
        /// <summary>
        /// The game's version, as four numbers with dots between them.
        /// </summary>
        /// <remarks>Steam leaves a server whose version has fewer parts, such as Unity's <c>1.0</c>, out of its internet list and reports no error.</remarks>
        [SerializeField]
        [Tooltip("The game's version, as four numbers such as 1.0.0.0. Steam leaves a server with fewer out of its internet list.")]
        private string _gameServerVersion = "1.0.0.0";
        /// <summary>
        /// The callback that reports the game server's logon succeeding, held so it is not collected.
        /// </summary>
        private Callback<SteamServersConnected_t> _gameServerConnectedCallback;
        /// <summary>
        /// The callback that reports the game server's logon failing, held so it is not collected.
        /// </summary>
        private Callback<SteamServerConnectFailure_t> _gameServerConnectFailureCallback;

        /// <summary>
        /// Checks whether the user's Steam can be called.
        /// </summary>
        /// <returns><see langword="true"/> when Steam is initialized and not shut down.</returns>
        public static bool IsSteamAvailable()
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

        /// <summary>
        /// Initializes the user's Steam or a game server, or adopts the one an earlier scene initialized, and starts relay discovery.
        /// </summary>
        private void Awake()
        {
            IsSteamInitialized = _gameServerEnabled ? TryInitializeGameServer() : TryInitializeSteam();
            enabled = IsSteamInitialized;
        }

        /// <summary>
        /// Pumps Steam's callbacks, which is where the transport's connection state changes arrive from.
        /// </summary>
        private void Update()
        {
            // Something else may have shut Steam down, and Steamworks.NET throws on every pump after that.
            if (_gameServerEnabled)
            {
                if (IsGameServerAvailable())
                    GameServer.RunCallbacks();
            }
            else if (IsSteamAvailable())
            {
                SteamAPI.RunCallbacks();
            }
        }

        /// <summary>
        /// Stops listening to the game server's logon, leaving Steam running for the next scene.
        /// </summary>
        private void OnDestroy()
        {
            _gameServerConnectedCallback?.Dispose();
            _gameServerConnectFailureCallback?.Dispose();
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

            if (_gameServerEnabled)
            {
                SteamGameServer.LogOff();
                GameServer.Shutdown();
            }
            else
            {
                SteamAPI.Shutdown();
            }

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
        /// Initializes a Steam game server and logs it on, unless an earlier scene already did.
        /// </summary>
        /// <returns><see langword="true"/> when the game server is up.</returns>
        /// <remarks>The logon completes a moment later, in <see cref="OnGameServerConnected"/>.</remarks>
        private bool TryInitializeGameServer()
        {
            _gameServerConnectedCallback = Callback<SteamServersConnected_t>.CreateGameServer(OnGameServerConnected);
            _gameServerConnectFailureCallback = Callback<SteamServerConnectFailure_t>.CreateGameServer(OnGameServerConnectFailure);

            if (IsGameServerAvailable())
            {
                if (SteamGameServer.BLoggedOn())
                    OwnSteamId = SteamGameServer.GetSteamID().m_SteamID;

                return true;
            }

            if (!TryReadLoginToken(Environment.GetCommandLineArgs(), out string loginToken))
                return false;

            if (!GameServer.Init(unIP: 0, _gameServerPort, _gameServerQueryPort, EServerMode.eServerModeAuthenticationAndSecure, _gameServerVersion))
            {
                Debug.LogError($"[{nameof(SteamBootstrap)}] could not initialize a Steam game server. steam_appid.txt must be in the project folder, or beside the executable in a build, and no other server may hold port [{_gameServerPort}] or [{_gameServerQueryPort}].");

                return false;
            }

            // Steam reads these as the server logs on.
            SteamGameServer.SetProduct(SteamGameServerUtils.GetAppID().ToString());
            SteamGameServer.SetModDir(_gameServerModDirectory);
            SteamGameServer.SetGameDescription(_gameServerDescription);
            SteamGameServer.SetDedicatedServer(true);

            if (loginToken is null)
                SteamGameServer.LogOnAnonymous();
            else
                SteamGameServer.LogOn(loginToken);

            SteamGameServerNetworkingUtils.InitRelayNetworkAccess();
            Debug.Log($"[{nameof(SteamBootstrap)}] Steam game server initialized on game port [{_gameServerPort}] and query port [{_gameServerQueryPort}], logging on {(loginToken is null ? "anonymously" : "with its login token")}.");

            return true;
        }

        /// <summary>
        /// Records the game server's SteamID and says that it has one.
        /// </summary>
        /// <param name="steamServersConnected">Steam's notice.</param>
        private void OnGameServerConnected(SteamServersConnected_t steamServersConnected)
        {
            OwnSteamId = SteamGameServer.GetSteamID().m_SteamID;
            Debug.Log($"[{nameof(SteamBootstrap)}] game server logged on with SteamID [{OwnSteamId}].");

            GameServerLoggedOn?.Invoke();
        }

        /// <summary>
        /// Logs why the game server could not log on.
        /// </summary>
        /// <param name="steamServerConnectFailure">Steam's notice.</param>
        private void OnGameServerConnectFailure(SteamServerConnectFailure_t steamServerConnectFailure) =>
            Debug.LogError($"[{nameof(SteamBootstrap)}] game server could not log on: [{steamServerConnectFailure.m_eResult}], still retrying: [{steamServerConnectFailure.m_bStillRetrying}].");

        /// <summary>
        /// Reads the login token from the file the launch arguments name, if they name one.
        /// </summary>
        /// <param name="arguments">The launch arguments.</param>
        /// <param name="loginToken">The token, or <see langword="null"/> to log on anonymously.</param>
        /// <returns><see langword="false"/> when a file was named but holds no token, so a server meant to use one does not start without it.</returns>
        private static bool TryReadLoginToken(string[] arguments, out string loginToken)
        {
            loginToken = null;
            int argumentIndex = Array.IndexOf(arguments, GameServerTokenFileArgument);

            if (argumentIndex < 0)
                return true;

            string tokenFilePath = argumentIndex + 1 < arguments.Length ? arguments[argumentIndex + 1] : string.Empty;

            if (File.Exists(tokenFilePath))
                loginToken = File.ReadAllText(tokenFilePath).Trim();

            if (!string.IsNullOrEmpty(loginToken))
                return true;

            Debug.LogError($"[{nameof(SteamBootstrap)}] found no login token in the file [{tokenFilePath}] that [{GameServerTokenFileArgument}] names, so the game server was not started.");

            return false;
        }

        /// <summary>
        /// Checks whether the Steam game server can be called.
        /// </summary>
        /// <returns><see langword="true"/> when the game server is initialized and not shut down.</returns>
        private static bool IsGameServerAvailable()
        {
            try
            {
                InteropHelp.TestIfAvailableGameServer();

                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }
}
