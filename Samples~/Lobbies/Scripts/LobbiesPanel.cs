using System;
using System.Collections.Generic;
using FishNet.Managing;
using FishNet.Transporting;
using Steamworks;
using UnityEngine;
using UnityEngine.UI;

namespace Fishworks.NET.Samples.Lobbies
{
    /// <summary>
    /// Finds the host through a Steam lobby: the host starts its server, creates a lobby and names itself the lobby's game server, and a
    /// player who enters the lobby connects to that SteamID. The lobby only finds the host; the session runs over Fishworks.NET.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A player joins by an invite or "Join game" in Steam, by a friend's lobby, by a lobby ID, or by launching with
    /// <c>+connect_lobby &lt;lobby id&gt;</c>, which is how Steam starts a game that was not running when its player accepted an invite.
    /// </para>
    /// <para>
    /// The panel is a canvas in the scene. This script listens to its buttons, and redraws it when FishNet or Steam reports a change.
    /// </para>
    /// </remarks>
    [HelpURL("https://github.com/maxkratt/fishworksnet/blob/master/Samples~/Lobbies/README.md")]
    public class LobbiesPanel : MonoBehaviour
    {
        /// <summary>
        /// Starts Steam for the scene.
        /// </summary>
        [SerializeField]
        [Tooltip("Starts Steam for the scene.")]
        private SteamBootstrap _steamBootstrap;
        /// <summary>
        /// The scene's NetworkManager.
        /// </summary>
        [SerializeField]
        [Tooltip("The scene's NetworkManager.")]
        private NetworkManager _networkManager;
        /// <summary>
        /// The most members a lobby this player creates holds, which Steam caps at 250.
        /// </summary>
        [SerializeField]
        [Tooltip("The most members a lobby this player creates holds.")]
        private int _maximumLobbyMembers = 8;
        /// <summary>
        /// The status line under the title.
        /// </summary>
        [SerializeField]
        [Tooltip("The status line under the title.")]
        private Text _statusLabel;
        /// <summary>
        /// The part shown before hosting or joining.
        /// </summary>
        [SerializeField]
        [Tooltip("The part shown before hosting or joining.")]
        private GameObject _startGroup;
        /// <summary>
        /// The part shown while hosting, joining or in a lobby.
        /// </summary>
        [SerializeField]
        [Tooltip("The part shown while hosting, joining or in a lobby.")]
        private GameObject _lobbyGroup;
        /// <summary>
        /// The lobby type tabs, in the order of <see cref="LobbyType"/>.
        /// </summary>
        [SerializeField]
        [Tooltip("The lobby type tabs, in the order Public, Friends only, Private.")]
        private SampleTabs _lobbyTypeTabs;
        /// <summary>
        /// The button that hosts and creates a lobby.
        /// </summary>
        [SerializeField]
        [Tooltip("Hosts and creates a lobby.")]
        private Button _hostButton;
        /// <summary>
        /// The button that looks for friends in a lobby.
        /// </summary>
        [SerializeField]
        [Tooltip("Looks for friends in a lobby of this game.")]
        private Button _refreshFriendsButton;
        /// <summary>
        /// The friends in a lobby of this game, hidden until a refresh finds one.
        /// </summary>
        [SerializeField]
        [Tooltip("Friends in a lobby of this game, hidden until a refresh finds one.")]
        private SampleList _friendList;
        /// <summary>
        /// The field a lobby's ID is entered in.
        /// </summary>
        [SerializeField]
        [Tooltip("Where a lobby's ID is entered.")]
        private InputField _lobbyIdField;
        /// <summary>
        /// The button that joins the lobby ID entered.
        /// </summary>
        [SerializeField]
        [Tooltip("Joins the lobby ID entered.")]
        private Button _joinLobbyButton;
        /// <summary>
        /// The lobby's buttons, data and members, shown once the lobby is entered.
        /// </summary>
        [SerializeField]
        [Tooltip("The lobby's buttons, data and members, shown once the lobby is entered.")]
        private GameObject _lobbyDetailsGroup;
        /// <summary>
        /// The button that copies the lobby's ID.
        /// </summary>
        [SerializeField]
        [Tooltip("Copies the lobby's ID.")]
        private Button _copyLobbyIdButton;
        /// <summary>
        /// The button that opens Steam's invite dialog.
        /// </summary>
        [SerializeField]
        [Tooltip("Opens Steam's invite dialog.")]
        private Button _inviteFriendsButton;
        /// <summary>
        /// The lobby data fields, shown to the host.
        /// </summary>
        [SerializeField]
        [Tooltip("The lobby data fields, shown to the host.")]
        private GameObject _lobbyDataEditGroup;
        /// <summary>
        /// The field the host enters the game mode in.
        /// </summary>
        [SerializeField]
        [Tooltip("Where the host enters the game mode.")]
        private InputField _gameModeField;
        /// <summary>
        /// The field the host enters the map in.
        /// </summary>
        [SerializeField]
        [Tooltip("Where the host enters the map.")]
        private InputField _mapField;
        /// <summary>
        /// The button that writes the game mode and map to the lobby.
        /// </summary>
        [SerializeField]
        [Tooltip("Writes the game mode and map to the lobby.")]
        private Button _applyLobbyDataButton;
        /// <summary>
        /// The lobby data line, shown to the other members.
        /// </summary>
        [SerializeField]
        [Tooltip("The lobby data line, shown to the other members.")]
        private Text _lobbyDataLabel;
        /// <summary>
        /// The list of the lobby's members.
        /// </summary>
        [SerializeField]
        [Tooltip("The list of the lobby's members.")]
        private SampleList _memberList;
        /// <summary>
        /// The button that leaves the lobby, and stops hosting.
        /// </summary>
        [SerializeField]
        [Tooltip("Leaves the lobby, and stops hosting.")]
        private Button _leaveButton;
        /// <summary>
        /// The NetworkManager's Fishworks.NET transport.
        /// </summary>
        private FishworksTransport _transport;
        /// <summary>
        /// Reads players' names and avatars, or <see langword="null"/> when Steam is not up.
        /// </summary>
        private SteamProfiles _steamProfiles;
        /// <summary>
        /// The callback that reports a member entering or leaving a lobby, held so it is not collected.
        /// </summary>
        private Callback<LobbyChatUpdate_t> _lobbyChatUpdateCallback;
        /// <summary>
        /// The callback that reports a lobby's data changing, held so it is not collected.
        /// </summary>
        private Callback<LobbyDataUpdate_t> _lobbyDataUpdateCallback;
        /// <summary>
        /// The callback that reports a lobby's game server being set, held so it is not collected.
        /// </summary>
        private Callback<LobbyGameCreated_t> _lobbyGameCreatedCallback;
        /// <summary>
        /// The callback that reports the player accepting an invite, or joining a friend, in Steam, held so it is not collected.
        /// </summary>
        private Callback<GameLobbyJoinRequested_t> _gameLobbyJoinRequestedCallback;
        /// <summary>
        /// The lobby this player is in, or <see cref="CSteamID.Nil"/>.
        /// </summary>
        private CSteamID _lobbySteamId = CSteamID.Nil;
        /// <summary>
        /// True from hosting or joining until leaving.
        /// </summary>
        private bool _isInSession;
        /// <summary>
        /// True while the session is one this player hosts.
        /// </summary>
        private bool _isHost;
        /// <summary>
        /// Counts the sessions that ended, so an answer from Steam to a session the player has since left is told apart.
        /// </summary>
        private uint _leaveCount;
        /// <summary>
        /// The lobby each friend found by the last refresh is in, by the friend's SteamID64.
        /// </summary>
        private readonly Dictionary<ulong, CSteamID> _lobbySteamIdsByFriendSteamId = new();
        /// <summary>
        /// The lobby data key of the game mode.
        /// </summary>
        private const string GameModeKey = "game_mode";
        /// <summary>
        /// The lobby data key of the map.
        /// </summary>
        private const string MapKey = "map";
        /// <summary>
        /// The argument Steam launches a game with when its player accepted an invite, or joined a friend, while it was not running.
        /// </summary>
        private const string ConnectLobbyArgument = "+connect_lobby";

