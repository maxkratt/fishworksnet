// Matches Steamworks.NET's own platform check, so this compiles out wherever Steamworks.NET does, and not only when it is missing.
#if FISHWORKS_STEAMWORKS && !DISABLESTEAMWORKS && (UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || UNITY_ANDROID || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX)
#define FISHWORKS_STEAMWORKS_ENABLED
#endif
using System;
#if FISHWORKS_STEAMWORKS_ENABLED
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
#endif
using FishNet.Authenticating;
using FishNet.Connection;
using FishNet.Managing;
using FishNet.Transporting;
#if FISHWORKS_STEAMWORKS_ENABLED
using Steamworks;
#endif
using UnityEngine;

namespace Fishworks.NET
{
#if FISHWORKS_STEAMWORKS_ENABLED
    /// <summary>
    /// A FishNet <see cref="Authenticator"/> that admits a client only once Steam has confirmed its auth session ticket belongs to the
    /// SteamID its Fishworks.NET link was authenticated as, and that the account owns the game.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Add it beside the NetworkManager, or assign it to the ServerManager's Authenticator. Both sides run it. The client asks Steam for a
    /// ticket, bound to the server it is linked to, as soon as its link is up and sends it once Steam reports it ready; the server begins
    /// an auth session bound to the link's SteamID and approves the client once Steam answers. The host's own client, paired in process,
    /// is approved at once. Under Multipass, a client of any transport other than Fishworks.NET has no SteamID and is refused.
    /// </para>
    /// <para>
    /// Steam opens one auth session per SteamID. A second link from the same account, such as a player rejoining before the server has
    /// seen the old link die, therefore evicts the first: the older connection is refused or kicked and the newer one takes the session.
    /// </para>
    /// <para>
    /// Steam's callbacks only queue what they report. The queues and every client's deadline are handled on FishNet's tick, which this
    /// listens to only while a client is pending, a session is open or this peer's own ticket is outstanding. A client refused here
    /// reads <see cref="DisconnectReason.Refused"/> when Fishworks.NET is the only transport.
    /// </para>
    /// <para>
    /// The 1024-byte ticket cap is checked after FishNet has deserialized the broadcast, so the memory one bad broadcast costs is
    /// bounded by the transport's reliable message size rather than by the cap.
    /// </para>
    /// <para>
    /// The client's ticket is bound to the server's SteamID. When the server's link reports an identity that is not a SteamID, the ticket is
    /// requested with no identity binding.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    [AddComponentMenu("FishNet/Authenticator/Fishworks.NET Steam Ticket Authenticator")]
    [HelpURL("https://github.com/maxkratt/fishworks.net#steam-ticket-authentication")]
    public class SteamTicketAuthenticator : Authenticator
    {
        /// <inheritdoc/>
        public override event Action<NetworkConnection, bool> OnAuthenticationResult;
        /// <summary>
        /// How long a connecting client has to send its ticket and have Steam approve it before the server refuses it, in seconds.
        /// </summary>
        /// <remarks>At least 1. Read when a client connects.</remarks>
        public int AuthenticationTimeoutSeconds
        {
            get => _authenticationTimeoutSeconds;
            set => _authenticationTimeoutSeconds = Math.Max(MinimumAuthenticationTimeoutSeconds, value);
        }
        /// <summary>
        /// The clients this server has an auth session for, awaiting Steam's verdict or approved. The host's own client is not counted, since it has no session.
        /// </summary>
        public int SessionCount => _sessionSteamIdsByConnection.Count;
        /// <summary>
        /// How long a connecting client has to send its ticket and have Steam approve it, in seconds.
        /// </summary>
        [SerializeField]
        [Tooltip("How long a connecting client has to send its Steam ticket and have Steam approve it, in seconds.")]
        private int _authenticationTimeoutSeconds = DefaultAuthenticationTimeoutSeconds;
        /// <summary>
        /// Connecting clients awaiting their ticket or Steam's verdict, with the SteamID their link was authenticated as and their deadline.
        /// </summary>
        private readonly Dictionary<NetworkConnection, PendingClient> _pendingClients = new();
        /// <summary>
        /// Clients with an open auth session, awaiting Steam's verdict or already approved, by connection.
        /// </summary>
        private readonly Dictionary<NetworkConnection, ulong> _sessionSteamIdsByConnection = new();
        /// <summary>
        /// Clients with an open auth session, by SteamID, which is all a verdict names.
        /// </summary>
        private readonly Dictionary<ulong, NetworkConnection> _sessionConnectionsBySteamId = new();
        /// <summary>
        /// Steam's verdicts on tickets, queued by the callback pump and applied on the tick.
        /// </summary>
        private readonly ConcurrentQueue<ValidateAuthTicketResponse_t> _ticketResponses = new();
        /// <summary>
        /// Steam's reports that this peer's own ticket is ready, queued by the callback pump and applied on the tick.
        /// </summary>
        private readonly ConcurrentQueue<GetAuthSessionTicketResponse_t> _ownTicketReadyResponses = new();
        /// <summary>
        /// Reused for timeouts, so the check allocates nothing.
        /// </summary>
        private readonly List<NetworkConnection> _expiredConnections = new();
        /// <summary>
        /// The buffer Steam writes this peer's own ticket into.
        /// </summary>
        private readonly byte[] _ownTicketBuffer = new byte[MaximumTicketBytes];
        /// <summary>
        /// The registration for ticket verdicts on the user's interface, or <see langword="null"/> while this is not subscribed.
        /// </summary>
        private Callback<ValidateAuthTicketResponse_t> _clientTicketResponseCallback;
        /// <summary>
        /// The registration for ticket verdicts on the game server interface, or <see langword="null"/> while this is not subscribed.
        /// </summary>
        private Callback<ValidateAuthTicketResponse_t> _gameServerTicketResponseCallback;
        /// <summary>
        /// The registration for reports that this peer's own ticket is ready, or <see langword="null"/> while this is not subscribed.
        /// </summary>
        private Callback<GetAuthSessionTicketResponse_t> _ownTicketReadyCallback;
        /// <summary>
        /// The interface the open auth sessions were begun on, which each is ended on.
        /// </summary>
        private SteamNetworkingInterface _sessionNetworkingInterface;
        /// <summary>
        /// The ticket this peer's client last requested, or <see cref="HAuthTicket.Invalid"/> while it has none outstanding.
        /// </summary>
        private HAuthTicket _ownTicket = HAuthTicket.Invalid;
        /// <summary>
        /// How many bytes of <see cref="_ownTicketBuffer"/> hold <see cref="_ownTicket"/>.
        /// </summary>
        private int _ownTicketByteCount;
        /// <summary>
        /// True from requesting this peer's own ticket until it has been sent or has failed, which is when the tick is needed for it.
        /// </summary>
        private bool _isOwnTicketAwaitingReady;
        /// <summary>
        /// True while this authenticator is subscribed to FishNet and Steam, so a teardown never leaves it registered.
        /// </summary>
        private bool _isSubscribed;
        /// <summary>
        /// True while this authenticator listens to FishNet's tick.
        /// </summary>
        private bool _isTickSubscribed;
        /// <summary>
        /// The longest ticket Steam writes, in bytes, which is also the most a client may send.
        /// </summary>
        private const int MaximumTicketBytes = 1024;
        /// <summary>
        /// The time a connecting client is given unless another is set, in seconds.
        /// </summary>
        private const int DefaultAuthenticationTimeoutSeconds = 15;
        /// <summary>
        /// The least time a connecting client may be given, in seconds.
        /// </summary>
        private const int MinimumAuthenticationTimeoutSeconds = 1;

