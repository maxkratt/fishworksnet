---
name: fishworks-net
description: Covers Fishworks.NET, the FishNet transport for Steam Networking Sockets built on Steamworks.NET. Explains the FishworksTransport component, addressing (Steam ID through Valve's relay, IP Address dialled directly over IPv4 or IPv6, Fake IP for game servers), RemoteSteamId and RemoteAddress, relay only, the Game Server setting, who initializes, pumps and shuts down Steam (SteamAPI or GameServer), finding the host through a Steam lobby (CreateLobby, SetLobbyGameServer, GetLobbyGameServer, GameLobbyJoinRequested_t, +connect_lobby), dedicated servers listed in Steam's server browser with a fake address or a login token, LastDisconnectReason and DisconnectReason, SteamTicketAuthenticator, ShareSteamIdsEnabled and SharedSteamIds, ConnectingClientFilter, TryGetSteamId and TryGetConnectionId, send rate and send buffer settings, TryGetLinkStatus and SteamLinkStatus, simulated network conditions, the -port, -steamid and -address launch arguments, moving from FishySteamworks, the samples, and testing on App ID 480. Load it when a FishNet project uses Steamworks.NET, Fishworks.NET or FishySteamworks, when code touches any of these names, when a Steam client cannot connect, or when someone asks how to join a friend, invite through Steam or run a Steam dedicated server with FishNet.
---

# FishNet over Steam with Fishworks.NET

FishNet's own model (NetworkManager, ServerManager, ClientManager, authenticators, broadcasts, RPCs) is FishNet's. This skill covers what is specific to Steam through Fishworks.NET and Steamworks.NET.

Confirm any API against the package source (`Packages/com.maxkratt.fishworks.net/`, or `Library/PackageCache/` when installed by git URL) before using it.

## Setup

- FishNet 4.5.7 or later, Unity 2021.3 or later, and Steamworks.NET 2025.164.1 or 2025.165.0.
- Add Steamworks.NET as a package: the **Add Steamworks.NET** button on the transport's inspector, or the git URL `https://github.com/rlabrecque/Steamworks.NET.git?path=/com.rlabrecque.steamworks.net#2025.165.0`. Fishworks.NET finds it by package name and does not see a copy under `Assets`.
- Without Steamworks.NET, with `DISABLESTEAMWORKS` defined, or on an unsupported build target, the component still loads and a start logs an error.
- Facepunch.Steamworks cannot share a project with Steamworks.NET: both declare the `Steamworks` namespace.
- Add **FishNet > Transport > Fishworks.NET** (`FishworksTransport`, namespace `Fishworks.NET`) beside the NetworkManager and assign it to the TransportManager.
- The transport never initializes, pumps or shuts down Steam. The game does: `SteamAPI.Init()` before the first start and `SteamAPI.RunCallbacks()` every frame, or `GameServer.Init(...)`, a logon and `GameServer.RunCallbacks()` on a dedicated server. The Shared sample's `SteamBootstrap` does all of this.
- Call `SteamNetworkingUtils.InitRelayNetworkAccess()` right after init, so the first connection does not wait for relay access.
- Shut Steam down only at quit: stop FishNet's client and server first, then `SteamAPI.Shutdown()` or `GameServer.Shutdown()`. Keep Steam up across scene loads.
- For testing, App ID 480 (Spacewar) in `steam_appid.txt`, in the project folder and beside a build's executable. Keep the file out of shipped builds.

## Pick a shape

| Shape | `Addressing` | `GameServerEnabled` | Steam the game initializes | The client sets |
| --- | --- | --- | --- | --- |
| Player hosts, friends join | `SteamId` (default) | `false` | `SteamAPI` | `RemoteSteamId` = the host's SteamID64 |
| Dedicated server, IP hidden behind Valve's relay | `FakeIp` | `true` | `GameServer` on the server | `RemoteAddress` = the server's `FakeAddress` |
| Dedicated server on a public port | `IpAddress` | `true` | `GameServer` on the server | `RemoteAddress` = `"ip:port"` or `"[ipv6]:port"` |
| Two processes on one Steam account | `IpAddress` | `false` | `SteamAPI` | `RemoteAddress` = `"localhost"` |

- A host starts the server, then the client: `ServerManager.StartConnection()`, then `ClientManager.StartConnection()`. Its client joins in process whatever the remote fields hold.
- A pure client sets `RemoteSteamId` or `RemoteAddress`, or calls FishNet's `SetClientAddress` (the SteamID by Steam ID, the address otherwise), then `ClientManager.StartConnection()`. Host names are not looked up.
- A client always uses the logged-in user's Steam. `GameServerEnabled` moves only the server.
- A Fake IP server's address comes from Steam after start, sometimes seconds later. Read `FakeAddress` or listen to `FakeAddressChanged`, and advertise it through a lobby or the server browser's game tags. It clears when the server stops.
- Steam ID between two machines needs two Steam accounts. One account across two processes needs IP Address.
- `RelayOnlyEnabled` is on by default, so no player learns another's IP address. Off, Steam may connect players directly for a lower ping; `SteamLinkStatus.IsRelayed` tells which.
- A game server that logs on anonymously gets a new SteamID each run, so never store it. A login token (`SteamGameServer.LogOn(token)`) keeps it. The token is a secret: keep it out of scenes and launch arguments.

## Find the host through a lobby

Fishworks.NET ships no lobby code in its runtime; the lobby only tells a joiner which SteamID to dial.

1. The host starts its server and waits until it is started, then starts its own client and calls `SteamMatchmaking.CreateLobby(type, maximumMembers)`. On `LobbyCreated_t` it calls `SteamMatchmaking.SetLobbyGameServer(lobby, 0, 0, SteamUser.GetSteamID())`. In this order nobody dials a server that is not listening.
2. A joiner enters the lobby with `SteamMatchmaking.JoinLobby`: from an invite or the friends list while the game runs (`GameLobbyJoinRequested_t`), or from `+connect_lobby <id>` when Steam launched the game to accept an invite. Read that from `Environment.GetCommandLineArgs()`; it is Steam's flag, not Fishworks.NET's.
3. Once entered (`LobbyEnter_t`), the joiner reads `SteamMatchmaking.GetLobbyGameServer`. If none is set, it waits for `LobbyGameCreated_t`. A game server that is no longer the lobby's owner means the host left. Otherwise it sets `RemoteSteamId` and starts the client.
4. On leaving, call `SteamMatchmaking.LeaveLobby` and stop the client. Leave the lobby too when the client stops, since the server went with the host.

Keep every `Callback<T>` and `CallResult<T>` in a field and dispose it in `OnDestroy`: Steamworks.NET stops raising one that has been collected.

The Lobbies sample (`LobbiesPanel`) shows the whole flow. The Lobby Browser sample searches with `SteamMatchmaking.RequestLobbyList` and estimates ping with `SteamNetworkingUtils.EstimatePingTimeFromLocalHost`.

## Dedicated server in Steam's server browser

Give `GameServer.Init` a version of four numbers such as `1.0.0.0`, and call `SteamGameServer.SetModDir`: Steam leaves a server without them out of its lists and reports no error. Set `SetServerName`, `SetMapName`, `SetMaxPlayerCount`, `SetGameTags` and `SetAdvertiseServerActive(true)`, and put the fake address in the game tags. Clients list servers with `SteamMatchmakingServers.RequestInternetServerList` or `RequestLANServerList`, read the address from the tags, set `RemoteAddress` and start. The Dedicated Server sample does both sides.

## Why a connection closed

On the client, `LastDisconnectReason` (`DisconnectReason`), `LastKickReason` and `LastDisconnectText` are set before FishNet reports the client `Stopped`. Read them in that handler, not at `Stopping`. Under Multipass a kick reads as `Disconnected`.

- `ConnectingTimedOut`: no server answered. Check the SteamID or address, that both sides use the same `Addressing` and port, that the server is started, and that the two sides are different Steam accounts by Steam ID.
- `Refused`: `ConnectingClientFilter` or the ticket authenticator. `ServerFull`: the maximum was reached.
- `ConnectionProblem`: Steam's own reason is in `LastDisconnectText`.

## Identity and admission

- On the server, `TryGetSteamId(connectionId, out ulong steamId)`, `TryGetConnectionId(steamId, out int connectionId)` and `GetConnectionAddress(connectionId)` give the SteamID Steam authenticated. The host's own client reports the host's SteamID. Never let a client report its own SteamID.
- `SteamTicketAuthenticator` (a FishNet `Authenticator`) admits a client only once Steam validates its auth session ticket against the link's SteamID and the account owns the game. Put it beside the NetworkManager on every peer. A client with no verdict within `AuthenticationTimeoutSeconds` (15) is refused, the host's own client is approved at once, and a verdict withdrawn later (such as a VAC ban) sends `SteamAuthRevokedBroadcast` and kicks the client. Under Multipass, a client of any other transport is refused.
- `ShareSteamIdsEnabled` (Share Steam IDs, off by default, set the same on every peer) tells every client every other client's SteamID once FishNet authenticates it. Read `transport.SharedSteamIds`: `TryGetSteamId(connection or clientId, out ulong)`, `TryGetClientId`, `TryGetConnection`, `SteamIds`, and `SteamIdChanged` (`int clientId, ulong steamId`; `0` when the client left). The IDs arrive after the client joins, so subscribe as well as read.
- `ConnectingClientFilter`, a `bool (ulong steamId)`, refuses a client before FishNet is told about it. One that throws refuses. The host's own client is never asked. A full server refuses first.

## Behaviour worth knowing

- **Steam ID links send at the minimum send rate** (256 KiB/s by default) and do not climb, so large reliable data crawls there. Raise `SendRateMinimumBytesPerSecond` within the host's upload across all clients. Set past what the connection carries, throughput falls.
- Timeouts, send rates and the send buffer are per link. `SetTimeout` reaches open links; the others apply to links opened afterwards. Zero keeps Steam's own value.
- MTUs are 16 KiB (reliable) and 1200 bytes (unreliable). FishNet splits anything larger itself.
- Reliable messages that would overfill Steam's send buffer wait in the transport. `RefusedReliableSendCount` above zero means a link closed with `SendRefused`.
- `TryGetLinkStatus(connectionId, out SteamLinkStatus)` on the server and `TryGetServerLinkStatus` on a client allocate on each read inside Steamworks.NET, so read a few times a second. Both return false for the host's own client.
- Simulated conditions are process wide, affect outgoing packets only, never touch the host's own client, and stack with FishNet's `LatencySimulator`.
- `ApplyCommandLineArguments()` applies `-port`, `-steamid` and `-address`. Nothing calls it for you.
- Call Steamworks.NET only while Steam is initialized: its calls throw `InvalidOperationException` otherwise.

## Moving from FishySteamworks

Steam startup and lobby code stays. Server and clients must move together, since the two do not talk to each other. Peer To Peer on becomes `Addressing` Steam ID, off becomes IP Address; Client Address becomes `RemoteSteamId` or `RemoteAddress`; `LocalUserSteamID` becomes `SteamUser.GetSteamID().m_SteamID`. Turn `GameServerEnabled` on for a dedicated server, which FishySteamworks decided by build target, and start the server before the host's client. The type `FishySteamworks.FishySteamworks` becomes `Fishworks.NET.FishworksTransport`. The defaults differ too: the port was 7770 and is 27015, and maximum clients was 9001 and is 250.

## Samples

Shared (`SteamBootstrap`, the uGUI panel pieces, Steam names and avatars, a player mover and name tags; every other sample needs it), Quick Start, Lobbies, Lobby Browser, Dedicated Server, Voice Chat (Steam voice as unreliable RPCs that the server relays), Ban List (kick, ban and a blacklist file through `ConnectingClientFilter`), and Quick Match (lobby matchmaking at widening distances that starts the match in a second scene). Each has its own README.

Every field and default: [references/settings.md](references/settings.md).
