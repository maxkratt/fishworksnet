# Fishworks.NET

A Steam Networking Sockets transport for [FishNet](https://github.com/FirstGearGames/FishNet), built on [Steamworks.NET](https://github.com/rlabrecque/Steamworks.NET). It supports player hosting by SteamID through Valve's relay, dedicated servers on Steam's game server interface (by fake IP or public port), and direct IPv4 or IPv6 connections.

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
   https://github.com/maxkratt/fishworksnet.git
   ```
3. Add **FishNet > Transport > Fishworks.NET** to your NetworkManager's GameObject and assign it to the TransportManager.
4. If the project does not have Steamworks.NET, press **Add Steamworks.NET** on the transport's inspector, or add this git URL yourself:
   ```
   https://github.com/rlabrecque/Steamworks.NET.git?path=/com.rlabrecque.steamworks.net#2025.165.0
   ```

Fishworks.NET finds Steamworks.NET by its package name, `com.rlabrecque.steamworks.net`, so a copy under `Assets` is not detected. To install it without Git, copy the folder of that name from [its repository](https://github.com/rlabrecque/Steamworks.NET) into your project's `Packages` folder. If the package is missing, `DISABLESTEAMWORKS` is defined, or Steamworks.NET does not support the build target, the component stays in your scenes but logs an error when started. The inspector shows the cause.

Facepunch.Steamworks cannot share a project with Steamworks.NET, since both declare the `Steamworks` namespace.

## Steam

Your game has to initialize Steam, run its callbacks and shut it down; the transport does none of this. Call `SteamAPI.Init()` before the first start and `SteamAPI.RunCallbacks()` every frame, or `GameServer.Init(...)` and `GameServer.RunCallbacks()` on a dedicated server. See `SteamBootstrap` in the Shared sample for an example.

| Setup | Addressing | Game Server | Initialize | Client sets |
| --- | --- | --- | --- | --- |
| Player hosts, friends join | Steam ID (default) | Off | `SteamAPI` | **Remote Steam ID** |
| Dedicated server behind Valve's relay | Fake IP | On | `GameServer` on the server | **Remote Address**, the server's fake address |
| Dedicated server on a public port | IP Address | On | `GameServer` on the server | **Remote Address**, `ip:port` or `[ipv6]:port` |
| Two processes on one account | IP Address | Off | `SteamAPI` | **Remote Address**, `localhost` |

**Game Server** on the transport runs the server on Steam's game server interface, which needs no Steam client on the machine. A client always uses the logged-in user's Steam. The game server has to log on, with `SteamGameServer.LogOnAnonymous()` or with a login token, which keeps its SteamID the same across runs. The Dedicated Server sample shows both.

Connecting two machines by Steam ID needs two Steam accounts. To connect two processes on the same account, use IP Address.

The first connection can be delayed while Steam connects to its relay network. To avoid that, call `SteamNetworkingUtils.InitRelayNetworkAccess()` right after `SteamAPI.Init`.

Keep Steam initialized across scene loads and shut it down only when the game quits. Stop FishNet's client and server before calling `SteamAPI.Shutdown()` or `GameServer.Shutdown()`, or the other side will not be told and has to time out.

## Connecting

Set **Addressing** on the transport. The server and all clients must use the same mode.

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

FishNet's `SetClientAddress` sets `RemoteSteamId` when **Addressing** is Steam ID, and `RemoteAddress` otherwise. Host names are not supported.

If the server is already running when you start the client, the client connects to it locally without using Steam. `IsLocalTransport` is true only for this client, and it stops when the server stops.

**Relay Only** is on by default and keeps Steam ID connections on Valve's relay, which hides players' IP addresses from each other. Turn it off to allow direct connections, which can lower ping; each player's Steam settings also affect this. Fake IP connections always use the relay. Check `SteamLinkStatus.IsRelayed` to see whether a connection is relayed.

Steam assigns the fake address after the server starts, which can take a few seconds. Read it from `FakeAddress` or subscribe to `FakeAddressChanged`, then share it through a lobby or the server browser. It is cleared when the server stops.

### Launch arguments

`ApplyCommandLineArguments()` reads `-port`, `-steamid` and `-address` into the port, `RemoteSteamId` and `RemoteAddress`. You need to call it yourself, before starting. There is no argument for **Addressing**.

### Disconnect reasons

Both sides get a reason when a connection closes. On the client, `LastDisconnectReason` is set before FishNet reports the client as stopped:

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
| `Kicked` | The client was kicked through FishNet. `LastKickReason` holds the `KickReason`. |
| `ServerFull` | The server already held its maximum number of clients. |
| `Refused` | `ConnectingClientFilter` or the ticket authenticator refused the client. |
| `SendRefused` | Steam refused a reliable message, so the link was closed. |
| `ConnectingTimedOut` | The link did not connect in time. |
| `TimedOut` | Nothing was received for longer than the idle timeout. |
| `SteamShutDown` | Steam was shut down while connected. |
| `ConnectionProblem` | Steam closed the link. `LastDisconnectText` has the details. |

With Multipass, kicks show up as `Disconnected`, because FishNet passes Multipass's connection id with the kick. If a process exits right after stopping, the close message may not be sent, and the other side gets `ConnectionProblem` or `TimedOut`.

## Running a server

### Filtering clients

`ConnectingClientFilter` is called with each client's authenticated SteamID before FishNet is told about the client. Return false to refuse it:

```csharp
transport.ConnectingClientFilter = steamId => !bannedSteamIds.Contains(steamId);
```

Refused clients get `Refused` as their disconnect reason. If the filter throws, the client is refused. The filter is not called for the host's own client, or when the server is full. Clients that are still connecting and the host's own client count toward **Maximum Clients**.

On the server, `TryGetSteamId(connectionId, out ulong steamId)` and `TryGetConnectionId(steamId, out int connectionId)` convert between connection ids and SteamIDs, and `GetConnectionAddress` returns the SteamID64 as a string. All three use the SteamID authenticated by Steam, in every addressing mode.

### Send rate and buffer

Steam ID connections send at **Minimum Send Rate** and do not speed up toward the maximum, so raise the minimum if scene loads or other large reliable sends are too slow. In testing over the relay, 5 MB took 21.2 seconds at the default 256 KiB/s and 5.4 seconds at 1 MiB/s. The rate is per client, so a player host needs enough upload for all of them. Setting it higher than the connection can handle is slower: at 4 MiB/s the same 5 MB took 28.1 seconds and delayed unreliable messages by 3 seconds.

When **Send Buffer Size** is full, reliable messages are queued in the transport until there is room and unreliable messages are dropped. Reliable and unreliable messages use separate Steam lanes, weighted 3 to 1 in favor of unreliable, so a large reliable send does not block state updates.

### Packet sizes

The MTU is 16 KiB for reliable messages and 1200 bytes for unreliable. FishNet splits anything larger. The reliable MTU is kept small because FishNet allocates send buffers of that size for each connection. With 250 clients, managed memory use was 21.1 MB at 16 KiB, 70.2 MB at 64 KiB and 267 MB at 256 KiB.

### Link status

`TryGetLinkStatus(connectionId, out SteamLinkStatus)` on the server and `TryGetServerLinkStatus(out SteamLinkStatus)` on a client return the ping, connection quality in both directions, send and receive rates, queued bytes and whether the link is relayed. Steamworks.NET allocates on every call, so avoid calling them every frame. They return false for the host's own client, since it does not use Steam.

`GetPacketLoss` returns the client's own packet loss, or the average across all clients on the server. `RefusedReliableSendCount`, `RefusedUnreliableSendCount`, `LargestReliablePacketBytes` and `LargestUnreliablePacketBytes` are tracked for the lifetime of the component.

### Simulated network conditions

**Simulated Conditions** adds latency, jitter, loss, reordering and duplication to outgoing packets using Steam's own simulation. The values apply to every Steam connection in the process and only to packets it sends, so enable it on both sides to affect both directions. The host's own client is unaffected. If FishNet's `LatencySimulator` is also on, the effects add up. Turning the setting off restores Steam's defaults.

## Identity

### Steam ticket authentication

`SteamTicketAuthenticator` is a FishNet `Authenticator` that uses Steam auth session tickets to check that a client owns its SteamID and the game. Add it beside the NetworkManager on the server and every client, or press **Add** under **Identity** on the transport's inspector. FishNet's ServerManager finds it on the same GameObject; otherwise assign it there.

- Clients that Steam does not approve within **Authentication Timeout Seconds** (15) are disconnected with `Refused`.
- The host's own client is approved immediately.
- If Steam later withdraws its approval, such as after a VAC ban, the server sends `SteamAuthRevokedBroadcast` with Steam's reason and kicks the client.
- Steam allows one auth session per SteamID. If a player rejoins before the server notices the old connection dropped, the new connection replaces it.
- With Multipass, clients on other transports are refused because they have no SteamID.

### Sharing SteamIDs

With **Share Steam IDs** on, the server sends each client's SteamID to all other clients after FishNet authenticates it. It has to be on for the server and every client.

```csharp
SharedSteamIds sharedSteamIds = transport.SharedSteamIds;

if (sharedSteamIds.TryGetSteamId(networkObject.Owner, out ulong steamId))
    nameLabel.text = SteamFriends.GetFriendPersonaName(new CSteamID(steamId));

// steamId is 0 when the client has left.
sharedSteamIds.SteamIdChanged += (clientId, steamId) => RefreshPlayerList();
```

Use `TryGetClientId` and `TryGetConnection` to look up a client by SteamID. The SteamIDs always come from the server, so clients cannot fake them.

## Settings

Changes apply at the next start unless noted. Settings in the Advanced group are per connection.

| Inspector | Property | Default | What it does |
| --- | --- | --- | --- |
| Addressing | `Addressing` | Steam ID | How a client reaches the server. See [Connecting](#connecting). |
| Remote Steam ID | `RemoteSteamId` | 0 | The host a client joins by Steam ID. |
| Remote Address | `RemoteAddress` | Empty | The server a client joins by IP Address or Fake IP. |
| Virtual Port, or Port | `GetPort`, `SetPort` | 27015 | Steam's virtual port by Steam ID, the UDP port by IP Address. Fake IP ignores it. |
| Bind Address | `BindAddress` | Empty | The local address an IP Address server listens on. |
| Relay Only | `RelayOnlyEnabled` | On | Steam ID links use Valve's relay only. |
| Game Server | `GameServerEnabled` | Off | Runs the server on Steam's game server interface. |
| Maximum Clients | `GetMaximumClients`, `SetMaximumClients` | 250 | Applies immediately to new clients. |
| Share Steam IDs | `ShareSteamIdsEnabled` | Off | Sends every client's SteamID to the other clients. Applies immediately, but should be set before starting. |
| Connecting Timeout | `ConnectingTimeoutSeconds` | 10 s | Time allowed for a connection attempt. |
| Idle Timeout | `GetTimeout`, `SetTimeout` | 15 s | Time without receiving anything before a connection is dropped. Applies immediately to open connections. |
| Minimum Send Rate | `SendRateMinimumBytesPerSecond` | 256 KiB/s | Lowest rate Steam sends at. See [Send rate and buffer](#send-rate-and-buffer). |
| Maximum Send Rate | `SendRateMaximumBytesPerSecond` | 4 MiB/s | Highest rate Steam sends at. |
| Send Buffer Size | `SendBufferSizeBytes` | 2 MiB | Maximum data queued in Steam per connection. |
| Simulated Conditions | `SimulatedConditionsEnabled` | Off | See [Simulated network conditions](#simulated-network-conditions). Applies immediately while running. |

Set a timeout or send setting to 0 to use Steam's default.

## Comparison

Compared with the other Steam transports for FishNet, based on their source code in December 2026:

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

These were measured on one machine between two Steam accounts over Valve's relay, with the same traffic for each transport. The burst is 5,120 reliable broadcasts of 1 KiB sent in one tick. Each number is from a single run. FishyFacepunch was not measured.

| | Fishworks.NET 0.5 | FishySteamworks 4.1.1 | FishPunch 1.0.1 |
| --- | --- | --- | --- |
| 5 MB burst at the default send rate | 21.2 s | Link closed | 21.2 s |
| 5 MB burst at 1 MiB a second | 5.43 s | Link closed | 5.56 s |
| One 5 MB broadcast at 1 MiB a second | 5.39 s | Link closed | 5.59 s |
| Transport garbage, Mono | None | 40 bytes a tick on the server | None |
| Transport garbage, IL2CPP | None | 232 bytes per Steam message received, and 40 bytes a tick on the server | 232 bytes per Steam message received on the server |
| Managed memory added by 250 clients | 21.1 MB | 1.05 GB | 21.2 MB |

FishySteamworks disconnected because its reliable MTU is 1 MiB, but Steam rejects messages over 512 KiB and FishySteamworks closes the connection when that happens. FishPunch does not allocate on the server with its Per Connection Receive option on; it was off in this test.

## Moving from FishySteamworks

Both use Steamworks.NET, so your Steam initialization, lobbies and other Steamworks code do not need to change.

The two transports are not compatible with each other, so update the server and all clients together.

1. Install Fishworks.NET as [above](#install). If Steamworks.NET is under `Assets`, remove that copy and add the package instead.
2. On the NetworkManager, note FishySteamworks' settings, remove it, add **Fishworks.NET**, and assign it to the TransportManager, or to Multipass.
3. Copy the settings:

   | FishySteamworks | Fishworks.NET |
   | --- | --- |
   | Peer To Peer on | **Addressing** Steam ID, the default |
   | Peer To Peer off | **Addressing** IP Address |
   | Client Address | **Remote Steam ID**, or **Remote Address** by IP Address |
   | Server Bind Address | **Bind Address** |
   | Port, 7770 | **Port**, 27015. Set it to 7770 if your firewall rules name that port. |
   | Maximum Clients, 9001 | **Maximum Clients**, 250 |

4. Update code that uses the old type:

   | FishySteamworks | Fishworks.NET |
   | --- | --- |
   | `FishySteamworks.FishySteamworks` | `Fishworks.NET.FishworksTransport` |
   | `SetClientAddress(steamId)` | The same, or `RemoteSteamId` |
   | `LocalUserSteamID` | `SteamUser.GetSteamID().m_SteamID` |
   | `GetConnectionAddress(connectionId)` | The same, or `TryGetSteamId` for a number |
   | `IsNetworkAccessAvailable()` | No counterpart: a start without Steam logs an error and returns false |

5. Delete the `FishySteamworks` folder, in `Assets/FishNet/Plugins` by default, once nothing refers to it.

Differences in behavior:

- Steam ID connections always use Valve's relay unless you turn **Relay Only** off. FishySteamworks lets Steam decide.
- FishySteamworks uses Steam's game server interface in dedicated server builds. Fishworks.NET uses it when **Game Server** is on, in any build, so turn it on for your server.
- Start the server before the client when hosting. If a client is already running when the server starts, FishySteamworks makes it the host's client; Fishworks.NET leaves it connected to the server it joined.
- A client can join by IP address, with the port in the address or from **Port**.
- `SetMaximumClients` is kept when the server starts. FishySteamworks 4.1.1 overwrites it with the inspector value.
- The host's own client has a normal connection id instead of 32767. Use `IsLocalTransport` or FishNet's `IsLocalClient` to recognize it.
- Kicked or disconnected clients still receive data sent before the kick, and can check `LastDisconnectReason`.
- When Steam's send buffer is full, reliable data is queued instead of being dropped or closing the connection. Steam ID connections send at **Minimum Send Rate**.

## Samples

Import them from the Package Manager: select Fishworks.NET, open **Samples**, and press **Import**. Each has its own README with steps to test it.

| Sample | What it shows |
| --- | --- |
| **Shared** | Steam bootstrap, UI, name tags and player movement used by the other samples. Required by all of them. |
| **Quick Start** | Host or join by SteamID and walk a capsule around, with Steam names and ticket authentication. |
| **Lobbies** | Find the host through a Steam lobby, by invite, friend or lobby ID. |
| **Lobby Browser** | Search public lobbies by distance, with an estimated ping for each. |
| **Dedicated Server** | Run a headless game server by fake IP or real IP, list it in Steam's server browser, and join it from there. |
| **Voice Chat** | Push to talk over Steam voice, with a speaking icon above the player's name. |
| **Ban List** | Kick, ban or blacklist players by SteamID, and refuse banned players before they reach FishNet. |
| **Quick Match** | One button that fills a Steam lobby and starts the match in a game scene. |

The sample scenes' materials are made for URP.

## Agent skill

`Skills~/fishworks-net` is a skill for AI coding agents that covers setup, addressing, lobbies, dedicated servers, identity and every setting. Copy the folder into your agent's skills folder.

## Tests

To see the tests in the Test Runner, add the package to `testables` in `Packages/manifest.json`:

```json
"testables": ["com.maxkratt.fishworks.net"]
```

The play mode tests are skipped unless Steam is running and logged in. They run on a single account, so clients connect by IP address over loopback. Joining by SteamID or fake IP has to be tested with two accounts, for example with a Quick Start build on each.

## Licence

MIT, see [LICENSE.md](LICENSE.md). Steamworks.NET is MIT and is not included. Steam's native libraries come with Steamworks.NET and are Valve's, distributed under the Steamworks SDK terms.
