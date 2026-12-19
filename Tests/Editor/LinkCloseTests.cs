// Matches Steamworks.NET's own platform check, so this compiles out wherever Steamworks.NET does, and not only when it is missing.
#if FISHWORKS_STEAMWORKS && !DISABLESTEAMWORKS && (UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || UNITY_ANDROID || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX)
#define FISHWORKS_STEAMWORKS_ENABLED
#endif
#if FISHWORKS_STEAMWORKS_ENABLED
using System;
using System.Runtime.InteropServices;
using System.Text;
using FishNet.Managing.Server;
using NUnit.Framework;
using Steamworks;

namespace Fishworks.NET.Tests
{
    /// <summary>
    /// Covers that the side a close is sent to reads the reason the closing side gave.
    /// </summary>
    public class LinkCloseTests
    {
        /// <summary>
        /// Every reason a link can close for survives the trip, inside Steam's application range.
        /// </summary>
        /// <param name="disconnectReason">The reason sent.</param>
        [TestCase(DisconnectReason.ClientStopped)]
        [TestCase(DisconnectReason.ServerStopped)]
        [TestCase(DisconnectReason.Disconnected)]
        [TestCase(DisconnectReason.Kicked)]
        [TestCase(DisconnectReason.ServerFull)]
        [TestCase(DisconnectReason.Refused)]
        [TestCase(DisconnectReason.SendRefused)]
        [TestCase(DisconnectReason.ConnectingTimedOut)]
        [TestCase(DisconnectReason.TimedOut)]
        [TestCase(DisconnectReason.SteamShutDown)]
        [TestCase(DisconnectReason.ConnectionProblem)]
        public void FromSteam_ReadsTheReasonSent(DisconnectReason disconnectReason)
        {
            LinkClose sentLinkClose = LinkClose.FromLocal(disconnectReason);
            LinkClose receivedLinkClose = Receive(sentLinkClose.EndReason, sentLinkClose.Text, isConnecting: false);

            Assert.That(sentLinkClose.EndReason, Is.InRange((int)ESteamNetConnectionEnd.k_ESteamNetConnectionEnd_App_Min, (int)ESteamNetConnectionEnd.k_ESteamNetConnectionEnd_App_Max));
            Assert.That(sentLinkClose.IsLocal, Is.True);
            Assert.That(receivedLinkClose.Reason, Is.EqualTo(disconnectReason));
            Assert.That(receivedLinkClose.Text, Is.EqualTo(sentLinkClose.Text));
            Assert.That(receivedLinkClose.IsLocal, Is.False);
        }

        /// <summary>
        /// Every FishNet kick reason survives the trip with its kick.
        /// </summary>
        /// <param name="kickReason">The kick reason sent.</param>
        [Test]
        public void FromSteam_ReadsTheKickReasonSent([Values] KickReason kickReason)
        {
            LinkClose sentLinkClose = LinkClose.FromLocal(DisconnectReason.Kicked, kickReason);
            LinkClose receivedLinkClose = Receive(sentLinkClose.EndReason, sentLinkClose.Text, isConnecting: false);

            Assert.That(receivedLinkClose.Reason, Is.EqualTo(DisconnectReason.Kicked));
            Assert.That(receivedLinkClose.KickReason, Is.EqualTo(kickReason));
        }

        /// <summary>
        /// Steam's own timeouts read as a connect timeout or an idle one, by whether the link had connected.
        /// </summary>
        /// <param name="steamNetConnectionEnd">Steam's reason.</param>
        [TestCase(ESteamNetConnectionEnd.k_ESteamNetConnectionEnd_Misc_Timeout)]
        [TestCase(ESteamNetConnectionEnd.k_ESteamNetConnectionEnd_Remote_Timeout)]
        [TestCase(ESteamNetConnectionEnd.k_ESteamNetConnectionEnd_Misc_P2P_Rendezvous)]
        public void FromSteam_TellsAConnectTimeoutFromAnIdleOne(ESteamNetConnectionEnd steamNetConnectionEnd)
        {
            Assert.That(Receive((int)steamNetConnectionEnd, string.Empty, isConnecting: true).Reason, Is.EqualTo(DisconnectReason.ConnectingTimedOut));
            Assert.That(Receive((int)steamNetConnectionEnd, string.Empty, isConnecting: false).Reason, Is.EqualTo(DisconnectReason.TimedOut));
        }

        /// <summary>
        /// An application code the transport never sends, and a Steam failure of another kind, read as a plain problem.
        /// </summary>
        /// <param name="endReason">The code received.</param>
        [TestCase((int)ESteamNetConnectionEnd.k_ESteamNetConnectionEnd_App_Min)]
        [TestCase((int)ESteamNetConnectionEnd.k_ESteamNetConnectionEnd_App_Min + 99)]
        [TestCase((int)ESteamNetConnectionEnd.k_ESteamNetConnectionEnd_Remote_BadCert)]
        public void FromSteam_UnknownCode_IsAConnectionProblem(int endReason) => Assert.That(Receive(endReason, "Steam's text", isConnecting: false).Reason, Is.EqualTo(DisconnectReason.ConnectionProblem));

        /// <summary>
        /// Reads a close as Steam would report it.
        /// </summary>
        /// <param name="endReason">The code.</param>
        /// <param name="text">The text.</param>
        /// <param name="isConnecting">True when the link had not finished connecting.</param>
        /// <returns>The close.</returns>
        /// <remarks>Steam's struct is read from native memory, as its callbacks are, because the managed one cannot be given a text.</remarks>
        private static LinkClose Receive(int endReason, string text, bool isConnecting)
        {
            byte[] connectionInfoBytes = new byte[Marshal.SizeOf<SteamNetConnectionInfo_t>()];
            int textOffset = (int)Marshal.OffsetOf<SteamNetConnectionInfo_t>("m_szEndDebug_");
            Encoding.UTF8.GetBytes(text, charIndex: 0, text.Length, connectionInfoBytes, textOffset);
            IntPtr connectionInfoPointer = Marshal.AllocHGlobal(connectionInfoBytes.Length);

            try
            {
                Marshal.Copy(connectionInfoBytes, startIndex: 0, connectionInfoPointer, connectionInfoBytes.Length);

                SteamNetConnectionInfo_t connectionInfo = Marshal.PtrToStructure<SteamNetConnectionInfo_t>(connectionInfoPointer);
                connectionInfo.m_eEndReason = endReason;

                return LinkClose.FromSteam(connectionInfo, isConnecting);
            }
            finally
            {
                Marshal.FreeHGlobal(connectionInfoPointer);
            }
        }
    }
}
#endif
