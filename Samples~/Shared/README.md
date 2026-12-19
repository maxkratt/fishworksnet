# Shared

Pieces every other Fishworks.NET sample uses. Import it beside any of them.

- `SteamBootstrap` initializes the user's Steam with `SteamAPI.Init` before any other sample component wakes. It starts relay network access, pumps callbacks on the main thread, and on quit stops FishNet before shutting Steam down. Steam outlives a scene load, so the next scene's bootstrap adopts it. `SteamShutdownStarted` is raised as the application exits, the last moment to leave a lobby or make any other Steam call. Fishworks.NET never initializes Steam itself. `IsSteamAvailable` tells a script that may outlive Steam whether it can still be called.
  With **Game Server** on it runs a Steam game server instead, for a dedicated server: it logs on anonymously, or with the login token in the file named by the `-gameservertokenfile` launch argument, and raises `GameServerLoggedOn` with the server's SteamID in `OwnSteamId`. Turn on the transport's own Game Server option with it.
- `SteamProfiles` reads players' Steam names and small avatars, and raises `ProfileChanged` when Steam sends one it did not have yet.
- `PlayerMover` walks a player's object with WASD or the arrow keys on the peer that owns it. It reads the Input System when that package is installed, otherwise the legacy Input Manager.
- `PlayerNameTag` shows the owner's Steam name above a player's object. The SteamID comes from the transport's `SharedSteamIds`, so the transport needs Share Steam IDs on. The server fills that from the link Steam authenticated, so a client cannot claim another player's name. Give it a speaking icon and set `IsSpeaking` to show the icon over the name, as Voice Chat does.
- `UI/` holds the scripts the panels bind to:
  - `SampleCanvas` sits on each panel's canvas and gives the scene's EventSystem the Input System's UI module when that package is installed, otherwise the legacy Standalone module. The scenes ship their EventSystem without one, since the legacy module throws in a project set to the Input System only.
  - `SampleTabs` turns a row of toggles in a toggle group into tabs, and recolours the picked tab's label.
  - `SampleList` is the framed list with a header line. It copies a hidden template row for each entry and grows up to a set number of rows, then scrolls.
  - `SampleListRow` fills one row: an avatar, its labels, a badge such as YOU or HOST, and buttons such as Kick or Join.
- `Sprites/` holds the nine-sliced sprites the panels are drawn with. Each button has its own hover and pressed sprite, swapped by the Selectable's Sprite Swap transition.
- `Materials/` holds the ground and player materials, made for URP.

Each panel is a Screen Space Overlay canvas in its sample's scene, laid out with layout groups, so it can be edited in the Scene view. Text is Unity's legacy `Text` with the built-in font, so the samples need no TextMeshPro setup. They do need the uGUI package (`com.unity.ugui`).

## App ID

Steam reads the App ID from `steam_appid.txt` in the project folder, which Steamworks.NET writes with 480 (Spacewar, Steam's test app). A build started outside Steam needs the same file beside the executable. Leave it out of a shipped build and set the bootstrap's App ID instead: a copy started outside Steam is then relaunched through Steam.
