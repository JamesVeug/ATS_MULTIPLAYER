# Backlog

**The milestone** (the user, 2026-11-30): a player presses Multiplayer on the main menu, joins a room, appears on the world map beside the host, plays at least one settlement with them, and is back on the world map. The host's game is the authority and every other game syncs from it.

The items are in the order to do them. Each is about one session's work and ends with a check to run in the game with two copies (`CLAUDE.md`, Testing a change). `TEST-RUNS.md` records what was seen. Tick an item when its check has been seen.

## Decisions (the user, 2026-11-30, unless dated otherwise)

| | |
|---|---|
| Authority | The host's game decides everything; a guest's game syncs from the host. |
| Entry | A Multiplayer card on the main menu, the fourth beside Play, Options and Quit. Host and Join start there. |
| The host's world | The game profile the host has selected. A guest's own profile is never written, and a guest earns nothing on it. |
| Connecting | Both ways before the milestone is done: the host's address (Direct), and Steam. On Steam a guest joins through Steam friends (invite, Join Game) or a room name with an optional password. No second Steam account exists yet: the Steam items come last, and their join check waits for one. |
| The world map | Shown to every player, controlled by the host (2026-11-28). Guests see the host's embark screen live, read-only. |
| Staying in sync | Never a loading screen to put a guest right: every part of the settlement is corrected live. (My reading: the scene changes every player has anyway still load: joining, entering a settlement, leaving it.) |
| Late join | A player can join or rejoin while a settlement runs. |
| Pause and speed | The host only. A host setting lets guests control them too. |
| Automatic pauses | The host's autopause options (new season, newcomers, trader, glade opened) pause for everyone. The host's menus, the trader's panel and losing focus do not. Nothing of a guest's pauses anyone. |
| Votes | Cornerstones, blueprints, newcomers and order picks are voted: majority, the host's vote breaks a tie, closed when everyone has voted or when the host closes it early. |
| Not voted | Glade event decisions and trader deals are ordinary actions: any player does them and the host applies the first. |
| Seeing each other | The player list, and each player's pointer with their name on the world map and in the settlement. Action notices and chat are not in the milestone. |
| DLC | The host's DLC covers its guests for the session, if the game can show DLC content to a player who does not own it; if it cannot, the join is refused for a missing DLC. |

## Assumptions (mine: say so to change one)

