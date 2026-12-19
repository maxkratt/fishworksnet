using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using NUnit.Framework;
using Steamworks;
using UnityEngine;
using UnityEngine.TestTools;

namespace Fishworks.NET.Tests
{
    /// <summary>
    /// What every play mode case needs: Steam, peers that are cleaned up, and waits that pump Steam's callbacks.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The cases are skipped unless the Steam client is running, with <c>steam_appid.txt</c> in the project folder. Every peer runs in this
    /// process on one account, so a remote client dials the server by IP address on the loopback.
    /// </para>
    /// <para>
    /// Steam is initialized when nothing else has, and never shut down, since shutting it down just after links have closed can hang
    /// inside Steam's library. The editor's exit releases it.
    /// </para>
    /// </remarks>
    public abstract class SteamPlayTests
    {
        /// <summary>
        /// The longest a case may run, in milliseconds.
        /// </summary>
        protected const int CaseTimeoutMilliseconds = 90000;
        /// <summary>
        /// The peers the case created, stopped and destroyed after it.
        /// </summary>
        private readonly List<TestPeer> _peers = new();
        /// <summary>
        /// The longest any wait runs before it gives up, in seconds.
        /// </summary>
        private const float MaximumWaitSeconds = 20f;

        /// <summary>
        /// Skips the case unless Steam is running, and initializes Steam unless something already has.
        /// </summary>
        [SetUp]
        public void SetUpSteam()
        {
            if (!SteamAPI.IsSteamRunning())
                Assert.Ignore("The Steam client is not running.");

            if (!IsSteamInitialized() && !SteamAPI.Init())
                Assert.Ignore("Steam would not initialize. It needs a signed-in Steam client, and steam_appid.txt in the project folder.");
        }

        /// <summary>
        /// Stops and destroys every peer the case created.
        /// </summary>
        /// <returns>The coroutine driving the teardown.</returns>
        [UnityTearDown]
        public IEnumerator TearDownPeers()
        {
            foreach (TestPeer peer in _peers)
                peer.Stop();

            // Lets the closes leave before the transports go.
            for (int i = 0; i < 5 && IsSteamInitialized(); i++)
            {
                SteamAPI.RunCallbacks();

                yield return null;
            }

            foreach (TestPeer peer in _peers)
                peer.Destroy();

            _peers.Clear();

            yield return null;
        }

        /// <summary>
        /// Pumps Steam each frame until a condition holds, and fails the case when it does not in time.
        /// </summary>
        /// <param name="condition">The condition.</param>
        /// <param name="failureText">What to report when the wait runs out.</param>
        /// <returns>The coroutine driving the wait.</returns>
        protected static IEnumerator WaitUntil(Func<bool> condition, string failureText)
        {
            float deadlineSeconds = Time.realtimeSinceStartup + MaximumWaitSeconds;

            while (!condition() && Time.realtimeSinceStartup < deadlineSeconds)
            {
                SteamAPI.RunCallbacks();

                yield return null;
            }

            Assert.That(condition(), Is.True, failureText);
        }

        /// <summary>
        /// Has the case clean a peer up.
        /// </summary>
        /// <param name="peer">The peer.</param>
        /// <returns>The same peer.</returns>
        private protected TestPeer Track(TestPeer peer)
        {
            _peers.Add(peer);

            return peer;
        }

        /// <summary>
        /// Starts a peer's server on a free loopback port.
        /// </summary>
        /// <param name="server">The peer.</param>
        private protected static void StartServer(TestPeer server)
        {
            if (server.Transport != null)
                server.Transport.SetPort(ProbeFreeUdpPort());

            if (server.Tugboat != null)
                server.Tugboat.SetPort(ProbeFreeUdpPort());

            Assert.That(server.NetworkManager.ServerManager.StartConnection(), Is.True, "The server would not start.");
        }

        /// <summary>
        /// Starts a Fishworks.NET client dialling a server in this process.
        /// </summary>
        /// <param name="server">The peer running the server.</param>
        /// <param name="client">The peer running the client.</param>
        private protected static void StartClient(TestPeer server, TestPeer client)
        {
            client.Transport.RemoteAddress = $"127.0.0.1:{server.Transport.GetPort()}";

            Assert.That(client.NetworkManager.ClientManager.StartConnection(), Is.True, "The client would not start.");
        }

        /// <summary>
        /// Starts a Fishworks.NET client and waits until it has joined.
        /// </summary>
        /// <param name="server">The peer running the server.</param>
        /// <param name="client">The peer running the client.</param>
        /// <returns>The coroutine driving the join.</returns>
        private protected static IEnumerator Join(TestPeer server, TestPeer client)
        {
            int previousClientCount = server.ClientCount;

            StartClient(server, client);

            yield return WaitUntil(() => client.IsJoined && server.ClientCount == previousClientCount + 1, "The client never joined.");
        }

        /// <summary>
        /// Starts a peer's server and its own client, and waits until the client has joined.
        /// </summary>
        /// <param name="host">The peer.</param>
        /// <returns>The coroutine driving the start.</returns>
        private protected static IEnumerator StartHost(TestPeer host)
        {
            StartServer(host);

            Assert.That(host.NetworkManager.ClientManager.StartConnection(), Is.True, "The host's client would not start.");

            yield return WaitUntil(() => host.IsJoined && host.ClientCount == 1, "The host's client never joined.");
        }

        /// <summary>
        /// Finds a free loopback UDP port.
        /// </summary>
        /// <returns>The port.</returns>
        /// <remarks>The probe closes before the port is used, so anything else on the machine could still take it.</remarks>
        private static ushort ProbeFreeUdpPort()
        {
            using UdpClient udpClient = new(new IPEndPoint(IPAddress.Loopback, port: 0));

            return (ushort)((IPEndPoint)udpClient.Client.LocalEndPoint).Port;
        }

        /// <summary>
        /// Checks whether Steam calls can be made.
        /// </summary>
        /// <returns><see langword="true"/> when Steam is initialized.</returns>
        private static bool IsSteamInitialized()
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