        /// <inheritdoc/>
        public override void InitializeOnce(NetworkManager networkManager)
        {
            base.InitializeOnce(networkManager);

            Subscribe();
        }

        /// <inheritdoc/>
        public override void OnRemoteConnection(NetworkConnection connection)
        {
            if (NetworkManager.TransportManager.IsLocalTransport(connection.TransportIndex, connection.ClientId))
            {
                OnAuthenticationResult?.Invoke(connection, true);

                return;
            }

            string address = connection.GetAddress();

            if (!ulong.TryParse(address, out ulong steamId) || steamId == FishworksTransport.UnsetSteamId)
            {
                NetworkManager.LogWarning($"A client with no SteamID [{address}] was refused. {nameof(SteamTicketAuthenticator)} admits Fishworks.NET clients only.");
                Refuse(connection);

                return;
            }

            long deadline = Stopwatch.GetTimestamp() + _authenticationTimeoutSeconds * Stopwatch.Frequency;
            _pendingClients[connection] = new PendingClient(steamId, deadline, isTicketReceived: false);

            RefreshTickSubscription();
        }

        /// <summary>
        /// Ends every auth session and cancels this peer's ticket when the component goes.
        /// </summary>
        private void OnDestroy() => Unsubscribe();

        /// <summary>
        /// Registers the broadcasts and Steam callbacks. Called once per NetworkManager, and never twice, since a second Steam
        /// subscription would apply every verdict twice.
        /// </summary>
        private void Subscribe()
        {
            if (_isSubscribed)
                return;

            _isSubscribed = true;

            NetworkManager.ServerManager.RegisterBroadcast<SteamAuthTicketBroadcast>(OnTicketReceived, requireAuthentication: false);
            NetworkManager.ServerManager.OnRemoteConnectionState += OnRemoteConnectionState;
            NetworkManager.ServerManager.OnServerConnectionState += OnServerConnectionState;
            NetworkManager.ClientManager.RegisterBroadcast<SteamAuthRevokedBroadcast>(OnRevokedReceived);
            NetworkManager.ClientManager.OnClientConnectionState += OnClientConnectionState;

            // Registering touches no native code, so it works before the game has initialized Steam.
            _clientTicketResponseCallback = SteamNetworkingInterface.Client.CreateValidateAuthTicketCallback(OnTicketResponse);
            _gameServerTicketResponseCallback = SteamNetworkingInterface.GameServer.CreateValidateAuthTicketCallback(OnTicketResponse);
            _ownTicketReadyCallback = Callback<GetAuthSessionTicketResponse_t>.Create(OnOwnTicketReady);
        }

