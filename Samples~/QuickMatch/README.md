# Quick Match

One Find Match button. It searches for an open lobby, farther out each time, and creates one when it finds none. When the lobby is full, every member loads the game scene and the match starts there.

## What it shows

- Lobby searches filtered by sample, game version, open state and a free place, at Close, Default, Far and then Worldwide.
- Invisible lobbies, which searches find but friends do not see.
- Matchmaking without a server. The menu scene has no NetworkManager, and the host starts its server only once the lobby is full.
- Two players who search at the same moment, and so both create a lobby. A player alone in a lobby searches again every few seconds and moves to an open lobby with a lower lobby ID, which only one of the two can do.
- A lobby carried through a scene load by `QuickMatchSession`, then `SetLobbyGameServer` once the server listens, so nobody connects too early.
- `ConnectingClientFilter` letting in only members of the lobby.
- A lobby that closes itself: each member leaves it once it is in the match, and the host leaves last.
- A NetworkManager with **Dont Destroy On Load** off, so it goes with the game scene and each match starts with a fresh one.

## Requirements

- FishNet 4.5.7 or later, Fishworks.NET, Steamworks.NET, and the Shared sample imported beside this one.
- Steam running and logged in, and `steam_appid.txt` in the project folder (see the Shared sample's README).
- Both scenes in the build, since they load each other by name. Select **QuickMatch** in `Scenes/FishworksNetQuickMatch.unity` and press **Add both scenes to the build** in its inspector.

## Testing with two accounts

Steam does not connect two copies on one account by SteamID, so this takes two accounts.

1. Open `Scenes/FishworksNetQuickMatchGame.unity`. If FishNet asks, let it set the NetworkManager's Spawnable Prefabs to DefaultPrefabObjects.
2. Open `Scenes/FishworksNetQuickMatch.unity` and add both scenes to the build as above, with this one first.
3. Build it, copy `steam_appid.txt` beside the executable, and run one copy on each Steam account.
4. Press **Find Match** on one, then on the other. Both load the game scene, and each lists both players.
5. Press **Leave match** on the host. The other player returns to the menu, which says that the host left.
6. Press **Find Match** on both at once. Each waits alone for a few seconds, then one moves to the other's lobby.

**Player Count** on QuickMatch sets how many players start a match. Every player needs the same value.

## Limits

- Only a player alone in a lobby moves to another. With a Player Count above 2, two lobbies that each hold some players wait for new ones rather than merge.
- A match starts with whoever arrives. If a member leaves while the game scene loads, the others play without them.
- Nobody can join a match that has started, and a player who drops out cannot come back to it.
- Lobbies are matched by distance and nothing else. For skill or game mode, add lobby data and another filter in `QuickMatchPanel.RequestLobbies`.
