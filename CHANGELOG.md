# Changelog

## Fishworks 0.3.0
- Host client: a client started while this peer's server runs, with no SteamID set or its own, joins that server in process with no Steam link. `IsLocalTransport` is true only for it, and stopping the server stops it.
- Close reasons: every close carries a reason that both ends read, FishNet's kick reason included, and each side logs every close once. The client reads why it last stopped from `LastDisconnectReason`, `LastKickReason` and `LastDisconnectText`.
- A server stop reads as `ServerStopped` on its clients: a client that FishNet stops on the server's disconnect message waits up to 500 ms for the server's close, and a stopped server keeps its listen socket open for a second so that close goes out. A server restarted within that second closes the old socket at once, so the clients it just closed may read `TimedOut` or `ConnectionProblem` instead.
- `ConnectingClientFilter` refuses a client by its SteamID before FishNet hears of it. A full server refuses first, and clients still connecting count toward the maximum.
- `SetTimeout` reaches links already open, not only new ones.
- A client waiting for Steam's network config gives up after `ConnectingTimeoutSeconds`.
- A client that stops hands Steam what FishNet already sent and closes with linger, so a reliable message sent before the stop still arrives.

## Fishworks 0.2.0
- `FishworksTransport`, a FishNet transport over Steam Networking Sockets through Steamworks.NET. A server listens on its SteamID through Valve's relay, and clients connect to that SteamID.
- The server receives from every client with one poll group call per tick, and each side sends everything staged in a tick with one `SendMessages` call.
- Messages carry no channel header: the FishNet channel is read from Steam's reliable flag.
- Reliable and unreliable messages travel on separate Steam lanes, weighted 3 to 1 toward unreliable.
- `TryGetLinkStatus` (server, per client) and `TryGetServerLinkStatus` (client) report ping, connection quality, send and receive rates and pending bytes for a link.

## Fishworks 0.1.0
- Package manifest, README, MIT license and the runtime assembly, compiled only when Steamworks.NET is installed.
