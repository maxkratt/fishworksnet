using FishNet.Broadcast;

namespace Fishworks.NET
{
    /// <summary>
    /// The Steam auth session ticket a client sends the server so <see cref="SteamTicketAuthenticator"/> can check it with Steam.
    /// </summary>
    /// <remarks>Sent before the client is authenticated, so the server registers it with <c>requireAuthentication: false</c>.</remarks>
    public struct SteamAuthTicketBroadcast : IBroadcast
    {
        /// <summary>
        /// The ticket as Steam wrote it.
        /// </summary>
        public byte[] Ticket;
    }

    /// <summary>
    /// The reason a <see cref="SteamTicketAuthenticator"/> server gives a client it kicks because Steam withdrew its approval mid-session.
    /// </summary>
    /// <remarks>
    /// Steam withdraws an approved ticket when, for example, the account is VAC banned, its licence is revoked, or a Family Sharing owner
    /// starts playing. The client's authenticator logs the reason; a game that wants to show it registers its own handler for this broadcast.
    /// </remarks>
    public struct SteamAuthRevokedBroadcast : IBroadcast
    {
        /// <summary>
        /// Steam's verdict, the name of its <c>EAuthSessionResponse</c> value.
        /// </summary>
        public string Response;
    }
}
