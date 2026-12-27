using System.Collections;
using System.Collections.Generic;
using System.Linq;
using FishNet.Connection;
using FishNet.Managing.Server;
using FishNet.Transporting;
using NUnit.Framework;
using Steamworks;
using UnityEngine.TestTools;

namespace Fishworks.NET.Tests
{
    /// <summary>
    /// Covers joining, leaving and being dropped, and the messages between, on a running Steam.
    /// </summary>
    public class ConnectionPlayTests : SteamPlayTests
    {
        /// <summary>
        /// The SteamIDs the server's filter was asked about, in order.
        /// </summary>
        private readonly List<ulong> _filteredSteamIds = new();

        /// <summary>
        /// Forgets what the last case's filter was asked.
        /// </summary>
        [SetUp]
        public void SetUp() => _filteredSteamIds.Clear();

        /// <summary>
        /// A host's own client joins in process, under the account's SteamID and with no Steam link.
        /// </summary>
        /// <returns>The coroutine driving the case.</returns>
        [UnityTest]
        [Timeout(CaseTimeoutMilliseconds)]
        public IEnumerator HostClient_JoinsInProcess()
        {
            TestPeer host = Track(new("Host"));

            yield return StartHost(host);

            int clientId = host.NetworkManager.ClientManager.Connection.ClientId;

            Assert.That(host.Transport.IsLocalTransport(clientId), Is.True);
            Assert.That(host.Transport.TryGetSteamId(clientId, out ulong steamId), Is.True);
            Assert.That(steamId, Is.EqualTo(SteamUser.GetSteamID().m_SteamID));
            Assert.That(host.Transport.TryGetServerLinkStatus(out _), Is.False);

            yield return ExchangeBroadcasts(host, host, payloadBytes: 100);
        }

        /// <summary>
        /// Stopping a host's server stops its own client, which reads why.
        /// </summary>
        /// <returns>The coroutine driving the case.</returns>
        [UnityTest]
        [Timeout(CaseTimeoutMilliseconds)]
        public IEnumerator HostClient_ServerStops_StopsToo()
        {
            TestPeer host = Track(new("Host"));

            yield return StartHost(host);

            host.NetworkManager.ServerManager.StopConnection(sendDisconnectMessage: true);

            yield return WaitUntil(() => host.IsClientStopped, "The host's client outlived its server.");

            Assert.That(host.Transport.LastDisconnectReason, Is.EqualTo(DisconnectReason.ServerStopped));
        }

        /// <summary>
        /// A client dialling by IP address joins under the SteamID Steam authenticated, and broadcasts cross both ways on both channels.
        /// </summary>
        /// <returns>The coroutine driving the case.</returns>
        [UnityTest]
        [Timeout(CaseTimeoutMilliseconds)]
        public IEnumerator RemoteClient_JoinsByIpAddress()
        {
            TestPeer server = Track(new("Server"));
            TestPeer client = Track(new("Client"));
            StartServer(server);

            yield return Join(server, client);

            ulong steamId = SteamUser.GetSteamID().m_SteamID;
            NetworkConnection connection = server.NetworkManager.ServerManager.Clients.Values.Single();

            Assert.That(server.Transport.IsLocalTransport(connection.ClientId), Is.False);
            Assert.That(connection.GetAddress(), Is.EqualTo(steamId.ToString()));
            Assert.That(server.Transport.TryGetConnectionId(steamId, out int connectionId), Is.True);
            Assert.That(connectionId, Is.EqualTo(connection.ClientId));
            Assert.That(server.Transport.TryGetLinkStatus(connection.ClientId, out SteamLinkStatus serverLinkStatus), Is.True);
            Assert.That(serverLinkStatus.IsRelayed, Is.False);
            Assert.That(client.Transport.TryGetServerLinkStatus(out _), Is.True);

            yield return ExchangeBroadcasts(server, client, payloadBytes: 100);
        }

