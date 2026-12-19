# Lobby Browser

A public lobby list with a distance filter and an estimated ping for each lobby. Hosts open public lobbies. Players search, pick one by its ping, and join.

## What it shows

- Hosting a public lobby that publishes a name, a tag marking it as this sample's, and the host's Steam ping location as lobby data. The host starts its server before it creates the lobby, as in the Lobbies sample.
- Searching with `SteamMatchmaking.RequestLobbyList`, filtered to this sample's tag and to a distance (Close, Default, Far or Worldwide), and sorted by ping.
- Estimating each lobby's ping without contacting its host. The host publishes its ping location as a string, and `SteamNetworkingUtils.EstimatePingTimeFromLocalHost` compares it with the searcher's own.
- Joining a listed lobby, connecting to the game server its host named, and leaving the lobby once the client stops.

## Requirements

- FishNet 4.5.7 or later, Fishworks.NET, Steamworks.NET, and the Shared sample imported beside this one.
- Steam running and logged in, and `steam_appid.txt` in the project folder (see the Shared sample's README).

## Testing with two accounts

Steam does not connect two copies on one account by SteamID, so this takes two accounts.

1. Open `Scenes/FishworksNetLobbyBrowser.unity`, build it, copy `steam_appid.txt` beside the executable, and run one copy on each Steam account.
2. On the first, enter a lobby name and press **Host public lobby**.
3. On the second, pick a distance and press **Search**. The lobby is listed with its member count and estimated ping. Press **Join**.
4. Press **Leave** on the host. The player's client stops and it leaves the lobby too.

Steam measures a player's ping location in the first seconds after it starts. Until both sides have one, the ping shows as `? ms`. A searcher's list fills in as its own arrives, and a host's reaches players with their next search. The estimate runs through Steam's relays, so it is not zero even for a lobby on the same machine.

On App ID 480 (Spacewar), every developer's public lobbies share one list, which is why a search asks only for lobbies with this sample's tag. Anyone else running this sample on 480 does show up. Give your game its own App ID and it needs no tag.

## What to look at

- `LobbyBrowserPanel.Search` adds the tag, distance and result count filters. Steam forgets them after each request, so every search adds them again.
- `LobbyBrowserPanel.OnLobbyMatchList` reads the lobbies found. Steam sends their data with the answer, so `GetLobbyData` works on a lobby the player has not entered.
- `LobbyBrowserPanel.PublishPingLocation` is the host's side of the ping, and `EstimatePingMilliseconds` the searcher's. `OnRelayNetworkStatusChanged` runs both again once Steam has measured this player's location.
- `LobbyBrowserPanel.RefreshLobbyList` sorts the lobbies and fills the panel's list, a Shared `SampleList`.
