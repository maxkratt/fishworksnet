using System.Collections;
using NUnit.Framework;
using Steamworks;
using UnityEngine.TestTools;

namespace Fishworks.NET.Tests
{
    /// <summary>
    /// Covers <see cref="SteamTicketAuthenticator"/> and <see cref="SharedSteamIds"/> on a running Steam.
    /// </summary>
    public class IdentityPlayTests : SteamPlayTests
    {
        /// <summary>
        /// A host's own client needs no Steam session to be approved, is shared under the account's SteamID, and is forgotten as it leaves.
        /// </summary>
        /// <returns>The coroutine driving the case.</returns>
        [UnityTest]
        [Timeout(CaseTimeoutMilliseconds)]
        public IEnumerator HostClient_IsApprovedAndShared()
        {
            TestPeer host = Track(new("Host", isTicketRequired: true, isSharingSteamIds: true));

            yield return StartHost(host);

            ulong steamId = SteamUser.GetSteamID().m_SteamID;
            SharedSteamIds sharedSteamIds = host.Transport.SharedSteamIds;

            Assert.That(host.Authenticator.SessionCount, Is.EqualTo(0));

            yield return WaitUntil(() => sharedSteamIds.TryGetClientId(steamId, out _), "The host's client was never shared.");

            Assert.That(sharedSteamIds.TryGetClientId(steamId, out int clientId), Is.True);
            Assert.That(clientId, Is.EqualTo(host.NetworkManager.ClientManager.Connection.ClientId));

            host.NetworkManager.ClientManager.StopConnection();

            yield return WaitUntil(() => sharedSteamIds.SteamIds.Count == 0, "The host's client was still shared after it left.");
        }

        /// <summary>
        /// A remote client with a real ticket is approved, holds one session, and frees it as it leaves.
        /// </summary>
        /// <returns>The coroutine driving the case.</returns>
        [UnityTest]
        [Timeout(CaseTimeoutMilliseconds)]
        public IEnumerator RemoteClient_WithATicket_IsApproved()
        {
            TestPeer server = Track(new("Server", isTicketRequired: true));
            TestPeer client = Track(new("Client", isTicketRequired: true));
            StartServer(server);

            yield return Join(server, client);

            Assert.That(server.Authenticator.SessionCount, Is.EqualTo(1));

            client.NetworkManager.ClientManager.StopConnection();

            yield return WaitUntil(() => server.ClientCount == 0, "The client never left.");

            Assert.That(server.Authenticator.SessionCount, Is.EqualTo(0));
        }

        /// <summary>
        /// A remote client that sends a made-up ticket is refused and never authenticated.
        /// </summary>
        /// <returns>The coroutine driving the case.</returns>
        [UnityTest]
        [Timeout(CaseTimeoutMilliseconds)]
        public IEnumerator RemoteClient_WithABadTicket_IsRefused()
        {
            TestPeer server = Track(new("Server", isTicketRequired: true));
            TestPeer client = Track(new("Client"));
            StartServer(server);
            StartClient(server, client);

            yield return WaitUntil(() => client.NetworkManager.ClientManager.Started, "The client never connected.");

            client.NetworkManager.ClientManager.Broadcast(new SteamAuthTicketBroadcast { Ticket = new byte[] { 1, 2, 3, 4 } });

            yield return WaitUntil(() => client.IsClientStopped, "The refused client never stopped.");

            Assert.That(client.Transport.LastDisconnectReason, Is.EqualTo(DisconnectReason.Refused));
            Assert.That(server.Authenticator.SessionCount, Is.EqualTo(0));
        }

        /// <summary>
        /// A remote client that sends no ticket is refused once its time is up.
        /// </summary>
        /// <returns>The coroutine driving the case.</returns>
        [UnityTest]
        [Timeout(CaseTimeoutMilliseconds)]
        public IEnumerator RemoteClient_WithNoTicket_IsRefusedInTime()
        {
            TestPeer server = Track(new("Server", isTicketRequired: true));
            TestPeer client = Track(new("Client"));
            server.Authenticator.AuthenticationTimeoutSeconds = 1;
            StartServer(server);
            StartClient(server, client);

            yield return WaitUntil(() => client.NetworkManager.ClientManager.Started, "The client never connected.");
            yield return WaitUntil(() => client.IsClientStopped, "The refused client never stopped.");

            Assert.That(client.Transport.LastDisconnectReason, Is.EqualTo(DisconnectReason.Refused));
        }
    }
}
