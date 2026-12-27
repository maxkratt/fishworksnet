# Changelog

## Fishworks.NET 0.19.2
- Reworded the README, three sample descriptions in the Package Manager, the **Maximum Clients** tooltip and some API docs. Nothing behaves differently.
- The help button on each sample component opens its sample's README, and on `SteamBootstrap` the main README's Steam section.
- The README no longer has the comparison with other Steam transports or the guide for moving from FishySteamworks. The agent skill still covers the move.

## Fishworks.NET 0.19.1
- The repository is at `https://github.com/maxkratt/fishworksnet`, and the inspector help buttons and package links point there. The 0.19.0 address, with a period in it, redirects to it.

## Fishworks.NET 0.19.0
- The package is named Fishworks.NET. It was Fishworks up to 0.18.1, and the older entries below use the new name too.
- The package ID is `com.maxkratt.fishworks.net` and the repository is `https://github.com/maxkratt/fishworks.net`. Remove `com.maxkratt.fishworks` and add the new git URL.
- The namespaces and assemblies start with `Fishworks.NET`, so `using Fishworks;` becomes `using Fishworks.NET;`. Type names such as `FishworksTransport` are the same, and scenes and prefabs keep their components.
- The component is under **FishNet > Transport > Fishworks.NET**.
- The samples' scenes start with `FishworksNet`, and their lobbies and servers carry new Steam tags, so they do not find ones from 0.18.1 or earlier.

## Fishworks.NET 0.18.1
- The transport inspector shows its send rate and send buffer warnings while **Advanced** is collapsed too.
- The Shared sample's `SteamBootstrap` inspector drops "Game Server" from the labels under its toggle, where the longest did not fit.

## Fishworks.NET 0.18.0
- Fake IP links always go over Valve's relay. Steam was free to connect them directly, and then sent each side the other's real IP addresses, so a Fake IP server's address was not hidden as the README says. Ping on those links now includes the relay.

## Fishworks.NET 0.17.2
- Fishworks.NET compiles with FishNet 4.5.7 to 4.6.4. It called `ServerManager.IsAnyServerStarted`, which FishNet has only had since 4.6.5.

## Fishworks.NET 0.17.1
- The `FishworksTransport` inspector recognizes a copy of Steamworks.NET under `Assets`, which Fishworks.NET cannot see, and says to delete it first. It used to call Steamworks.NET missing and offer to add the package beside that copy, which leaves two assemblies of the same name.
- Without Git, the inspector says to copy Steamworks.NET's `com.rlabrecque.steamworks.net` folder into `Packages`. It used to suggest the `.unitypackage`, which Fishworks.NET does not see.

## Fishworks.NET 0.17.0
- Fishworks.NET works with Steamworks.NET 2025.165.0 as well as 2025.164.1, and the **Add Steamworks.NET** button installs 2025.165.0.
- With 2025.165.0, once Steam refuses a message it drops the rest of that tick's messages to the same client without trying them. `RefusedUnreliableSendCount` counts those too.

## Fishworks.NET 0.16.1
- The README covers setup, addressing, running a server, identity and every setting, compares Fishworks.NET with the other Steam transports for FishNet, and has a guide for moving from FishySteamworks.
- The README names Steamworks.NET 2025.164.1 as the version to install. It used to say "or later", but 2025.165.0 changed a call Fishworks.NET uses, and Fishworks.NET does not compile with it.
- A skill for AI coding agents in `Skills~/fishworks-net`.
- The help buttons of `FishworksTransport` and `SteamTicketAuthenticator` in the inspector open their sections of the README.

## Fishworks.NET 0.16.0
- A Quick Match sample: one Find Match button that searches open Steam lobbies farther and farther out, or creates one and waits. Two players who search at the same moment end up in one lobby. Once it is full every member loads the game scene, where the host starts its server and only members of the lobby get in.

## Fishworks.NET 0.15.0
- A Ban List sample: the host kicks, bans or blacklists a player by SteamID. A ban lasts until the host stops, and the blacklist is a text file that can be edited by hand. Either is refused through `ConnectingClientFilter` before FishNet hears of the client, and a player who is removed is told why.
- The Shared sample's `SampleListRow` takes more than one button, set by index.

## Fishworks.NET 0.14.0
- A Voice Chat sample: hold V to talk over Steam voice. The server relays each chunk unreliably to the other players, whoever talks lights up with a speaking icon over their name, and their microphone is muted in Steam's own voice chat meanwhile.
- The Shared sample's `PlayerNameTag` takes a speaking icon, shown over the name while `IsSpeaking` is set.
- `SteamBootstrap.IsSteamAvailable` is public, for a script that must not call Steam after it has shut down.