- A guest's action is sent to the host and shows when the host has done it (a delay of one round trip); a guest's game never changes the settlement by itself.
- The host leaving ends the session: every guest goes back to their own profile. No host migration.
- Built for up to four players, checked with two.
- Each player keeps their own camera, selection and game options. Options that feed the simulation (default camp mode, automatic payments, order tracking...) are the host's.
- The late-game special buildings (building upgrades, ports, altars, seals, the black market, shrines, the perk crafter, the DLC's poro) are the host's to operate in the milestone: a guest sees them and what they do, and is told they are not shared yet. Sharing them comes after.
- The cycle's end on the world map reloads the map for the guests, as the host's own game does.

## What the game's code says (read 2026-11-30, game 1.11.5R)

These facts decide the design; the items below refer to them.

- **A settlement is one `GameState`** (`StateService.State`): `world`, `buildings`, `actors`, `goods`, `effects`, `hookedEffects`, `dynamicEffects`, `buildingsEffects`, `orders`, `gameObjectives` (reputation, impatience, won, lost), `trade`, `gameplay` (year, season), `engine` (time, timeScale, `lastId`), `conditions` (with the seed), `cornerstones`, `reputationRewards`, `newcomers`, `hostility`, `blightActivation`, `seasonalEffects`, `trends`, `stats`, `events`, `altar`, `content`, `sealGame`, `adoption`, `prefs`, `camera`. The services and objects hold references to these very objects and change them live: a save needs no preparation and can be taken at any moment on the main thread (`StateService.ForceSaveState`, the JSON `JsonIO` writes).
- **Two games cannot simulate alike.** The simulation steps once a frame with `Time.deltaTime` (`RXService.EveryUpdate`, `GameMB.SetUpUpdate`; villagers every 0.5 s of real time), and about a hundred files draw from one global `UnityEngine.Random` (`RNG`). Map generation is not repeatable either (`ListShuffler`'s own time-seeded generator, the global generator across frames). So a guest never simulates and never generates: it is given the host's state.
- **Ids come from one counter**, `engine.lastId` (`StateService.GetUniqueId`), for buildings, villagers, deposits and more. It advances on things a player only tries: a click on the build menu (`BuildingRequest.CreateBuilding`), a move attempt (`BuildingMover.PrepareCopy`). Only the host may advance it. Trees are keyed by map field, orders by their index (`OrderState.id` comes from the profile and differs per player), glade decisions and payments by index, goods and models by name.
- **The season is advanced by a HUD view** (`CalendarDisplay.SelfUpdate`), not by a service.
- **A new settlement**: `EmbarkScreen.Embark` writes the conditions into the profile (`MetaState.gameConditions`), then `GameSaveService.RequestNewGame` and `MainController.LoadGame`; `GameLoader.StartNewGame` generates the map, `LoadGame` rebuilds one from a state. The first save is written five frames after the settlement starts (`SavingBlend`), then every 300 s.
- **The end**: `ReputationService` detects the win and the loss and raises `OnGameResult`; `MetaStateGameUpdater` and `CycleStateGameUpdater` write the profile and the world; `GameResultPopup` adds experience and rewards as it shows, and its two buttons save and go back to the world map or carry on.
- **The menu**: each card is a script (`LoadGameButton`, `OptionsButton`, `QuitAppButton` in `Eremite.View.Menu`) that adds its handler to a plain `Button` in `Start`, with a `LocalizationText` for the label. Popups derive from `Eremite.View.Popups.Popup`; `ProfileSlot` (`Eremite.Voting`) has the game's text field. The API mod has texts (`LocalizationManager`), a generic popup, hotkeys, a Mods tab built from every plugin's config entries, and `EventBus.OnStartGame`.

## Done

- [x] **M-01 Two players in one session, both on the host's world map.** Done 2026-11-30 (TEST-RUNS).
- [x] **The mod in its own repository**, on the shared network code as a submodule (`UnityRealtimeNetworkService`, cut from the Tales of the Shire mod's repository with its history). Done 2026-11-30: built from here, deployed and run with two copies (TEST-RUNS).

## 1. The door: the menu and who may join

- [ ] **U-01 The Multiplayer card and its screen.** A fourth card on the main menu, a copy of one of the game's (its own script removed before its `Start`, its label a text of ours), opening a screen in the game's look with Host and Join: the player's name, and for Join the host's address. Texts through the API's `LocalizationManager`, which makes the API a hard dependency. Check: the card beside the other three in a screenshot, pressed through the harness and by hand; the screen's Back closes it. *Built 2026-11-30 (second in the row, after Play; `MenuDoor.cs`, `MultiplayerPopup.cs`): seen in screenshots, pressed and closed through the harness (its Back, its close button). Still to see: a press by hand with the real mouse, typing in its fields, and a real Esc (TEST-RUNS).*
- [x] **U-02 Host and Join from the screen.** Host opens the session and goes to the host's world map (or carries on the host's settlement in progress, once L-03 exists). Join shows the join's steps and, when it fails, why, in the screen, with another try. Check: both copies reach the same world map from their main menus with no tool but the buttons. *Done 2026-11-30 (TEST-RUNS). Not seen yet: the screen opening again by itself after a join that fails once the profile has changed.*
- [x] **W-06 Who may join.** The join's check grows from the two versions to the list of other mods (a difference refuses, as in the other mod) and the DLCs. First find out whether a player without a DLC can be shown its content (`DLCsService.HasDLC`, the DLC assets): if so a guest's game answers with the host's DLCs while in the session; if not, a missing DLC refuses the join by name. Check: a join refused for a different mod list, with the reason on the guest's screen; the DLC answer written into this file. *Done 2026-11-30 (TEST-RUNS). **The DLC answer: yes, a game can show a DLC its player does not own.** Every DLC's content ships in every copy of the game (the install has no depot for either DLC: its Steam depots are the game and the Supporter Pack's art; the content is in the game's own asset files), and ownership is one flag set as the game starts from the store's answer (`BasePlatformService.VerifyDLCs`, Steam's `BIsDlcInstalled`), read only through `DLCsService.HasDLC`. So a guest's game answers that check with the host's DLCs from the host's snapshot until it is back on its own profile (`DlcCover`); without it, a guest lacking one of the host's DLCs would meet the game's DLC downgrade popup as the session profile loads, which waits for the player and marks the saves as old. A DLC only the guest owns is hidden for the session too. Nothing is refused for a DLC.**
- [x] **W-04 Where the host is.** The host's phase (menu, world map, settlement, loading) told to the guests as it changes. A guest follows the host between the world map and a settlement; while the host is in the main menu the guests wait on the world map with a line saying so. Check: the host goes to the menu and back, the guest's line follows. *Done 2026-11-30 (TEST-RUNS): the host's phase told as it changes (`SettlementSyncService`, `HostPhase`), the guest's strip and window say where the host is; the guest followed the host into a settlement and back out, and waited on the world map while the host was in the main menu.*

## 2. Into the settlement

- [x] **L-01 Everyone loads the host's settlement.** When the host embarks, its game generates the settlement as always; once it has started the host sends its state (`Save.save` as the game would write it, with the profile's two files) and each guest loads it by the game's own path for a saved settlement (`GameSaveService.RequestLoading`, `MainController.LoadGame`, on the session profile). The host's clock waits until every guest is in, or the host starts anyway. Check: both copies in the same new settlement: the same glades, hearth, villagers and goods. *Done 2026-11-30 (TEST-RUNS): the host's world message carries `Save.save` while it is in a settlement (`WorldSyncService`, layout 2) and a guest loads it through the main menu with the game's Continue path; the clock hold is the game's own time lock on both games (`SettlementSyncService`), with "Start without waiting" in the host's window. Seen with a new settlement (embarked) and with the host's saved one continued. Not seen: a new settlement with the hold (the first run's hold packets were not sent, fixed and seen on the continued one), more than one guest.*
- [x] **R-01 Fingerprints.** A tool on every game that hashes each part of `GameState` (a count and a hash per top-level field, buildings and actors also by id), and one that compares host and guest. Every check from here on is "the fingerprints match". Check: equal right after L-01's load; a building placed on the host alone shows as the one part that differs. *Done 2026-11-30 (TEST-RUNS): `settlement` (the mod's tool) and `mp_compare` (scripts/dev.sh, `compare_settlements.py`). Numbers are rounded to 3 decimals before hashing (Unity's rotations differ in their last float digits between two games) and `engine.unscaledTime` is each game's own. Equal right after the load; a shelter placed on the host alone showed as `buildings` (`houses:209` only on the host) and `engine` (the id counter, 207 to 209).*
- [x] **R-02 A guest's game decides nothing.** The spike the rest stands on. With the guest in the host's settlement, find the fewest gates that stop its game from simulating while its views keep animating: the per-frame updates of the services that own state, the villagers' 0.5 s update, the timers, `RNG`. Also here: a guest never advances `engine.lastId` (its build-menu and move previews use ids of their own that never enter the state), and a guest's own options never write the state at load (`GameLoader` reads client options there). Written up as `docs/SETTLEMENT-SYNC.md`: each gate, and what each kind of view needs to redraw. Check: the host plays five minutes at 3x; the guest's settlement stands still without an error in its log and its fingerprints are those of the load. *Done 2026-11-30 (TEST-RUNS, `docs/SETTLEMENT-SYNC.md`): one gate on the update service's subscriptions, classed by the type that asks, plus the villagers' path following, the id counter and the season. The host ran five minutes at the 3x setting (about six game minutes: the copy in the background ran at a low frame rate), through a season change; the guest's fingerprints stayed those of its load, its clock running, no error. With the gates opened for 20 s, 8 parts changed.*
- [ ] **R-03 One clock.** The host's time, speed and pause on every game (`TimeScaleService`, `GameTimeService`), and the season, quarter and year from the host (a guest's `CalendarDisplay` no longer advances them). A guest's pause and speed keys are refused with a line, or sent to the host when the host's setting allows guests. In a session the host's autopause options still pause, for everyone; the host's game menu, the trader's panel and losing focus no longer do; nothing of a guest's pauses. Check: the calendars match after a year at mixed speeds; a pause on the host stops both; the setting on, a guest's pause stops both.

