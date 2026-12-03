using System;
using System.Collections.Generic;
using FishNet.Broadcast;
using FishNet.Connection;
using FishNet.Managing;
using FishNet.Transporting;
using UnityEngine;

namespace Fishworks
{
    /// <summary>
    /// The SteamID of every client, as each peer knows it, filled while <see cref="FishworksTransport.ShareSteamIdsEnabled"/> is on.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The server records each client's SteamID as Fishworks authenticated its link once FishNet authenticates the client, tells the others,
    /// and sends the newcomer everyone already present. Clients of any other transport under Multipass have no SteamID and are left out.
    /// </para>
    /// <para>
    /// Only the server's records are authoritative: a client learns them from the server and cannot vouch for anyone itself. While sharing
    /// is off nothing is registered or sent, and this stays empty.
    /// </para>
    /// </remarks>
    public sealed class SharedSteamIds
    {
        /// <summary>
        /// Raised on any peer when a client's SteamID becomes known, or when the client leaves.
        /// </summary>
        /// <remarks>Also raised, as a leave, for every entry dropped when this peer's server or client stops, or sharing is turned off.</remarks>
        public event SteamIdChangedHandler SteamIdChanged;
        /// <summary>
        /// Handler for the <see cref="SteamIdChanged"/> event.
        /// </summary>
        /// <param name="clientId">The <c>NetworkConnection.ClientId</c> of the client.</param>
        /// <param name="steamId">The client's SteamID64, or <see cref="FishworksTransport.UnsetSteamId"/> when the client has left.</param>
        public delegate void SteamIdChangedHandler(int clientId, ulong steamId);
        /// <summary>
        /// The clients whose SteamID this peer knows, by <c>NetworkConnection.ClientId</c>.
        /// </summary>
        public IReadOnlyDictionary<int, ulong> SteamIds => _steamIdsByClientId;
        /// <summary>
        /// The SteamID64 of each known client, by <c>NetworkConnection.ClientId</c>.
        /// </summary>
        private readonly Dictionary<int, ulong> _steamIdsByClientId = new();
        /// <summary>
        /// The <c>NetworkConnection.ClientId</c> of each known client, by SteamID64.
        /// </summary>
        private readonly Dictionary<ulong, int> _clientIdsBySteamId = new();
        /// <summary>
        /// The NetworkManager sharing runs on, or <see langword="null"/> while it is off.
        /// </summary>
        private NetworkManager _networkManager;
        /// <summary>
        /// True once the client's handler for <see cref="SteamIdBroadcast"/> is registered.
        /// </summary>
        private bool _isBroadcastRegistered;

        /// <summary>
        /// Creates a new instance, owned by a <see cref="FishworksTransport"/>.
        /// </summary>
        internal SharedSteamIds()
        {
        }

        /// <summary>
        /// Gets the SteamID of a connected client.
        /// </summary>
        /// <param name="clientId">The client's <c>NetworkConnection.ClientId</c>, on any peer.</param>
        /// <param name="steamId">The client's SteamID64, as Steam authenticated its link.</param>
        /// <returns><see langword="true"/> when this peer knows it.</returns>
        public bool TryGetSteamId(int clientId, out ulong steamId) => _steamIdsByClientId.TryGetValue(clientId, out steamId);

        /// <summary>
        /// Gets the SteamID of a connected client.
        /// </summary>
        /// <param name="connection">The client's connection, on any peer.</param>
        /// <param name="steamId">The client's SteamID64, as Steam authenticated its link.</param>
        /// <returns><see langword="true"/> when this peer knows it.</returns>
        public bool TryGetSteamId(NetworkConnection connection, out ulong steamId)
        {
            steamId = FishworksTransport.UnsetSteamId;

            return connection is not null && TryGetSteamId(connection.ClientId, out steamId);
        }