## Fishworks.NET 0.13.0
- A Dedicated Server sample: a Steam game server with ticket authentication, reached by a fake IP or its real IP and listed in Steam's server browser with its name, map, player count and limit. A second scene lists those servers from the internet or the local network with their ping, and joins one from its row or by a pasted address.
- The Shared sample's `SteamBootstrap` gains a Game Server option, which runs a Steam game server in place of the user's Steam. It logs on anonymously, or with the login token in the file the `-gameservertokenfile` launch argument names, and raises `GameServerLoggedOn` once it has a SteamID.
- The Shared sample's `SampleListRow` takes a button without a label, for one that shows an icon.

## Fishworks.NET 0.12.0
- A Lobby Browser sample: host a named public Steam lobby, or search for lobbies by distance and join one. Each is listed with its member count and a ping estimated from the Steam ping location its host publishes, the lowest first.

## Fishworks.NET 0.11.0
- A Lobbies sample: host a public, friends-only or private Steam lobby, and join it by an invite or "Join game" in Steam, by a friend's lobby, by its ID, or by launching with `+connect_lobby`. The lobby shows its members with Steam names and avatars and the game mode and map the host sets, and its members leave it when the host does.
- The Shared sample gains `SampleTabs`, a row of toggles drawn as tabs, and `SteamBootstrap.SteamShutdownStarted`, raised as the application exits while Steam can still be called.

## Fishworks.NET 0.10.0
- A Quick Start sample: host or join by SteamID and walk a capsule around, with a player list of Steam names and avatars, ticket authentication, a Kick button for the host and the reason a connection ended.
- A Shared sample that Quick Start needs: a bootstrap that starts, pumps and shuts down the user's Steam, Steam names and avatars, a player mover, name tags, and the uGUI list and sprites the panel is built from.

## Fishworks.NET 0.9.1
- Turning `SimulatedConditionsEnabled` off, or shutting the transport down, returns Steam's simulated condition values to Steam's own defaults. It used to write zeros, which left Steam's jitter ceiling, jitter share and reorder delay off their defaults for the rest of the process.

## Fishworks.NET 0.9.0
- An inspector for `FishworksTransport`. It shows only the settings the chosen addressing uses, groups the rest under Session, Identity, Advanced and Simulated Conditions, gives timeouts and send settings their units, and warns when the minimum send rate is above the maximum or the send buffer is smaller than one reliable message. In play mode it shows the server and client state and a Fake IP server's address with a copy button.
- When Steamworks.NET is missing or compiled out, the inspector says which of the package, Git, the `DISABLESTEAMWORKS` define or the build target is the cause, and offers to add the Steamworks.NET package.
- The Identity group adds or removes a `SteamTicketAuthenticator` on the same object.
- An inspector for `SteamTicketAuthenticator`.

## Fishworks.NET 0.8.0
- `ApplyCommandLineArguments` reads `-port`, `-steamid` and `-address` from the launch arguments into the port, `RemoteSteamId` and `RemoteAddress`. The transport never calls it itself: call it before starting the server or client. It takes `-port 27016` and `-port=27016`, one dash or two, in any letter case, and a value that does not parse is logged and leaves the setting as it was.

## Fishworks.NET 0.7.0
- `SimulatedConditionsEnabled` turns on Steam's own simulated network conditions for outgoing packets: `SimulatedLatencyMilliseconds`, `SimulatedJitterMilliseconds`, `SimulatedPacketLossChance`, `SimulatedOutOfOrderChance` and `SimulatedDuplicateChance`. They can change while links are open. Steam holds these values for the whole process, so they reach every Steam link in it, not one client, and the host's own client never crosses Steam and is unaffected. They add to FishNet's `LatencySimulator` when both are on. Off by default, and while it has never been on the transport leaves Steam's values alone.

## Fishworks.NET 0.6.0
- `RefusedReliableSendCount` and `RefusedUnreliableSendCount` count the sends Steam refused: a refused reliable send closes its link with `SendRefused`, a refused unreliable send is dropped.
- `LargestReliablePacketBytes` and `LargestUnreliablePacketBytes` hold the largest packet FishNet has handed the transport on each channel.
- `SteamLinkStatus.QueuedReliableBytes` reports the reliable bytes the transport is holding back until Steam's send buffer has room, which `PendingReliableBytes` does not include.

## Fishworks.NET 0.5.4
- `GetPacketLoss` asks Steam for a link's quality only, where it also fetched the link's connection info, and keeps its answer for half a second, so reading it every frame costs one Steam call per link twice a second.

## Fishworks.NET 0.5.3
- A client refused before it connected still reads why when the server stops straight after: `Refused` or `ServerFull`, or `ServerStopped` for a client that tries to join a server that has just stopped. Steam tells such a client nothing until it asks to connect again, half a second later, and ignores it once the listen socket has closed, so the client used to time out instead. A stopped server now keeps its listen socket open until 5 seconds after its last refusal, and for 5 seconds after the stop once a client tries to join, where it kept it for one second.