        /// <summary>
        /// Listens to the buttons and to everything the panel shows, then joins the lobby the game was launched to join, if any.
        /// </summary>
        private void Awake()
        {
            // The bootstrap wakes first, so Steam is up here or never will be.
            if (!_steamBootstrap.IsSteamInitialized)
            {
                _statusLabel.text = "Steam could not be started, so this peer cannot host or join. The console says why.";
                _startGroup.SetActive(false);
                _lobbyGroup.SetActive(false);

                return;
            }

            _transport = _networkManager.TransportManager.GetTransport<FishworksTransport>();
            _steamProfiles = new();

            _hostButton.onClick.AddListener(Host);
            _refreshFriendsButton.onClick.AddListener(FindFriendsInLobbies);
            _joinLobbyButton.onClick.AddListener(JoinEnteredLobby);
            _copyLobbyIdButton.onClick.AddListener(CopyLobbyId);
            _inviteFriendsButton.onClick.AddListener(InviteFriends);
            _applyLobbyDataButton.onClick.AddListener(ApplyLobbyData);
            _leaveButton.onClick.AddListener(OnLeaveClicked);

            _networkManager.ServerManager.OnServerConnectionState += OnServerConnectionState;
            _networkManager.ClientManager.OnClientConnectionState += OnClientConnectionState;
            _steamBootstrap.SteamShutdownStarted += OnSteamShutdownStarted;
            _steamProfiles.ProfileChanged += OnProfileChanged;
            _lobbyChatUpdateCallback = Callback<LobbyChatUpdate_t>.Create(OnLobbyChatUpdate);
            _lobbyDataUpdateCallback = Callback<LobbyDataUpdate_t>.Create(OnLobbyDataUpdate);
            _lobbyGameCreatedCallback = Callback<LobbyGameCreated_t>.Create(OnLobbyGameCreated);
            _gameLobbyJoinRequestedCallback = Callback<GameLobbyJoinRequested_t>.Create(OnGameLobbyJoinRequested);

            _lobbyTypeTabs.Selected = (int)LobbyType.FriendsOnly;
            _statusLabel.text = "Not in a lobby.";
            RefreshGroups();
            RefreshFriendList();

            if (TryGetLaunchLobby(Environment.GetCommandLineArgs(), out CSteamID launchLobbySteamId))
                JoinLobby(launchLobbySteamId);
        }

