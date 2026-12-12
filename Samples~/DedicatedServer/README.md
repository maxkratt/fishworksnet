# Dedicated Server

A headless Steam game server with ticket authentication, listed in Steam's server browser, that players reach by a fake IP through Steam's relay or by its real IP. A second scene lists those servers and joins one.

## What it shows

- `Scenes/FishworksDedicatedServer.unity`: `SteamBootstrap` and the Fishworks transport with their Game Server options on, the transport on Fake IP with ticket authentication, and `DedicatedServerListing`, which starts the server and lists its name, map, player limit and game tags through `SteamGameServer`. On Fake IP, the address Steam grants goes into the game tags, so a browsing client reads it from the server's entry. The panel shows the server's address with a copy button.
- `Scenes/FishworksServerBrowser.unity`: `ServerBrowserPanel` lists this sample's servers from Steam's internet list or the local network, with name, map, players and ping, and joins one. An address can also be pasted. The transport is on Fake IP with ticket authentication. A client on Fake IP or IP Address dials an address the same way, so it joins both kinds of server.

## Requirements

- FishNet 4.5.7 or later, Fishworks, Steamworks.NET, and the Shared sample imported beside this one.
- `steam_appid.txt` in the project folder, and beside the executable of each build (see the Shared sample's README). The server reads its App ID from it and needs no Steam client. The browser needs Steam running and logged in.

## Testing

`SteamBootstrap` starts either a game server or the user's Steam, so the server and the browser run as two processes. One machine and one Steam account are enough.

1. Build `FishworksDedicatedServer.unity` alone, copy `steam_appid.txt` beside the executable, and run it, with `-batchmode -nographics` for a headless server. Its log shows the game server logging on and the fake address Steam granted.
2. Open `FishworksServerBrowser.unity`, press Play and **Refresh internet**. Steam can take a minute or two to list a new server. Press **Join** beside it.
3. Or run the server in a window, press the copy button beside its address, paste it into **Server address** in the browser, and press **Join address**.
4. Stop the server. The client returns to the browser.

On App ID 480 (Spacewar), every developer's servers share one list, which is why the browser asks only for servers with this sample's tag. Anyone else running this sample on 480 does show up.

## Fake IP or real IP

The server follows its transport's **Addressing**, set on the NetworkManager in the dedicated server scene:

| | Fake IP (the default) | IP Address |
| --- | --- | --- |
| How players reach it | Through Valve's relay, at a fake address Steam grants each process. | Directly over UDP, at the server's public IP and the transport's port. |
| Address | Hidden, so the server cannot be attacked by its IP. | Public. |
| Ports | None need opening, for playing or for the internet list. | The game port and the query port must be open, and forwarded to the machine behind a router. |
| Ping | Through the relay. | Direct. |

For IP Address, keep the transport's **Port** the same as the bootstrap's **Game Server Port** (27015 by default): Steam lists the game port, and browsers dial it. The server warns when they differ. Steam ID addressing does not work here: an anonymous game server gets a new SteamID each run, so `DedicatedServerListing` logs an error and lists nothing.

A machine often cannot reach its own public IP. To try IP Address on one machine, use **Refresh LAN**, which lists the server's local address, or paste `127.0.0.1:27015`.

## Login token

The server logs on anonymously unless it is launched with a login token, which keeps its SteamID the same across runs. Make one for your game's App ID on Steam's [game server account page](https://steamcommunity.com/dev/managegameservers), save it in a text file that only the server can read, and launch with:

```
FishworksDedicatedServer.exe -batchmode -nographics -gameservertokenfile C:\server\token.txt
```

The token is a secret. The bootstrap has no inspector field for it, because a scene is committed and shipped, and it takes a file rather than the token itself, because launch arguments show in the process list. When the file is missing or empty, the server does not start. When Steam refuses the token, the log says so and the server stays unlisted. Two servers cannot share one token.

## Version

Steam lists only servers whose version has four parts, such as `1.0.0.0`, and reports nothing about the others. Unity's own version is often `1.0`, so the bootstrap has a **Game Server Version** of its own.

## What to look at

- `SteamBootstrap.TryInitializeGameServer` is everything a Steam game server needs before it logs on.
- `DedicatedServerListing.OnServerConnectionState` lists the server once it listens, and `OnFakeAddressChanged` adds its fake address to the tags.
- `ServerBrowserPanel.OnServerResponded` reads a server's entry, and `TryGetAddress` picks the address to dial.
- Steam takes the player count it lists from the auth sessions on the server, which ticket authentication opens for each player.