        /// <summary>
        /// Ends every auth session, cancels this peer's ticket, and unregisters everything, so a destroyed authenticator never lingers as
        /// a Steam callback that answers for the next one.
        /// </summary>
        private void Unsubscribe()
        {
            if (!_isSubscribed)
                return;

            _isSubscribed = false;

            EndAllSessions();
            CancelOwnTicket();

            _clientTicketResponseCallback.Dispose();
            _gameServerTicketResponseCallback.Dispose();
            _ownTicketReadyCallback.Dispose();
            _clientTicketResponseCallback = null;
            _gameServerTicketResponseCallback = null;
            _ownTicketReadyCallback = null;

            RefreshTickSubscription();

            if (NetworkManager == null)
                return;

            NetworkManager.ServerManager.UnregisterBroadcast<SteamAuthTicketBroadcast>(OnTicketReceived);
            NetworkManager.ServerManager.OnRemoteConnectionState -= OnRemoteConnectionState;
            NetworkManager.ServerManager.OnServerConnectionState -= OnServerConnectionState;
            NetworkManager.ClientManager.UnregisterBroadcast<SteamAuthRevokedBroadcast>(OnRevokedReceived);
            NetworkManager.ClientManager.OnClientConnectionState -= OnClientConnectionState;
        }

        /// <summary>
        /// Listens to FishNet's tick while there is something to apply or time, and stops once there is not.
        /// </summary>
        /// <remarks>Called after anything that adds or removes a pending client, a session or this peer's own ticket awaiting Steam's report. What Steam queued for nothing is dropped when it stops, and the callbacks queue nothing while it is stopped.</remarks>
        private void RefreshTickSubscription()
        {
            bool isTickWanted = _isSubscribed && (_pendingClients.Count > 0 || _sessionSteamIdsByConnection.Count > 0 || _isOwnTicketAwaitingReady);

            if (isTickWanted == _isTickSubscribed)
                return;

            _isTickSubscribed = isTickWanted;

            if (isTickWanted)
            {
                NetworkManager.TimeManager.OnTick += OnTick;

                return;
            }

            // A NetworkManager already destroyed took its tick event with it.
            if (NetworkManager != null)
                NetworkManager.TimeManager.OnTick -= OnTick;

            _ticketResponses.Clear();
            _ownTicketReadyResponses.Clear();
        }

        /// <summary>
        /// Applies Steam's queued verdicts and report that this peer's ticket is ready, then refuses clients whose time is up.
        /// </summary>
        private void OnTick()
        {
            while (_ticketResponses.TryDequeue(out ValidateAuthTicketResponse_t ticketResponse))
                ApplyTicketResponse(ticketResponse);

            while (_ownTicketReadyResponses.TryDequeue(out GetAuthSessionTicketResponse_t ownTicketReadyResponse))
                ApplyOwnTicketReady(ownTicketReadyResponse);

            RefuseExpiredClients();
            RefreshTickSubscription();
        }