        /// <summary>
        /// A reliable broadcast many times the transport's packet limit arrives whole, and no packet passes the limit.
        /// </summary>
        /// <returns>The coroutine driving the case.</returns>
        [UnityTest]
        [Timeout(CaseTimeoutMilliseconds)]
        public IEnumerator RemoteClient_ReceivesALargeReliableBroadcastWhole()
        {
            TestPeer server = Track(new("Server"));
            TestPeer client = Track(new("Client"));
            StartServer(server);

            yield return Join(server, client);

            byte[] payload = CreatePayload(1024 * 1024);
            server.NetworkManager.ServerManager.Broadcast(new TestBroadcast { Payload = payload });

            yield return WaitUntil(() => client.ClientReceived.Count == 1, "The broadcast never arrived.");

            Assert.That(client.ClientReceived[0].Payload.SequenceEqual(payload), Is.True, "The broadcast arrived changed.");
            Assert.That(server.Transport.LargestReliablePacketBytes, Is.LessThanOrEqualTo((uint)FishworksTransport.ReliableMaximumTransmissionUnit));
            Assert.That(server.Transport.RefusedReliableSendCount, Is.EqualTo(0u));
        }

        /// <summary>
        /// Unreliable broadcasts sent past the send buffer are dropped, every one of them is counted as refused, and the link stays up.
        /// </summary>
        /// <returns>The coroutine driving the case.</returns>
        [UnityTest]
        [Timeout(CaseTimeoutMilliseconds)]
        public IEnumerator RemoteClient_UnreliableSendsPastTheBuffer_AreCounted()
        {
            const int BroadcastCount = 400;

            TestPeer server = Track(new("Server"));
            TestPeer client = Track(new("Client"));
            server.Transport.SendBufferSizeBytes = 64 * 1024;
            StartServer(server);

            yield return Join(server, client);

            // Large enough that no packet holds two.
            TestBroadcast testBroadcast = new() { Payload = CreatePayload(800) };

            for (int i = 0; i < BroadcastCount; i++)
                server.NetworkManager.ServerManager.Broadcast(testBroadcast, requireAuthenticated: true, Channel.Unreliable);

            yield return WaitUntil(() => client.ClientReceived.Count > 0 && client.ClientReceived.Count + server.Transport.RefusedUnreliableSendCount >= BroadcastCount, "Some broadcasts neither arrived nor were counted as refused.");

            Assert.That(server.Transport.RefusedUnreliableSendCount, Is.GreaterThan(0u));
            Assert.That(client.IsJoined, Is.True);

            yield return ExchangeBroadcasts(server, client, payloadBytes: 100);
        }

        /// <summary>
        /// A client kicked through FishNet reads that it was kicked and why, and the server keeps running.
        /// </summary>
        /// <returns>The coroutine driving the case.</returns>
        [UnityTest]
        [Timeout(CaseTimeoutMilliseconds)]
        public IEnumerator RemoteClient_Kicked_ReadsTheKickReason()
        {
            TestPeer server = Track(new("Server"));
            TestPeer client = Track(new("Client"));
            StartServer(server);

            yield return Join(server, client);

            server.NetworkManager.ServerManager.Kick(server.NetworkManager.ServerManager.Clients.Values.Single(), KickReason.UnusualActivity);

            yield return WaitUntil(() => client.IsClientStopped && server.ClientCount == 0, "The kicked client never dropped.");

            Assert.That(client.Transport.LastDisconnectReason, Is.EqualTo(DisconnectReason.Kicked));
            Assert.That(client.Transport.LastKickReason, Is.EqualTo(KickReason.UnusualActivity));
            Assert.That(server.Transport.GetConnectionState(server: true), Is.EqualTo(LocalConnectionState.Started));
        }