        /// <summary>
        /// Stops listening.
        /// </summary>
        private void OnDestroy()
        {
            if (_steamProfiles is null)
                return;

            // A lobby Steam is still opening is left as it answers.
            _leaveCount++;

            _networkManager.ServerManager.OnServerConnectionState -= OnServerConnectionState;
            _networkManager.ClientManager.OnClientConnectionState -= OnClientConnectionState;
            _steamBootstrap.SteamShutdownStarted -= OnSteamShutdownStarted;
            _steamProfiles.Dispose();
            _lobbyChatUpdateCallback.Dispose();
            _lobbyDataUpdateCallback.Dispose();
            _lobbyGameCreatedCallback.Dispose();
            _gameLobbyJoinRequestedCallback.Dispose();
        }

        /// <summary>
        /// Starts a server. <see cref="OnServerConnectionState"/> goes on once it listens, so nobody can dial a server that is not up yet.
        /// </summary>
        private void Host()
        {
            _isInSession = true;
            _isHost = true;
            _statusLabel.text = "Starting the server.";
            RefreshGroups();

            if (!_networkManager.ServerManager.StartConnection())
                Leave("Could not start hosting. The console says why.");
        }

        /// <summary>
        /// Asks Steam for a lobby of the type picked. <see cref="OnLobbyCreated"/> goes on with the answer.
        /// </summary>
        private void CreateLobby()
        {
            LobbyType lobbyType = (LobbyType)_lobbyTypeTabs.Selected;
            uint leaveCount = _leaveCount;

            _statusLabel.text = "Creating the lobby.";

            // Each request has its own call result, so the answer to one the player has since left is still heard, and that lobby left.
            CallResult<LobbyCreated_t> lobbyCreatedCallResult = CallResult<LobbyCreated_t>.Create((lobbyCreated, isIoFailure) => OnLobbyCreated(lobbyCreated, isIoFailure, lobbyType, leaveCount));
            lobbyCreatedCallResult.Set(SteamMatchmaking.CreateLobby(GetSteamLobbyType(lobbyType), _maximumLobbyMembers));
        }