## 3. The guest shows the host's settlement

The host sends what changed in each part of the state; the guest writes it into the same state objects its services already hold, then makes, removes and redraws what the change calls for. No part is ever put right by a reload.

- [ ] **R-04 The state's transport.** One mechanism for every part: a version per part, the changes since the last one sent (whole at first), written into the guest's existing objects by key so references stay valid, and a hook per part for what must happen afterwards. First part: `gameObjectives` and `gameplay`. Check: the reputation and impatience bars on the guest follow the host's through a year; R-01 equal for those parts.
- [ ] **R-05 Goods.** The main storage and every building's storage (`GoodsStorageState`, `StorageService`), with the HUD's goods and the trends. Check: the goods bar and a warehouse's panel show the host's numbers as villagers haul.
- [ ] **R-06 Buildings.** Sites placed, built, moved and removed, roads and farm fields, each building's state. A building new to the guest is made by the game's own restore from its state, one that is gone removed without its refund or effects. Check: the host builds, moves and demolishes; screenshots and R-01 match.
- [ ] **R-07 The map.** Trees and other resources by field (cut, marked, charges), deposits, ore, springs and lakes, glades opened and the fog, fire. Check: the host's woodcutters clear a path into a glade; the guest's map shows the same trees gone and the glade open.
- [ ] **R-08 Villagers and other actors.** A guest's villagers, automatons and traders are puppets: where they are, what they do and carry from the host a few times a second (unreliable packets, played back a moment behind), their arrivals, deaths and leaving, their homes and jobs. Resolve and needs per species with the species bar. Check: the same villagers at the same work on both screens; the counts per species equal.
- [ ] **R-09 Inside the panels.** What a building's panel reads on a guest: recipes and their progress, worker slots, a camp's mode, the hearth's fire and fuel, a house's residents. Check: the same building opened on both copies shows the same panel, production bars moving on both.
- [ ] **R-10 Effects.** Effects and perks in force, cornerstones owned, seasonal effects (the forest mysteries), hostility, blight, rainpunk, statistics. Check: the modifiers panel and the hostility bar match through a storm.
- [ ] **R-11 Orders, trade and glade events.** Order slots with their progress and timers, the blueprints and newcomers waiting, the trader's visit and offers, trade routes, payments due, each glade event's progress. Check: an order's objectives count up on the guest; the trader arrives and leaves on both.
- [ ] **R-12 What happened.** The news log, the alerts and their sounds on a guest come from the host's events, not from a simulation the guest no longer runs (`NewsService`, `MonitorsService`). Check: "a villager has left", an order's completion and a storm's start appear on the guest.
- [ ] **R-13 Never silently apart.** Every few seconds the games compare fingerprints; a part that differs is sent whole and written in place, and counted. Check: a part changed by hand on the guest (a tool) is right again within seconds, with no loading screen, and the count shows it.
- [ ] **R-14 Size and speed.** Bytes a second and the time a frame spends on sync, on the host and on a guest, in a new settlement and in a large late one; rates and packing adjusted until neither game stutters. Check: the numbers in TEST-RUNS; a late settlement watched for ten minutes at 3x.
- [ ] **L-02 The same picture.** A loaded settlement picks its look (which variant of a tree or a building) from a generator that is never seeded on a load (`MapGenerationService.MapRandom`): seeded alike on every game, so two screens show the same forest. Check: screenshots of the same spot on both copies.
- [ ] **L-03 Joining a settlement that runs.** The join's snapshot carries the settlement when the host is in one; the guest loads it from its menu and takes the changes that came meanwhile. The same path is a rejoin after a drop and the host continuing a saved settlement another day. Check: a guest joins in year 2, and after a quit rejoins: fingerprints equal each time.