        /// <summary>
        /// Begins an auth session for a connecting client's ticket, bound to the SteamID its link was authenticated as.
        /// </summary>
        /// <param name="connection">The client.</param>
        /// <param name="ticketBroadcast">The ticket.</param>
        /// <param name="channel">The channel it arrived on.</param>
        /// <remarks>A ticket from a client already past this step, or from one this authenticator never saw connect, is ignored.</remarks>
        private void OnTicketReceived(NetworkConnection connection, SteamAuthTicketBroadcast ticketBroadcast, Channel channel)
        {
            if (!_pendingClients.TryGetValue(connection, out PendingClient pendingClient) || pendingClient.IsTicketReceived)
                return;

            ulong steamId = pendingClient.SteamId;
            byte[] ticket = ticketBroadcast.Ticket;

            if (ticket is null || ticket.Length == 0)
            {
                Deny(connection, steamId, "sent an empty ticket");

                return;
            }

            if (ticket.Length > MaximumTicketBytes)
            {
                Deny(connection, steamId, "sent a ticket longer than Steam writes");

                return;
            }

            if (!TryGetServerNetworkingInterface(out SteamNetworkingInterface steamNetworkingInterface))
            {
                Deny(connection, steamId, "sent a ticket while Steam was down");

                return;
            }

            if (!TryBeginAuthSession(steamNetworkingInterface, ticket, steamId, out string refusal, out bool isDuplicate))
            {
                /* Steam opens one session per SteamID, so a player who rejoins before this server sees its old link die is refused until the
                 * old connection, which Steam's networking authenticated as the same account, is put out. */
                if (!isDuplicate || !_sessionConnectionsBySteamId.TryGetValue(steamId, out NetworkConnection staleConnection) || staleConnection == connection)
                {
                    Deny(connection, steamId, refusal);

                    return;
                }

                EvictStaleConnection(staleConnection, steamId);

                // A verdict still queued for the old session must not be applied to the new connection.
                DropQueuedTicketResponses(steamId);

                if (!TryBeginAuthSession(steamNetworkingInterface, ticket, steamId, out refusal, out _))
                {
                    Deny(connection, steamId, refusal);

                    return;
                }
            }

            _sessionNetworkingInterface = steamNetworkingInterface;
            _pendingClients[connection] = new PendingClient(steamId, pendingClient.Deadline, isTicketReceived: true);
            _sessionSteamIdsByConnection[connection] = steamId;
            _sessionConnectionsBySteamId[steamId] = connection;

            RefreshTickSubscription();
        }

        /// <summary>
        /// Gets the interface the Fishworks.NET server runs on, which Steam's auth sessions for its clients belong to.
        /// </summary>
        /// <param name="steamNetworkingInterface">The interface.</param>
        /// <returns><see langword="true"/> when there is a running Fishworks.NET server and its interface is up.</returns>
        private bool TryGetServerNetworkingInterface(out SteamNetworkingInterface steamNetworkingInterface)
        {
            steamNetworkingInterface = null;

            if (!TryGetTransport(out FishworksTransport transport) || transport.ServerSocket.State is not LocalConnectionState.Started)
                return false;

            steamNetworkingInterface = transport.ServerSocket.NetworkingInterface;

            return !steamNetworkingInterface.IsShutDown();
        }

        /// <summary>
        /// Gets the Fishworks.NET transport of this NetworkManager.
        /// </summary>
        /// <param name="transport">The transport.</param>
        /// <returns><see langword="true"/> when the NetworkManager has one, initialized.</returns>
        private bool TryGetTransport(out FishworksTransport transport)
        {
            transport = NetworkManager.TransportManager.GetTransport<FishworksTransport>();

            return transport != null && transport.ServerSocket is not null;
        }