        /// <summary>
        /// Joins the lobby ID entered.
        /// </summary>
        private void JoinEnteredLobby()
        {
            if (ulong.TryParse(_lobbyIdField.text.Trim(), out ulong lobbyId))
                JoinLobby(new(lobbyId));
            else
                _statusLabel.text = "That is not a lobby ID.";
        }

        /// <summary>
        /// Asks Steam to enter a lobby. <see cref="OnLobbyEntered"/> goes on with the answer.
        /// </summary>
        /// <param name="lobbySteamId">The lobby.</param>
        private void JoinLobby(CSteamID lobbySteamId)
        {
            if (_isInSession)
            {
                _statusLabel.text = "Leave this lobby before joining another.";

                return;
            }

            if (!lobbySteamId.IsLobby())
            {
                _statusLabel.text = "That is not a lobby ID.";

                return;
            }

            uint leaveCount = _leaveCount;

            _isInSession = true;
            _statusLabel.text = $"Entering lobby {lobbySteamId}.";
            RefreshGroups();

            CallResult<LobbyEnter_t> lobbyEnterCallResult = CallResult<LobbyEnter_t>.Create((lobbyEnter, isIoFailure) => OnLobbyEntered(lobbyEnter, isIoFailure, leaveCount));
            lobbyEnterCallResult.Set(SteamMatchmaking.JoinLobby(lobbySteamId));
        }

        /// <summary>
        /// Connects to the lobby's game server, unless this player already does.
        /// </summary>
        /// <param name="serverSteamId">The game server's SteamID64.</param>
        private void StartClient(ulong serverSteamId)
        {
            if (_transport.GetConnectionState(server: false) is not LocalConnectionState.Stopped)
                return;

            _statusLabel.text = $"Connecting to the host {serverSteamId}.";
            _transport.RemoteSteamId = serverSteamId;

            if (!_networkManager.ClientManager.StartConnection())
                Leave("Could not connect. The console says why.");
        }

        /// <summary>
        /// Leaves the lobby and stops this player's client, and the server when hosting.
        /// </summary>
        /// <param name="statusText">What the status line says afterwards.</param>
        private void Leave(string statusText)
        {
            bool isHosting = _isHost;

            LeaveLobby();

            // Cleared before stopping, which would otherwise come back here through the connection states.
            _leaveCount++;
            _isInSession = false;
            _isHost = false;

            _networkManager.ClientManager.StopConnection();

            if (isHosting)
                _networkManager.ServerManager.StopConnection(sendDisconnectMessage: true);

            _statusLabel.text = statusText;
            RefreshGroups();
        }

        /// <summary>
        /// Leaves the lobby this player is in, if any.
        /// </summary>
        private void LeaveLobby()
        {
            if (_lobbySteamId == CSteamID.Nil)
                return;

            SteamMatchmaking.LeaveLobby(_lobbySteamId);
            _lobbySteamId = CSteamID.Nil;
        }

        /// <summary>
        /// Lists the friends who are in a lobby of this game.
        /// </summary>
        private void FindFriendsInLobbies()
        {
            AppId_t ownAppId = SteamUtils.GetAppID();
            int friendCount = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);