*After this stage a guest watches the host play a whole settlement, in sync.*

## 4. Acting

A guest's action is a request to the host, which does it with the game's own code as that player; the result reaches every game through stage 3. A refusal goes back with the game's reason.

- [ ] **C-01 The request round.** Request, the host's check and act, the answer or refusal; what a guest sees while it waits. With it an audit: every handler in the settlement's UI that changes the state (the inventory of 2026-11-30) either sends a request or is refused on a guest by name. Check: a refused action shows its reason; nothing a guest presses changes its own state (R-13 counts nothing).
- [ ] **C-02 Placing buildings.** The guest's placing works as always up to the click, which sends the model, field and rotation; a ghost stays until the site appears or the refusal comes. Check: the guest places a camp and a house; both games show them under the same ids.
- [ ] **C-03 Roads, fields, removing, moving, priority.** Roads and farm fields as lists of fields, removal with its question asked on the asker's game, a building moved, rotated or mirrored, a site's construction priority.
- [ ] **C-04 Workers.** A slot filled (building, slot, species: the host picks the villager as the game does) and freed, all workers out, the woodcutters' shortcut.
- [ ] **C-05 Production settings.** Recipes on and off, their priority, local and global limits, ingredients allowed, a camp's mode, sleep and wake, the fishing bait, a house's locked places.
- [ ] **C-06 Storage and delivery.** Deliver-here toggles, goods taken out of a workshop, storage limits and tracked goods, the haulers' toggles.
- [ ] **C-07 Trees and resources.** Marking and unmarking by field, over an area, and the path to a glade.
- [ ] **C-08 Glade events.** Starting and cancelling one, its decision and its goods picks. Not voted: the first request the host receives stands.
- [ ] **C-09 Orders and the hearth.** Delivering a finished order, tracking; the hearth's fuels and their order, sacrifices.
- [ ] **C-10 Trade.** A deal (what is sold and bought), a trader's perk, calling the trader early, the assault, trade routes. Not voted. The trader's panel pauses nobody in a session.
- [ ] **C-11 Needs, favours, rainpunk, payments.** Consumption control, a species favoured, engines installed and their pressure, the blight post's limit, paying and automatic payment, cycle abilities.
- [ ] **C-12 The rest is named.** Each special building's actions (see Assumptions) refused on a guest with "not shared yet"; the host uses them and the guests see the outcome. Check for C-03 to C-12: each action taken on the guest through the harness, seen on both games, fingerprints equal.

