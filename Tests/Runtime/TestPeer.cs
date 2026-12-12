using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using FishNet.Broadcast;
using FishNet.Connection;
using FishNet.Managing;
using FishNet.Managing.Object;
using FishNet.Managing.Transporting;
using FishNet.Transporting;
using FishNet.Transporting.Multipass;
using FishNet.Transporting.Tugboat;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Fishworks.Tests
{
    /// <summary>
    /// One peer of a play mode case: a NetworkManager of its own, with the transports the case asked for, recording what it receives.
    /// </summary>
    /// <remarks>FishNet destroys a second NetworkManager unless told otherwise, so every peer allows several.</remarks>
    internal sealed class TestPeer
    {
        /// <summary>
        /// The peer's NetworkManager.
        /// </summary>
        public readonly NetworkManager NetworkManager;
        /// <summary>
        /// The peer's Fishworks transport, or <see langword="null"/> when it has none.
        /// </summary>
        public readonly FishworksTransport Transport;
        /// <summary>
        /// The peer's Tugboat transport, or <see langword="null"/> when it has none.
        /// </summary>
        public readonly Tugboat Tugboat;
        /// <summary>
        /// The peer's ticket authenticator, or <see langword="null"/> when it has none.
        /// </summary>
        public readonly SteamTicketAuthenticator Authenticator;
        /// <summary>
        /// What the peer's server received, in order.
        /// </summary>
        public readonly List<ReceivedBroadcast> ServerReceived = new();
        /// <summary>
        /// What the peer's client received, in order.
        /// </summary>
        public readonly List<ReceivedBroadcast> ClientReceived = new();
        /// <summary>
        /// True while the peer's client is connected and authenticated.
        /// </summary>
        public bool IsJoined => NetworkManager.ClientManager.Started && NetworkManager.ClientManager.Connection.IsAuthenticated;
        /// <summary>
        /// True once the peer's client has fully stopped, or before it started.
        /// </summary>
        public bool IsClientStopped => Transport.GetConnectionState(server: false) is LocalConnectionState.Stopped;
        /// <summary>
        /// How many clients the peer's server holds.
        /// </summary>
        public int ClientCount => NetworkManager.ServerManager.Clients.Count;

        /// <summary>
        /// Creates and initializes the peer.
        /// </summary>
        /// <param name="name">The name of its object.</param>
        /// <param name="transports">The transports it has; both puts them under Multipass.</param>
        /// <param name="isTicketRequired">True to give it a <see cref="SteamTicketAuthenticator"/>.</param>
        /// <param name="isSharingSteamIds">True to turn on <see cref="FishworksTransport.ShareSteamIdsEnabled"/>.</param>
        public TestPeer(string name, PeerTransports transports = PeerTransports.Fishworks, bool isTicketRequired = false, bool isSharingSteamIds = false)
        {
            // Built inactive, so the NetworkManager wakes with its transport, authenticator and prefabs in place.
            GameObject gameObject = new(name);
            gameObject.SetActive(false);

            if ((transports & PeerTransports.Fishworks) != 0)
            {
                Transport = gameObject.AddComponent<FishworksTransport>();
                Transport.Addressing = FishworksAddressing.IpAddress;
                Transport.BindAddress = "localhost";
                Transport.ShareSteamIdsEnabled = isSharingSteamIds;
            }

            if ((transports & PeerTransports.Tugboat) != 0)
                Tugboat = gameObject.AddComponent<Tugboat>();

            if (isTicketRequired)
                Authenticator = gameObject.AddComponent<SteamTicketAuthenticator>();

            TransportManager transportManager = gameObject.AddComponent<TransportManager>();

            if (transports is PeerTransports.Both)
            {
                Multipass multipass = gameObject.AddComponent<Multipass>();
                SetSerializedField(multipass, "_transports", new List<Transport> { Transport, Tugboat });
                transportManager.Transport = multipass;
            }
            else
            {
                transportManager.Transport = Transport != null ? Transport : Tugboat;
            }

            // In the editor, adding a NetworkManager validates it before any prefabs can be assigned.
            if (Application.isEditor)
                LogAssert.Expect(LogType.Error, new Regex("SpawnablePrefabs is null"));

            NetworkManager = gameObject.AddComponent<NetworkManager>();
            NetworkManager.SpawnablePrefabs = ScriptableObject.CreateInstance<DefaultPrefabObjects>();
            SetSerializedField(NetworkManager, "_persistence", NetworkManager.PersistenceType.AllowMultiple);
            gameObject.SetActive(true);

            NetworkManager.ServerManager.RegisterBroadcast<TestBroadcast>(OnServerReceived);
            NetworkManager.ClientManager.RegisterBroadcast<TestBroadcast>(OnClientReceived);
        }

        /// <summary>
        /// Stops the peer's client and server.
        /// </summary>
        public void Stop()
        {
            if (NetworkManager == null)
                return;

            if (NetworkManager.ClientManager.Started)
                NetworkManager.ClientManager.StopConnection();

            if (NetworkManager.ServerManager.IsAnyServerStarted())
                NetworkManager.ServerManager.StopConnection(sendDisconnectMessage: true);
        }

        /// <summary>
        /// Destroys the peer.
        /// </summary>
        public void Destroy()
        {
            if (NetworkManager != null)
                UnityEngine.Object.Destroy(NetworkManager.gameObject);
        }

        /// <summary>
        /// Records a broadcast the server received.
        /// </summary>
        /// <param name="connection">The client it came from.</param>
        /// <param name="testBroadcast">The broadcast.</param>
        /// <param name="channel">The channel it arrived on.</param>
        private void OnServerReceived(NetworkConnection connection, TestBroadcast testBroadcast, Channel channel) => ServerReceived.Add(new(connection.ClientId, testBroadcast.Payload, channel));

        /// <summary>
        /// Records a broadcast the client received.
        /// </summary>
        /// <param name="testBroadcast">The broadcast.</param>
        /// <param name="channel">The channel it arrived on.</param>
        private void OnClientReceived(TestBroadcast testBroadcast, Channel channel) => ClientReceived.Add(new(NetworkConnection.UNSET_CLIENTID_VALUE, testBroadcast.Payload, channel));

        /// <summary>
        /// Sets a field FishNet only offers in its inspector.
        /// </summary>
        /// <param name="component">The component.</param>
        /// <param name="fieldName">The field.</param>
        /// <param name="value">The value.</param>
        private static void SetSerializedField(Component component, string fieldName, object value)
        {
            FieldInfo fieldInfo = component.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);

            Assert.That(fieldInfo, Is.Not.Null, $"This FishNet version has no field [{fieldName}] on [{component.GetType().Name}].");

            fieldInfo.SetValue(component, value);
        }
    }

    /// <summary>
    /// The transports a <see cref="TestPeer"/> has.
    /// </summary>
    [Flags]
    internal enum PeerTransports : uint
    {
        /// <summary>
        /// Fishworks, by IP address.
        /// </summary>
        Fishworks = 1,
        /// <summary>
        /// FishNet's Tugboat.
        /// </summary>
        Tugboat = 2,
        /// <summary>
        /// Both, under Multipass.
        /// </summary>
        Both = Fishworks | Tugboat
    }

    /// <summary>
    /// A payload either side sends the other.
    /// </summary>
    public struct TestBroadcast : IBroadcast
    {
        /// <summary>
        /// The bytes sent.
        /// </summary>
        public byte[] Payload;
    }

    /// <summary>
    /// A <see cref="TestBroadcast"/> as it arrived.
    /// </summary>
    internal readonly struct ReceivedBroadcast
    {
        /// <summary>
        /// The client it came from, on the server.
        /// </summary>
        public readonly int ClientId;
        /// <summary>
        /// The bytes received.
        /// </summary>
        public readonly byte[] Payload;
        /// <summary>
        /// The channel it arrived on.
        /// </summary>
        public readonly Channel Channel;

        /// <summary>
        /// Creates a new instance.
        /// </summary>
        /// <param name="clientId">The client it came from.</param>
        /// <param name="payload">The bytes received.</param>
        /// <param name="channel">The channel it arrived on.</param>
        public ReceivedBroadcast(int clientId, byte[] payload, Channel channel)
        {
            ClientId = clientId;
            Payload = payload;
            Channel = channel;
        }
    }
}