            _lobbySteamIdsByFriendSteamId.Clear();

            for (int i = 0; i < friendCount; i++)
            {
                CSteamID friendSteamId = SteamFriends.GetFriendByIndex(i, EFriendFlags.k_EFriendFlagImmediate);

                if (SteamFriends.GetFriendGamePlayed(friendSteamId, out FriendGameInfo_t friendGameInfo) && friendGameInfo.m_gameID.AppID() == ownAppId && friendGameInfo.m_steamIDLobby.IsLobby())
                    _lobbySteamIdsByFriendSteamId[friendSteamId.m_SteamID] = friendGameInfo.m_steamIDLobby;
            }

            _statusLabel.text = _lobbySteamIdsByFriendSteamId.Count == 0 ? "No friends are in a lobby of this game." : $"Friends in a lobby of this game: {_lobbySteamIdsByFriendSteamId.Count}.";
            RefreshFriendList();
        }

        /// <summary>
        /// Copies the lobby's ID to the clipboard.
        /// </summary>
        private void CopyLobbyId() => GUIUtility.systemCopyBuffer = _lobbySteamId.ToString();

        /// <summary>
        /// Opens Steam's invite dialog, which needs the Steam overlay.
        /// </summary>
        private void InviteFriends() => SteamFriends.ActivateGameOverlayInviteDialog(_lobbySteamId);

        /// <summary>
        /// Writes the game mode and map entered to the lobby, which only its owner may do.
        /// </summary>
        private void ApplyLobbyData()
        {
            SteamMatchmaking.SetLobbyData(_lobbySteamId, GameModeKey, _gameModeField.text);
            SteamMatchmaking.SetLobbyData(_lobbySteamId, MapKey, _mapField.text);
        }

        /// <summary>
        /// Leaves at the player's request.
        /// </summary>
        private void OnLeaveClicked() => Leave("Left the lobby.");

        /// <summary>
        /// Starts this player's own client and creates the lobby once the server listens, or leaves when it stops.
        /// </summary>
        /// <param name="serverConnectionStateArgs">The state change.</param>
        private void OnServerConnectionState(ServerConnectionStateArgs serverConnectionStateArgs)
        {
            if (!_isHost)
                return;

            if (serverConnectionStateArgs.ConnectionState is LocalConnectionState.Started)
            {
                _transport.RemoteSteamId = FishworksTransport.UnsetSteamId;
                _networkManager.ClientManager.StartConnection();
                CreateLobby();
            }
            else if (serverConnectionStateArgs.ConnectionState is LocalConnectionState.Stopped)
            {
                Leave("The server stopped.");
            }
        }

        /// <summary>
        /// Leaves the lobby when a member's client stops: the server went with the host, even though Steam hands the lobby on.
        /// </summary>
        /// <param name="clientConnectionStateArgs">The state change.</param>
        private void OnClientConnectionState(ClientConnectionStateArgs clientConnectionStateArgs)
        {
            // A host's status is about its server and lobby.
            if (!_isInSession || _isHost)
                return;

            if (clientConnectionStateArgs.ConnectionState is LocalConnectionState.Started)
                _statusLabel.text = "Connected to the host.";
            else if (clientConnectionStateArgs.ConnectionState is LocalConnectionState.Stopped)
                Leave(DescribeDisconnect(_transport.LastDisconnectReason));
        }

        /// <summary>
        /// Leaves the lobby before Steam shuts down, so the other members see this player go at once.
        /// </summary>
        private void OnSteamShutdownStarted() => LeaveLobby();

