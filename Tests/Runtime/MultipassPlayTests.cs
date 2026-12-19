using System.Collections;
using System.Linq;
using FishNet.Connection;
using FishNet.Managing.Server;
using NUnit.Framework;
using Steamworks;
using UnityEngine.TestTools;

namespace Fishworks.NET.Tests
{
    /// <summary>
    /// Covers Fishworks.NET beside Tugboat under FishNet's Multipass, on a running Steam.
    /// </summary>
    public class MultipassPlayTests : SteamPlayTests
    {
        /// <summary>
        /// One server admits a client of each transport, reaches both with one broadcast, and drops one without the other.
        /// </summary>
        /// <returns>The coroutine driving the case.</returns>
        [UnityTest]
        [Timeout(CaseTimeoutMilliseconds)]
        public IEnumerator Server_ServesClientsOfBothTransports()
        {
            TestPeer server = Track(new("Server", PeerTransports.Both));
            TestPeer steamClient = Track(new("Steam Client"));
            TestPeer tugboatClient = Track(new("Tugboat Client", PeerTransports.Tugboat));
            StartServer(server);

            yield return Join(server, steamClient);

            tugboatClient.Tugboat.SetClientAddress("127.0.0.1");
            tugboatClient.Tugboat.SetPort(server.Tugboat.GetPort());
            Assert.That(tugboatClient.NetworkManager.ClientManager.StartConnection(), Is.True);

            yield return WaitUntil(() => tugboatClient.IsJoined && server.ClientCount == 2, "The Tugboat client never joined.");

            NetworkConnection steamConnection = server.NetworkManager.ServerManager.Clients.Values.Single(connection => connection.TransportIndex == server.Transport.Index);

            Assert.That(steamConnection.GetAddress(), Is.EqualTo(SteamUser.GetSteamID().m_SteamID.ToString()));

            server.NetworkManager.ServerManager.Broadcast(new TestBroadcast { Payload = new byte[] { 1 } });
            steamClient.NetworkManager.ClientManager.Broadcast(new TestBroadcast { Payload = new byte[] { 2 } });
            tugboatClient.NetworkManager.ClientManager.Broadcast(new TestBroadcast { Payload = new byte[] { 3 } });

            yield return WaitUntil(() => steamClient.ClientReceived.Count == 1 && tugboatClient.ClientReceived.Count == 1 && server.ServerReceived.Count == 2, "Not every broadcast arrived.");

            Assert.That(server.ServerReceived.Single(receivedBroadcast => receivedBroadcast.ClientId == steamConnection.ClientId).Payload, Is.EqualTo(new byte[] { 2 }));

            server.NetworkManager.ServerManager.Kick(steamConnection, KickReason.UnusualActivity);

            yield return WaitUntil(() => steamClient.IsClientStopped && server.ClientCount == 1, "The kicked client never dropped.");

            // FishNet's kick names Multipass's connection id, so the kick reason does not travel.
            Assert.That(steamClient.Transport.LastDisconnectReason, Is.EqualTo(DisconnectReason.Disconnected));
            Assert.That(tugboatClient.IsJoined, Is.True);
        }

        /// <summary>
        /// A ticket-checking server refuses the Tugboat client, which has no SteamID, and approves the Fishworks.NET one.
        /// </summary>
        /// <returns>The coroutine driving the case.</returns>
        [UnityTest]
        [Timeout(CaseTimeoutMilliseconds)]
        public IEnumerator TicketAuthenticator_AdmitsOnlyTheFishworksClient()
        {
            TestPeer server = Track(new("Server", PeerTransports.Both, isTicketRequired: true));
            TestPeer steamClient = Track(new("Steam Client", isTicketRequired: true));
            TestPeer tugboatClient = Track(new("Tugboat Client", PeerTransports.Tugboat));
            StartServer(server);

            yield return Join(server, steamClient);

            tugboatClient.Tugboat.SetClientAddress("127.0.0.1");
            tugboatClient.Tugboat.SetPort(server.Tugboat.GetPort());
            Assert.That(tugboatClient.NetworkManager.ClientManager.StartConnection(), Is.True);

            yield return WaitUntil(() => tugboatClient.NetworkManager.ClientManager.Started, "The Tugboat client never connected.");
            yield return WaitUntil(() => !tugboatClient.NetworkManager.ClientManager.Started, "The Tugboat client was not refused.");

            Assert.That(steamClient.IsJoined, Is.True);
            Assert.That(server.Authenticator.SessionCount, Is.EqualTo(1));
        }
    }
}