        /// <summary>
        /// Gets the client id of the client playing as a SteamID.
        /// </summary>
        /// <param name="steamId">The SteamID64 to find.</param>
        /// <param name="clientId">The client's <c>NetworkConnection.ClientId</c>.</param>
        /// <returns><see langword="true"/> when this peer knows a client with that SteamID.</returns>
        /// <remarks>When several clients share the SteamID, this is the most recently recorded one, or another still known once that one leaves.</remarks>
        public bool TryGetClientId(ulong steamId, out int clientId) => _clientIdsBySteamId.TryGetValue(steamId, out clientId);

        /// <summary>
        /// Gets this peer's connection for the client playing as a SteamID.
        /// </summary>
        /// <param name="steamId">The SteamID64 to find.</param>
        /// <param name="connection">The server's connection on the server, or the client's view of it on a client.</param>
        /// <returns><see langword="true"/> when this peer knows the SteamID and holds a connection for its client.</returns>
        public bool TryGetConnection(ulong steamId, out NetworkConnection connection)
        {
            connection = null;

            if (_networkManager == null || !TryGetClientId(steamId, out int clientId))
                return false;

            Dictionary<int, NetworkConnection> clients = _networkManager.IsServerStarted ? _networkManager.ServerManager.Clients : _networkManager.ClientManager.Clients;

            return clients.TryGetValue(clientId, out connection);
        }

        /// <summary>
        /// Starts sharing on a NetworkManager, or stops when it is <see langword="null"/>. Stopping forgets every client.
        /// </summary>
        /// <param name="networkManager">The NetworkManager, or <see langword="null"/> to stop.</param>
        internal void SetNetworkManager(NetworkManager networkManager)
        {
            if (networkManager == _networkManager)
                return;

            if (_networkManager != null)
            {
                _networkManager.ServerManager.OnAuthenticationResult -= OnServerAuthenticationResult;
                _networkManager.ServerManager.OnRemoteConnectionState -= OnRemoteConnectionState;
                _networkManager.ServerManager.OnServerConnectionState -= OnServerConnectionState;
                _networkManager.ClientManager.OnClientConnectionState -= OnClientConnectionState;

                if (_isBroadcastRegistered)
                    _networkManager.ClientManager.UnregisterBroadcast<SteamIdBroadcast>(OnSteamIdReceived);

                _isBroadcastRegistered = false;
                ForgetAll();
            }

            _networkManager = networkManager;

            if (_networkManager == null)
                return;

            _networkManager.ServerManager.OnAuthenticationResult += OnServerAuthenticationResult;
            _networkManager.ServerManager.OnRemoteConnectionState += OnRemoteConnectionState;
            _networkManager.ServerManager.OnServerConnectionState += OnServerConnectionState;
            _networkManager.ClientManager.OnClientConnectionState += OnClientConnectionState;

            /* The transport is initialized before the ClientManager, which cannot register a broadcast until it is; the client's start
             * registers it then, before anything can arrive. */
            if (_networkManager.Initialized)
                RegisterBroadcast();
        }

        /// <summary>
        /// Registers the client's handler for <see cref="SteamIdBroadcast"/>, once.
        /// </summary>
        private void RegisterBroadcast()
        {
            if (_isBroadcastRegistered)
                return;

            _isBroadcastRegistered = true;
            _networkManager.ClientManager.RegisterBroadcast<SteamIdBroadcast>(OnSteamIdReceived);
        }