        /// <summary>
        /// Begins an auth session for <paramref name="ticket"/>.
        /// </summary>
        /// <param name="steamNetworkingInterface">The interface to begin it on.</param>
        /// <param name="ticket">The ticket the client sent, whose whole length is read.</param>
        /// <param name="steamId">The SteamID the client's link was authenticated as.</param>
        /// <param name="refusal">Why Steam refused the ticket, as the end of a sentence, or <see langword="null"/> when it began the session.</param>
        /// <param name="isDuplicate"><see langword="true"/> when Steam refused because <paramref name="steamId"/> already holds a session.</param>
        /// <returns><see langword="true"/> when Steam began the session.</returns>
        private static bool TryBeginAuthSession(SteamNetworkingInterface steamNetworkingInterface, byte[] ticket, ulong steamId, out string refusal, out bool isDuplicate)
        {
            EBeginAuthSessionResult beginAuthSessionResult = steamNetworkingInterface.BeginAuthSession(ticket, ticket.Length, new CSteamID(steamId));

            isDuplicate = beginAuthSessionResult is EBeginAuthSessionResult.k_EBeginAuthSessionResultDuplicateRequest;
            refusal = beginAuthSessionResult is EBeginAuthSessionResult.k_EBeginAuthSessionResultOK ? null : $"sent a ticket Steam refused: [{beginAuthSessionResult}]";

            return refusal is null;
        }

        /// <summary>
        /// Ends the session an older connection holds for <paramref name="steamId"/> and puts that connection out, so the player's newer
        /// connection can open one.
        /// </summary>
        /// <param name="staleConnection">The older connection holding the session.</param>
        /// <param name="steamId">The SteamID both connections were authenticated as.</param>
        private void EvictStaleConnection(NetworkConnection staleConnection, ulong steamId)
        {
            bool isAuthenticated = staleConnection.IsAuthenticated;

            EndSession(staleConnection);

            if (!isAuthenticated)
            {
                Deny(staleConnection, steamId, "was replaced by a newer connection with the same SteamID");

                return;
            }

            NetworkManager.LogWarning($"Client [{steamId}] joined again on a new connection, so its old connection was kicked.");
            RecordRefusal(staleConnection);
            staleConnection.Disconnect(true);
        }

        /// <summary>
        /// Drops Steam's queued verdicts for a SteamID, which belong to a session that has ended.
        /// </summary>
        /// <param name="steamId">The SteamID whose verdicts to drop.</param>
        /// <remarks>Runs on the tick, like the queue's other consumer, so the queue holds only what was there at the start.</remarks>
        private void DropQueuedTicketResponses(ulong steamId)
        {
            int queuedCount = _ticketResponses.Count;

            for (int i = 0; i < queuedCount; i++)
            {
                if (_ticketResponses.TryDequeue(out ValidateAuthTicketResponse_t ticketResponse) && ticketResponse.m_SteamID.m_SteamID != steamId)
                    _ticketResponses.Enqueue(ticketResponse);
            }
        }

        /// <summary>
        /// Approves or refuses a client as Steam judged its ticket.
        /// </summary>
        /// <param name="ticketResponse">Steam's verdict.</param>
        private void ApplyTicketResponse(ValidateAuthTicketResponse_t ticketResponse)
        {
            ulong steamId = ticketResponse.m_SteamID.m_SteamID;

            if (!_sessionConnectionsBySteamId.TryGetValue(steamId, out NetworkConnection connection))
                return;

            EAuthSessionResponse authSessionResponse = ticketResponse.m_eAuthSessionResponse;

            if (authSessionResponse is EAuthSessionResponse.k_EAuthSessionResponseOK)
            {
                if (_pendingClients.Remove(connection))
                    OnAuthenticationResult?.Invoke(connection, true);

                return;
            }

            // A verdict withdrawn after approval, such as a VAC ban mid-session, kicks the client and tells it why first.
            if (connection.IsAuthenticated)
            {
                NetworkManager.LogWarning($"Steam withdrew its approval of client [{steamId}]: [{authSessionResponse}], so it was kicked.");
                NetworkManager.ServerManager.Broadcast(connection, new SteamAuthRevokedBroadcast { Response = authSessionResponse.ToString() });
                EndSession(connection);
                RecordRefusal(connection);
                connection.Disconnect(false);

                return;
            }

            EndSession(connection);
            Deny(connection, steamId, $"was refused by Steam: [{authSessionResponse}]");
        }