## 5. Votes

- [ ] **V-01 The vote.** The host opens a vote with the options it drew; every game shows the game's own popup with those options and every player's vote on them; a vote can be changed until it closes: when everyone has voted, or when the host closes it. Most votes win, the host's vote breaks a tie, the host applies the result. A player who leaves loses their vote; one who joins gets the open votes. Check: two players disagree, the host's option wins; they agree against the host's first choice, theirs wins.
- [ ] **V-02 Cornerstones.** The yearly pick with decline and reroll as options of the same vote, and the removal asked for at the limit (`CornerstonesService`, `RewardPickPopup`, `CornerstonesLimitPickPopup`).
- [ ] **V-03 Blueprints.** The picks from reputation with reroll (`ReputationRewardsService`, `ReputationRewardsPopup`). The wildcard pick stays the host's.
- [ ] **V-04 Newcomers.** Which group to take (`NewcomersService.PickGroup`).
- [ ] **V-05 Order picks.** An order slot's options, drawn by the host the first time anyone opens the slot (`OrdersService.GetPicksFor`, `OrderPicked`).

## 6. The end, and back

- [ ] **E-01 Winning and losing.** Only the host's game decides the end. Every game shows the result screen with the host's numbers; a guest's buttons wait for the host. The experience and rewards go to the host's profile alone.
- [ ] **E-02 Back to the world map together.** The host's "back to the world map" takes everyone there, the guests with the host's new progress and the new town on the map; the host's "continue" keeps everyone in the settlement; abandoning is the host's. Check: after a win both copies stand on the world map with the town, fingerprints equal.
- [ ] **E-03 Leaving in the middle.** The host saves and quits, or leaves: the guests are told and are back on their own profiles, untouched. A guest leaves: the host plays on. A dropped guest is back in within the recovery's minute by L-03. Check: each of the three, and the host's settlement continued later with the guest joining into it.

