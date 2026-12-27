using System.Collections.Generic;
using Steamworks;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Fishworks.NET.Samples.QuickMatch
{
    /// <summary>
    /// The matchmaking menu. Find Match searches open lobbies at widening distances and enters the first with room, or creates an invisible
    /// lobby and waits in it. Once the lobby is full every member loads the game scene, where <see cref="QuickMatchGame"/> starts the match.
    /// </summary>
    /// <remarks>
    /// <para>
    /// No server runs while matchmaking, and this scene has no NetworkManager. Two players who search at the same moment both find nothing
    /// and both create a lobby, so a player alone in their lobby keeps searching, and moves into any open lobby with a lower lobby ID. Only
    /// one of the two can do that.
    /// </para>
    /// <para>
    /// The panel is a canvas in the scene. This script listens to its buttons, and redraws it as Steam answers.
    /// </para>
    /// </remarks>
    [HelpURL("https://github.com/maxkratt/fishworksnet/blob/master/Samples~/QuickMatch/README.md")]
    public class QuickMatchPanel : MonoBehaviour
    {
        /// <summary>
        /// Starts Steam for the scene.
        /// </summary>
        [SerializeField]
        [Tooltip("Starts Steam for the scene.")]
        private SteamBootstrap _steamBootstrap;
        /// <summary>
        /// How many players start a match, this player included.
        /// </summary>
        [SerializeField]
        [Tooltip("How many players start a match, this player included.")]
        private int _playerCount = 2;
        /// <summary>
        /// The status line under the title.
        /// </summary>
        [SerializeField]
        [Tooltip("The status line under the title.")]
        private Text _statusLabel;
        /// <summary>
        /// The line counting the lobby's members, shown while waiting in one.
        /// </summary>
        [SerializeField]
        [Tooltip("The line counting the lobby's members, shown while waiting in one.")]
        private Text _playerCountLabel;
        /// <summary>
        /// The button that starts matchmaking.
        /// </summary>
        [SerializeField]
        [Tooltip("Starts matchmaking.")]
        private Button _findMatchButton;
        /// <summary>
        /// The button that stops matchmaking.
        /// </summary>
        [SerializeField]
        [Tooltip("Stops matchmaking.")]
        private Button _cancelButton;
        /// <summary>
        /// The callback that reports a member entering or leaving, held so it is not collected.
        /// </summary>
        private Callback<LobbyChatUpdate_t> _lobbyChatUpdateCallback;
        /// <summary>
        /// The callback that reports lobby data changing, held so it is not collected.
        /// </summary>
        private Callback<LobbyDataUpdate_t> _lobbyDataUpdateCallback;
        /// <summary>
        /// How far matchmaking has come.
        /// </summary>
        private MatchState _matchState = MatchState.Unavailable;
        /// <summary>
        /// The lobby this player is in, or <see cref="CSteamID.Nil"/>.
        /// </summary>
        private CSteamID _lobbySteamId = CSteamID.Nil;
        /// <summary>
        /// The distance of the search under way, or of the last one.
        /// </summary>
        private ELobbyDistanceFilter _searchDistance;
        /// <summary>
        /// True while a player alone in their lobby waits for Steam to answer a search for another one.
        /// </summary>
        private bool _isMergeSearching;
        /// <summary>
        /// Counts the times matchmaking was cancelled, so Steam's answer to something asked before that is told apart.
        /// </summary>
        private uint _cancelCount;
        /// <summary>
        /// The lobbies found and not yet tried.
        /// </summary>
        private readonly Queue<CSteamID> _candidateLobbySteamIds = new();
        /// <summary>
        /// The lobby data key that marks a lobby as this sample's. Every developer testing on App ID 480 shares one lobby list, so a
        /// search asks only for lobbies that carry it.
        /// </summary>
        private const string SampleKey = "fishworks_net_sample";
        /// <summary>
        /// The lobby data value under <see cref="SampleKey"/>.
        /// </summary>
        private const string SampleValue = "quick_match";
        /// <summary>
        /// The lobby data key of the game's version, so only players on the same one meet.
        /// </summary>
        private const string VersionKey = "version";
        /// <summary>
        /// The lobby data key that says whether the lobby still waits for players.
        /// </summary>
        private const string StateKey = "state";
        /// <summary>
        /// The value under <see cref="StateKey"/> of a lobby that waits for players.
        /// </summary>
        private const string OpenState = "open";
        /// <summary>
        /// The value under <see cref="StateKey"/> of a full lobby, whose members load the game.
        /// </summary>
        private const string StartingState = "starting";
        /// <summary>
        /// The shortest wait before a player alone in their lobby searches again.
        /// </summary>
        private const float MinimumMergeDelaySeconds = 2f;
        /// <summary>
        /// The longest wait before a player alone in their lobby searches again.
        /// </summary>
        private const float MaximumMergeDelaySeconds = 5f;

        /// <summary>
        /// Listens to the buttons and to the lobby, and says how the last match ended.
        /// </summary>
        private void Awake()
        {
            QuickMatchSession.LobbyId = QuickMatchSession.UnsetLobbyId;

            // The bootstrap wakes first, so Steam is up here or never will be.
            if (!_steamBootstrap.IsSteamInitialized)
            {
                SetMatchState(MatchState.Unavailable, "Steam could not be started, so this peer cannot find a match. The console says why.");

                return;
            }

            // Found out now, since a player who cannot load the game would strand the others.
            if (!Application.CanStreamedLevelBeLoaded(QuickMatchSession.GameSceneName) || !Application.CanStreamedLevelBeLoaded(QuickMatchSession.MenuSceneName))
            {
                SetMatchState(MatchState.Unavailable, "Both Quick Match scenes must be in the build. Select QuickMatch in this scene to add them.");

                return;
            }

            _findMatchButton.onClick.AddListener(FindMatch);
            _cancelButton.onClick.AddListener(Cancel);

            _steamBootstrap.SteamShutdownStarted += OnSteamShutdownStarted;
            _lobbyChatUpdateCallback = Callback<LobbyChatUpdate_t>.Create(OnLobbyChatUpdate);
            _lobbyDataUpdateCallback = Callback<LobbyDataUpdate_t>.Create(OnLobbyDataUpdate);

            SetMatchState(MatchState.Idle, QuickMatchSession.EndReason ?? "Press Find Match.");
            QuickMatchSession.EndReason = null;
        }

        /// <summary>
        /// Stops listening, and leaves the lobby unless the game scene is loading to play from it.
        /// </summary>
        private void OnDestroy()
        {
            if (_matchState is MatchState.Unavailable)
                return;

            // A lobby Steam is still opening is left as it answers.
            _cancelCount++;

            _steamBootstrap.SteamShutdownStarted -= OnSteamShutdownStarted;
            _lobbyChatUpdateCallback.Dispose();
            _lobbyDataUpdateCallback.Dispose();

            if (_matchState is not MatchState.Loading)
                LeaveLobby();
        }

        /// <summary>
        /// Starts with a search close by. <see cref="EnterNextLobby"/> widens it until a lobby takes this player.
        /// </summary>
        private void FindMatch()
        {
            SetMatchState(MatchState.Searching, "Searching for a match.");
            _candidateLobbySteamIds.Clear();
            _searchDistance = ELobbyDistanceFilter.k_ELobbyDistanceFilterClose;
            RequestLobbies();
        }

        /// <summary>
        /// Stops matchmaking and leaves the lobby.
        /// </summary>
        private void Cancel()
        {
            _cancelCount++;
            _isMergeSearching = false;
            CancelInvoke(nameof(SearchForMerge));
            LeaveLobby();
            SetMatchState(MatchState.Idle, "Cancelled.");
        }

        /// <summary>
        /// Asks Steam for this sample's open lobbies with a free place, within <see cref="_searchDistance"/>.
        /// <see cref="OnLobbyMatchList"/> goes on with the answer.
        /// </summary>
        /// <remarks>
        /// Steam forgets the filters after each request, so every search adds them again. Each request also has a call result of its own:
        /// Steamworks.NET clears a call result after its handler returns, so one set again inside its own handler is never answered.
        /// </remarks>
        private void RequestLobbies()
        {
            uint cancelCount = _cancelCount;

            SteamMatchmaking.AddRequestLobbyListStringFilter(SampleKey, SampleValue, ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListStringFilter(VersionKey, Application.version, ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListStringFilter(StateKey, OpenState, ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListFilterSlotsAvailable(1);
            SteamMatchmaking.AddRequestLobbyListDistanceFilter(_searchDistance);

            CallResult<LobbyMatchList_t> lobbyMatchListCallResult = CallResult<LobbyMatchList_t>.Create((lobbyMatchList, isIoFailure) => OnLobbyMatchList(lobbyMatchList, isIoFailure, cancelCount));
            lobbyMatchListCallResult.Set(SteamMatchmaking.RequestLobbyList());
        }

        /// <summary>
        /// Asks Steam to enter the next lobby found. With none left it searches farther out, and after the widest search creates a lobby.
        /// </summary>
        private void EnterNextLobby()
        {
            if (_candidateLobbySteamIds.Count > 0)
            {
                uint cancelCount = _cancelCount;

                CallResult<LobbyEnter_t> lobbyEnterCallResult = CallResult<LobbyEnter_t>.Create((lobbyEnter, isIoFailure) => OnLobbyEntered(lobbyEnter, isIoFailure, cancelCount));
                lobbyEnterCallResult.Set(SteamMatchmaking.JoinLobby(_candidateLobbySteamIds.Dequeue()));
            }
            else if (_searchDistance is ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide)
            {
                CreateLobby();
            }
            else
            {
                _searchDistance++;
                RequestLobbies();
            }
        }

        /// <summary>
        /// Asks Steam for an invisible lobby. <see cref="OnLobbyCreated"/> goes on with the answer.
        /// </summary>
        /// <remarks>Searches find an invisible lobby, but friends do not see it.</remarks>
        private void CreateLobby()
        {
            uint cancelCount = _cancelCount;

            CallResult<LobbyCreated_t> lobbyCreatedCallResult = CallResult<LobbyCreated_t>.Create((lobbyCreated, isIoFailure) => OnLobbyCreated(lobbyCreated, isIoFailure, cancelCount));
            lobbyCreatedCallResult.Set(SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypeInvisible, _playerCount));
        }

        /// <summary>
        /// Waits in a lobby this player has entered.
        /// </summary>
        /// <param name="lobbySteamId">The lobby.</param>
        private void WaitInLobby(CSteamID lobbySteamId)
        {
            _lobbySteamId = lobbySteamId;
            _candidateLobbySteamIds.Clear();
            SetMatchState(MatchState.Waiting, "Waiting for players.");
            ReadLobby();
        }

        /// <summary>
        /// Reads the lobby this player waits in: loads the game once the lobby is starting, starts it when this player owns it and it is
        /// full, and searches again later when this player is alone in it.
        /// </summary>
        /// <remarks>The owner is read each time, since Steam hands the lobby on when its owner leaves.</remarks>
        private void ReadLobby()
        {
            if (SteamMatchmaking.GetLobbyData(_lobbySteamId, StateKey) == StartingState)
            {
                LoadGame();

                return;
            }

            int memberCount = SteamMatchmaking.GetNumLobbyMembers(_lobbySteamId);
            _playerCountLabel.text = $"PLAYERS {memberCount} / {_playerCount}";

            if (memberCount > 1)
                CancelInvoke(nameof(SearchForMerge));
            else if (!_isMergeSearching && !IsInvoking(nameof(SearchForMerge)))
                Invoke(nameof(SearchForMerge), Random.Range(MinimumMergeDelaySeconds, MaximumMergeDelaySeconds));

            if (memberCount < _playerCount || SteamMatchmaking.GetLobbyOwner(_lobbySteamId).m_SteamID != _steamBootstrap.OwnSteamId)
                return;

            SteamMatchmaking.SetLobbyJoinable(_lobbySteamId, bLobbyJoinable: false);
            SteamMatchmaking.SetLobbyData(_lobbySteamId, QuickMatchSession.HostKey, _steamBootstrap.OwnSteamId.ToString());

            // Set last, since every member loads the game on it. Steam reports the change to this player too, which comes back here.
            SteamMatchmaking.SetLobbyData(_lobbySteamId, StateKey, StartingState);
        }

        /// <summary>
        /// Searches for another open lobby while this player is alone in theirs.
        /// </summary>
        /// <remarks>Steam has no notice for a new lobby, so it has to be asked.</remarks>
        private void SearchForMerge()
        {
            _isMergeSearching = true;
            _searchDistance = ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide;
            RequestLobbies();
        }

        /// <summary>
        /// Moves this player from the lobby they are alone in to one found with a lower lobby ID, or waits to search again.
        /// </summary>
        /// <param name="lobbyCount">How many lobbies the search found.</param>
        private void MergeIntoLowerLobby(int lobbyCount)
        {
            _isMergeSearching = false;

            for (int i = 0; i < lobbyCount; i++)
            {
                CSteamID lobbySteamId = SteamMatchmaking.GetLobbyByIndex(i);

                if (lobbySteamId.m_SteamID < _lobbySteamId.m_SteamID)
                    _candidateLobbySteamIds.Enqueue(lobbySteamId);
            }

            // Someone may have entered during the search, and leaving would strand them.
            if (_candidateLobbySteamIds.Count == 0 || SteamMatchmaking.GetNumLobbyMembers(_lobbySteamId) > 1)
            {
                _candidateLobbySteamIds.Clear();
                ReadLobby();

                return;
            }

            Debug.Log($"[{nameof(QuickMatchPanel)}] is leaving lobby [{_lobbySteamId}] to enter one of [{_candidateLobbySteamIds.Count}] with a lower ID.");
            LeaveLobby();
            SetMatchState(MatchState.Searching, "Joining another lobby.");
            EnterNextLobby();
        }

        /// <summary>
        /// Loads the game scene, which plays from this lobby. Loading a scene does not take this player out of it.
        /// </summary>
        private void LoadGame()
        {
            CancelInvoke(nameof(SearchForMerge));
            SetMatchState(MatchState.Loading, "Starting the match.");

            QuickMatchSession.LobbyId = _lobbySteamId.m_SteamID;
            SceneManager.LoadScene(QuickMatchSession.GameSceneName);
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
        /// Records how far matchmaking has come, and shows the parts of the panel that fit it.
        /// </summary>
        /// <param name="matchState">The state.</param>
        /// <param name="statusText">What the status line says.</param>
        private void SetMatchState(MatchState matchState, string statusText)
        {
            _matchState = matchState;
            _statusLabel.text = statusText;
            _playerCountLabel.gameObject.SetActive(matchState is MatchState.Waiting);
            _findMatchButton.gameObject.SetActive(matchState is MatchState.Idle);
            _cancelButton.gameObject.SetActive(matchState is MatchState.Searching or MatchState.Waiting);
        }

        /// <summary>
        /// Leaves the lobby before Steam shuts down, so nobody waits for this player.
        /// </summary>
        private void OnSteamShutdownStarted() => LeaveLobby();

        /// <summary>
        /// Tries the lobbies a search found, or checks them for one to merge into while waiting.
        /// </summary>
        /// <param name="lobbyMatchList">Steam's answer.</param>
        /// <param name="isIoFailure">True when Steam could not answer, which counts as finding none.</param>
        /// <param name="cancelCount">The value of <see cref="_cancelCount"/> when the search was made.</param>
        private void OnLobbyMatchList(LobbyMatchList_t lobbyMatchList, bool isIoFailure, uint cancelCount)
        {
            if (cancelCount != _cancelCount)
                return;

            int lobbyCount = isIoFailure ? 0 : (int)lobbyMatchList.m_nLobbiesMatching;

            if (_matchState is MatchState.Waiting)
            {
                MergeIntoLowerLobby(lobbyCount);
            }
            else if (_matchState is MatchState.Searching)
            {
                for (int i = 0; i < lobbyCount; i++)
                    _candidateLobbySteamIds.Enqueue(SteamMatchmaking.GetLobbyByIndex(i));

                EnterNextLobby();
            }
        }

        /// <summary>
        /// Waits in the lobby this player entered, or tries the next one when it filled, started or closed since the search.
        /// </summary>
        /// <param name="lobbyEnter">Steam's answer.</param>
        /// <param name="isIoFailure">True when Steam could not answer.</param>
        /// <param name="cancelCount">The value of <see cref="_cancelCount"/> when the lobby was asked for.</param>
        private void OnLobbyEntered(LobbyEnter_t lobbyEnter, bool isIoFailure, uint cancelCount)
        {
            bool isEntered = !isIoFailure && (EChatRoomEnterResponse)lobbyEnter.m_EChatRoomEnterResponse is EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess;
            CSteamID enteredLobbySteamId = new(lobbyEnter.m_ulSteamIDLobby);

            if (cancelCount != _cancelCount)
            {
                if (isEntered)
                    SteamMatchmaking.LeaveLobby(enteredLobbySteamId);

                return;
            }

            if (isEntered)
                WaitInLobby(enteredLobbySteamId);
            else
                EnterNextLobby();
        }

        /// <summary>
        /// Opens the lobby this player asked for to searches and waits in it, or says why Steam refused it.
        /// </summary>
        /// <param name="lobbyCreated">Steam's answer.</param>
        /// <param name="isIoFailure">True when Steam could not answer.</param>
        /// <param name="cancelCount">The value of <see cref="_cancelCount"/> when the lobby was asked for.</param>
        private void OnLobbyCreated(LobbyCreated_t lobbyCreated, bool isIoFailure, uint cancelCount)
        {
            EResult result = isIoFailure ? EResult.k_EResultIOFailure : lobbyCreated.m_eResult;
            CSteamID createdLobbySteamId = new(lobbyCreated.m_ulSteamIDLobby);

            if (cancelCount != _cancelCount)
            {
                if (result is EResult.k_EResultOK)
                    SteamMatchmaking.LeaveLobby(createdLobbySteamId);

                return;
            }

            if (result is not EResult.k_EResultOK)
            {
                SetMatchState(MatchState.Idle, $"Steam refused the lobby: {result}. Try again.");

                return;
            }

            SteamMatchmaking.SetLobbyData(createdLobbySteamId, SampleKey, SampleValue);
            SteamMatchmaking.SetLobbyData(createdLobbySteamId, VersionKey, Application.version);
            SteamMatchmaking.SetLobbyData(createdLobbySteamId, StateKey, OpenState);
            WaitInLobby(createdLobbySteamId);
        }

        /// <summary>
        /// Reads the lobby again as a member enters or leaves.
        /// </summary>
        /// <param name="lobbyChatUpdate">Steam's notice.</param>
        private void OnLobbyChatUpdate(LobbyChatUpdate_t lobbyChatUpdate)
        {
            if (_matchState is MatchState.Waiting && lobbyChatUpdate.m_ulSteamIDLobby == _lobbySteamId.m_SteamID)
                ReadLobby();
        }

        /// <summary>
        /// Reads the lobby again as its data changes, which is how every member learns that the match starts.
        /// </summary>
        /// <param name="lobbyDataUpdate">Steam's notice.</param>
        private void OnLobbyDataUpdate(LobbyDataUpdate_t lobbyDataUpdate)
        {
            if (_matchState is MatchState.Waiting && lobbyDataUpdate.m_ulSteamIDLobby == _lobbySteamId.m_SteamID)
                ReadLobby();
        }

        /// <summary>
        /// How far matchmaking has come.
        /// </summary>
        private enum MatchState : byte
        {
            /// <summary>
            /// Matchmaking cannot run, because Steam or one of the scenes is missing.
            /// </summary>
            Unavailable,
            /// <summary>
            /// The player has not pressed Find Match.
            /// </summary>
            Idle,
            /// <summary>
            /// The player is in no lobby yet, and one is being searched for, entered or created.
            /// </summary>
            Searching,
            /// <summary>
            /// The player is in a lobby that waits for more.
            /// </summary>
            Waiting,
            /// <summary>
            /// The game scene is loading.
            /// </summary>
            Loading
        }
    }
}
