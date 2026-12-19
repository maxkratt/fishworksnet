// Matches Steamworks.NET's own platform check, so this compiles out wherever Steamworks.NET does, and not only when it is missing.
#if FISHWORKS_STEAMWORKS && !DISABLESTEAMWORKS && (UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || UNITY_ANDROID || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX)
#define FISHWORKS_STEAMWORKS_ENABLED
#endif
#if FISHWORKS_STEAMWORKS_ENABLED
using System;
using FishNet.Managing.Server;
using Steamworks;

namespace Fishworks.NET
{
    /// <summary>
    /// Why one link closed: the reason, the kick reason that came with a kick, Steam's end reason code and its text.
    /// </summary>
    /// <remarks>
    /// The side that closes a link sends <see cref="EndReason"/> and <see cref="Text"/> through <c>CloseConnection</c>, and the other side
    /// reads them back from its status change, so both ends report the same reason.
    /// </remarks>
    internal readonly struct LinkClose
    {
        /// <summary>
        /// Why the link closed.
        /// </summary>
        public readonly DisconnectReason Reason;
        /// <summary>
        /// FishNet's kick reason when <see cref="Reason"/> is <see cref="DisconnectReason.Kicked"/>, otherwise <see cref="KickReason.Unset"/>.
        /// </summary>
        public readonly KickReason KickReason;
        /// <summary>
        /// The reason as text: the one sent with the close, or Steam's own.
        /// </summary>
        public readonly string Text;
        /// <summary>
        /// Steam's end reason code, as sent or as received.
        /// </summary>
        public readonly int EndReason;
        /// <summary>
        /// True when this side chose to close the link, false when Steam reported it closed.
        /// </summary>
        public readonly bool IsLocal;
        /// <summary>
        /// The end reason code a handle is released with once Steam has already closed its link, where nobody reads it.
        /// </summary>
        public const int ReleaseEndReason = (int)ESteamNetConnectionEnd.k_ESteamNetConnectionEnd_App_Generic;
        /// <summary>
        /// The first end reason code Steam leaves to the application.
        /// </summary>
        private const int ApplicationEndReasonMinimum = (int)ESteamNetConnectionEnd.k_ESteamNetConnectionEnd_App_Min;
        /// <summary>
        /// The last end reason code Steam leaves to the application.
        /// </summary>
        private const int ApplicationEndReasonMaximum = (int)ESteamNetConnectionEnd.k_ESteamNetConnectionEnd_App_Max;
        /// <summary>
        /// Where kicks start in the application range: a kick closes with this plus FishNet's kick reason.
        /// </summary>
        /// <remarks>Far above the last <see cref="DisconnectReason"/>, so new reasons never collide with a kick.</remarks>
        private const int KickEndReasonOffset = 100;

        /// <summary>
        /// Creates a new instance.
        /// </summary>
        /// <param name="reason">Why the link closed.</param>
        /// <param name="kickReason">FishNet's kick reason for a kick, otherwise <see cref="KickReason.Unset"/>.</param>
        /// <param name="text">The reason as text.</param>
        /// <param name="endReason">Steam's end reason code.</param>
        /// <param name="isLocal">True when this side chose to close the link.</param>
        public LinkClose(DisconnectReason reason, KickReason kickReason, string text, int endReason, bool isLocal)
        {
            Reason = reason;
            KickReason = kickReason;
            Text = text ?? string.Empty;
            EndReason = endReason;
            IsLocal = isLocal;
        }

        /// <summary>
        /// Gets the reason as log text, with the kick reason after a kick.
        /// </summary>
        /// <returns>The reason, such as <c>Kicked, UnusualActivity</c>.</returns>
        public override string ToString() => Reason is DisconnectReason.Kicked ? $"{Reason}, {KickReason}" : Reason.ToString();

        /// <summary>
        /// Describes a close this side chooses, with the code and text the other side will read.
        /// </summary>
        /// <param name="reason">Why the link is closing.</param>
        /// <param name="kickReason">FishNet's kick reason for <see cref="DisconnectReason.Kicked"/>.</param>
        /// <param name="text">The text to send, or <see langword="null"/> for the reason's usual text.</param>
        /// <returns>The close.</returns>
        public static LinkClose FromLocal(DisconnectReason reason, KickReason kickReason = KickReason.Unset, string text = null)
        {
            // Out of the range the kick offset leaves, a kick reason could not be read back, so it is sent as unset.
            if (reason is not DisconnectReason.Kicked || kickReason < 0 || (int)kickReason > ApplicationEndReasonMaximum - ApplicationEndReasonMinimum - KickEndReasonOffset)
                kickReason = KickReason.Unset;

            int endReason = reason is DisconnectReason.Kicked ? ApplicationEndReasonMinimum + KickEndReasonOffset + (int)kickReason : ApplicationEndReasonMinimum + (int)reason;

            return new(reason, kickReason, text ?? Describe(reason, kickReason), endReason, isLocal: true);
        }

        /// <summary>
        /// Reads why Steam reports a link closed, from the code and text the other side sent or from Steam's own reason.
        /// </summary>
        /// <param name="connectionInfo">Steam's description of the closed link.</param>
        /// <param name="isConnecting">True when the link had not finished connecting, which tells a connect timeout from an idle one.</param>
        /// <returns>The close.</returns>
        public static LinkClose FromSteam(SteamNetConnectionInfo_t connectionInfo, bool isConnecting)
        {
            int endReason = connectionInfo.m_eEndReason;
            DisconnectReason reason = DisconnectReason.ConnectionProblem;
            KickReason kickReason = KickReason.Unset;

            if (endReason is >= ApplicationEndReasonMinimum and <= ApplicationEndReasonMaximum)
            {
                int applicationCode = endReason - ApplicationEndReasonMinimum;

                if (applicationCode >= KickEndReasonOffset)
                {
                    reason = DisconnectReason.Kicked;
                    kickReason = (KickReason)(applicationCode - KickEndReasonOffset);
                }
                // A code this version does not know, or another application's, reads as a plain problem rather than a wrong reason.
                else if (applicationCode is > (int)DisconnectReason.None and <= byte.MaxValue && Enum.IsDefined(typeof(DisconnectReason), (byte)applicationCode))
                {
                    reason = (DisconnectReason)applicationCode;
                }
            }
            else if ((ESteamNetConnectionEnd)endReason is ESteamNetConnectionEnd.k_ESteamNetConnectionEnd_Misc_Timeout or ESteamNetConnectionEnd.k_ESteamNetConnectionEnd_Remote_Timeout or ESteamNetConnectionEnd.k_ESteamNetConnectionEnd_Misc_P2P_Rendezvous)
            {
                // Steam gives up on finding a peer that never answers with a rendezvous failure rather than a timeout.
                reason = isConnecting ? DisconnectReason.ConnectingTimedOut : DisconnectReason.TimedOut;
            }

            return new(reason, kickReason, connectionInfo.m_szEndDebug, endReason, isLocal: false);
        }

        /// <summary>
        /// Gets the usual text a reason is sent with.
        /// </summary>
        /// <param name="reason">The reason.</param>
        /// <param name="kickReason">FishNet's kick reason, for a kick.</param>
        /// <returns>The text, short enough for Steam's 128 characters.</returns>
        private static string Describe(DisconnectReason reason, KickReason kickReason)
        {
            switch (reason)
            {
                case DisconnectReason.ClientStopped:
                    return "The client left.";
                case DisconnectReason.ServerStopped:
                    return "The server stopped.";
                case DisconnectReason.Disconnected:
                    return "The server disconnected the client.";
                case DisconnectReason.Kicked:
                    return $"The server kicked the client: {kickReason}.";
                case DisconnectReason.ServerFull:
                    return "The server is full.";
                case DisconnectReason.Refused:
                    return "The server refused the client.";
                case DisconnectReason.SendRefused:
                    return "Steam refused a reliable message, so the two sides could no longer agree.";
                case DisconnectReason.ConnectingTimedOut:
                    return "The link did not connect in time.";
                case DisconnectReason.TimedOut:
                    return "The link heard nothing from the other side for too long.";
                case DisconnectReason.SteamShutDown:
                    return "Steam was shut down.";
                case DisconnectReason.None:
                case DisconnectReason.ConnectionProblem:
                default:
                    return "The link failed.";
            }
        }
    }
}
#endif