        /// <summary>
        /// A client that leaves and joins again is admitted each time, under a new connection id, and can still talk.
        /// </summary>
        /// <returns>The coroutine driving the case.</returns>
        [UnityTest]
        [Timeout(CaseTimeoutMilliseconds)]
        public IEnumerator RemoteClient_LeavesAndRejoins()
        {
            TestPeer server = Track(new("Server"));
            TestPeer client = Track(new("Client"));
            HashSet<int> seenClientIds = new();
            StartServer(server);

            for (int i = 0; i < 3; i++)
            {
                yield return Join(server, client);

                Assert.That(seenClientIds.Add(client.NetworkManager.ClientManager.Connection.ClientId), Is.True, "A connection id was reused at once.");

                yield return ExchangeBroadcasts(server, client, payloadBytes: 100);

                Assert.That(client.NetworkManager.ClientManager.StopConnection(), Is.True);

                yield return WaitUntil(() => client.IsClientStopped && server.ClientCount == 0, "The client never left.");

                Assert.That(client.Transport.LastDisconnectReason, Is.EqualTo(DisconnectReason.ClientStopped));
            }
        }

        /// <summary>
        /// One of two clients leaving takes nothing from the other, though both play as one SteamID.
        /// </summary>
        /// <returns>The coroutine driving the case.</returns>
        [UnityTest]
        [Timeout(CaseTimeoutMilliseconds)]
        public IEnumerator TwoClients_OneLeaves_TheOtherStays()
        {
            TestPeer server = Track(new("Server"));
            TestPeer stayingClient = Track(new("Staying Client"));
            TestPeer leavingClient = Track(new("Leaving Client"));
            StartServer(server);

            yield return Join(server, stayingClient);
            yield return Join(server, leavingClient);

            leavingClient.NetworkManager.ClientManager.StopConnection();

            yield return WaitUntil(() => server.ClientCount == 1, "The leaving client never left.");

            Assert.That(server.Transport.TryGetConnectionId(SteamUser.GetSteamID().m_SteamID, out int connectionId), Is.True);
            Assert.That(connectionId, Is.EqualTo(stayingClient.NetworkManager.ClientManager.Connection.ClientId));

            yield return ExchangeBroadcasts(server, stayingClient, payloadBytes: 100);
        }

        /// <summary>
        /// A client reads that the server stopped, and can join again once it is back.
        /// </summary>
        /// <returns>The coroutine driving the case.</returns>
        [UnityTest]
        [Timeout(CaseTimeoutMilliseconds)]
        public IEnumerator ServerStops_ClientReadsWhyAndRejoinsTheNextOne()
        {
            TestPeer server = Track(new("Server"));
            TestPeer client = Track(new("Client"));
            StartServer(server);

            yield return Join(server, client);

            server.NetworkManager.ServerManager.StopConnection(sendDisconnectMessage: true);

            yield return WaitUntil(() => client.IsClientStopped, "The client outlived the server.");

            Assert.That(client.Transport.LastDisconnectReason, Is.EqualTo(DisconnectReason.ServerStopped));

            StartServer(server);

            yield return Join(server, client);
        }

        /// <summary>
        /// A client the filter turns away reads that it was refused, and FishNet's server is never told about it.
        /// </summary>
        /// <returns>The coroutine driving the case.</returns>
        [UnityTest]
        [Timeout(CaseTimeoutMilliseconds)]
        public IEnumerator ConnectingClientFilter_Refuses()
        {
            TestPeer server = Track(new("Server"));
            TestPeer client = Track(new("Client"));
            server.Transport.ConnectingClientFilter = RefuseEveryone;
            StartServer(server);

            StartClient(server, client);

            yield return WaitUntil(() => client.IsClientStopped, "The refused client never stopped.");

            Assert.That(client.Transport.LastDisconnectReason, Is.EqualTo(DisconnectReason.Refused));
            Assert.That(_filteredSteamIds, Is.EqualTo(new[] { SteamUser.GetSteamID().m_SteamID }));
            Assert.That(server.ClientCount, Is.EqualTo(0));
        }

        /// <summary>
        /// A server whose one place its own client holds turns the next client away as full.
        /// </summary>
        /// <returns>The coroutine driving the case.</returns>
        [UnityTest]
        [Timeout(CaseTimeoutMilliseconds)]
        public IEnumerator FullServer_Refuses()
        {
            TestPeer host = Track(new("Host"));
            TestPeer client = Track(new("Client"));
            host.Transport.SetMaximumClients(1);

            yield return StartHost(host);

            StartClient(host, client);

            yield return WaitUntil(() => client.IsClientStopped, "The refused client never stopped.");

            Assert.That(client.Transport.LastDisconnectReason, Is.EqualTo(DisconnectReason.ServerFull));
            Assert.That(host.ClientCount, Is.EqualTo(1));
            Assert.That(host.IsJoined, Is.True);
        }