        /// <summary>
        /// Refuses clients that did not send a ticket, or that Steam did not answer for, in time.
        /// </summary>
        private void RefuseExpiredClients()
        {
            if (_pendingClients.Count == 0)
                return;

            long now = Stopwatch.GetTimestamp();

            foreach (KeyValuePair<NetworkConnection, PendingClient> pendingClient in _pendingClients)
            {
                if (now >= pendingClient.Value.Deadline)
                    _expiredConnections.Add(pendingClient.Key);
            }

            foreach (NetworkConnection expiredConnection in _expiredConnections)
            {
                if (!_pendingClients.TryGetValue(expiredConnection, out PendingClient expiredClient))
                    continue;

                EndSession(expiredConnection);
                Deny(expiredConnection, expiredClient.SteamId, expiredClient.IsTicketReceived ? "was not answered for by Steam in time" : "sent no ticket in time");
            }

            _expiredConnections.Clear();
        }

        /// <summary>
        /// Ends a departing client's auth session, which Steam would otherwise keep open.
        /// </summary>
        /// <param name="connection">The client.</param>
        /// <param name="remoteConnectionStateArgs">The state change.</param>
        private void OnRemoteConnectionState(NetworkConnection connection, RemoteConnectionStateArgs remoteConnectionStateArgs)
        {
            if (remoteConnectionStateArgs.ConnectionState != RemoteConnectionState.Stopped)
                return;

            _pendingClients.Remove(connection);
            EndSession(connection);
            RefreshTickSubscription();
        }

        /// <summary>
        /// Ends every auth session when the server stops.
        /// </summary>
        /// <param name="serverConnectionStateArgs">The state change.</param>
        private void OnServerConnectionState(ServerConnectionStateArgs serverConnectionStateArgs)
        {
            if (serverConnectionStateArgs.ConnectionState != LocalConnectionState.Stopped || NetworkManager.ServerManager.Started)
                return;

            EndAllSessions();
            RefreshTickSubscription();
        }

        /// <summary>
        /// Ends a client's auth session, if it has one.
        /// </summary>
        /// <param name="connection">The client.</param>
        private void EndSession(NetworkConnection connection)
        {
            if (!_sessionSteamIdsByConnection.Remove(connection, out ulong steamId))
                return;

            _sessionConnectionsBySteamId.Remove(steamId);

            if (!_sessionNetworkingInterface.IsShutDown())
                _sessionNetworkingInterface.EndAuthSession(new CSteamID(steamId));
        }

        /// <summary>
        /// Ends every auth session and forgets every pending client.
        /// </summary>
        private void EndAllSessions()
        {
            List<NetworkConnection> sessionConnections = new(_sessionSteamIdsByConnection.Keys);

            foreach (NetworkConnection sessionConnection in sessionConnections)
                EndSession(sessionConnection);

            _pendingClients.Clear();
        }

        /// <summary>
        /// Refuses a connecting client and logs why.
        /// </summary>
        /// <param name="connection">The client.</param>
        /// <param name="steamId">Its SteamID.</param>
        /// <param name="reason">Why, as the end of a sentence.</param>
        private void Deny(NetworkConnection connection, ulong steamId, string reason)
        {
            _pendingClients.Remove(connection);

            NetworkManager.LogWarning($"Client [{steamId}] {reason}, so it was refused.");
            Refuse(connection);
            RefreshTickSubscription();
        }

        /// <summary>
        /// Tells FishNet a client failed authentication, and the transport to close it as refused.
        /// </summary>
        /// <param name="connection">The client.</param>
        private void Refuse(NetworkConnection connection)
        {
            RecordRefusal(connection);
            OnAuthenticationResult?.Invoke(connection, false);
        }

        /// <summary>
        /// Has the transport close a client as <see cref="DisconnectReason.Refused"/>, where Fishworks.NET is the only transport.
        /// </summary>
        /// <param name="connection">The client.</param>
        /// <remarks>Under Multipass the connection id is Multipass's rather than the transport's, so the client reads <see cref="DisconnectReason.Disconnected"/> instead.</remarks>
        private void RecordRefusal(NetworkConnection connection)
        {
            if (TryGetTransport(out FishworksTransport transport) && NetworkManager.TransportManager.Transport == transport)
                transport.RecordRefusal(connection.ClientId);
        }

