using System;
using System.Globalization;

namespace Fishworks.NET
{
    public partial class FishworksTransport
    {
        /// <summary>
        /// The launch argument that sets <see cref="GetPort"/>.
        /// </summary>
        public const string PortArgument = "port";
        /// <summary>
        /// The launch argument that sets <see cref="RemoteSteamId"/>.
        /// </summary>
        public const string SteamIdArgument = "steamid";
        /// <summary>
        /// The launch argument that sets <see cref="RemoteAddress"/>.
        /// </summary>
        public const string AddressArgument = "address";

        /// <summary>
        /// Applies the <c>-port</c>, <c>-steamid</c> and <c>-address</c> launch arguments of this process.
        /// </summary>
        /// <remarks>
        /// The transport never calls this itself. Call it before the server or client starts. An argument that is absent leaves its setting alone, and
        /// none of them changes <see cref="Addressing"/>.
        /// </remarks>
        public void ApplyCommandLineArguments() => ApplyCommandLineArguments(Environment.GetCommandLineArgs());

        /// <summary>
        /// Applies the <c>-port</c>, <c>-steamid</c> and <c>-address</c> launch arguments in the given list.
        /// </summary>
        /// <param name="arguments">The launch arguments, whose first element is the executable and is ignored.</param>
        /// <remarks>A value that cannot be used is logged as an error and leaves its setting alone.</remarks>
        internal void ApplyCommandLineArguments(string[] arguments)
        {
            if (CommandLineArguments.TryGetValue(arguments, PortArgument, out string portText))
            {
                if (ushort.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out ushort port))
                    SetPort(port);
                else
                    LogUnattached($"The launch argument [{PortArgument}] value [{portText}] is not a port.", isError: true);
            }

            if (CommandLineArguments.TryGetValue(arguments, SteamIdArgument, out string steamIdText))
            {
                if (ulong.TryParse(steamIdText, NumberStyles.None, CultureInfo.InvariantCulture, out ulong steamId) && steamId != UnsetSteamId)
                    RemoteSteamId = steamId;
                else
                    LogUnattached($"The launch argument [{SteamIdArgument}] value [{steamIdText}] is not a SteamID64.", isError: true);
            }

            if (CommandLineArguments.TryGetValue(arguments, AddressArgument, out string addressText))
            {
                if (!string.IsNullOrWhiteSpace(addressText))
                    RemoteAddress = addressText;
                else
                    LogUnattached($"The launch argument [{AddressArgument}] value [{addressText}] is not an address.", isError: true);
            }
        }
    }
}