        /// <summary>
        /// A client dialling an address nobody listens on gives up after its own timeout.
        /// </summary>
        /// <returns>The coroutine driving the case.</returns>
        [UnityTest]
        [Timeout(CaseTimeoutMilliseconds)]
        public IEnumerator NoServer_ClientTimesOut()
        {
            TestPeer server = Track(new("Server"));
            TestPeer client = Track(new("Client"));
            client.Transport.ConnectingTimeoutSeconds = 2;

            // Started only to take a free port, then stopped for good.
            StartServer(server);
            server.NetworkManager.ServerManager.StopConnection(sendDisconnectMessage: false);
            server.Transport.Shutdown();

            StartClient(server, client);

            yield return WaitUntil(() => client.IsClientStopped, "The client never gave up.");

            Assert.That(client.Transport.LastDisconnectReason, Is.EqualTo(DisconnectReason.ConnectingTimedOut));
        }

        /// <summary>
        /// Records who the server asked about, and turns them away.
        /// </summary>
        /// <param name="steamId">The client's SteamID64.</param>
        /// <returns><see langword="false"/>.</returns>
        private bool RefuseEveryone(ulong steamId)
        {
            _filteredSteamIds.Add(steamId);

            return false;
        }

        /// <summary>
        /// Sends a payload each way on each channel, and checks each arrives whole on the channel it was sent on.
        /// </summary>
        /// <param name="server">The peer running the server.</param>
        /// <param name="client">The peer running the client, which may be the same one.</param>
        /// <param name="payloadBytes">The payload's size.</param>
        /// <returns>The coroutine driving the exchange.</returns>
        private static IEnumerator ExchangeBroadcasts(TestPeer server, TestPeer client, int payloadBytes)
        {
            byte[] payload = CreatePayload(payloadBytes);
            TestBroadcast testBroadcast = new() { Payload = payload };
            NetworkConnection connection = server.NetworkManager.ServerManager.Clients[client.NetworkManager.ClientManager.Connection.ClientId];
            Channel[] channels = { Channel.Reliable, Channel.Unreliable };
            server.ServerReceived.Clear();
            client.ClientReceived.Clear();

            foreach (Channel channel in channels)
            {
                server.NetworkManager.ServerManager.Broadcast(connection, testBroadcast, requireAuthenticated: true, channel);
                client.NetworkManager.ClientManager.Broadcast(testBroadcast, channel);
            }

            yield return WaitUntil(() => server.ServerReceived.Count == 2 && client.ClientReceived.Count == 2, "Not every broadcast arrived.");

            Assert.That(server.ServerReceived.Select(receivedBroadcast => receivedBroadcast.Channel), Is.EquivalentTo(channels));
            Assert.That(client.ClientReceived.Select(receivedBroadcast => receivedBroadcast.Channel), Is.EquivalentTo(channels));
            Assert.That(server.ServerReceived.All(receivedBroadcast => receivedBroadcast.ClientId == connection.ClientId && receivedBroadcast.Payload.SequenceEqual(payload)), Is.True);
            Assert.That(client.ClientReceived.All(receivedBroadcast => receivedBroadcast.Payload.SequenceEqual(payload)), Is.True);
        }

        /// <summary>
        /// Creates a payload whose bytes differ along its length, so a lost or repeated piece shows.
        /// </summary>
        /// <param name="payloadBytes">The payload's size.</param>
        /// <returns>The payload.</returns>
        private static byte[] CreatePayload(int payloadBytes)
        {
            byte[] payload = new byte[payloadBytes];

            for (int i = 0; i < payload.Length; i++)
                payload[i] = (byte)((i * 31) ^ (i >> 8));

            return payload;
        }
    }
}
