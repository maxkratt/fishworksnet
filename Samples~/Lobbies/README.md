# Lobbies

Find the host through a Steam lobby. The host starts its server, creates a lobby, and names itself the lobby's game server. A player who enters the lobby connects to that SteamID. The lobby only finds the host; the session runs over Fishworks.NET.

## What it shows

- Hosting a public, friends-only or private lobby.
- Inviting through the Steam overlay, and accepting an invite or "Join game" in Steam. This works while the game runs (`GameLobbyJoinRequested_t`), and when Steam starts the game with `+connect_lobby <lobby id>`.
- Joining a friend who is in a lobby of this game, or a lobby ID typed or pasted.
- The member list with Steam names and avatars, kept current by Steam's lobby callbacks.
- Lobby data: the host sets a game mode and map, and every member reads them.
- Leaving, and the host leaving. Steam passes the lobby to another member, but the server went with the host, so each member leaves the lobby once its client stops.

## Requirements

- FishNet 4.5.7 or later, Fishworks.NET, Steamworks.NET, and the Shared sample imported beside this one.
- Steam running and logged in, and `steam_appid.txt` in the project folder (see the Shared sample's README).

## Testing with two accounts

Steam does not connect two copies on one account by SteamID, so this takes two accounts.

1. Open `Scenes/FishworksNetLobbies.unity`, build it, copy `steam_appid.txt` beside the executable, and run one copy on each Steam account.
2. On the first, pick a lobby type and press **Host lobby**.
3. Join from the second in any of these ways:
   - **Invite friends** on the host, and accept in Steam. The invite dialog is part of the Steam overlay, so it opens only in a copy the overlay is attached to.
   - **Refresh friends**, then **Join** beside the host, if the accounts are friends.
   - **Copy lobby ID** on the host, and paste it into **Lobby ID**.
   - Start the build with `+connect_lobby <lobby id>` on its command line.
4. Change the game mode or map on the host and press **Apply lobby data**. The member sees it.
5. Press **Leave** on the host. The member's client stops and it leaves the lobby too.

On App ID 480 (Spacewar), a public lobby is visible to every developer testing on it, so prefer friends-only or private while testing.

## What to look at

- `LobbiesPanel.Host` starts the server, and `OnServerConnectionState` asks Steam for the lobby only once it listens, so nobody can dial a server that is not up yet. `OnLobbyCreated` then sets the lobby data and names this player the game server with `SteamMatchmaking.SetLobbyGameServer`.
- `LobbiesPanel.OnLobbyEntered` reads the lobby's game server, and `StartClient` sets `FishworksTransport.RemoteSteamId` to it and connects. A lobby whose game server is no longer its owner lost its host, so the player leaves it at once.
- `LobbiesPanel.TryGetLaunchLobby` reads `+connect_lobby <lobby id>`. Steam passes it when a player accepts an invite while the game is not running. A game needs nothing else to support joining from outside.
- `SteamBootstrap.SteamShutdownStarted` is where the panel leaves its lobby on quit, while Steam can still be called.
