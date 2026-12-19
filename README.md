# Fishworks.NET

A Steam Networking Sockets transport for [FishNet](https://github.com/FirstGearGames/FishNet), built on [Steamworks.NET](https://github.com/rlabrecque/Steamworks.NET). Players host and join each other by SteamID through Valve's relay, dedicated servers run as Steam game servers behind a fake IP or on a public port, and two processes can dial each other by IPv4 or IPv6 address.

Coming from FishySteamworks? See [Moving from FishySteamworks](#moving-from-fishysteamworks).

## Requirements

- Unity 2021.3 or later, building for Windows, Linux or macOS.
- FishNet 4.5.7 or later.
- Steamworks.NET 2025.164.1 or 2025.165.0.
- Steam running and logged in, except on a machine that only runs a game server. App ID 480 (Spacewar) works for testing.

## Install

1. Import FishNet.
2. In the Package Manager, **+ > Install package from git URL** (**Add package from git URL** in older editors), add:
   ```
   https://github.com/maxkratt/fishworks.net.git
   ```
3. Add **FishNet > Transport > Fishworks.NET** to your NetworkManager's GameObject and assign it to the TransportManager.
4. If the project does not have Steamworks.NET, press **Add Steamworks.NET** on the transport's inspector, or add this git URL yourself:
   ```
   https://github.com/rlabrecque/Steamworks.NET.git?path=/com.rlabrecque.steamworks.net#2025.165.0
   ```

Fishworks.NET finds Steamworks.NET by its package name, `com.rlabrecque.steamworks.net`, so it does not see a copy that sits under `Assets`. To install it without Git, copy the folder of that name from [its repository](https://github.com/rlabrecque/Steamworks.NET) into your project's `Packages` folder. Without the package, with `DISABLESTEAMWORKS` defined, or on a build target Steamworks.NET does not support, the component still loads, so your scenes keep it, and starting logs an error. The inspector shows which of these is the cause.

Facepunch.Steamworks cannot share a project with Steamworks.NET, since both declare the `Steamworks` namespace.

## Steam

The transport never initializes, pumps or shuts down Steam. Your game does: `SteamAPI.Init()` before the first start and `SteamAPI.RunCallbacks()` every frame, or `GameServer.Init(...)` and `GameServer.RunCallbacks()` on a dedicated server. The Shared sample's `SteamBootstrap` does all of this and can serve as a starting point.

| Shape | Addressing | Game Server | Steam the game initializes | The client sets |
| --- | --- | --- | --- | --- |
| Player hosts, friends join | Steam ID (default) | Off | `SteamAPI` | **Remote Steam ID** |
| Dedicated server behind Valve's relay | Fake IP | On | `GameServer` on the server | **Remote Address**, the server's fake address |
| Dedicated server on a public port | IP Address | On | `GameServer` on the server | **Remote Address**, `ip:port` or `[ipv6]:port` |
| Two processes on one account | IP Address | Off | `SteamAPI` | **Remote Address**, `localhost` |

**Game Server** on the transport runs the server on Steam's game server interface, which needs no Steam client on the machine. A client always uses the logged-in user's Steam. The game server has to log on, with `SteamGameServer.LogOnAnonymous()` or with a login token, which keeps its SteamID the same across runs. The Dedicated Server sample shows both.

Steam ID addressing between two machines needs two Steam accounts. One account across two processes needs IP Address.

A process's first connection can wait while Steam reaches its relay network. Call `SteamNetworkingUtils.InitRelayNetworkAccess()` right after `SteamAPI.Init` to have it ready before the player joins.

Shut Steam down only when the game quits: stop FishNet's client and server first, so their closes reach the other side while Steam can still send them, then call `SteamAPI.Shutdown()` or `GameServer.Shutdown()`. Otherwise the other side waits out its idle timeout. Keep Steam up across scene loads.

## Connecting

Pick **Addressing** on the transport. Server and clients must agree.

| Addressing | Server | Client sets |
| --- | --- | --- |
| **Steam ID** | Listens by its SteamID on the virtual port **Virtual Port**. No port forwarding. | **Remote Steam ID**, the host's SteamID64. |
| **IP Address** | Listens on **Bind Address** and **Port**. An empty bind address listens on every interface. | **Remote Address**, such as `203.0.113.7:27015` or `[2001:db8::7]:27015`. Without a port, **Port** is used. |
| **Fake IP** | Asks Steam for a fake address and listens behind Valve's relay, so its real IP stays hidden. The port is ignored. | **Remote Address**, the fake address Steam granted the server, such as `169.254.12.34:27015`. |

From code:

```csharp
FishworksTransport transport = networkManager.TransportManager.GetTransport<FishworksTransport>();

// Host: the server first, then this player's own client.
networkManager.ServerManager.StartConnection();
networkManager.ClientManager.StartConnection();

// Join.
transport.RemoteSteamId = hostSteamId;
networkManager.ClientManager.StartConnection();
```

FishNet's `SetClientAddress` sets `RemoteSteamId` by Steam ID, and `RemoteAddress` otherwise. Host names are not looked up.

A client started while this peer's server runs always joins that server, in process, with no Steam link. `IsLocalTransport` is true only for it, and stopping the server stops it.

**Relay Only**, on by default, carries Steam ID links over Valve's relay only, so no player learns another's IP address. Turn it off to let Steam connect players directly for a lower ping; whether it does also follows each player's own Steam setting. Fake IP links always use the relay, whatever this is set to. `SteamLinkStatus.IsRelayed` tells which route a link took.

A Fake IP server's address arrives from Steam after the server starts, sometimes seconds later. Read it from `FakeAddress`, or listen for `FakeAddressChanged`, and advertise it through a lobby or the server browser. It clears when the server stops.

### Launch arguments

`ApplyCommandLineArguments()` reads `-port`, `-steamid` and `-address` into the port, `RemoteSteamId` and `RemoteAddress`. Call it before starting. The transport never calls it itself, and no argument changes **Addressing**.

### Why a connection closed

Every close carries a reason that both ends read. On the client, `LastDisconnectReason` is set before FishNet reports the client stopped:

```csharp
private void OnClientConnectionState(ClientConnectionStateArgs clientConnectionStateArgs)
{
    if (clientConnectionStateArgs.ConnectionState == LocalConnectionState.Stopped)
        statusLabel.text = $"{_transport.LastDisconnectReason}: {_transport.LastDisconnectText}";
}
```

| `DisconnectReason` | Meaning |
| --- | --- |
| `ClientStopped` | The client left. |
| `ServerStopped` | The server stopped. |
| `Disconnected` | The server disconnected the client without kicking it. |
| `Kicked` | FishNet's kick. `LastKickReason` holds its `KickReason`. |
| `ServerFull` | The server already held its maximum number of clients. |
| `Refused` | `ConnectingClientFilter` or the ticket authenticator refused the client. |
| `SendRefused` | Steam refused a reliable message, so the link was closed. |
| `ConnectingTimedOut` | The link did not connect in time. |
| `TimedOut` | The other side was silent for longer than the idle timeout. |
| `SteamShutDown` | Steam was shut down under the link. |
| `ConnectionProblem` | Steam ended the link for a reason of its own, given in `LastDisconnectText`. |

Under Multipass a kick reads as `Disconnected`, since FishNet's kick names Multipass's connection id there. A process that exits right after it stops may not get its close out, and the other side then reads `ConnectionProblem` or `TimedOut`.

## Running a server

### Who may join

`ConnectingClientFilter` is asked about each client before FishNet hears of it, with the SteamID Steam authenticated:

```csharp
transport.ConnectingClientFilter = steamId => !bannedSteamIds.Contains(steamId);
```

A refused client reads `Refused`. The host's own client is never asked, and a filter that throws refuses the client. A full server refuses before the filter is asked; clients still connecting and the host's own client count toward **Maximum Clients**.

On the server, `TryGetSteamId(connectionId, out ulong steamId)` and `TryGetConnectionId(steamId, out int connectionId)` look a client up either way, and `GetConnectionAddress` returns the SteamID64 as text. All three report the SteamID Steam authenticated, in every addressing mode.

### Send rate and buffer

A Steam ID link sends at **Minimum Send Rate** and does not climb from there toward the maximum, so the minimum decides how long a scene load or other large reliable data takes. At the default 256 KiB a second, 5 MB took 21.2 seconds over the relay, and at 1 MiB a second 5.4 seconds. A listen server pays the rate once per client from the host's upload. Raising it past what the connection carries makes things worse: on the machine tested, 4 MiB a second took 28.1 seconds and held unreliable messages up for 3 seconds.

Reliable messages that would overfill **Send Buffer Size** wait in the transport until Steam has room. Unreliable ones are dropped. Reliable and unreliable messages ride separate Steam lanes, weighted 3 to 1 toward unreliable, so state keeps arriving during a large reliable send.

### Packet sizes

The reliable MTU is 16 KiB and the unreliable one 1200 bytes. FishNet splits anything larger itself. FishNet sizes each connection's send bundles by the MTU, so a larger one costs memory for every client: with 250 clients connected, 16 KiB used 21.1 MB of managed memory, 64 KiB 70.2 MB and 256 KiB 267 MB.

### Link status

`TryGetLinkStatus(connectionId, out SteamLinkStatus)` on the server and `TryGetServerLinkStatus(out SteamLinkStatus)` on a client read Steam's ping, quality each way, rates, queued bytes and whether the link is relayed. Steamworks.NET allocates on each read, so read a few times a second rather than every frame. The host's own client has no Steam link and no status.

`GetPacketLoss` gives a client its own loss and the server the mean over its clients. `RefusedReliableSendCount`, `RefusedUnreliableSendCount`, `LargestReliablePacketBytes` and `LargestUnreliablePacketBytes` count for the lifetime of the component.

### Simulated network conditions

**Simulated Conditions** has Steam delay, jitter, lose, reorder and duplicate outgoing packets. Steam keeps these values for the whole process, so they reach every Steam link in it, not one client, and each side simulates only what it sends. The host's own client is unaffected. They stack with FishNet's `LatencySimulator` when both are on. Turning them off returns Steam's own defaults.

## Identity

### Steam ticket authentication

`SteamTicketAuthenticator` is a FishNet `Authenticator` that admits a client only once Steam confirms its auth session ticket belongs to the SteamID its link was authenticated as, and that the account owns the game. Add it beside the NetworkManager on the server and every client, or press **Add** under **Identity** on the transport's inspector. FishNet's ServerManager picks it up from the same GameObject, or assign it there.

- A client Steam does not approve within **Authentication Timeout Seconds** (15) is refused and reads `Refused`.
- The host's own client is approved at once.
- If Steam later withdraws its approval, such as after a VAC ban, the server sends `SteamAuthRevokedBroadcast` with Steam's reason and kicks the client.
- Steam allows one auth session per SteamID. A player who joins again before the server has seen the old link drop replaces it.
- Under Multipass, a client of any other transport has no SteamID and is refused.

### Sharing SteamIDs

Turn on **Share Steam IDs** on the server and every client, and the server tells every client the SteamID of every other client once FishNet authenticates it. Off, nothing is registered or sent.

```csharp
SharedSteamIds sharedSteamIds = transport.SharedSteamIds;

if (sharedSteamIds.TryGetSteamId(networkObject.Owner, out ulong steamId))
    nameLabel.text = SteamFriends.GetFriendPersonaName(new CSteamID(steamId));

// steamId is 0 when the client has left.
sharedSteamIds.SteamIdChanged += (clientId, steamId) => RefreshPlayerList();
```

`TryGetClientId` and `TryGetConnection` look the other way. Clients learn SteamIDs only from the server, so a client cannot claim another player's.

## Settings

Settings apply at the next start unless noted. Those in the Advanced group apply to each link on its own, not to the whole process.

| Inspector | Property | Default | What it does |
| --- | --- | --- | --- |
| Addressing | `Addressing` | Steam ID | How a client reaches the server. See [Connecting](#connecting). |
| Remote Steam ID | `RemoteSteamId` | 0 | The host a client joins by Steam ID. |
| Remote Address | `RemoteAddress` | Empty | The server a client joins by IP Address or Fake IP. |
| Virtual Port, or Port | `GetPort`, `SetPort` | 27015 | Steam's virtual port by Steam ID, the UDP port by IP Address. Fake IP ignores it. |
| Bind Address | `BindAddress` | Empty | The local address an IP Address server listens on. |
| Relay Only | `RelayOnlyEnabled` | On | Steam ID links use Valve's relay only. |
| Game Server | `GameServerEnabled` | Off | Runs the server on Steam's game server interface. |
| Maximum Clients | `GetMaximumClients`, `SetMaximumClients` | 250 | Applies at once to clients that arrive after it is set. |
| Share Steam IDs | `ShareSteamIdsEnabled` | Off | Tells every client every other client's SteamID. Applies at once, but set it before starting. |
| Connecting Timeout | `ConnectingTimeoutSeconds` | 10 s | How long a link may spend connecting. |
| Idle Timeout | `GetTimeout`, `SetTimeout` | 15 s | How long a link may hear nothing before it drops. Applies at once to open links. |
| Minimum Send Rate | `SendRateMinimumBytesPerSecond` | 256 KiB/s | The rate Steam never sends slower than. See [Send rate and buffer](#send-rate-and-buffer). |
| Maximum Send Rate | `SendRateMaximumBytesPerSecond` | 4 MiB/s | The rate Steam never sends faster than. |
| Send Buffer Size | `SendBufferSizeBytes` | 2 MiB | What Steam may hold queued per link. |
| Simulated Conditions | `SimulatedConditionsEnabled` | Off | See [Simulated network conditions](#simulated-network-conditions). Applies at once while running. |

Zero in a timeout or send setting keeps Steam's own value.

## Comparison

The other Steam transports for FishNet, read from their source in December 2026:

| | Fishworks.NET | FishySteamworks 4.1.1 | FishyFacepunch 4.1.0 | FishPunch 1.0.2 |
| --- | --- | --- | --- | --- |
| Steam library | Steamworks.NET | Steamworks.NET | Facepunch.Steamworks | Facepunch.Steamworks |
| Join by SteamID | Yes | Yes | Yes | Yes |
| Join by IP address | IPv4 and IPv6 | No: the client reads the address as a SteamID | Only to a dedicated server build | IPv4 and IPv6 |
| Fake IP | Yes | No | No | Yes |
| Relay only | Setting, on by default | No | No | No |
| Game server interface | Setting | Dedicated server builds only | No setting | Whichever Steam the game initialized |
| Reliable MTU | 16,384 bytes | 1,048,576 bytes | 1,048,576 bytes | 16,383 bytes |
| Header per message | None | 1 byte | 1 byte | 1 byte |
| Server receive | One call for all clients | One call per client | One call for all clients | One call for all clients, or one per client |
| Send | One call per tick, written into Steam's own buffers | One call per message | One call per message | One call per message |
| Reliable data past Steam's send buffer | Waits | Dropped and logged | Dropped and logged | Waits |
| Separate reliable and unreliable lanes | Yes | No | No | Yes |
| Why a client was dropped | Reason, kick reason and text | No | No | No |
| Refuse a client by SteamID before FishNet | Yes | No | No | Yes |
| Steam ticket authenticator | Yes | No | No | Yes |
| Timeouts | Connecting and idle, idle also on open links | Not settable | Connecting only | Connecting and idle, at the next start |
| Send rate and buffer | Per link | No | No | Whole process |
| `GetPacketLoss` | Client and server | Always 0 | Always 0 | Client |
| Simulated conditions | Latency, jitter, loss, reordering, duplication | No | No | Latency, loss |

Measured on one machine between two Steam accounts, over Valve's relay, with the same traffic for each. The burst is 5,120 reliable broadcasts of 1 KiB sent in one tick, and each figure is one run. FishyFacepunch was not measured.

| | Fishworks.NET 0.5 | FishySteamworks 4.1.1 | FishPunch 1.0.1 |
| --- | --- | --- | --- |
| 5 MB burst at the default send rate | 21.2 s | Link closed | 21.2 s |
| 5 MB burst at 1 MiB a second | 5.43 s | Link closed | 5.56 s |
| One 5 MB broadcast at 1 MiB a second | 5.39 s | Link closed | 5.59 s |
| Transport garbage, Mono | None | 40 bytes a tick on the server | None |
| Transport garbage, IL2CPP | None | 232 bytes per Steam message received, and 40 bytes a tick on the server | 232 bytes per Steam message received on the server |
| Managed memory added by 250 clients | 21.1 MB | 1.05 GB | 21.2 MB |

FishySteamworks lost the link because FishNet fills bundles up to its 1 MiB reliable MTU, Steam refuses any message over 512 KiB, and FishySteamworks closes the link on that refusal. FishPunch's server garbage goes away with its Per Connection Receive option, which was off here.

## Moving from FishySteamworks

Both sit on Steamworks.NET, so the code that starts Steam, your lobbies and the rest of your Steamworks calls stay as they are.

The two do not talk to each other, since FishySteamworks adds a channel byte to each message. Update the server and every client together.

1. Install Fishworks.NET as [above](#install). If Steamworks.NET sits under `Assets`, remove that copy and add the package instead.
2. On the NetworkManager, note FishySteamworks' settings, remove it, add **Fishworks.NET**, and assign it to the TransportManager, or to Multipass.
3. Carry the settings over:

   | FishySteamworks | Fishworks.NET |
   | --- | --- |
   | Peer To Peer on | **Addressing** Steam ID, the default |
   | Peer To Peer off | **Addressing** IP Address |
   | Client Address | **Remote Steam ID**, or **Remote Address** by IP Address |
   | Server Bind Address | **Bind Address** |
   | Port, 7770 | **Port**, 27015. Set it to 7770 if your firewall rules name that port. |
   | Maximum Clients, 9001 | **Maximum Clients**, 250 |

4. Change the code that names the old type:

   | FishySteamworks | Fishworks.NET |
   | --- | --- |
   | `FishySteamworks.FishySteamworks` | `Fishworks.NET.FishworksTransport` |
   | `SetClientAddress(steamId)` | The same, or `RemoteSteamId` |
   | `LocalUserSteamID` | `SteamUser.GetSteamID().m_SteamID` |
   | `GetConnectionAddress(connectionId)` | The same, or `TryGetSteamId` for a number |
   | `IsNetworkAccessAvailable()` | No counterpart: a start without Steam logs an error and returns false |

5. Delete the `FishySteamworks` folder, in `Assets/FishNet/Plugins` by default, once nothing refers to it.

What behaves differently:

- Steam ID links stay on Valve's relay unless you turn **Relay Only** off. FishySteamworks leaves the choice to Steam.
- FishySteamworks uses Steam's game server interface in dedicated server builds. Fishworks.NET uses it when **Game Server** is on, in any build, so turn it on for your server.
- Start the server before the client when hosting. FishySteamworks turns a running client into the host's own when the server starts; Fishworks.NET leaves it on the server it joined.
- A client can join by IP address, with the port in the address or from **Port**.
- `SetMaximumClients` holds across a server start. In FishySteamworks 4.1.1 the inspector's value replaces it.
- The host's own client has an ordinary connection id, not 32767. Use `IsLocalTransport` or FishNet's `IsLocalClient` to recognize it.
- A kicked or disconnected client still receives what was sent to it first, and reads why from `LastDisconnectReason`.
- Reliable data waits for room in Steam's send buffer instead of being dropped or closing the link. By Steam ID it leaves at **Minimum Send Rate**.

## Samples

Import them from the Package Manager: select Fishworks.NET, open **Samples**, and press **Import**. Each has its own README with steps to test it.

| Sample | What it shows |
| --- | --- |
| **Shared** | The Steam bootstrap, panel pieces, name tags and player mover every other sample uses. Import it beside them. |
| **Quick Start** | Host or join by SteamID and walk a capsule around, with Steam names and ticket authentication. |
| **Lobbies** | Find the host through a Steam lobby, by invite, friend or lobby ID. |
| **Lobby Browser** | Search public lobbies by distance, with an estimated ping for each. |
| **Dedicated Server** | Run a headless game server by fake IP or real IP, list it in Steam's server browser, and join it from there. |
| **Voice Chat** | Push to talk over Steam voice, with a speaking icon over the name of whoever talks. |
| **Ban List** | Kick, ban or blacklist players by SteamID, and refuse them before FishNet hears of them. |
| **Quick Match** | One button that fills a Steam lobby and starts the match in a game scene. |

The sample scenes' materials are made for URP.

## Agent skill

`Skills~/fishworks-net` is a skill for AI coding agents that covers setup, addressing, lobbies, dedicated servers, identity and every setting. Copy the folder into your agent's skills folder.

## Tests

The tests show in the Test Runner when the package is listed under `testables` in `Packages/manifest.json`:

```json
"testables": ["com.maxkratt.fishworks.net"]
```

The play mode tests need Steam running and logged in, and are skipped without it. Every peer runs in one process on your one account, so remote clients join by IP address on the loopback. Joining by SteamID or fake IP needs two accounts, such as a Quick Start build run on each.

## Licence

MIT, see [LICENSE.md](LICENSE.md). Steamworks.NET is MIT and is not included. Steam's native libraries come with Steamworks.NET and are Valve's, distributed under the Steamworks SDK terms.
