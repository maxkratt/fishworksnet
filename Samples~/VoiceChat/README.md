# Voice Chat

Push to talk over Steam voice. Hold V to talk, and the other players hear you.

## What it shows

- `VoiceChatPlayer` recording with `SteamUser.StartVoiceRecording` while its owner holds V, and reading the compressed voice with `GetVoice` each frame. Steam goes on recording for a moment after V is let go, and that is sent too.
- Each chunk going to the server as an unreliable `ServerRpc`, and from there to every other player as an unreliable `ObserversRpc`. A lost chunk is a short gap, while a resent one would arrive too late to play. Nobody hears themselves, and a dedicated server only relays.
- `DecompressVoice` at Steam's optimal sample rate into a one second ring that a streamed `AudioClip` plays. It gathers 0.1 seconds before it starts, so uneven arrival does not stutter.
- The capsule turning green, and a speaking icon over its name, while its player talks.
- `SteamFriends.SetInGameVoiceSpeaking`, which mutes the player's microphone in Steam's own voice chat while they talk in the game.

Voice is not positional. Raise the Spatial Blend of the `AudioSource` on `Prefabs/VoiceChatPlayer.prefab` to make it so.

The panel is Quick Start's, so this sample needs nothing but Shared.

## Requirements

- FishNet 4.5.7 or later, Fishworks.NET, Steamworks.NET, and the Shared sample imported beside this one.
- Steam running and logged in, and `steam_appid.txt` in the project folder (see the Shared sample's README).
- A microphone, picked in Steam under Settings > Voice. Steam sends nothing while it hears only silence.
- The materials are made for URP. In the built-in pipeline, give the ground and the capsule a material of your own.

## Testing with two accounts

Steam does not connect two copies on one account by SteamID, so this takes two accounts.

1. Open `Scenes/FishworksNetVoiceChat.unity`. If FishNet asks, let it set the NetworkManager's Spawnable Prefabs to DefaultPrefabObjects.
2. Build it, copy `steam_appid.txt` beside the executable, and run one copy on each Steam account.
3. On the first, press **Host**, then **Copy my SteamID**.
4. On the second, paste the SteamID into **Host's SteamID** and press **Join**.
5. Move the capsules apart with WASD, then hold V on either account and talk. The other hears it, and sees the capsule turn green with the speaking icon over its name.
