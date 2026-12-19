# Quick Start

Host or join by SteamID and walk a capsule around.

## What it shows

- A NetworkManager with the Fishworks.NET transport (Steam ID addressing), Share Steam IDs on, `SteamTicketAuthenticator`, and FishNet's `PlayerSpawner`.
- Hosting: the server starts and its own client joins in process.
- Joining: a client sets `RemoteSteamId` to the host's SteamID64 and starts.
- A player list with Steam names and avatars, and the host kicking a player.
- `LastDisconnectReason` telling a player why the connection ended: kicked, refused, the host stopped, or no host answered.
- A client-authoritative `NetworkTransform` carrying each player's capsule, with the owner's Steam name above it.

## Requirements

- FishNet 4.5.7 or later, Fishworks.NET, Steamworks.NET, and the Shared sample imported beside this one.
- Steam running and logged in, and `steam_appid.txt` in the project folder (see the Shared sample's README).
- The materials are made for URP. In the built-in pipeline, give the ground and the capsule a material of your own.

## Testing with two accounts

Steam does not connect two copies on one account by SteamID, so this takes two accounts.

1. Open `Scenes/FishworksNetQuickStart.unity`. If FishNet asks, let it set the NetworkManager's Spawnable Prefabs to DefaultPrefabObjects.
2. Build it, copy `steam_appid.txt` beside the executable, and run one copy on each Steam account.
3. On the first, press **Host**, then **Copy my SteamID**.
4. On the second, paste the SteamID into **Host's SteamID** and press **Join**. Both capsules appear, each with its owner's name.
5. Move each with WASD. The host can **Kick** the other player.