        /// <summary>
        /// Queues one of Steam's verdicts. Runs inside Steam's callback pump, which must only queue.
        /// </summary>
        /// <param name="ticketResponse">Steam's verdict.</param>
        /// <remarks>Nothing is queued while the tick is stopped, since nothing would apply it. Beginning a session subscribes the tick before the pump can deliver its verdict.</remarks>
        private void OnTicketResponse(ValidateAuthTicketResponse_t ticketResponse)
        {
            if (_isTickSubscribed)
                _ticketResponses.Enqueue(ticketResponse);
        }

        /// <summary>
        /// Requests this peer's ticket when its client links up to another peer's server, and cancels it when the link drops.
        /// </summary>
        /// <param name="clientConnectionStateArgs">The state change.</param>
        private void OnClientConnectionState(ClientConnectionStateArgs clientConnectionStateArgs)
        {
            LocalConnectionState connectionState = clientConnectionStateArgs.ConnectionState;

            if (connectionState is LocalConnectionState.Stopped)
                CancelOwnTicket();
            else if (connectionState is LocalConnectionState.Started && !NetworkManager.IsServerStarted)
                RequestOwnTicket();
        }

        /// <summary>
        /// Logs the reason a server gave for kicking this client after Steam withdrew its approval.
        /// </summary>
        /// <param name="revokedBroadcast">The server's word.</param>
        /// <param name="channel">The channel it arrived on.</param>
        private void OnRevokedReceived(SteamAuthRevokedBroadcast revokedBroadcast, Channel channel) =>
            NetworkManager.LogWarning($"The server kicked this client because Steam withdrew its approval: [{revokedBroadcast.Response}].");

        /// <summary>
        /// Asks Steam for this peer's ticket, bound to the server it is linked to; <see cref="ApplyOwnTicketReady"/> sends it once Steam
        /// reports it ready.
        /// </summary>
        /// <remarks>Sending the ticket before Steam has readied it fails the server's check on a quick rejoin, so it waits for Steam's report.</remarks>
        private void RequestOwnTicket()
        {
            CancelOwnTicket();

            if (SteamNetworkingInterface.Client.IsShutDown())
            {
                NetworkManager.LogError("Steam is not initialized, so this client has no Steam ticket and the server will refuse it.");

                return;
            }

            /* The ticket is bound to the server's identity, so a server that is handed it cannot replay it to another. Without a Steam
             * link to read it from, such as under Multipass, or when the link's identity is not a SteamID, the identity stays invalid
             * and the ticket is unbound. */
            SteamNetworkingIdentity serverIdentity = default;

            if (TryGetTransport(out FishworksTransport transport) && transport.ClientSocket.TryGetServerIdentity(out SteamNetworkingIdentity linkIdentity) && linkIdentity.GetSteamID64() != FishworksTransport.UnsetSteamId)
                serverIdentity = linkIdentity;

            _ownTicket = SteamUser.GetAuthSessionTicket(_ownTicketBuffer, MaximumTicketBytes, out uint ticketSize, ref serverIdentity);

            if (_ownTicket == HAuthTicket.Invalid)
            {
                NetworkManager.LogError("Steam did not issue an auth session ticket, so the server will refuse this client.");

                return;
            }

            _ownTicketByteCount = (int)ticketSize;
            _isOwnTicketAwaitingReady = true;

            RefreshTickSubscription();
        }

        /// <summary>
        /// Queues Steam's report that this peer's own ticket is ready. Runs inside Steam's callback pump, which must only queue.
        /// </summary>
        /// <param name="ownTicketReadyResponse">Steam's report.</param>
        /// <remarks>Nothing is queued while the tick is stopped, since nothing would apply it. Requesting the ticket subscribes the tick before the pump can deliver its report.</remarks>
        private void OnOwnTicketReady(GetAuthSessionTicketResponse_t ownTicketReadyResponse)
        {
            if (_isTickSubscribed)
                _ownTicketReadyResponses.Enqueue(ownTicketReadyResponse);
        }