        /// <summary>
        /// Records an authenticated client's SteamID, tells the other clients, and sends the newcomer everyone already present.
        /// </summary>
        /// <param name="connection">The client.</param>
        /// <param name="isAuthenticated">True when FishNet authenticated it.</param>
        private void OnServerAuthenticationResult(NetworkConnection connection, bool isAuthenticated)
        {
            if (!isAuthenticated || !TryReadSteamId(connection, out ulong steamId))
                return;

            int clientId = connection.ClientId;
            Record(clientId, steamId);

            SteamIdBroadcast steamIdBroadcast = new() { ClientId = clientId, SteamId = steamId };
            bool isNewcomerLocal = IsLocalClient(connection);

            foreach (NetworkConnection client in _networkManager.ServerManager.Clients.Values)
            {
                if (client == connection || !client.IsAuthenticated || IsLocalClient(client))
                    continue;

                _networkManager.ServerManager.Broadcast(client, steamIdBroadcast);
            }

            // The host's own client shares these records with its server.
            if (isNewcomerLocal)
                return;

            foreach (KeyValuePair<int, ulong> steamIdByClientId in _steamIdsByClientId)
                _networkManager.ServerManager.Broadcast(connection, new SteamIdBroadcast { ClientId = steamIdByClientId.Key, SteamId = steamIdByClientId.Value });
        }

        /// <summary>
        /// Forgets a departing client's SteamID and tells the remaining clients.
        /// </summary>
        /// <param name="connection">The client.</param>
        /// <param name="remoteConnectionStateArgs">The state change.</param>
        private void OnRemoteConnectionState(NetworkConnection connection, RemoteConnectionStateArgs remoteConnectionStateArgs)
        {
            if (remoteConnectionStateArgs.ConnectionState != RemoteConnectionState.Stopped)
                return;

            int clientId = connection.ClientId;

            if (!Forget(clientId))
                return;

            SteamIdBroadcast steamIdBroadcast = new() { ClientId = clientId, SteamId = FishworksTransport.UnsetSteamId };

            foreach (NetworkConnection client in _networkManager.ServerManager.Clients.Values)
            {
                if (client == connection || !client.IsAuthenticated || IsLocalClient(client))
                    continue;

                _networkManager.ServerManager.Broadcast(client, steamIdBroadcast);
            }
        }

        /// <summary>
        /// Forgets every client once the last server stops.
        /// </summary>
        /// <param name="serverConnectionStateArgs">The state change.</param>
        private void OnServerConnectionState(ServerConnectionStateArgs serverConnectionStateArgs)
        {
            if (serverConnectionStateArgs.ConnectionState == LocalConnectionState.Stopped && !_networkManager.ServerManager.IsAnyServerStarted())
                ForgetAll();
        }

        /// <summary>
        /// Reads the SteamID Fishworks authenticated a client's link as, through FishNet's address lookup so Multipass maps the id.
        /// </summary>
        /// <param name="connection">The client.</param>
        /// <param name="steamId">The SteamID64.</param>
        /// <returns><see langword="true"/> when the client has a SteamID.</returns>
        private static bool TryReadSteamId(NetworkConnection connection, out ulong steamId) =>
            ulong.TryParse(connection.GetAddress(), out steamId) && steamId != FishworksTransport.UnsetSteamId;

        /// <summary>
        /// Checks whether a client is the host's own, paired in process.
        /// </summary>
        /// <param name="connection">The client.</param>
        /// <returns><see langword="true"/> for the host's own client.</returns>
        private bool IsLocalClient(NetworkConnection connection) =>
            _networkManager.TransportManager.IsLocalTransport(connection.TransportIndex, connection.ClientId);

        /// <summary>
        /// Applies the server's word about a client, unless this peer is the host, whose records are the server's own.
        /// </summary>
        /// <param name="steamIdBroadcast">The server's word.</param>
        /// <param name="channel">The channel it arrived on.</param>
        private void OnSteamIdReceived(SteamIdBroadcast steamIdBroadcast, Channel channel)
        {
            if (_networkManager.IsServerStarted)
                return;

            if (steamIdBroadcast.SteamId == FishworksTransport.UnsetSteamId)
                Forget(steamIdBroadcast.ClientId);
            else
                Record(steamIdBroadcast.ClientId, steamIdBroadcast.SteamId);
        }