        /// <summary>
        /// Fills the lobby this player asked for and names this player its game server, or says why Steam refused it.
        /// </summary>
        /// <param name="lobbyCreated">Steam's answer.</param>
        /// <param name="isIoFailure">True when Steam could not answer.</param>
        /// <param name="lobbyType">The type asked for.</param>
        /// <param name="leaveCount">The value of <see cref="_leaveCount"/> when the lobby was asked for.</param>
        private void OnLobbyCreated(LobbyCreated_t lobbyCreated, bool isIoFailure, LobbyType lobbyType, uint leaveCount)
        {
            EResult result = isIoFailure ? EResult.k_EResultIOFailure : lobbyCreated.m_eResult;
            CSteamID createdLobbySteamId = new(lobbyCreated.m_ulSteamIDLobby);

            if (leaveCount != _leaveCount)
            {
                if (result is EResult.k_EResultOK)
                    SteamMatchmaking.LeaveLobby(createdLobbySteamId);

                return;
            }

            if (result is not EResult.k_EResultOK)
            {
                _statusLabel.text = $"Steam refused the lobby: {result}. The server is still up.";

                return;
            }

            _lobbySteamId = createdLobbySteamId;
            _statusLabel.text = $"Hosting a {DescribeLobbyType(lobbyType)} lobby.";
            ApplyLobbyData();

            // The server already listens, so members may dial it from here on.
            SteamMatchmaking.SetLobbyGameServer(_lobbySteamId, unGameServerIP: 0, unGameServerPort: 0, new(_steamBootstrap.OwnSteamId));

            RefreshGroups();
            RefreshLobby();
        }