        /// <summary>
        /// Sends this peer's ticket to the server once Steam reports it ready, or logs why Steam could not ready it.
        /// </summary>
        /// <param name="ownTicketReadyResponse">Steam's report.</param>
        private void ApplyOwnTicketReady(GetAuthSessionTicketResponse_t ownTicketReadyResponse)
        {
            // A report for a ticket already cancelled, or replaced by a newer connect, has nothing left to send.
            if (!_isOwnTicketAwaitingReady || ownTicketReadyResponse.m_hAuthTicket != _ownTicket)
                return;

            // Either way the report settles the ticket, so the tick has nothing left to wait for. The handle stays for cancelling it on stop.
            _isOwnTicketAwaitingReady = false;

            if (ownTicketReadyResponse.m_eResult is not EResult.k_EResultOK)
            {
                NetworkManager.LogError($"Steam could not ready an auth session ticket: [{ownTicketReadyResponse.m_eResult}], so the server will refuse this client.");

                return;
            }

            if (!NetworkManager.ClientManager.Started)
                return;

            // FishNet writes an array whole, so the ticket is copied into one of its exact length, once per connect.
            byte[] ticket = new byte[_ownTicketByteCount];
            Array.Copy(_ownTicketBuffer, ticket, _ownTicketByteCount);

            NetworkManager.ClientManager.Broadcast(new SteamAuthTicketBroadcast { Ticket = ticket });
        }

        /// <summary>
        /// Cancels this peer's outstanding ticket, so it can no longer be used.
        /// </summary>
        private void CancelOwnTicket()
        {
            if (_ownTicket == HAuthTicket.Invalid)
                return;

            if (!SteamNetworkingInterface.Client.IsShutDown())
                SteamUser.CancelAuthTicket(_ownTicket);

            _ownTicket = HAuthTicket.Invalid;
            _isOwnTicketAwaitingReady = false;

            RefreshTickSubscription();
        }

        /// <summary>
        /// A connecting client this server has not approved yet.
        /// </summary>
        private readonly struct PendingClient
        {
            /// <summary>
            /// The SteamID the client's link was authenticated as.
            /// </summary>
            public readonly ulong SteamId;
            /// <summary>
            /// The <see cref="Stopwatch"/> timestamp by which Steam has to approve the client.
            /// </summary>
            public readonly long Deadline;
            /// <summary>
            /// True once the client's ticket has begun an auth session, so only Steam's verdict is awaited.
            /// </summary>
            public readonly bool IsTicketReceived;

            /// <summary>
            /// Creates a new instance.
            /// </summary>
            /// <param name="steamId">The SteamID the client's link was authenticated as.</param>
            /// <param name="deadline">The timestamp by which Steam has to approve the client.</param>
            /// <param name="isTicketReceived">True once the client's ticket has begun an auth session.</param>
            public PendingClient(ulong steamId, long deadline, bool isTicketReceived)
            {
                SteamId = steamId;
                Deadline = deadline;
                IsTicketReceived = isTicketReceived;
            }
        }
    }
#else
    /// <summary>
    /// A FishNet <see cref="Authenticator"/> that refuses every client, because Steamworks.NET is compiled out or not installed, so Steam
    /// cannot vouch for anyone.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("FishNet/Authenticator/Fishworks.NET Steam Ticket Authenticator")]
    [HelpURL("https://github.com/maxkratt/fishworks.net#steam-ticket-authentication")]
    public class SteamTicketAuthenticator : Authenticator
    {
        /// <inheritdoc/>
        public override event Action<NetworkConnection, bool> OnAuthenticationResult;
        /// <summary>
        /// How long a connecting client has to send its ticket and have Steam approve it, in seconds, which nothing reads without Steamworks.NET.
        /// </summary>
        /// <remarks>At least 1.</remarks>
        public int AuthenticationTimeoutSeconds
        {
            get => _authenticationTimeoutSeconds;
            set => _authenticationTimeoutSeconds = Math.Max(1, value);
        }
        /// <summary>
        /// The clients this server has an auth session for, which is none without Steamworks.NET.
        /// </summary>
        public int SessionCount => 0;
        /// <summary>
        /// How long a connecting client has to send its ticket and have Steam approve it, in seconds.
        /// </summary>
        [SerializeField]
        [Tooltip("How long a connecting client has to send its Steam ticket and have Steam approve it, in seconds.")]
        private int _authenticationTimeoutSeconds = 15;

        /// <summary>
        /// Refuses a client, and logs why.
        /// </summary>
        /// <param name="connection">The client.</param>
        public override void OnRemoteConnection(NetworkConnection connection)
        {
            NetworkManager.LogError($"A client was refused. {nameof(SteamTicketAuthenticator)} cannot check Steam tickets without Steamworks.NET, which is not installed or is compiled out for this build target.");
            OnAuthenticationResult?.Invoke(connection, false);
        }
    }
#endif
}