## 7. Beside each other

- [ ] **P-01 Pointers on the world map.** Each player's pointer with their name on every other map, a few times a second.
- [ ] **P-02 Pointers in the settlement.** The same over the settlement's ground, wherever each camera looks.
- [ ] **W-05 The host's embark screen, live.** A guest sees the field the host opened and its picks as they change (difficulty, caravan, embark bonuses, the town's name), read-only, in the game's own screen (`EmbarkScreen`, `BuildingsPickScreen`, `WorldBlackboardService`).
- [ ] **W-02 The host's world map changes in place.** An upgrade bought in the Smoldering City or a modifier reward picked reaches the guests without the reload through the menu that M-01 does.
- [ ] **W-03 The rest of what only the host does on the world map**, each refused on a guest where it is pressed: upgrades, modifier rewards, the daily and training expeditions, tutorials.
- [ ] **U-03 The mod's settings in the game's options** (the API's Mods tab lists every config entry): name, port, the connection, "guests may pause and change speed", the room's name and password. Their order and labels made right for a player.
- [ ] **U-04 The session on screen.** The player list with the host's mark and each ping on the world map and in the settlement; Leave and Close session in the game's own menus; notices as the game shows its own. The placeholder window (`SessionWindow.cs`) goes.

## 8. Steam

Last, because the join cannot be checked here (one computer has one Steam account). Each item is built and checked as far as one account goes.

- [ ] **N-01 A Steam connection.** The host-relay layer over the game's Steamworks.NET (`com.rlabrecque.steamworks.net.dll`; the game's `Eremite.Services.SteamService` starts Steam): a lobby to find the room, Steam's relay for the connections. Check alone: hosting makes a lobby; the layer's own packets loop back.
- [ ] **N-02 A room name and a password.** The host names the room, a guest types the name; a room with a password refuses a wrong or missing one, the password never sent.
- [ ] **N-03 Steam friends.** The host invites through Steam; a friend's Join Game on the host, or the invitation, brings the guest's game into the session from wherever it is, the main menu included.
- [ ] **N-04 Choosing the connection.** Steam for players, the address for tests and local networks: the Multiplayer screen shows the fields of the one in use.

## 9. The milestone's checks

- [ ] **Q-01 The run, over the address.** Two copies on one machine, by the buttons a player has: Multiplayer, Host; Multiplayer, Join; both on the world map with each other's pointers; the host opens a field (seen live on the guest) and embarks; both in the settlement; the guest builds, staffs and sets recipes; a vote of each of the four kinds; the guest leaves and rejoins once; the settlement won on Settler; the result on both; both back on the world map. Fingerprints equal at every step, and no loading screen on the guest but the scene changes.
- [ ] **Q-02 The same over Steam**, with two accounts on two computers. Waiting for a second account.

## After the milestone

- **S-01 The shared network code's own places for each game.** The repository itself exists since 2026-11-30 (`UnityRealtimeNetworkService`, a submodule here; this mod has its own repository too). Still open in it: each game's own packet codes and service types (now values of the other mod's enums, `AtsPackets.cs`), the Direct transport's connection key per game (now the other mod's name for both), and where a Steam layer on Steamworks.NET lives (N-01: here, or in the shared repository if another game can use it).
- The special buildings shared (see Assumptions), the wildcard pick voted, votes on the world map (the user named it as a later update, 2026-11-28).
- Action notices ("Guest placed a Woodcutters' Camp") and chat.
- A public list of open sessions.
- A README for players, a manifest and an icon for the mod manager.
- The game's "Loading Error" at start with the API mod (the menu reloads while the profile loads): a fix belongs in the API mod; today only the harness guards against it.
