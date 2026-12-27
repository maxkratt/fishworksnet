# Fishworks.NET settings

## FishworksTransport (`Fishworks.NET`)

Each serialized field has a script property of the same name without the underscore, except `_port`, `_maximumClients` and `_idleTimeoutSeconds`, which are read and set through FishNet's `GetPort`/`SetPort`, `GetMaximumClients`/`SetMaximumClients` and `GetTimeout`/`SetTimeout`. Addressing, the remote fields, the port, the bind address and the Game Server setting apply at the next start. Zero in a send setting or timeout keeps Steam's own value.

| Serialized field | Default | Meaning |
| --- | --- | --- |
| `_addressing` | `FishworksAddressing.SteamId` | `SteamId`, `IpAddress` or `FakeIp` |
| `_remoteSteamId` | `0` (`UnsetSteamId`, join own server) | The SteamID64 a client dials by Steam ID. Ignored while this peer runs a server |
| `_remoteAddress` | empty (join own server) | `ip`, `ip:port`, `[ipv6]:port` or `localhost`, for IP Address and Fake IP. Without a port, `_port` is used. Host names are not looked up |
| `_port` | `27015` (`DefaultPort`) | Steam's virtual port by Steam ID, or the UDP port an IP Address server listens on. Server and clients must agree. Fake IP ignores it |
| `_bindAddress` | empty (every interface) | The local IPv4 or IPv6 address, or `localhost`, an IP Address server listens on |
| `_relayOnlyEnabled` | `true` | Steam ID links use Valve's relay only, so no player learns another's IP address. Applies to links opened after it is set |
| `_gameServerEnabled` | `false` | The server runs on Steam's game server interface (`GameServer.Init`). The client always uses the user's |
| `_maximumClients` | `250` | A full server refuses before FishNet is told about the client. Clients still connecting and the host's own client count |
| `_shareSteamIdsEnabled` | `false` | The server tells every client every other client's SteamID, read from `SharedSteamIds`. Off registers and sends nothing. Set it the same on every peer |
| `_connectingTimeoutSeconds` | `10` | How long a link may spend connecting. Applies to links opened after it is set |
| `_idleTimeoutSeconds` | `15` | How long a peer waits without hearing from the other side. `SetTimeout` also reaches open links |
| `_sendRateMinimumBytesPerSecond` | `262144` (256 KiB/s) | The rate Steam never sends slower than. Steam ID links stay at it |
| `_sendRateMaximumBytesPerSecond` | `4194304` (4 MiB/s) | The rate Steam never sends faster than |
| `_sendBufferSizeBytes` | `2097152` (2 MiB) | What Steam may hold queued per link. Reliable messages past it wait in the transport, unreliable ones are dropped |
| `_simulatedConditionsEnabled` | `false` | Turns the five values below on, for every Steam link in the process. Off returns Steam's own defaults |
| `_simulatedLatencyMilliseconds` | `0` | Delay added to every outgoing packet |
| `_simulatedJitterMilliseconds` | `0` | The most extra delay, averaging half of it |
| `_simulatedPacketLossChance` | `0` (0 to 1) | Chance an outgoing packet is lost |
| `_simulatedOutOfOrderChance` | `0` (0 to 1) | Chance an outgoing packet is held back `SimulatedReorderDelayMilliseconds` (100) |
| `_simulatedDuplicateChance` | `0` (0 to 1) | Chance an outgoing packet is sent twice |

Code-only members:

- `ConnectingClientFilter` (`bool (ulong steamId)`, null admits anyone while there is room).
- `FakeAddress` and `FakeAddressChanged` (`string fakeAddress`, empty when the server stops).
- `LastDisconnectReason`, `LastKickReason` and `LastDisconnectText`, on the client.
- `TryGetSteamId(connectionId, out ulong)` and `TryGetConnectionId(steamId, out int)`, on the server.
- `TryGetLinkStatus(connectionId, out SteamLinkStatus)` on the server and `TryGetServerLinkStatus(out SteamLinkStatus)` on a client.
- `GetPacketLoss(asServer)`: the client's own loss, or the mean over the server's clients, read from Steam at most twice a second.
- `RefusedReliableSendCount`, `RefusedUnreliableSendCount`, `LargestReliablePacketBytes` and `LargestUnreliablePacketBytes`, kept for the life of the component.
- `ApplyCommandLineArguments()`.
- The constants `ReliableMaximumTransmissionUnit` (16384), `UnreliableMaximumTransmissionUnit` (1200), `DefaultPort` (27015), `UnsetSteamId` (0) and `UnsetSendSetting` (0).

## SteamLinkStatus

`PingMilliseconds`, `LocalQuality` and `RemoteQuality` (0 to 1, negative while unmeasured), `LocalPacketLoss`, `OutBytesPerSecond`, `InBytesPerSecond`, `SendRateBytesPerSecond` (Steam's estimate), `PendingReliableBytes`, `PendingUnreliableBytes`, `SentUnacknowledgedReliableBytes`, `QueuedReliableBytes` (held back by the transport) and `IsRelayed`.

## DisconnectReason

`None`, `ClientStopped`, `ServerStopped`, `Disconnected`, `Kicked`, `ServerFull`, `Refused`, `SendRefused`, `ConnectingTimedOut`, `TimedOut`, `SteamShutDown` and `ConnectionProblem`.

## SteamTicketAuthenticator (`Fishworks.NET`)

| Serialized field | Default | Meaning |
| --- | --- | --- |
| `_authenticationTimeoutSeconds` | `15` (at least 1) | How long a connecting client has to send its ticket and have Steam approve it |

`SessionCount` is the number of open auth sessions. Broadcasts: `SteamAuthTicketBroadcast` (client to server) and `SteamAuthRevokedBroadcast` (server to a kicked client, with Steam's reason in `Response`).

## SharedSteamIds (`transport.SharedSteamIds`)

Filled while `ShareSteamIdsEnabled` is on, empty while off. `SteamIds` (client id to SteamID), `TryGetSteamId`, `TryGetClientId`, `TryGetConnection` and `SteamIdChanged` (`int clientId, ulong steamId`, `0` when the client left). It travels as `SteamIdBroadcast`.

## Launch arguments

Read only by `ApplyCommandLineArguments()`: `-port`, `-steamid` and `-address`, as `-port 27016` or `-port=27016`, with one dash or two, in any letter case. A value that does not parse is logged and leaves the setting alone. None of them changes `Addressing`.

Steam's own `+connect_lobby <id>` names a lobby, not a host, so the game reads it, as the Lobbies sample's `LobbiesPanel.TryGetLaunchLobby` does.
