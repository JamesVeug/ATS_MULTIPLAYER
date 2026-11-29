# Backlog

The goal (the user, 2026-11-28): **one settlement that every player acts on. The world map is shown to every player and controlled by the host** (voting is a possible later update). Each item is one session's work and ends with a check to run in the game with two copies (`CLAUDE.md`, Testing a change). `TEST-RUNS.md` records what was seen.

## Done

- **M-01 Two players in one session, both on the host's world map.** Done 2026-11-30 (TEST-RUNS). A session hosted and joined over the Direct transport; the join handshake; the host's progress and world map loaded on the guest through the session profile; the host's saves sent again as they happen; the guest's game refused saves, achievements, Embark, the cycle's end and every settlement start; leaving (either side) takes the guest back to its own profile, untouched; the placeholder session window; the harness tools.

## The world map

1. **W-01 See each other on the world map.** Every player's pointer, or the field they look at, shown on the others' maps with their name (unreliable packets, a few a second), and the host's embark screen mirrored: a guest sees which field the host has open and its picks (difficulty, caravan, embark bonuses, the town's name) as they change. Read first: `WorldInputService`, `WorldFieldPanel`, `EmbarkScreen`, `BuildingsPickScreen`, `WorldBlackboardService`. Check: the host hovers and opens a field, the guest's screenshot shows the same field marked and the same picks.
2. **W-02 The host's world changes without a reload.** Now every save of the host's (a capital upgrade, a modifier reward, the cycle's end) reloads the guest's game through the menu, a loading screen of several seconds each. Apply the common ones in place: the state swapped in the services and the map's views told (`WorldBlackboardService`'s subjects), keeping the reload for the cycle's end and for anything unknown. Check: the host buys an upgrade in the Smoldering City, the guest's currencies and upgrade list change with no loading screen, and the fingerprints match.
3. **W-03 The rest of what only the host does.** A guest's Embark, cycle end and every way into a settlement are refused. Still open on a guest: the Smoldering City's upgrades, modifier rewards, the daily and training expeditions' and custom game's screens, tutorials. They change only the guest's copy until the host's next change, but each should be refused with its reason where the player presses. Read first: `CapitalUpgradePopup`, `WorldTutorialsHUD`, `DailyChallengePopup`, `CustomGamePopup`, the modifier pick popup. Check: each pressed on the guest through the harness, refused, fingerprints still match.
4. **W-04 The host is somewhere else.** A guest who joins while the host is in the main menu or in a settlement gets the world map with a line saying so; the host moving between menu, world map and settlement is not told to the guests yet. Send the host's phase as it changes, and decide what a guest sees while the host is in the menu (the user's call: wait on the world map, or follow to a waiting screen).

## One settlement

5. **G-01 How far do two copies drift?** Before choosing how a settlement is shared: the same save loaded on two copies and run with no input, compared part by part over a year (the harness's backlog item, a fingerprint of `GameState`: buildings, actors, goods, effects). The game uses Unity's `Time` and its own `RNG`; the answer decides between replaying every player's commands on every game with corrections from the host, and the host simulating alone with the guests shown its state.
6. **G-02 Everyone loads the host's settlement.** When the host embarks (or continues a settlement), every guest's game loads the same settlement: the host's `Save.save` beside the two files a guest already gets, `GameSaveService.RequestLoading` and `MainController.LoadGame` on the session profile. A join into a settlement in progress is the same path. Check: both copies in the same settlement, the same buildings, villagers and goods at the load.
7. **G-03 One clock.** Pause and speed are shared: the host's, or anyone's with the host deciding (`TimeScaleService`, the autopause settings are each player's own and must not stop the others). Check: a speed change on either copy shows on both.
8. **G-04 Commands.** Each thing a player does becomes a Host-sequenced packet every game applies through the game's own code. The harness's act tools are the list (ATS_MCP `BACKLOG.md`, M2): place and remove buildings, roads and fields, workers, recipes and limits, tree marking, glade events, orders, trade, the hearth, favours and consumption. One kind per session, each with its check.
9. **G-05 Choices.** Cornerstones, blueprints, newcomers, order options: one choice for the settlement. The host picks first; a vote is the later update the user named.
10. **G-06 The end.** The result screen for everyone, the host's progress saved, everyone back on the host's world map.

## Network

- **N-01 Steam.** The game ships Steamworks.NET (`com.rlabrecque.steamworks.net.dll`), not the Facepunch wrapper the other mod's `SteamService` uses: a `HostRelayService` over Steamworks.NET (a lobby to find the room, Steam's relay for the connections) is new code. Until then a session needs the host's address, and over the internet a forwarded port.
- **N-02 Drops and reconnects.** The framework's recovery (60 s, a guest rejoins and takes the snapshot again) is compiled in and never run in this game. Check with the Direct layer's simulated drop.
- **N-03 Who may join.** The join checks the mod's and the game's versions only. DLCs the host has and the guest lacks, and other mods, are not checked: a guest without a DLC loads a host's world that names its content. A room password, as the other mod has.

## Shared code

- **S-01 A repository for the shared network code** (the user's decision, 2026-11-28): `RealtimeService`, `HostRelayLayer`, `DirectServiceLayer` and the framework's game-free files (now compiled into this plugin by link from `TOTS_Multiplayer\Example\`) move to a repository both mods use as a git submodule; this mod then moves to its own repository. With it: a place for each game's own packet codes and service types (now values of the other mod's enums, `AtsPackets.cs`), the Direct transport's connection key per game (now the other mod's name for both), and each game's own `UniTask.dll` to compile against (now the other game's: a call whose signature differs is missing at run time).

## The player's side

- **U-01 A session screen made of the game's own parts**: a button in the main menu and on the world map, the game's panels, fonts and buttons, texts in the game's languages. Replaces the placeholder window (`SessionWindow.cs`).
- **U-02 Chat**: the framework has the messages (`MessagingPacketService`, not compiled in yet).
- **U-03 A README for players, a manifest and an icon** for the mod manager, once there is something to play.
