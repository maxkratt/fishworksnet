# Ban List

Keep players out by SteamID. The host kicks, bans or blacklists a player, and can take a ban or a blacklist entry back.

## What it shows

- `ConnectingClientFilter`, set on the transport before the server can start. It is asked about each client before FishNet is told about it, so a refused player costs no FishNet connection and no ticket check.
- A ban, which lasts until the host stops.
- A blacklist, which stays. It is one SteamID per line in `FishworksNetBanListBlacklist.txt` under `Application.persistentDataPath`, and the panel shows the full path. It can be edited by hand, and is read again each time hosting starts.
- A reason reaching a player who is removed: a `BanNotice` broadcast, then `NetworkConnection.Disconnect(false)`, which sends what is waiting before the link closes.
- `LastDisconnectReason` reading `Refused` for a player the filter kept out.

## Requirements

- FishNet 4.5.7 or later, Fishworks.NET, Steamworks.NET, and the Shared sample imported beside this one.
- Steam running and logged in, and `steam_appid.txt` in the project folder (see the Shared sample's README).

## Testing with two accounts

Steam does not connect two copies on one account by SteamID, so this takes two accounts.

1. Open `Scenes/FishworksNetBanList.unity`. If FishNet asks, let it set the NetworkManager's Spawnable Prefabs to DefaultPrefabObjects.
2. Build it, copy `steam_appid.txt` beside the executable, and run one copy on each Steam account.
3. On the first, press **Host**, then **Copy my SteamID**.
4. On the second, paste the SteamID into **Host's SteamID** and press **Join**.
5. On the host, press **Kick**. The player reads that the host kicked them, and can join again.
6. Press **Ban**. The player reads that they are banned, and is refused when joining again. Press **Unban**, and they can join.
7. Press **Blacklist**, then **Stop hosting** and **Host** again. The player is still refused, until **Remove** takes them off the blacklist.

## Limits

- A player the filter refuses learns only that the host refused them, not whether it was a ban or the blacklist. The notice goes only to a player who is already in.
- The filter sees the SteamID of the account that is playing. Someone banned can come back on another account, including one that borrows the game through Steam Families.
- Steam lobbies have no kick. In a game with lobbies, a ban closes the connection to the host but leaves the player in the lobby.