        /// <summary>
        /// Connects to the game server of the lobby this player entered, or says why Steam refused the player.
        /// </summary>
        /// <param name="lobbyEnter">Steam's answer.</param>
        /// <param name="isIoFailure">True when Steam could not answer.</param>
        /// <param name="leaveCount">The value of <see cref="_leaveCount"/> when the lobby was asked for.</param>
        private void OnLobbyEntered(LobbyEnter_t lobbyEnter, bool isIoFailure, uint leaveCount)
        {
            EChatRoomEnterResponse response = isIoFailure ? EChatRoomEnterResponse.k_EChatRoomEnterResponseError : (EChatRoomEnterResponse)lobbyEnter.m_EChatRoomEnterResponse;
            CSteamID enteredLobbySteamId = new(lobbyEnter.m_ulSteamIDLobby);

            if (leaveCount != _leaveCount)
            {
                if (response is EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
                    SteamMatchmaking.LeaveLobby(enteredLobbySteamId);

                return;
            }

            if (response is not EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
            {
                Leave(DescribeRefusedEntry(response));

                return;
            }

            _lobbySteamId = enteredLobbySteamId;
            RefreshGroups();
            RefreshLobby();

            // A game server set before this player entered raised no notice for them, so it is read here. Otherwise OnLobbyGameCreated follows.
            if (!SteamMatchmaking.GetLobbyGameServer(_lobbySteamId, out uint _, out ushort _, out CSteamID serverSteamId))
            {
                _statusLabel.text = "Waiting for the host's server.";

                return;
            }

            // The host owned this lobby, so another owner means Steam handed the lobby on after the host left.
            if (serverSteamId != SteamMatchmaking.GetLobbyOwner(_lobbySteamId))
            {
                Leave("The host of that lobby has left.");

                return;
            }

            StartClient(serverSteamId.m_SteamID);
        }

        /// <summary>
        /// Redraws the lobby as a member enters or leaves it.
        /// </summary>
        /// <param name="lobbyChatUpdate">Steam's notice.</param>
        private void OnLobbyChatUpdate(LobbyChatUpdate_t lobbyChatUpdate)
        {
            if (lobbyChatUpdate.m_ulSteamIDLobby == _lobbySteamId.m_SteamID)
                RefreshLobby();
        }

        /// <summary>
        /// Redraws the lobby as its data changes.
        /// </summary>
        /// <param name="lobbyDataUpdate">Steam's notice.</param>
        private void OnLobbyDataUpdate(LobbyDataUpdate_t lobbyDataUpdate)
        {
            if (lobbyDataUpdate.m_ulSteamIDLobby == _lobbySteamId.m_SteamID)
                RefreshLobby();
        }

        /// <summary>
        /// Connects a member who entered the lobby before its host named the game server.
        /// </summary>
        /// <param name="lobbyGameCreated">Steam's notice.</param>
        private void OnLobbyGameCreated(LobbyGameCreated_t lobbyGameCreated)
        {
            if (!_isHost && lobbyGameCreated.m_ulSteamIDLobby == _lobbySteamId.m_SteamID)
                StartClient(lobbyGameCreated.m_ulSteamIDGameServer);
        }

        /// <summary>
        /// Joins the lobby of an invite, or of a friend, accepted in Steam while this game runs.
        /// </summary>
        /// <param name="gameLobbyJoinRequested">Steam's notice.</param>
        private void OnGameLobbyJoinRequested(GameLobbyJoinRequested_t gameLobbyJoinRequested) => JoinLobby(gameLobbyJoinRequested.m_steamIDLobby);

        /// <summary>
        /// Redraws the list shown once Steam has sent a player's name or avatar.
        /// </summary>
        /// <param name="steamId">The player's SteamID64.</param>
        private void OnProfileChanged(ulong steamId)
        {
            if (_lobbySteamId != CSteamID.Nil)
                RefreshLobby();
            else if (_lobbySteamIdsByFriendSteamId.ContainsKey(steamId))
                RefreshFriendList();
        }

        /// <summary>
        /// Shows the parts of the panel that fit the session's state.
        /// </summary>
        private void RefreshGroups()
        {
            _startGroup.SetActive(!_isInSession);
            _lobbyGroup.SetActive(_isInSession);
            _lobbyDetailsGroup.SetActive(_lobbySteamId != CSteamID.Nil);
            _lobbyDataEditGroup.SetActive(_isHost);
            _lobbyDataLabel.gameObject.SetActive(!_isHost);
        }

        /// <summary>
        /// Shows the lobby's data and lists its members.
        /// </summary>
        private void RefreshLobby()
        {
            string gameMode = SteamMatchmaking.GetLobbyData(_lobbySteamId, GameModeKey);
            string map = SteamMatchmaking.GetLobbyData(_lobbySteamId, MapKey);
            int memberCount = SteamMatchmaking.GetNumLobbyMembers(_lobbySteamId);
            CSteamID ownerSteamId = SteamMatchmaking.GetLobbyOwner(_lobbySteamId);

            _lobbyDataLabel.text = gameMode.Length == 0 && map.Length == 0 ? "The host has set no lobby data." : $"{gameMode} on {map}";
            _memberList.SetHeader($"MEMBERS {memberCount} / {SteamMatchmaking.GetLobbyMemberLimit(_lobbySteamId)}");
            _memberList.SetCount(memberCount);

            for (int i = 0; i < memberCount; i++)
            {
                CSteamID memberSteamId = SteamMatchmaking.GetLobbyMemberByIndex(_lobbySteamId, i);
                SampleListRow row = _memberList.GetRow(i);

                row.SetAvatar(_steamProfiles.GetAvatar(memberSteamId.m_SteamID));
                row.SetLabel(index: 0, _steamProfiles.GetName(memberSteamId.m_SteamID));
                row.SetBadge(memberSteamId == ownerSteamId ? "HOST" : null);
            }
        }

        /// <summary>
        /// Lists the friends the last refresh found, with a Join button beside each.
        /// </summary>
        private void RefreshFriendList()
        {
            int friendCount = _lobbySteamIdsByFriendSteamId.Count;
            int rowIndex = 0;

            _friendList.SetHeader(friendCount == 1 ? "1 FRIEND IN A LOBBY" : $"{friendCount} FRIENDS IN A LOBBY");
            _friendList.SetCount(friendCount);

            foreach (KeyValuePair<ulong, CSteamID> lobbySteamIdByFriendSteamId in _lobbySteamIdsByFriendSteamId)
            {
                ulong friendSteamId = lobbySteamIdByFriendSteamId.Key;
                CSteamID friendLobbySteamId = lobbySteamIdByFriendSteamId.Value;
                SampleListRow row = _friendList.GetRow(rowIndex++);

                row.SetAvatar(_steamProfiles.GetAvatar(friendSteamId));
                row.SetLabel(index: 0, _steamProfiles.GetName(friendSteamId));
                row.SetButton("Join", () => JoinLobby(friendLobbySteamId));
            }
        }

        /// <summary>
        /// Finds the lobby Steam launched this game to join, from <c>+connect_lobby &lt;lobby id&gt;</c>.
        /// </summary>
        /// <param name="arguments">The launch arguments.</param>
        /// <param name="lobbySteamId">The lobby.</param>
        /// <returns><see langword="true"/> when the arguments name one.</returns>
        private static bool TryGetLaunchLobby(string[] arguments, out CSteamID lobbySteamId)
        {
            int argumentIndex = Array.IndexOf(arguments, ConnectLobbyArgument);

            if (argumentIndex >= 0 && argumentIndex + 1 < arguments.Length && ulong.TryParse(arguments[argumentIndex + 1], out ulong lobbyId))
            {
                lobbySteamId = new(lobbyId);

                return true;
            }

            lobbySteamId = CSteamID.Nil;

            return false;
        }

        /// <summary>
        /// Gets Steam's value for a lobby type.
        /// </summary>
        /// <param name="lobbyType">The type.</param>
        /// <returns>Steam's type.</returns>
        private static ELobbyType GetSteamLobbyType(LobbyType lobbyType)
        {
            return lobbyType switch
            {
                LobbyType.Public => ELobbyType.k_ELobbyTypePublic,
                LobbyType.FriendsOnly => ELobbyType.k_ELobbyTypeFriendsOnly,
                _ => ELobbyType.k_ELobbyTypePrivate
            };
        }

        /// <summary>
        /// Names a lobby type for the status line.
        /// </summary>
        /// <param name="lobbyType">The type.</param>
        /// <returns>The name, in lower case.</returns>
        private static string DescribeLobbyType(LobbyType lobbyType)
        {
            return lobbyType switch
            {
                LobbyType.Public => "public",
                LobbyType.FriendsOnly => "friends-only",
                _ => "private"
            };
        }

        /// <summary>
        /// Says why Steam did not let this player into a lobby.
        /// </summary>
        /// <param name="response">Steam's response.</param>
        /// <returns>A sentence for the status line.</returns>
        private static string DescribeRefusedEntry(EChatRoomEnterResponse response)
        {
            return response switch
            {
                EChatRoomEnterResponse.k_EChatRoomEnterResponseDoesntExist => "That lobby does not exist.",
                EChatRoomEnterResponse.k_EChatRoomEnterResponseNotAllowed => "That lobby does not let you in.",
                EChatRoomEnterResponse.k_EChatRoomEnterResponseFull => "That lobby is full.",
                _ => $"Could not enter the lobby: {response}."
            };
        }

        /// <summary>
        /// Says why this player's client stopped.
        /// </summary>
        /// <param name="disconnectReason">The reason the transport gave.</param>
        /// <returns>A sentence for the status line.</returns>
        private static string DescribeDisconnect(DisconnectReason disconnectReason)
        {
            return disconnectReason switch
            {
                DisconnectReason.ServerStopped => "The host left.",
                DisconnectReason.ServerFull => "The host is full.",
                DisconnectReason.ConnectingTimedOut => "The host did not answer.",
                _ => "Lost the connection to the host."
            };
        }

        /// <summary>
        /// Who can find and enter a lobby, in the order of the panel's tabs.
        /// </summary>
        private enum LobbyType : byte
        {
            /// <summary>
            /// Anyone can find it in a lobby search.
            /// </summary>
            Public,
            /// <summary>
            /// The members' friends can see and join it, and a lobby search does not return it.
            /// </summary>
            FriendsOnly,
            /// <summary>
            /// Nobody sees it without an invite.
            /// </summary>
            Private
        }
    }
}