        /// <summary>
        /// Registers the broadcast handler as the client starts, and forgets every client once the client has stopped and no server runs.
        /// </summary>
        /// <param name="clientConnectionStateArgs">The state change.</param>
        private void OnClientConnectionState(ClientConnectionStateArgs clientConnectionStateArgs)
        {
            LocalConnectionState connectionState = clientConnectionStateArgs.ConnectionState;

            if (connectionState is LocalConnectionState.Starting or LocalConnectionState.Started)
                RegisterBroadcast();

            if (connectionState == LocalConnectionState.Stopped && !_networkManager.IsServerStarted)
                ForgetAll();
        }

        /// <summary>
        /// Records a client's SteamID, raising <see cref="SteamIdChanged"/> unless it is already known.
        /// </summary>
        /// <param name="clientId">The client's <c>NetworkConnection.ClientId</c>.</param>
        /// <param name="steamId">Its SteamID64.</param>
        private void Record(int clientId, ulong steamId)
        {
            if (_steamIdsByClientId.TryGetValue(clientId, out ulong recordedSteamId))
            {
                if (recordedSteamId == steamId)
                    return;

                _clientIdsBySteamId.Remove(recordedSteamId);
            }

            _steamIdsByClientId[clientId] = steamId;
            _clientIdsBySteamId[steamId] = clientId;
            RaiseSteamIdChanged(clientId, steamId);
        }

        /// <summary>
        /// Forgets a client, raising <see cref="SteamIdChanged"/> as a leave.
        /// </summary>
        /// <param name="clientId">The client's <c>NetworkConnection.ClientId</c>.</param>
        /// <returns><see langword="true"/> when the client was known.</returns>
        /// <remarks>When the SteamID lookup pointed at this client and another known client shares the SteamID, it is pointed at that one instead.</remarks>
        private bool Forget(int clientId)
        {
            if (!_steamIdsByClientId.Remove(clientId, out ulong steamId))
                return false;

            if (_clientIdsBySteamId.TryGetValue(steamId, out int recordedClientId) && recordedClientId == clientId)
            {
                _clientIdsBySteamId.Remove(steamId);

                foreach (KeyValuePair<int, ulong> steamIdByClientId in _steamIdsByClientId)
                {
                    if (steamIdByClientId.Value != steamId)
                        continue;

                    _clientIdsBySteamId[steamId] = steamIdByClientId.Key;

                    break;
                }
            }

            RaiseSteamIdChanged(clientId, FishworksTransport.UnsetSteamId);

            return true;
        }

        /// <summary>
        /// Forgets every client, raising <see cref="SteamIdChanged"/> for each as a leave.
        /// </summary>
        private void ForgetAll()
        {
            if (_steamIdsByClientId.Count == 0)
                return;

            List<int> clientIds = new(_steamIdsByClientId.Keys);

            foreach (int clientId in clientIds)
                Forget(clientId);
        }

        /// <summary>
        /// Raises <see cref="SteamIdChanged"/>, logging a handler that throws rather than letting it break the walk.
        /// </summary>
        /// <param name="clientId">The client's <c>NetworkConnection.ClientId</c>.</param>
        /// <param name="steamId">Its SteamID64, or <see cref="FishworksTransport.UnsetSteamId"/> for a leave.</param>
        private void RaiseSteamIdChanged(int clientId, ulong steamId)
        {
            try
            {
                SteamIdChanged?.Invoke(clientId, steamId);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }
    }

    /// <summary>
    /// The server's word to a client that a connected client has a SteamID, or has left, sent while
    /// <see cref="FishworksTransport.ShareSteamIdsEnabled"/> is on.
    /// </summary>
    public struct SteamIdBroadcast : IBroadcast
    {
        /// <summary>
        /// The <c>NetworkConnection.ClientId</c> of the client this is about.
        /// </summary>
        public int ClientId;
        /// <summary>
        /// The client's SteamID64 as Steam authenticated its link, or <see cref="FishworksTransport.UnsetSteamId"/> when the client has left.
        /// </summary>
        public ulong SteamId;
    }
}