## Fishworks.NET 0.5.2
- A send rate or send buffer setting above `int.MaxValue` is held at `int.MaxValue`. It used to turn negative, which switched off the wait for send room.
- Unreliable sends take Steam's per-message framing out of the send room estimate, as reliable sends do.

## Fishworks.NET 0.5.1
- Steady traffic allocates no managed memory in the transport: a link's send buffer is read from Steam only when a reliable packet no longer fits what was left at the last reading. This holds on both Mono and IL2CPP.

## Fishworks.NET 0.5.0
- `SendRateMinimumBytesPerSecond`, `SendRateMaximumBytesPerSecond` and `SendBufferSizeBytes` set Steam's send rate floor and ceiling and its send buffer on each link, by default 256 KiB a second, 4 MiB a second and 2 MiB. A Steam ID link sends at the floor rather than climbing towards the ceiling, so raise it where Steam ID links carry scene loads or other large reliable data.

## Fishworks.NET 0.4.0
- `Addressing` chooses how a server is reached: by Steam ID (the default), by IP Address, or by a Steam Fake IP that hides the server's real address behind Valve's relay. `RemoteAddress` and `BindAddress` carry the address, IPv4 and IPv6, and `SetClientAddress` follows the chosen addressing.
- `FakeAddress` holds the fake address Steam granted a Fake IP server, and `FakeAddressChanged` is raised when it is granted and when the server stops.
- `RelayOnlyEnabled`, on by default, carries Steam ID links over Valve's relay only, so no player learns another's IP address. Turn it off to let Steam connect players directly for a lower ping.
- `SteamLinkStatus.IsRelayed` reports whether Steam carries a link over Valve's relay.
- `TryGetSteamId` and `TryGetConnectionId` look up a connected client's SteamID64 from its connection id and back on the server. The host's own client is found by this peer's SteamID.
- `SharedSteamIds`, switched on with `ShareSteamIdsEnabled`, tells every client the SteamID of every other client once FishNet authenticates it. `SteamIdChanged` is raised when one becomes known or leaves.
- `SteamTicketAuthenticator`, a FishNet authenticator that admits a client only once Steam confirms its auth session ticket belongs to the SteamID its link was authenticated as. The host's own client is approved at once, `AuthenticationTimeoutSeconds` bounds the wait, a refused client reads `Refused` as its disconnect reason, and Steam withdrawing its approval later, such as for a VAC ban, kicks the client. Steam allows one auth session per SteamID, so a second link from the same account replaces the first.

## Fishworks.NET 0.3.0
- Host client: a client started while this peer's server runs, with no SteamID set or its own, joins that server in process with no Steam link. `IsLocalTransport` is true only for it, and stopping the server stops it.
- Close reasons: every close carries a reason that both ends read, FishNet's kick reason included, and each side logs every close once. The client reads why it last stopped from `LastDisconnectReason`, `LastKickReason` and `LastDisconnectText`.
- A server stop reads as `ServerStopped` on its clients: a client that FishNet stops on the server's disconnect message waits up to 500 ms for the server's close, and a stopped server keeps its listen socket open for a second so that close goes out. A server restarted within that second closes the old socket at once, so the clients it just closed may read `TimedOut` or `ConnectionProblem` instead.
- `ConnectingClientFilter` refuses a client by its SteamID before FishNet hears of it. A full server refuses first, and clients still connecting count toward the maximum.
- `SetTimeout` reaches links already open, not only new ones.
- A client waiting for Steam's network config gives up after `ConnectingTimeoutSeconds`.
- A client that stops hands Steam what FishNet already sent and closes with linger, so a reliable message sent before the stop still arrives.

## Fishworks.NET 0.2.0
- `FishworksTransport`, a FishNet transport over Steam Networking Sockets through Steamworks.NET. A server listens on its SteamID through Valve's relay, and clients connect to that SteamID.
- The server receives from every client with one poll group call per tick, and each side sends everything staged in a tick with one `SendMessages` call.
- Messages carry no channel header: the FishNet channel is read from Steam's reliable flag.
- Reliable and unreliable messages travel on separate Steam lanes, weighted 3 to 1 toward unreliable.
- Reliable messages that would overfill Steam's send buffer wait in the transport until it has room.
- `GameServerEnabled` runs the server on Steam's game server interface instead of the logged-in user's. The client always uses the user's.
- `TryGetLinkStatus` (server, per client) and `TryGetServerLinkStatus` (client) report ping, connection quality, send and receive rates and pending bytes for a link.

## Fishworks.NET 0.1.0
- Package manifest, README, MIT license and the runtime assembly, compiled only when Steamworks.NET is installed.
