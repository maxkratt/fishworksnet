# Changelog

## Fishworks 0.2.0
- `FishworksTransport`, a FishNet transport over Steam Networking Sockets through Steamworks.NET. A server listens on its SteamID through Valve's relay, and clients connect to that SteamID.
- The server receives from every client with one poll group call per tick, and each side sends everything staged in a tick with one `SendMessages` call.
- Messages carry no channel header: the FishNet channel is read from Steam's reliable flag.
- Reliable and unreliable messages travel on separate Steam lanes, weighted 3 to 1 toward unreliable.
- `TryGetLinkStatus` (server, per client) and `TryGetServerLinkStatus` (client) report ping, connection quality, send and receive rates and pending bytes for a link.

## Fishworks 0.1.0
- Package manifest, README, MIT license and the runtime assembly, compiled only when Steamworks.NET is installed.
