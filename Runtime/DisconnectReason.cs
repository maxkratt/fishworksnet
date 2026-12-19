namespace Fishworks.NET
{
    /// <summary>
    /// Why a Fishworks.NET link closed, as both ends of it report it.
    /// </summary>
    /// <remarks>
    /// The side that closes a link sends its reason in Steam's application range of end reasons, so the other side reads the same value
    /// rather than a bare disconnect. A reason Steam itself ends a link with, such as a timeout, is read into the nearest value here.
    /// </remarks>
    public enum DisconnectReason : byte
    {
        /// <summary>
        /// No link has closed yet.
        /// </summary>
        None = 0,
        /// <summary>
        /// The client left on its own.
        /// </summary>
        ClientStopped = 1,
        /// <summary>
        /// The server stopped.
        /// </summary>
        ServerStopped = 2,
        /// <summary>
        /// The server disconnected the client without kicking it, such as after a failed authentication.
        /// </summary>
        Disconnected = 3,
        /// <summary>
        /// The server kicked the client through FishNet's kick, whose reason travels with it.
        /// </summary>
        Kicked = 4,
        /// <summary>
        /// The server already held its maximum number of clients.
        /// </summary>
        ServerFull = 5,
        /// <summary>
        /// The server refused the client, through its connecting client filter or because it had no connection id to give.
        /// </summary>
        Refused = 6,
        /// <summary>
        /// Steam refused a reliable message, after which the two sides could no longer agree.
        /// </summary>
        SendRefused = 7,
        /// <summary>
        /// The link did not finish connecting in time.
        /// </summary>
        ConnectingTimedOut = 8,
        /// <summary>
        /// The link stopped hearing from the other side for longer than the idle timeout.
        /// </summary>
        TimedOut = 9,
        /// <summary>
        /// Steam was shut down under the link.
        /// </summary>
        SteamShutDown = 10,
        /// <summary>
        /// Steam ended the link for a reason of its own, such as a relay or certificate problem; the reason text carries Steam's.
        /// </summary>
        ConnectionProblem = 11
    }
}
