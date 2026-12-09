# Test runs

What has been seen working in the running game, newest first. Two copies on one machine through the ATS_MCP harness unless a run says otherwise (`CLAUDE.md`, Testing a change).

## 2026-12-09: Photon as a third connection (N-06)

Game 1.11.5R, mod 0.1.0, the library at its main with the Photon layer. Host instance 2 on `MCP Test Tutorial`, guest instance 3 on `MCP Test 2`, both set to Photon with `configure {connection: 'photon'}` (USA, East, the built-in app id). Three runs (`mp_start` twice, then `MP_HOST_MENU=true`).

| Check | Seen |
|---|---|
| Host on Photon from the world map, room `atsphotontest` | "Hosting room atsphotontest on Photon. Others join with that name."; status transport Photon, connected region `us` |
| Join by the room's name from the guest's menu | Joined; world fingerprints equal (c838c476884a6423) |
| The host embarks (`world_embark`); the guest follows | Both in Royal Woodlands; host paused: all 30 parts equal, 326 checks passed, 0 repairs; 1.9 KB/s from the host at 1x |
| The guest leaves, and joins the running settlement by name | Back on its own profile; joined into the settlement, 30 parts equal |
| The guest asks for 2x (Guests May Pause on) | Both clocks at speed 2 |
| The host closes the session | The guest at its menu on its own profile |
| Find on Photon (`sessions {open}`) | The host's room listed with its name, host, avatar, 1 of 8; after the library's fix, closed and opened again still listed (before it: "The room list is not available", then nothing) |
| Join from the list (`press_join`) | Joined the host's world map, fingerprints equal (41f8287f0ce60cec) |
| The players panel's ping (the user: "the multiplayer overlay doesn't show players ping"; `PhotonPingServer` added) | Guest: 207 ms on both games (the round trip to Photon's server) |
| Regression: the address | Hosted 192.168.68.108:7777, joined, fingerprints equal |
| Regression: Steam | Hosted room `atssteamtest`: a lobby made |

Not seen: two computers, a region other than USA, East, a Photon App Id of the player's own, the Multiplayer screen's connection button pressed for real (the harness's `configure` changes the setting), `test_drop` on Photon.

## 2026-12-09: the user's third bug list (B-03)

Game 1.11.5R, mod 0.1.0, Direct transport, 127.0.0.1:7777, started with `mp_play`. Host instance 2 on `MCP Test Tutorial` (the play test's settlement won, back on the world map; a new one embarked: Royal Woodlands, Settler), guest instance 3 on `MCP Test 2`. The play test's logs were read first (the harvest tool's end, the trades, the moves).

| Check | Seen |
|---|---|
| The players panel | At the top left, right of the population bar, its top level with the bar's (screenshot) |
| The host sacrifices wood at the hearth (`hearth_sacrifice`), then stops | The hearth view's shield on, then off, on the guest |
| A site the host placed (Woodcutters' Camp, 64,58), moved by the guest (`build_move`) to 70,58 | The host moved it; the guest's grid as the host's: 64-65,58-59 free, 70-71,58-59 the camp. The guest's path over the old fields (`road_place`): asked, the host built 4 path sites |
| The guest's storage panel open, the harvest slot picked, a tree marked | After the host's answer the panel was shown again 3 times; the harvest tool stayed on |
| Picks "anyone"; the blueprint window open on both; the guest's Reroll (the window's own) | Both windows stayed open with the new options; then a pick of the guest's: both showed the next pick (2 left) |
| The trader's panel open on both (a trading post spawned, the trader called); the guest's trade through its own panel (offers set, its Confirm) | The guest's panel at once with the village's goods after the trade (Meat 5) and the trader's (Roots 44), the host's panel the same |
| The host's trade while the guest's panel holds 3 Meat on the table | The guest's panel: its Eggs 30 to 20, the trader's Berries 50 to 47, its 3 Meat still offered |
| The guest's panel opened while the next trader was on its way, the trader called | Switched to the trader's wares as it arrived (screenshot) |
| State checks | 426 passed, no repair; one error on each game, the game's own menu generator during the profile switch |

Found: the game's `TraderPanel.Instance` was not the panel shown on the guest (the follow never ran): the shown one is found among the scene's trader panels. A guest's panel opened as the trader arrived said it was on its way: the arrival is followed too. After `test_host_save` and a restart the host's settlement was back at its start (time 0, no trading post): not looked at.

Not checked: the workshop worker panel's guard (no workshop in the run); the old build's path failure itself (not reproduced; the fix is seen).

## 2026-12-09: the user's second bug list (B-02)

Game 1.11.5R, mod 0.1.0, Direct transport, 127.0.0.1:7777. Host instance 2 on `MCP Test Tutorial`, guest instance 3 on `MCP Test 2`, the API, ATS_Control and this mod on each. The host's test profile was copied aside first (it held the settlement of the user's review), its settlement abandoned to embark anew, and the copy put back after the run. The guest's logs of the review (the freeze, the embark) were read first.

| Check | Seen |
|---|---|
| The menu's card | "The Multiplayer card is on the main menu" logged as the menu's loading screen lifted, before the scene load reported done; "The Multiplayer screen is ready" just after |
| The host embarks (Royal Woodlands, Settler) | The guest's embark screen stayed open; then "written in place (75 changes) before its settlement loads from the world map" and one scene load (1): no main menu, no profile change. Every check passed after (28, no repair) |
| A guest's shelter with the click held (`test_activity {at: [63,66], click: true, plan: 'Shelter'}`) | One request asked; the next shelter's plan blocked (5 times in its first frames) instead of placing itself; the host built it, the ghost arrived; the game answered all along |
| The plan's arrow | A Woodcutters' Camp plan held at 58,62 on the guest: the game's entrance icon at (59.5, 61.5), the entrance point at (59.5, 62.5); the host's arrow ends at (59.5, 61.5). Screenshots: the guest's chevron and the host's mark at the same corner |
| Pointers In Settlements | The guest's pointer not drawn on the host by default (`shown` false), drawn with the setting on |
| The players panel | Folded by a click's flag: one strip "Multiplayer (2)" under the top bar's right-hand buttons (screenshot) |
| A dangerous glade opened by the host (the game's `GladesService.RevealGlade`) | 42 glade markers told on the guest (none before), the glade shown open with no danger marker on both games (screenshots) |

Not checked: the glade's tooltip itself while hovered (the harness moves no mouse; the marker that holds it is switched off, which hides it), the folded panel over a list of orders (no orders yet in a new settlement), a real mouse's click repeat (the test aid counts the click for one frame as the game reads it).

## 2026-12-08: the user's bug list (B-01)

Game 1.11.5R, mod 0.1.0, Direct transport, 127.0.0.1:7777. Host instance 2 on `MCP Test Tutorial`, guest instance 3 on `MCP Test 2`, the API, ATS_Control and this mod on each. Three builds: the first run continued the host's saved Royal Woodlands settlement (Picks: anyone), the second abandoned it to look at the world map, the third looked at the Mods tab and nothing else.

| Check | Seen |
|---|---|
| The guest's hard lock | No "Stack empty" thrown in the guest's log through the run (one villager's brain restored in part, logged); the pointer's update never failed (`pointerFailures` 0), the camera and building clicks kept working |
| Ping | "<1 ms" for the guest on both games' panels (it was 0 ms) |
| The host's address | Gone from the panel's title; the Players menu shows "Others join at 192.168.68.108:7777" and Copy the address |
| Workers | A guest's assign shown on the guest 0.63 s after the click (the host's `actionFlushes` 1: the parts sent before its answer) |
| A guest's cornerstone pick (anyone) | The guest's window closed ("closed (chosen)"); "Guest chose Family Gratitude as the cornerstone." on the host |
| Newcomers | A guest's pick closed the host's own window (the game's); the host's pick closed the guest's ("newcomers: closed (chosen)") |
| Blueprints | Two picks waiting (`reputation.add 2`): the guest's pick moved its open window to the next one ("446: Herb Garden, Trapper's Camp, Fishing Hut", refreshed 1); the host's last pick closed the guest's window |
| Orders' unseen mark | Each game keeps its own (`IsAnyOrderUnseen` true on both); the checks pass with `seen` left out |
| A deposit selected and let go | The guest's Slickshell Broodmother shown on the host at [51,66,1,1]; the panel hidden on the guest → none on the host |
| A Harvester Camp's plan | Shown on the host with its entrance arrow; the guest's deposit markers lit 4 deposits (its `AvailableDeposits` filled from the opened glades) |
| Your Name changed in the session | "Guesty McGuestface" in the host's players list 3 s after the typing stopped; named back |
| A guest's click on a field (world map) | Refused with the notice; no embark screen |
| The host's field on the guest | The host opened (-2,0,2): the guest's highlight on (-2,0,2), its Embark `CanInteract` false, difficulty, town name and dice not interactable; the host's Embark true |
| Pointers unfocused | The guest's window without focus drew the host's pointer |
| The Mods tab | Avatar a dropdown labelled "Avatar" (screenshot), 7 number components taken off the text rows, no "200" in an empty field, Your Name takes 24 characters |

Found on the way: the Avatar dropdown's label read "Resolution" (the copied row's localization text, destroyed late by the API) and an empty Room Name showed the Twitch row's "200": both fixed and seen in the third build. A pointer's avatar drew a white square after a scene change: fixed, compiled and deployed, not looked at.

Not checked: the Stonetooth burrow's idle marker (the event finished before a look), a fuel toggled by a guest with the host's panel open, the moved building's and the ghost's rotation on the other game, the harvest circle's glide by eye, a new order's alert on the guest, the API branch's change (not compiled here).

## 2026-12-08: DLCs only inside the session whose host bought them (`docs/DLC.md`)

Eremite Games' condition: a DLC is never accessed outside a multiplayer session whose host bought it. Three changes checked: the cover answers only on the session profile, `test_dlc` only takes DLCs away, the avatars offer and show a DLC species only where the DLC check says yes. Host instance 2 on `MCP Test Tutorial` (its settlement, owning both DLCs), guest instance 3 on `MCP Test 2` (both DLCs already marked seen in its progress), the API, ATS_Control and this mod on each; the guest made to own none (`test_dlc {owned: "None"}`) at its menu.

| Check | Seen |
|---|---|
| Avatars out of a session, owning none | Frog and Bat hidden (17 offered of 19), the saved `race:Frog` shown as the default (`race:Beaver`); the picker's Frog refused ("not offered here"), Harpy picked |
| `test_dlc` | `All` accepted (this account owns both: the refusal of a DLC not owned could not be shown) |
| A join from the guest's own world map | Watched every 0.25 s: the host's DLCs known from 2.5 s while still on `MCP Test 2`, **not answered** (covering false, Frogs and Bats false) until the session profile at 5.0 s, then both true; no downgrade popup; into the host's settlement at 11.5 s |
| Avatars in the session | The guest (owning none) offered all 19, its `race:Frog` shown on both games, the host's `race:Bat` on both. The host made to own none for a moment: the guest's Frog showed there as the default (`race:Lizard`), its own Bat as `race:Beaver`; back to both, back to Frog and Bat |
| Leaving | The guest's real DLCs restored first (a profile load with fewer is the game's downgrade), then left: back on `MCP Test 2`, the cover off, no downgrade popup, the session's folder gone, and its six save files byte for byte as before the join |

Found on the way: the `avatar` tool's `{pick}` reported "the Multiplayer screen is not made" after a pick that went through (`?? ` on `PressAvatar`'s null for success), and the screen's `choices` counted the hidden portraits: both fixed after the run, compiled, not run.

Not checked: the game's new-DLC popup itself in the old window (this test profile had both DLCs seen already; the check above is that nothing answers there), a host that owns fewer DLCs than its guest through a whole session, the session list's host avatar.


## 2026-12-01 — H-04 (the TOTS mod's backlog): the harness from UNITY_BUILD_MCP's ats branch

The harness moved to `UNITY_BUILD_MCP`'s `ats` branch (worktree `C:\GitProjects\UNITY_BUILD_MCP-ats`) on a core shared with Tales of the Shire's; `scripts/dev.sh` now drives it (`ATS_MCP_ROOT`). ATS_Control built there and deployed.

| Check | Seen |
|---|---|
| The bridge's tools | The same 133 names as ATS_MCP's, then 134 with the core's `key_press` |
| `mp_start` (MP_HOST_MENU=true), `mp_host host`, `mp_guest join 127.0.0.1:7777` | The guest on the host's world map (world `5e2938b377ce697f`, level 5, year 3), "Joined Host's session" |
| `mp_compare` | Exit 0 (no settlement on either) |
| `mp_harness guest key_press '{"key": "F8"}'` twice | `players_menu`: closed, then open ("Players: 2 in the session", Host and Guest), then closed again: the Players Key read through the Input System |
| Found and fixed in the core | A press in a window without focus: the Input System's default disables the keyboard there; the press now ignores focus and puts the game's setting back after |

## 2026-12-02: an avatar for each player (P-07)

Game 1.11.5R, mod 0.1.0, Direct transport, port 7790. Host instance 2 on `MCP Test Tutorial`, guest instance 3 on `MCP Test 2`. Avatars picked through the Multiplayer screen's picker with the test aid `avatar {pick}` (it presses the picker's portrait as a click does). Two builds: the first's picker was see-through (a profile slot's background) and its vote tags drew a white square (the picture's sprite was not set).

Seen:

- **The picker**: the Multiplayer screen's name row with "Your name, and your picture: Beaver" (the default) and the picture; **Picture** opened a grid of 19 portraits (7 species, 12 traders), the current one ringed in gold, on an opaque panel since the second build (screenshot). The host picked Old Farluf (a trader), the guest the Frog: each screen's picture and caption followed; the settings files held `Avatar = trader:Trader 2 - Brass Order` and `race:Frog`, and both were the same after both games restarted.
- **The open sessions' list**: the host's portrait at the left of its row on the guest (screenshot).
- **In the session**: both games held both players' avatars (`avatar`: Host Old Farluf, Guest Frog); the players box and the Players menu on the guest showed each portrait with the player's colour dot on its corner (screenshot); the host's pointer on the guest's settlement had Old Farluf's portrait on its name plate (screenshot); each chat line showed its sender's portrait (screenshot); the guest's cornerstone vote showed on the host's window as the Frog with "Guest" in the guest's pink (full-resolution crop).
- Every part equal after the vote closed.

Not seen: a third player, an unknown avatar's fallback to the default (equal builds know the same avatars), the Players Key pressed for real.

## 2026-12-02: the votes on the pick's own window (P-06)

Game 1.11.5R, mod 0.1.0, Direct transport, port 7790. Host instance 2 on `MCP Test Tutorial` (its Royal Woodlands settlement), guest instance 3 on `MCP Test 2`, Picks on majority vote. Picks opened by console on the host (`effect.cornerstones`, `newcomers.arrive`, `reputation.add 1`); the guest voted with the harness's pick tools (`{force: true}`), the windows opened by their HUD buttons' handlers (`test_call`). Five builds: the tag under the cornerstone card hid behind the Decline button's amber icon; on the button's top edge it covered "Pick" and, as the button's child, took its material and lost its colours; then above the button as a sibling, larger, without the dot the font lacks, and under Accept in the newcomers' window.

Seen:

- **Cornerstones**: the guest voted Peasant Supplies; the host's window (opened without voting) showed "Guest" in the guest's pink on a dark band just above Peasant Supplies' Pick (full-resolution crop). The guest changed to Decline: the tag moved above Decline on both games' windows, Peasant Supplies' gone. The host voted: the vote closed, no tag left (`votes`: `marks` empty).
- **Blueprints**: the guest's vote for the Smelter tagged above its Pick on the guest's window, clear of the description.
- **Newcomers**: the guest's vote for a group tagged on both windows; above Accept it covered the group's goods amounts, so it went under Accept (seen on the host's window), the amounts clear.
- Every part equal after the votes closed.

Not seen: an order slot's window (the harness's order tools close it again; the same code), several players on one option (the tag lists them side by side), the tag at a real 1080p screen (the copies render at 1920 x 1080 into screenshots; read from crops).

## 2026-12-01: the chat on every screen, and what the players choose (P-05)

Game 1.11.5R, mod 0.1.0, Direct transport, port 7790. Host instance 2 on `MCP Test Tutorial` (its saved Royal Woodlands settlement), guest instance 3 on `MCP Test 2`. Cornerstone picks opened on the host with the console's `effect.cornerstones`; picks made with the harness's `pick_cornerstone` (the guest's with `{force: true}`), the host's Picks setting changed with `configure {picks}`. Two builds: the first drew the chat under the game's windows (below).

Seen:

- **The main menu**: the host waiting in its main menu, the guest's line shown in the host's chat there (screenshot).
- **A vote** (majority): "A vote on the cornerstone is open" on both; the guest's vote and its change on the host only ("Guest voted on the cornerstone: Lost in the Wilds.", "Guest changed their vote on the cornerstone: From the Ashes."); the host's vote on the guest only ("Host voted on the cornerstone: Peasant Supplies."); the result on both with the count, "The vote on the cornerstone: Peasant Supplies (From the Ashes 1, Peasant Supplies 1)." (a tie, the host's choice), the winner first since the second build ("Lost in the Wilds (Lost in the Wilds 2)").
- **Anyone**: "Guest chose From the Ashes as the cornerstone." on the host. **Only the host**: "Host chose Generous Gifts as the cornerstone." and "Host declined the cornerstone." on the guest. Every part equal after each pick.
- **Over the game's windows**: in the first build the chat's own canvas fell to the "Default" sorting layer, under the settlement's "HUD" layer, so the cornerstone window and its dark blend covered it. Now on the scene canvas's layer: the chat, its frame and two lines typed while the guest's cornerstone window was open drawn over the window (screenshot).

Not seen: blueprints', newcomers' and orders' votes and picks (the same code; none waited), a third player, a game window other than the cornerstone's over the chat.

## 2026-12-01: the special buildings shared (C-13), action notices and chat (P-04), the open sessions' list (N-05)

Game 1.11.5R, mod 0.1.0. Host instance 2 on `MCP Test Tutorial` (its saved Royal Woodlands settlement, year 1), guest instance 3 on `MCP Test 2`, port 7790 (a Tales of the Shire copy ran beside them). Three builds: the second after the first run found the list asking the wrong port and the notices reaching the guests twice, the third for the chat's place on the world map. The special buildings were made on the host with the test aid `test_spawn_building` after unlocking them by console (`building.unlock`): a black market, a shrine (Manorial Court), a poro (Giant Fluffbeak), a perk crafter (Cornerstone Forge), the altar and a port; a finished Woodcutters' Camp with the console's camps' upgrades effect for an upgrade. The guest's actions went through the game's own handlers (`test_call` on the panels and buildings: the black market's offer slot and popup, the shrine's effects panel, the poro's need slot, the forge's popup and building, the port's goods and rewards panels and building, the altar's service), with C-13's new `test_call` arguments (a member path of the target, races, an upgrade's goods picker).

Seen, C-13:

- **The black market**: an offer bought on credit and a reroll from the guest, each asked of the host and done; the guest's open popup redrawn with the new offers, the amber spent and the reroll's cooldown (screenshot); all parts equal.
- **A shrine's effect** used from the guest; **the poro**: a need's good changed and the poro fed from the guest; equal.
- **The forge**: the guest's craft refused first, "the host's storage cannot pay for that perk" (no Thunderblight Shard), then with the shard done: the perk crafted on both (the results the same), the forge's popup on the guest redrawn for the next perk, "Forging 2/3" (screenshot); before it the hook, effect and penalty changed by their places, the perk named "Guest Perk" and its icon changed from the guest, the same on both; the crafted perks' models (`CHE_226`, `CHE_229`) on the guest as on the host.
- **An upgrade**: the camp's first level with its capacity option from the guest, paid by the host (two packs of building materials); level 1 and three workplaces on both.
- **The altar's offerings**: villagers not offered, then the Beavers taken off the species offered, from the guest; the new `altar` part the same on both.
- **The port**: the expedition's level to 2 (its expedition made again on the guest: the same goods and duration as the host's), a strider good picked, the blueprints' category picked, the expedition sent and cancelled, all from the guest and the same on both. Sent before the category: refused, "pick the blueprints' category first"; cancelled when not sent: refused with its reason.
- Every part equal after each action (32 parts with `altar` and `sealGame`); `guest_actions`: nothing of the audit unguarded.

Seen, P-04:

- **Notices**: the guest's camp placed, then each C-13 action, told on the host only: "Guest placed a building: Woodcutters' Camp", "Guest bought at the black market: Black Market", "Guest crafted a perk: Cornerstone Forge", "Guest upgraded a building: Woodcutters' Camp"…, in the chat and the game's alerts; the same words twice within 4 s one line counted, "Guest changed an expedition: Strider Port (x2)". In the first build the host's notice reached the guest too, through the host's news sent on to the guests (a third player would have had it twice); since then the host's own notice stays on the host's news (the host sent no news to the guest afterwards).
- **Chat**: a line from the guest and one from the host through the text field (its text set and submitted as Enter does), each shown on both in the chat at the bottom left with the sender's name in their pointer's colour; markup typed shown as typed (`<b>bold?</b>`); the field locked the game's keys while open and let them go when closed. On the world map too (screenshot): in the third build the chat moved right of the game's left panel there.

Seen, N-05:

- **Over the address**: the host hosting with a password and List My Session on; the guest's Find listed it ("192.168.68.108:7790 | Host: Host. 1 of 8 players, with a password.", screenshot). Join from the list without the password: refused, the Multiplayer screen saying "this session needs a password" with the address in its Join field (screenshot); with it: joined, the host's world map. The first build asked port 7777 for the list (the Port setting reached the transport only at a host or join): fixed.
- **List My Session off**: the host hosting with it off was not listed ("Looking… none found yet."); on again, listed, and the guest joined from the list.
- **On Steam** (one account): the host's room "Marsh Friends" listed on the guest as this account's own, Join greyed.

Not seen:

- The altar's pick (it needs the altar's biome effect and reputation charges), a seal (no room for its 6x6 in the clearing), a port's rewards (an expedition run to its end), the altar's currencies (the test aid reaches the species overload only).
- The Chat Key and Esc pressed for real (the harness has no keyboard), a third player's chat and notices.
- A join from the list over Steam (a second account), a host on another computer of the network.

## 2026-12-01: what the other players are doing (P-03); the host's cycle end (fixed)

Game 1.11.5R, mod 0.1.0, Direct transport. Host instance 2 on `MCP Test Tutorial` (a new Royal Woodlands settlement on Settler, after its cycle was ended: below), guest instance 3 on `MCP Test 2`. The players' activity made with the new test aid `test_activity` through the game's own controls: a building picked as a click picks it, the harvest panel's slot clicked, the build menu's building clicked, the remove tool's button; the harvest circle and the plan follow each copy's real mouse, and the remove tool's hover is held by the test aid (the game takes it from the mouse every frame). Three builds: the first drew the frames white (the line's vertex colours are not drawn by the `Sprites/Default` material: now a material per colour), the second had no ring round the harvest circle.

Seen:

- **Selected.** The guest picked the Ancient Hearth: on the host a frame round its 4 x 4 fields in the guest's colour (pink) with "Guest" on the pointers' plate at its corner (screenshot); gone when the guest picked nothing. The host picked the Main Warehouse: the same on the guest in the host's colour (blue), "Host".
- **The harvest circle.** The guest took the harvest tool: on the host a copy of the game's own disc where the guest's circle was (70.4, 53.1), at its size (radius 1.8, the game's), under the guest's pointer and name. The host took it to mark, then to unmark: on the guest the disc with a ring in the host's blue, then red (screenshots). The game's disc alone was faint over trees, hence the ring. Gone when the tool was left.
- **The plan.** The guest clicked the Woodcutters' Camp in the build menu: on the host its 2 x 2 footprint where the guest's plan was, paler and red-edged (it could not be placed there: fog), with "Guest: Woodcutters' Camp" (screenshot); gone when the guest gave it up.
- **The remove tool.** The guest took the remove tool over the Main Warehouse: on the host a red frame round its 4 x 3 fields with "Guest: remove" (screenshot); gone when the guest left the tool.
- **Nothing in the state.** With all of this done, all 30 parts equal and the guest's checks repaired nothing; the activity cost little (the host sent 2.3 KB/s in all).
- **The host's cycle end, fixed** (found in the run below): the host's cycle made endable with the console's `worldMap.finish` (year 32, both games the same world `a4cc1bbc458a670b`), then ended by its calendar's button: "The host's world changed (the cycle ended)", sent 2 s after quiet (838 KB, 56 KB deflated); the guest on the new cycle (year 0) through the menu 12 s after the press, world fingerprints equal (`db4222b4492029fe`).

Not seen:

- A plan that can be placed drawn in the full colour (each copy's mouse sat over the fog or the forest; the colour is the same material as the selection's frame).
- A real mouse's hover under the remove tool, and the indicators with a third player.
- Roads and farm fields being laid, and a building being moved (not shown by P-03).

## 2026-12-01: a guest's recipe priority and ingredients through the game's clicks; the host's cycle end

Game 1.11.5R, mod 0.1.0, Direct transport. Host instance 2 on `MCP Test Tutorial`, guest instance 3 on `MCP Test 2`, ATS_MCP at 467e323 (its `recipe_set` now presses the building panel's plus and minus and the ingredients menu instead of writing the recipe's state: Q-01's harness gap).

Seen:

- **Recipe priority from the guest** through the game's own panel clicks: a Crude Workstation's planks to 3 (one press) and back to 0 (three presses), a Small Foragers' Camp's vegetables (a gatherers' hut, the other panel) to 2 and 1: seven presses, each asked of the host (`guest_actions`: `recipePrio` 7), host and guest the same after each.
- **Ingredients from the guest**: Stone allowed for bricks, Reeds allowed and Plant Fibre switched off for fabric: three clicks in the ingredients menu, each asked of the host (`ingredient` 3), the same on both. The host's own click (Stone off) reached the guest. The guest's checks repaired nothing (0).

Found, then fixed:

- **The host's cycle end did not reach a guest by itself.** The host's cycle had run out (year 33 of 32), so its calendar's end of cycle was pressed (`world_cycle_end`) with the guest on the world map: the host had the new map (year 0) at once, the guest kept the old one (year 33) for over two minutes. The host sends its world after its game saves and after W-03's actions, and the game wrote nothing at the cycle's end; after `test_host_save` the guest loaded the new cycle through the menu (fingerprints equal). Never seen before (the cycle's end had only been refused on a guest). Fixed: a postfix on the game's "cycle ended" (`WorldMap.CallCycleEndEvent`, raised once the new map is built) marks the host's world changed (`WorldGuest_Patches.CycleEnded`). Checked: the host's cycle made endable with the console's `worldMap.finish` (year 32, both games the same world `a4cc1bbc458a670b`), then ended by its calendar's button (`world_cycle_end`): "The host's world changed (the cycle ended)", sent 2 s after quiet (838 KB, 56 KB deflated); the guest on the new cycle (year 0) through the menu 12 s after the press, world fingerprints equal (`db4222b4492029fe`).

## 2026-12-01: the milestone run over the address (Q-01)

Game 1.11.5R, mod 0.1.0, the Direct transport (Connection: Address), port 7777. Host instance 2 on `MCP Test Tutorial` (its unfinished Marshlands settlement abandoned first, a test profile), guest instance 3 on `MCP Test 2`. Picks on the default, Majority vote. The host acted through the harness; the guest through the harness with `{force: true}` (its session profile is not a test profile), so the shared actions went the guest's way: asked of the host, done by it. No console command and no test aid changed the settlement; `test_call` only pressed game buttons the harness has no tool for (the game menu, the trade routes popup).

Seen, in order:

- **Multiplayer, Host; Multiplayer, Join.** Both copies at their main menu. The host's Multiplayer card, then Host: its world map. The guest's card, then Join (the address in the field): the host's world map, "Joined Host's session: this is their world map.", world fingerprints equal (`c0bae05020e44763`).
- **Pointers.** Each copy's pointer on the world map (`test_pointer`) was shown on the other at its position, a second old.
- **The field, live.** The host opened Royal Woodlands (-2, 1, 1) and picked Settler, the second caravan (8 Lizards and two unknown), Wood, Eggs, Roots, Clay and Stone: the guest's own embark screen followed each pick (`embark_mirror`: same). Embarked (`world_embark`): both games in the settlement, the host's clock held until the guest reported it loaded; at its start all 30 parts equal.
- **The guest builds, staffs, sets production.** From the guest: two Woodcutters' Camps, then camps, shelters, a Trappers' Camp, a Trading Post, a Makeshift Post, roads (59 path fields for an order) and farm fields (28) placed; camps' modes, glade paths marked, buildings slept and woken, two camps moved and two sites removed; workers put into every kind of building and freed; recipes switched on and off (the workstation's pipes, the Butcher's oil, the Carpenter's luxury packs, the post's three packs) and a recipe's limit (Provisions at 20). Each done by the host, the same on both.
- **Votes, each kind.** Blueprints (three at the start: a tie, Carpenter against Lumber Mill, decided by the host's vote; then agreed ones; eight more later, eleven in all), cornerstones (each year), orders (twelve slots over the game) and newcomers (one tie, the host's group taken): 34 votes applied, none left open.
- **The guest leaves and rejoins.** In year 1's clearance, from the settlement's game menu (opened with `test_call` on `GameMenuPopup.Show`), **Leave the session** pressed by its label: the guest home on `MCP Test 2` with its world untouched (`650a5add484b94ce`), "Left the session. You are back on your own profile.", the host told "Guest left the session." and playing on. Then the guest's Multiplayer card and Join, with the host's clock running: into the settlement, all 30 parts equal.
- **Glade events, trade, orders from the guest.** Caches broken open and sent to the Citadel, the encampment's newcomers, the Fishmen Cave and a destroyed caravan started from the guest; four trades with traders and a glade merchant; trade routes started from the guest through the game's popup (the first time a trade route ran from a guest: a Stone route and a Planks route, both completed on the host, a town's offers extended); orders delivered from the guest, the last one the win.
- **The settlement won on Settler**, the game's own way, in year 6's clearance at 3383 s of game time: reputation 12 (orders 8, glade events 2.75, resolve 2), impatience at worst 6.5 of 14, 37 villagers, two left, none died, no hunger. "Settlement Complete!" on both, +30 experience and Level 5, the guest's buttons "Waiting for Host". The host's **Back to World Map**: both on the world map, world fingerprints equal (`0ad51f43fb6742ac`).
- **Fingerprints** equal at every check: the start, year 1 at 320 s, after the rejoin, 1543 s, 3201 s, just before the win, and on the world map at both ends. Between checks the guest's own checks (R-13) found and put right 12 differences in place: buildings 3, trade 3, world 2, actors 1, stats 1 (two of them the harness's direct writes, below).
- **No loading screen on the guest but the scene changes**: its log holds the join, the settlement's load, the leave and rejoin (by way of the menu and the profiles) and the way back to the world map (as W-04 has it, by way of the menu), and no other load in the 3400 s of play.
- **Costs** at 1543 s: the host sent 4.1 KB/s, 0.32 ms a frame of sync; the guest 0.04 ms a frame; both near 56 fps.

Found and fixed:

- **The guest's result screen drew a moment early**: score 337 against the host's 339, its "Orders Completed (7)" against (8). The result reached the guest in the `gameObjectives` part before the `orders` part that counted the winning order (each part goes out on its own timer), and the result screen reads the state once. Now the host, when its settlement ends, sends every part at once in that frame, the result last (`StateSyncService`, "sending every part now, the result last"). Checked in a second settlement won at once (`test_force win`) right after a building was placed: score 460 on both, every line the same. The original race was not reproduced on demand.

Harness gaps (the mod's guarded paths are the game's clicks; these harness tools write the state themselves, so on a guest they changed only the guest's copy, which R-13's checks then put back):

- `recipe_set {priority}` writes `RecipeState.prio`; the game's plus and minus buttons (guarded) were not pressed.
- `recipe_set {ingredient, allowed}` writes `IngredientState.allowed`; the ingredients menu's click (guarded) was not made. The host set ingredients in this run.

Not seen:

- A guest's recipe priority or ingredients through the game's own buttons with a real pointer (the harness cannot press them).
- A third player; the same run over Steam (Q-02).

## 2026-12-01: choosing the connection, Steam friends (N-04, N-03)

Game 1.11.5R, mod 0.1.0. Host instance 2 on `MCP Test Tutorial`, guest instance 3 on `MCP Test 2`, one Steam account (JamesGames) for both, the game started by the harness outside Steam's overlay (`overlayEnabled` false). A friend's request made with the new test aid `steam {friendJoin: <lobby>, allowOwnAccount: true}` (the same code as Steam's callbacks from the lobby on; `allowOwnAccount` lets a room of this account through to the join, which refuses it), and once by a real start with `+connect_lobby <lobby>` on the command line (`game_launch {arguments}`). Two builds; the second told a failure that came while the game was starting.

Seen:

- **N-04, the screen.** The Multiplayer screen's new first row, "How you connect": on the address "The host's address: a local network, or a port open on…" (cut off: shortened since) with **Use Steam**; pressed, at once and without a restart, "Steam: rooms by name, and your Steam friends." with **Use address**, the Host row "Host a room on Steam, named (empty: a random name)" with its name field, the Join row "Join a room on Steam by its name" holding the Steam room to join ("Marsh Friends") in place of the address; the setting written with it (`Connection = Steam` in the copy's config); **Use address** brought the address rows back. `configure {connection}` changed it at once too (`transport` in its answer). Screenshots of both.
- **N-03, Join Game offered.** The host on Steam (from the screen's Host, room "Marsh Friends"): Steam held this player's rich presence `connect` = `+connect_lobby 109775241814767259` (the room's lobby) and status "Playing a multiplayer session" (read back from Steam with `GetFriendRichPresence`).
- **N-03, from the main menu.** The guest at its menu on the **address** got a friend's request for the host's lobby: the room's name read from the lobby ("Marsh Friends"), the connection changed to Steam, the Multiplayer screen opened with the room in the Join field and joined, entering the lobby directly ("Joining a friend's room by its lobby"); refused as one account's: "Could not join: Room 'Marsh Friends' is hosted by this Steam account. A second player needs their own Steam account." in the screen (screenshot). Without `allowOwnAccount` the request itself failed with the same reason, told in the screen.
- **N-03, in a session.** The host copy hosting on the world map, a request for the guest copy's room: the game's question popup "Join a friend? A friend invited you to their session on Steam. Close your session and join them? Your guests go home." (screenshot); Confirm (`decision_answer`): the session closed and the join went from the world map, refused as this account's own.
- **N-03, in a settlement.** The host copy in its own saved Marshlands settlement, out of any session: "… Save this settlement and join them?". Cancel: nothing changed, the settlement ran on. A second request, Confirm: the settlement saved and left by the game's Save & Quit, the main menu, the screen joining. That join found no room: restarting the host copy had taken the shared Steam account out of the lobby the guest copy hosted (`k_EChatRoomEnterResponseDoesntExist`, and a search by name then listed nothing). With a lobby made again, the same request from the menu got the account refusal above.
- **N-03, a start by Steam.** The host copy started with `+connect_lobby <the guest copy's lobby>`: "Started by Steam to join a friend's room", resolved within 6 s of the start while the game was still starting, refused as this account's room; on the first build only logged, on the second told in the Multiplayer screen once the menu was up (screenshot).
- **N-03, inviting.** The guest copy hosting on Steam, on its world map: the Players menu showed **Invite Steam friends** above "Hide the corner list"; pressed: "Steam's overlay is off for this game, so its invite window cannot open: your friends can use Join Game on you in Steam's friends list." (screenshot). Off the address the button is not shown.

Not seen:

- A second account's join by any of these ways, so a friend's game actually getting in (Q-02).
- Steam's overlay invite dialog itself, and an invite or Join Game made by Steam's own friends list (the copies here start outside Steam's overlay, and one account cannot invite itself).
- A copy where Steam does not run (another store): the screen would say "The host's address (Steam is not running here)." with Use Steam greyed.
- A friend's request while a join or a load is under way (it waits up to 4 minutes for the game to be free).

## 2026-12-01: the Players menu and the kick, a Steam connection, a room's name and password (U-05, N-01, N-02)

Game 1.11.5R, mod 0.1.0. Host instance 2 on `MCP Test Tutorial`, guest instance 3 on `MCP Test 2`, one Steam account (JamesGames) for both. Seven runs: the Direct transport on port 7790 for U-05 and the password, Steam for N-01 and the room's name (each copy's own config folder, `BepInEx_P2` and `BepInEx_P3`, set with `Connection = Steam`). A new Marshlands settlement embarked on the host's test profile (`world_embark`) for the settlement half of U-05, later saved and quit.

Seen:

- **U-05, the Players menu.** Opened on both copies on the world map (`players_menu {open}`) and, on the guest in the host's settlement, by the settlement's game menu (opened with `test_call` on `GameMenuPopup.Show`) and its new **Players** button pressed by its label through the harness. The menu is a copy of the scene's game menu in its frame: "Players: 2 in the session", a row per player with their pointer's colour, "(host)" and "(you)", where they are ("world map", "settlement"), how long in ("in for 24 s", "in for 5 min") and the guest's round trip; Kick beside the guest on the host only; "Hide the corner list" and Close. Screenshots of both copies looked as the game's own menus do.
- **U-05, the kick.** On the host, Kick pressed once showed "Sure? Kick"; pressed again, the guest's game left the session and went home: on the world map in 4 s and, in a second run, from inside the host's settlement in about 10 s, on its own profile `MCP Test 2` with the same world hash as before joining (`650a5add484b94ce`), the Multiplayer screen opened by itself with "The host removed you from the session. You are back on your own profile." The host said "You removed Guest from the session." and played on (its settlement's clock running, unpaused). The guest joined again both times: onto the world map, and into the running settlement, where with the host paused all 30 parts were equal (`mp_compare`).
- **Found and fixed on the way:** the corner panel's title, "Multiplayer: you host at 192.168.68.108:7790", wrapped onto a second line under the first player's row; the rows now go under the title's real height.
- **N-01, Steam.** With the Connection setting on Steam: Steam ready as the game started (`steam`: running, this account's ID and name). Hosting from the main menu made a public lobby (`lobby` 109775241778765295, `lobbyRoom` the room's name) and a listening relay socket; the room was the random "bea2f" and the notice "Hosting room bea2f on Steam. Others join with that name." The guest copy's join by that name found the lobby by a search on its name ("'bea2f': 1 listed, 0 to join, one of this account's own") and was refused: "The only room named 'bea2f' is hosted by this Steam account. A second player needs their own Steam account." A name that no room has: "No room named 'nosuchroom' was found." After the host closed the session its lobby and socket were gone and the same search found nothing. Through Steam's own loopback (`steam {loopback}`: two connections inside the game, the layer's send and receive code): 1 B, 100 B, 1.2 KB, 16 KB and 200 KB reliable, and 1 B, 100 B and 1 KB unreliable, each received whole and byte for byte the same.
- **N-02, the room's name on Steam.** The host's Room Name "Marsh Friends": the room and its lobby had that name, and the guest's search by it found it (refused as this account's own, as above). The Multiplayer screen on Steam: "Host a room on Steam, named (empty: a random name)" with the name field, "Join a room on Steam by its name" with the name, the Password row; on the host while hosting, "Hosting room Marsh Friends on Steam. Others join w…" and Close.
- **N-02, the password**, over the address, the host's Room Password "moss pie": the guest with none was refused, "Could not join: the host refused the join: this session needs a password: type it in the Multiplayer screen and join again."; with "moss", "wrong password"; with "moss pie" it joined (the same world hash on both). The host counted one refusal of each kind, and neither game's log holds the password.

Not seen:

- A join over Steam, and so a password, a kick or the Players menu over Steam: one computer has one Steam account (Q-02).
- A third player: told of another's removal, or seeing the menu's rows of two guests.
- The corner panel's title for a Steam room ("you host room …"; compiled after the last Steam run).
- A removed game that does not leave (the host's warning after 10 s), and the Players Key and the password field with a real keyboard (the harness has no key input; the password was set through `configure`).

## 2026-12-01: beside each other (P-01, P-02, W-02, W-03, W-05, U-03, U-04)

Game 1.11.5R, mod 0.1.0, Direct transport, port 7777. Host instance 2 on `MCP Test Tutorial` (its Marshlands settlement abandoned to reach the world map; level raised to 4 with the console's `meta.level 4` to buy upgrades), guest instance 3 on `MCP Test 2`. Five runs (fixes between them). Pointers placed with the new test aid `test_pointer` (on one machine only one copy has the focus, and the harness moves no mouse); the embark screen through the harness's `embark_open`, `embark_set`, `embark_cancel`; the Mods tab looked at with the new test aid `ui_scroll`.

Seen:

- **W-02, the host's world map in place.** The host's level raised to 4 (170 values) and, later, two upgrades bought in the Smoldering City (Dim Square, Brass Forge: Food Stockpiles 46 → 28 → 10) and a modifier reward picked (Supply Package): each on the guest's world map in place, the world map never reloaded (worlds loaded stayed 1), the world hashes equal, the guest's Smoldering City showing the upgrades bought and the same currencies. From the third run the host sends its world after the purchase and the pick by itself (they do not save).
- **W-03.** On the guest: buying Dim Square refused, "Only the host can buy an upgrade in the Smoldering City."; picking a modifier reward refused; the world unchanged on both.
- **W-05, the host's embark screen.** The host opened a Marshlands field: the guest's game opened the same field's screen. The host chose Pioneer, the second caravan, Eggs and three villagers, and named the town Twin Fires: the guest's screen showed the same (screenshot). The guest's own unpick and difficulty refused, "Only the host can choose the embark goods and effects: you see the host's choices.", the host's picks still shown. The host's Cancel closed the guest's screen.
- **P-01, P-02, pointers.** Each copy's pointer on the other's world map at the same ground point, a dot in the player's colour with the name; in a new settlement by the hearth the same (screenshots). The name first drew too faint (an outline over a thin font): now on the game's tooltip frame.
- **U-04, the session on screen.** The players panel on the game's tooltip frame at the top right, on the world map and in the settlement: "Multiplayer: you host at 192.168.68.108:7777", each player in their pointer's colour, "(host)", "(you)", the guest's round trip (0 to 6 ms here); "Guest joined the session." and "Guest left the session." as notices. The host hosted from the world map's menu ("Host a session"); in a session that button reads Close the session on the host and Leave the session on the guest, above Save & Quit in the game's own style (screenshot), in the world map's menu and the settlement's game menu. The guest's Leave the session in the settlement's menu and its Save & Quit in the world map's menu each took it home: "Left the session. You are back on your own profile."
- **U-03, the settings.** The Mods tab's Multiplayer section: Your Name, Host Address, Port When Hosting, Guests May Pause, Picks, Players Key, Trace Logging, in that order; no player ID (screenshot).

Found and fixed on the way:

- **The settings' first key had an apostrophe** ("Host's Address"), which BepInEx refuses: the plugin did not load. Now "Host Address".
- **The pointers did not draw**: made on Unity's Default layer under the game's canvas, whose camera draws only its own layer. Now on the canvas's layer, beside the game's indicators (under its popups).
- **The host's embark screen did not reach the guests**: sent through the framework's broadcast, which for an unsequenced packet only handled it locally. Now sent straight to each guest, as the other host packets.
- **The players panel warned as a scene unloaded** (`?.` on a destroyed Unity object): Unity's own null check now.
- **A guest leaving from the world map changed profile there**, and the world map's own views (its rewards popup, pointer, currencies bar, seals HUD) read the destroyed profile for a frame: five errors in the guest's log. The game changes profile from the main menu only: a guest leaving goes there first now, from the world map as from a settlement. A last run (join, leave from the world map): no error but the game's own at start, no warning from this mod.

Not checked:

- A real mouse (the pointers followed a test aid), the Players Key pressed, more than two players, a round trip over a real network.
- A daily or training expedition, a tutorial, a world event's decision, a deed or a seal contract refused on a guest (each guarded where it is pressed, as the upgrade is; none pressed in a run).
- In both logs at the start, the game's own `MenuMapGenerator.SetUpCamera` error (as before).

## 2026-12-01: the end, and back (E-01 to E-03)

Game 1.11.5R, mod 0.1.0, Direct transport, port 7777. Host instance 2 on `MCP Test Tutorial`, guest instance 3 on `MCP Test 2`. Two runs (a fix between them). Settlements: the host's Royal Woodlands (Forest Map 04) continued and won, then two new ones embarked by the host in the Marshlands (Map 01, abandoned; Map 03, kept). The end through the harness's tools on either copy (`test_force {win}`, `settlement_abandon`, `result_status`, `result_continue`, `settlement_save_quit`, `game_quit`), a drop with the new test aid `test_drop`. The guest's own profile folder was hashed before the run and after each step.

Seen:

- **E-03, a drop.** The guest's connection cut for 10 s and then 15 s (`test_drop`) while the host ran at 2x: noticed after about 12 s, back in the room on the first or second try, synced 20 to 27 s after the drop with no loading screen (the guest kept the settlement on screen), its clock pulled to the host's once; all 30 parts equal, no repair.
- **E-03, a guest leaves.** The guest's own Save & Quit in the host's settlement left the session: "Left the session. You are back on your own profile."; the host played on alone, its clock running.
- **E-02, abandoning is the host's.** The guest's Abandon refused: "Only the host can abandon the settlement: you follow their choice." in its alerts; nothing lost on either game.
- **E-01, a win.** The host's reputation bar filled (`test_force win`): the result screen on both, the same in every number (Settlement Complete!, +30 experience, level 3 at 70/200, 6 Food Stockpiles and a reward, deeds, score 460; screenshots), both clocks stopped. The guest's one button read "Waiting for Host" and could not be pressed, Continue Settlement hidden; pressed anyway through the harness: refused, "Only the host can go back to the world map: you follow their choice.", no load.
- **E-01, keep playing.** The host's Continue Settlement: the guest's screen closed with it ("Host plays on in the settlement."), both clocks running; all 30 parts equal, no repair.
- **E-02, Move On.** The guest's Move On (the game menu, the settlement finished) refused. The host's Move On: both on the world map with the new town (3 towns, 2 before), the same world hash.
- **E-01, a loss; E-02, the result screen's button.** In a new settlement the host abandoned: "You Lost" on both, +0 experience, the guest waiting. The host's Back to World Map: the guest's button read "Host is going back to the world map" and its notice the same, then both on the world map, the same world hash.
- **E-03, the host closes the session** from inside a third settlement: the guest was told "The host ended the session.", was taken to the main menu on its own profile within 10 s, and the Multiplayer screen opened by itself with "The host ended the session. You are back on your own profile." (screenshot); the host played on alone.
- **E-03, the host's settlement continued later.** The host's Save & Quit, its session hosted again from the menu and the settlement continued: the guest joined into it, all 30 parts equal. With the guest inside, the host's Save & Quit again: the guest waited on the world map ("The host is in the main menu: you wait here on their world map."), then followed the host back in when it continued, all parts equal.
- **E-03, the host's game closes** (`game_quit`) with the guest in the settlement: the guest was told at once, home within 13 s, the screen open with why.
- **The guest's own profile** (`MCP Test 2`): every file the same as before the first run, after every step above.

Found and fixed on the way:

- **A rejoin after a drop failed after a minute.** Back in the room, the guest waited for the main menu or the world map before asking for the host's snapshot, and a guest in the host's settlement is in neither: "this game was not in the menu or on the world map within 60 s", and it went home. Now a guest on the session profile asks from the settlement too, and a snapshot of the settlement it already shows counts as loaded (every part comes whole after its ready report).

Not checked:

- A crash of the host's game or its network gone for good: the guest's recovery tries for a minute, then "Lost the connection to the host, and could not get back in." (not seen).
- A sealed biome's win (the game's credits on the host), the tutorial's settlements, Ironman, more than two players, a real mouse.
- The host's world map changes after a win reaching the guest without a reload through the menu (W-02).

## 2026-12-01: picks and votes (V-01 to V-05)

Game 1.11.5R, mod 0.1.0, Direct transport, port 7790. Host instance 2 on `MCP Test Tutorial` continuing its settlement (Royal Woodlands, Forest Map 04), guest instance 3 on `MCP Test 2`, joined in the settlement. Two runs (the second a new build: the order draw's errors, the votes box's place). Waiting in the settlement: the year's cornerstone (3 options), a blueprint (3), three order slots; newcomers brought by the harness's `test_force`. Picks through the harness's tools (`pick_cornerstone`, `pick_blueprint`, `pick_newcomers`, `order_pick`, which press the game's popups), the setting through `configure {picks}`.

Seen:

- **A vote, disagreeing (V-01, V-02).** Setting: majority vote. The guest chose Farsight, the host Hidden Reward: a tie, the host's choice won, applied on both (the cornerstone active on both, the pick gone). Both games' news: "A vote on the cornerstone is open: choose in its window." and "The vote on the cornerstone: Hidden Reward." Again in the second run (the guest From the Ashes, the host Farsight: Farsight).
- **The votes box.** On the guest, after its choice: "Vote on the cornerstone (1 of 2): Guest: Farsight; Host: not yet / Choose in the pick's window to vote or change your vote.", the game's cornerstone popup still open to change it. In the second run under the strip, the notice under it (screenshot).
- **A changed vote, then agreeing (V-03).** The guest chose the Herbalists' Camp, then the Fishing Hut (the box showed the change), the host the Fishing Hut: 2 of 2, the Fishing Hut unlocked on both and the next blueprint pick drawn (Cookhouse, Carpenter, Lumbermill) on both.
- **The host closing early (V-05).** The guest chose the second option of order slot 0 (Big Delivery); the host closed the votes (`votes {close}`): that option applied on both.
- **Only the host.** The guest's order pick refused, "Only the host chooses the order: the host's setting."; the host's own pick of slot 1 applied at once, on both. The guest's game took the host's setting within a second of the change.
- **Anyone.** The guest's pick of order slot 2 and of a newcomers group (a Lizard and two Beavers) applied by the host, on both; the host's own blueprint pick (the Lumbermill) applied at once.
- **Leaving and joining (V-01, V-04).** Majority vote again: the guest chose a newcomers group and left the session: the host's box showed the vote with no choice (0 of 1). The guest joined again and was shown the open vote (0 of 2); both chose the same group: applied.
- **Order options (V-05).** The host's game drew each order slot's options as soon as it could be picked; the guest's never drew any. All 30 parts equal after every step, no repair; no warning or error from this mod in either log in the second run.

Found and fixed on the way:

- **Order options drawn while the settlement loads.** The host's first draws ran before its services were up, and the game threw (5 errors in the host's log). Now only once the settlement is loaded and shown.
- **The votes box over the notice.** It covered the session's notice under the strip; now the notice goes under it.

Not checked:

- A reroll or "see more" voted, the cornerstones' limit (the host's removal popup), more than two players, a real mouse, the Mods tab's dropdown pressed by hand (the setting was changed through the tool).

## 2026-12-01: glade events, orders, the hearth, trade, needs from a guest (C-08 to C-12)

Game 1.11.5R, mod 0.1.0, Direct transport, port 7790. Host instance 2 on `MCP Test Tutorial` continuing its settlement (Royal Woodlands, Forest Map 04; a Crude Workstation and a Trading Post placed from the guest and built), guest instance 3 on `MCP Test 2`, joined in the settlement. Three runs (fixes between them). The guest's actions through the harness's tools where they reach the game's handlers (`hearth_fuel`, `hearth_sacrifice`, `order_track`, `order_deliver`, `trader_call`, `trader_trade`, `trader_buy_perk`), otherwise `test_call`. Glade events: none in reach, so the host made one with the new test aid `test_spawn_building` (as the game makes one in a glade or by an effect: `BuildingCreator.CreateCompletedBuilding`), an Ancient Shrine beside the settlement.

Seen:

- **C-08, glade events.** On the guest, the shrine's panel open: its second decision chosen and its good picked: the same on both. With a worker assigned from the guest, started from the guest: the host's own panel check passed and the event started on both; started again: refused, "Start a glade event: that glade event has started already" (the first request stands). Cancelled from the guest: stopped on both. Earlier, with no worker, the host refused the start with its panel's check; with the console's glade-event debug on, a start finished the event at once and it went from both maps (its reputation reward taken).
- **C-09, orders.** The host picked two orders (picking is V-05's). On the guest the second was untracked (the same on both) and the first delivered (with the console's order debug on both, as nothing had been gathered for it): completed on both.
- **C-09, the hearth.** Coal allowed with priority 2, the wood sacrifice set to level 1 and later 0, "stop sacrificing after the storm" switched on: the same on both.
- **C-10, trade.** The trader, 558 s away, called from the guest: it arrived on both 20 s later. A deal from the guest, 10 parts for 15 amber: the same goods on both sides on both games. A perk bought with that amber: sold on both. The assault from the guest's trader panel: done by the host (the trader gone, recorded as assaulted on both; the result popup on the host's game).
- **C-11.** Roots no longer allowed as raw food, the blight post's limit set to 4: the same on both. A species favoured from the guest: refused by the host as the button would be, "at least two species are needed to favour one" (the settlement has Lizards only).
- **C-12.** The altar's offerings changed on the guest: refused, "Only the host can change the altar's offerings: not shared yet."
- **C-08, the last run.** A new shrine's panel opened on the guest: nothing written (all parts equal, no repair); its first decision's rewards reordered from the guest (Ancient Tablet a place up): the same order on both.
- **Nothing a guest does changes its own state.** All 30 parts equal after each action, but for the two found below; 1,291 checks passed in the first run and 249 in the last, with no repair. Every refusal of the host's reached the guest's news.

Found and fixed on the way:

- **The guest marked a glade event seen.** Opening its panel writes `seen` into the event's state (the checks repaired it each time). Now stopped silently on a guest, with the same for an order's slots and a black market offer.
- **A favour the game undid.** The host favoured the only species, which the game's own update stopped at once: the host now refuses with the favour button's checks.
- **An error on the guest opening the hearth's panel.** A worker fetching goods shows the good its storage locked for it; a guest's storage has no locks (they are the host's simulation's), and the game threw. Now a guest shows no good there.

Not checked:

- Rain engines and fuel rods (this profile has no rainpunk), payments and cycle abilities (none in this settlement), the trade routes (not unlocked), an extra trader's visit, an order delivered for real (gathered goods).
- The order of a glade event's goods once it has some (its storage panel), and whether the hearth panel's error is gone for good: the last run opened the panel six times with time running and logged nothing, but the firekeeper was not seen fetching fuel at those moments.
- A real mouse.

## 2026-12-01: production settings, storage and trees from a guest (C-05, C-06, C-07)

Game 1.11.5R, mod 0.1.0, Direct transport, port 7790. Host instance 2 on `MCP Test Tutorial` continuing its settlement (Royal Woodlands, Forest Map 04), guest instance 3 on `MCP Test 2`, joined in the settlement. Two runs (the second a new build with the fixes below). In each a Crude Workstation, a Woodcutters' Camp, a Shelter and a Primitive Forager's Camp were placed from the guest and built by the host's builders at 3x (60 wood added on the host with the harness's `test_goods`), the workstation staffed from the guest. The host paused for the checks. The guest's actions went through the harness's tools where those reach the game's handlers (`recipe_set`'s limits, `trees_mark`, `glade_path`), otherwise through the new test aid `test_call`, which calls the game's own handler as a click does (a button's handler on the panel open on the guest, a service's method).

Seen:

- **C-05, a recipe's priority.** The workstation's panel open on the guest, its Fabric recipe's plus pressed twice quickly: priority 2 on both (the first run's build asked for a value, so two quick clicks gave 1; now a step). A forager's camp's Roots priority raised the same way (`RecipePrioPanel`): 1 on both. The guest's open panel was shown again after each answer (`guest_actions`: panels redrawn 20 times over the run): a screenshot of the guest's workstation panel shows Fabric sorted first with 2.
- **C-05, limits.** A local limit of 15 for Planks (`recipe_set`), then a global limit of 25 for planks (the service's setter): the local recipe kept 15 and the global limits read 25 on both; back to the global limit: 25 on both. The limit panel's lock pressed on the guest: Planks' limit local on both. The saved limits loaded (`LoadLimits`): done by the host.
- **C-05, ingredients.** In the ingredients menu, Reeds allowed for Fabric, then Wood disallowed for Planks: the same on both, and the workstation's 5 wood went back to the main storage (the host's option to take a disabled good out is on), on both.
- **C-05, a house's places.** Two places locked and one unlocked on the shelter: one locked place on both.
- **C-06, deliveries.** The woodcutters' camp's wood delivered once, then always: `constantDeliveryForced` on both, the once-only flag cleared.
- **C-06, goods taken out.** The workstation's 4 copper bars taken out from its ingredients panel on the guest: none left in the workstation, on both.
- **C-06, the main storage.** Wood's limit set to 40 and switched on, wood tracked: the same on both (the new `storagePrefs` part, from the profile's meta).
- **C-06, the haulers.** Hauling products switched off from the warehouse's panel; the haulers' priority for workshops' products set to 2: the same on both (the new `prefs` part).
- **C-07, trees.** 14 trees marked with one drag of the harness's `trees_mark` on the guest: one request (13 merged into it), marked on both maps. 6 unmarked, and the harness's `glade_path` marking the 4 trees to a glade: the same on both.
- **C-07, deposits.** A mushroom deposit's priority set to 3 and every flax deposit's to 2: the same on both.
- **Nothing a guest does changes its own state.** After each action all 30 parts equal; the second run's 400 checks passed with **no repair**; the host refused none of the guest's requests. No warning or error from this mod in either log.

Found and fixed on the way:

- **Two quick clicks on a priority counted once.** A guest's click asked for the new priority as a value, worked out from its own state, which the host's had not reached yet. Now a step.
- **Marked trees not found.** A frame's marks reached the host as one flat list of numbers instead of a list of fields (`new JArray(JArray)` is Json.NET's copy constructor), so the host found no tree. The same mistake was in a road placed through the build menu's placing (never reached by a click). Both built with an initializer now.
- **A guest's panel showed its old values.** Most panels read their building's state only as they are shown, so a guest's click seemed to do nothing until the panel was opened again. Now the open panel is shown again after the host has done it (`GuestPanels`).

Not checked:

- A fishing hut's bait, an institution's goods, a lake's priority, nets and goods: this map has no lake and the settlement no institution.
- A real mouse, and the modifier key's paths (an ingredient's priority with the modifier, a delivery always with the modifier): every action was a handler called by a tool.
- The recipe limit field typed into by hand (its text kept while focused).
- The haulers' priority panel and the ingredients menu were called while closed (`includeInactive`): their own drawing after the answer was not looked at.

## 2026-11-30: placing, building and workers from a guest (C-02, C-03, C-04)

Game 1.11.5R, mod 0.1.0, Direct transport, port 7790. Host instance 2 on `MCP Test Tutorial` continuing its settlement (Royal Woodlands, Forest Map 04), guest instance 3 on `MCP Test 2`, joined in the settlement. Two runs (the second a new build: farm fields' grass, the test aid for turning and removing resources). Every action on the guest through the harness's tools with `{force: true}`, which act through the game's own handlers; the host paused but for building the camp.

Seen:

- **C-02, placing.** On the guest a Woodcutters' Camp (rotation 1) and a Shelter placed (`build_place`): each asked of the host, placed there by its own code, and shown on both **under the same ids** (202, 203), field and rotation; the guest's plan stayed as a ghost until the host's site came (`guest_actions`: ghosts kept 2, arrived 2). All 30 parts equal. Screenshots of both the same.
- **C-03, roads and farm fields.** A path dragged on the guest (`road_place`): 12 fields asked at once, laid by the host, ids 204 to 215 on both. Farm fields over a patch of grass (`field_place`): 11 fields, ids 216 to 226 on both. All parts equal.
- **C-03, priority.** A shelter site's priority set to 3 and every farm field's to −2 (`build_priority`, one and `{all}`): `constructionPriority` the same on both.
- **C-03, moving.** The shelter moved from 64,67 to 70,59 with rotation 1 (`build_move`, the game's mover): its copy stayed as the ghost at 70,59 until the host's move came, then the shelter stood there on both; the guest's storage untouched (its paying skipped). All parts equal.
- **C-03, removing.** The camp and one path field removed (`build_remove`, the game's question answered on the guest): removed by the host, gone on both.
- **C-04, workers.** A camp placed from the guest and built by the host's builders at 3x. On the guest: one worker assigned (the host picked villager 195, the one the guest's slot would have picked), two more into slots 1 and 2, slot 1 freed, the woodcutters' button's three clicks (remove one, add, remove all), all three slots filled again and "all out": after each the camp's workers the same on both. 7 workers, 4 releases and 1 all-out asked, none refused, none unanswered. All parts equal.
- **C-03, turning and mirroring in place** (the second run; `test_building_action`, the game key's checks then its mover, as the harness has no tool for it): a camp placed from the guest turned to rotation 1, then mirrored: the same rotation and mirroring on both, all parts equal.
- **C-03, a deposit removed.** A mushroom deposit at 73,65 removed from the guest (`test_building_action {remove_resource}`, the destruction mode's click): the game's question "Are you sure?" opened on the guest and was confirmed there (`decision_answer`), the host removed it, gone from both maps. No lake or spring on this map to try.
- **The host's refusals.** The host and the guest placed a Shelter on the same spot at once: the host's own went first and the guest's was refused, "Place a building: it no longer fits there" in the guest's news, its ghost gone. Two assignments to the same slot at once: the second refused, "Assign a worker: that place is taken".
- **Nothing a guest does changes its own state** (C-01's check, again): over both runs every part equal after each action; the second run's 301 checks passed with **no repair**. An action not shared yet is still refused: 9 trees marked on the guest, each refused by name, nothing changed. No warning or error from this mod in either log.

Found and fixed on the way:

- **Grass through a guest's farm fields.** A building made on a guest by R-06 (the game's restore) never told the views that listen for a building placed, so the grass under new farm fields stayed (the host's fields bare, the guest's grassy, their state the same), and the footprint and placing dust were missing; a removal never showed the grass again. Now `GuestObjects` tells those views (`ViewEvents`), and the footprints' and placing dust's controllers run as views. Seen in the second run: eleven farm fields laid from the guest, as sites and once built, the same on both screens (posts and rope, then tilled earth, no grass).

Not checked:

- A real mouse: every action was the harness's (the guest's build menu's pointer, its rotation keys and the mover's pointer not driven).
- Placing several buildings in one go with the continuous-construction key, and a slot's race swap through the radial menu (the harness swaps by its own order: release, then assign; this settlement had only Lizards free).
- A lake's or spring's removal (none on this map), a move refused by the host, and a ghost on screen (each lasted under a second: seen only in `guest_actions`).

## 2026-11-30: the same picture, joining a running settlement, a guest's actions (L-02, L-03, C-01)

Game 1.11.5R, mod 0.1.0, Direct transport, port 7790. Host instance 2 on `MCP Test Tutorial`, guest instance 3 on `MCP Test 2`. Five runs. In the first two the host continued the settlement grown for R-14, which was lost to the Queen's impatience during the long runs at 3x: both games showed the same "You Lost" screen (the guest's from the host's state). Its loss had not been saved (the result screen's button saves it), so the third run abandoned it on the test profile (`settlement_abandon`, `result_continue`) and the host, back on its world map with the guest joined, embarked a new settlement (`world_embark`: Royal Woodlands, Forest Map 04).

Seen:

- **L-02, the same picture.** In the new settlement (generated by the host, loaded by the guest) both games seeded 6,260 objects' looks alike. Screenshots of the same spots on both, with the camera at the same field, show the same forest tree for tree (variants, sizes, places, turns) and the same deposits and flowers. Before this, a deposit's, lake's or spring's variant and every tree's, ore's, deposit's, lake's and spring's scale, offset and turn were drawn from unseeded generators on a load.
- **L-03, joining a running settlement.** The guest joined the host's settlement 40 s (old settlement) and 80 s (new) after the host had entered it alone: loaded from its menu with the host's state, every part whole on its ready report, **all 30 parts equal**. It left from inside the settlement, was back on its own profile, and joined again while the host played on (80 game seconds later): all 30 parts equal.
- **C-01, the request round.** On the guest (the harness's tools, which act through the game's own handlers): a woodcutters' camp put to sleep, woken, its mode set to "only marked" and its wood recipe switched off. Each was asked of the host, done there, and shown on both (the camp asleep, then awake, its mode, the recipe off on both). 4 asked, 4 done by the host, none refused, none unanswered.
- **C-01, refusals.** On the guest: a worker assigned, trees marked and a blueprint picked were refused with "Only the host can assign a worker for now.", "… mark trees …", "… pick a blueprint …" in the guest's news, with the failed sound; nothing happened on either game.
- **C-01's check: nothing a guest presses changes its own state.** With the host paused, after each of the guest's actions and after opening every building's panel, the recipes and trends popups, and reading picks, orders, the trader, payments, hostility, the forest mysteries, resolve, needs and effects: **all 30 parts equal each time**, 304 checks passed, **no repair**. All 151 guarded methods were found in this game (none missing). No warning or error from this mod in either log.

Found and fixed on the way:

- **A guest stuck in the host's settlement.** A guest that left the session from inside the settlement stayed in it, on the session profile, and could not join again ("could not connect"): it was taken back to its own profile only from the menu or the world map. Now from a settlement too, by way of the main menu.
- **The blueprints' popup wrote the guest's state.** Showing its options asked each offered building's recipes, which the game stores in the state the first time (`RecipesService.GetRecipesFor`): the guest's buildings part differed until a check put it right. On a guest the recipes are now answered from the game's data without storing.

Not checked:

- A drop and the connection's recovery (only a leave and a new join), a join in year 2 or later of a settlement (the long one was lost before).
- The pick of a cornerstone, newcomers, an order's tracking and an order slot's options on the guest: the new settlement had none waiting, so the harness acted on nothing. Drawing an order slot's options is known to write the guest's orders (not guarded: V-05).
- A real mouse: every action was the harness's, through the game's handlers.

## 2026-11-30: news and alerts, checks, size and speed (R-12, R-13, R-14)

Game 1.11.5R, mod 0.1.0, Direct transport, port 7790. Host instance 2 on `MCP Test Tutorial` continuing its saved settlement (Royal Woodlands, year 3 Storm), guest instance 3 on `MCP Test 2`, joined at the host's menu, the hold kept until the guest was in. Five runs; both copies in the background at about 4 frames a second throughout (the desktop locked), so a frame's numbers below are of such frames.

Seen:

- **News (R-12).** A villager made to leave and one killed on the host (the game's console): the guest's news showed "A Beaver (Woodcutter) left!" (cause: low Resolve, pointing at the woodcutters' camp) and "A Human (Builder) died!" (cause: Command), as the host's; screenshots of both alerts lists the same items. Over the runs 2, 8 and 11 items reached the guest, none lost or dropped.
- **Alerts (R-12).** The guest's alerts are its own monitors' over the host's state: "Choose a blueprint", "Choose a cornerstone", "Newcomers are waiting" on both (in another order on the guest: equal alerts are listed in the order each game's monitors added them).
- **An order's completion and the Storm's start (R-12's check).** The game posts no news for either (the host's news log has none): it shows them through views. The guest heard both as the host's views did (the harness's event log on both: the order picked and completed, the reputation, the blueprint to pick, "Season: Storm"), in the same order.
- **Checks (R-13).** In the first run 96 checks passed and none failed before anything was touched. Five parts were then changed by hand on the guest (`test_state_damage`: reputation, a good's amount, hostility points, a perk removed, a building put to sleep): **all five put right within 12 s** (5 repairs counted, one per part), no loading screen, then all 30 parts equal. Done again on the sliced checks of the last builds (buildings, effects and goods; then all five): put right each time.
- **A real difference found.** In ten minutes at 3x, 1,697 checks passed and one difference of the map was found and put right (not made by hand; what differed is not known: the check sends the part whole without saying).
- **A larger settlement (R-14).** The settlement grown on the host by the game's console: 60 villagers spawned (61 to 63 over the runs), 20 buildings placed (two Lumber Mills, two more woodcutters' camps, sixteen shelters), the workplaces staffed: 25 buildings and 5 automatons. Run at 3x for ten minutes, twice: before the tuning and after it. Autosaved by the host, so the later runs started from it.

| Ten minutes at 3x, 61 to 63 villagers | before | after |
|---|---|---|
| Host sends | 10 to 13.7 KB/s | 8.9 to 13.6 KB/s |
| Host's sync time | 15 to 26 ms a second | 16 to 24 ms a second |
| Host's worst sync frame (most minutes) | 16 to 19 ms | 6 to 10 ms |
| A look at the villagers / the buildings | 5.4 / 3.5 ms | 3.0 / 1.5 ms (a third each) |
| Guest's sync time | 4 to 10 ms a second | 2 to 10 ms a second |
| Guest's worst sync frame (most minutes) | 10 to 15 ms | 4 to 9 ms; 2 to 10 ms on the last build |
| Guest's check of the trends, villagers, map | 8.5, 9.3, 6 ms (as measured after the first slicing) | 4.3, 2.6, 1.1 ms (the last build) |

- **Paused after each run: all 30 parts equal.** No warning or error from this mod in the host's log; on the guest one, in the fourth run (below), none in the last.
- The last two runs stopped 53 game seconds in at the same autopause of the host's both times, so they ran mostly paused: they checked the last builds' checks, repairs and costs, not ten more minutes at 3x.

Found and fixed on the way:

- **Frames that did everything.** Parts of the same interval were looked at in the same frame: one frame in a second carried all the host's looks. The looks now stop after 3 ms a frame (1,273 to 2,571 looks waited a frame in ten minutes) and start staggered.
- **The two large parts read whole each look**, and a check that hashed a large part whole on the guest: now read and checked a slice at a time, and the hash takes no text of the values. See `docs/SETTLEMENT-SYNC.md`, Size and speed.
- **A fingerprint artefact**: once `actors` differed at the start with equal values: the comparer wrote a rotation's computed `normalized` on one game and left it out on the other (the last bit of a float decides). Fingerprints now leave vectors' computed members out.
- **An automaton's tasks** could not be restored once on the guest (its task named a camp's production the buildings part had not brought yet: the two parts now come in different slices). A restore that fails is now tried again at the next write of the actors, and only a second failure is a warning. In the last run the race came twice and both retries restored the brains (`brainsRetried` 2, no failure, no warning in either log).

Not checked:

- A real frame rate: both copies ran in the background at about 4 frames a second, so how a frame of a 60-frame game is affected is inferred, not seen. Single frames of 40 to 66 ms still came every few minutes on both, with single looks of tiny parts at 40 to 50 ms in them: garbage collections (the JSON allocates).
- A settlement of a hundred villagers or more, a late one with its glades opened; the bytes over the internet.
- News in another language than the host's: the texts come in the host's.

## 2026-11-30: panels, effects, orders, blueprints, newcomers (R-09, R-10, R-11)

Game 1.11.5R, mod 0.1.0, Direct transport, port 7790. Host instance 2 on `MCP Test Tutorial` continuing its saved settlement (Royal Woodlands, year 3 Clearance, 5 villagers; 3 blueprints, a cornerstone pick and newcomers waiting, 8 order slots to pick), guest instance 3 on `MCP Test 2`, joined at the host's menu, the hold kept until the guest was in. The host acted through the harness and the game's console (`test_command`). Three runs from the same save; the first found the faults below, the second and third ran on the fixed builds.

Seen:

- **The start.** The 13 new parts (effects, hooked and dynamic effects, the institutions' effects, cornerstones, forest mysteries, hostility, blight, content, statistics, orders, blueprints, newcomers) sent whole and written with the others: all 30 parts equal while held.
- **Effects (R-10).** On the host a cornerstone picked (Large Berry Baskets), two random perks added (`effect.randomPerks 2`), hostility raised by 250 (`hostility.add`, level 0 to 1) and a second cornerstone (Master Blueprint, which unlocks three camps and slows gathering): the guest's perks bar showed the same 6, then 9 perks in the same order, `effects_status` the same text, `hostility_status` the same level, points and sources, the hostility bar's level 1. The guest's views told: the perks panel, the hostility bar, the season effects HUD, the season rewards button.
- **Through a Storm (R-10's check).** The host run at 3x from Clearance into the Storm and two minutes on (`time_run`): both calendars turned together, the season effects HUD showed the same four forest mysteries on both (the Storm's penalty, Fog at hostility level 1...), the perks bar and the hostility bar the same; paused at the Storm's start and two minutes in, **all 30 parts equal**. No warning or error from this mod in the guest's log.
- **Orders (R-11's check).** An order picked on the host (Basic Logistics: 35 paths) ran on the guest's orders as on the host's; a path of 11 fields laid on the host and built: the guest's objective said 11/35 as the host's. The order completed on the host (`debug.orders`, delivered): completed on the guest, its reward's perk on the guest's perks bar.
- **Blueprints.** A blueprint picked on the host (Lumber Mill): the guest's reputation reward button counted 2 waiting, and (second run) the Lumber Mill was in the guest's build menu marked new, its category highlighted.
- **Newcomers.** Taken on the host: the guest's newcomers had gone too (8 villagers on both); brought again (`newcomers.arrive`): waiting on both.
- **The trader's offers.** A trader brought on the host: `trader_status` the same on both, offers included.
- **Panels (R-09).** A Lumber Mill built on the host (`debug.construction`), staffed, two of its recipes switched off and the planks' local limit set to 40; a camp's mode set to "only marked": the guest's panel showed the same recipes on and off, the same limit, the camp's mode; the workshop's worker read the host's task ("Producing", "Going to the workplace" paused); screenshots of the Lumber Mill's panel the same on both, with the marker over it.
- **Paused after each step of the second and third runs: all 30 parts equal**, the third in the Storm. No warning or error from this mod in either game's log in the third run.

Found and fixed on the way:

- **The build menu.** A blueprint picked on the host reached the guest's state but not its build menu: the menu draws the content service's own list of buildings, made at the load and kept beside the state. The `content` part's hook now makes that list again from the state (and marks a new one new).
- **A workshop's workers.** On the guest the two Lumber Mill workers read "Thinking": restoring their brains threw (10 times): their behaviour had been set up before their workplace existed on the guest, so its production task held no workshop; the failed restore left empty places in the brain's stack, which broke every later restore. The behaviour is now set up anew at each restore, and a stack that cannot be restored whole is left empty and counted.
- **Hostility's fingerprint.** Paused, `hostility` differed with the same values: the effects' new source was added to the dictionary of sources in another slot on each game. Fingerprints now take every dictionary in the order of its keys.
- **The forest mysteries in force** (seen in the second run, fixed for the third): the hostility service keeps them in a list beside the state, made again only on its own level change: on the guest Fog did not act in the Storm (the harness's `forest_mysteries`), though the HUD showed it. The hostility hook now makes the list again; in the third run, in the Storm at hostility level 1, `forest_mysteries` read the same on both.
- **An automaton's task** (second run, fixed for the third): a camp's automaton read "Going to a gathering node" on the guest and "Idling" on the host with equal state: automatons' brains were never restored from the host's task stack. They are now, as villagers' are; in the third run the camp's automaton and villager read the host's tasks ("Gathering", "Going to a gathering node"), 140 brains restored, none failed.

Not checked:

- A glade event's progress (none within the settlement's reach), a payment, the blight's cysts on a building (no rain engine; `blight.addCysts` changed nothing seen), a hooked effect's progress in a perk's tooltip, an order failing on its timer.
- The host's alerts ("choose a blueprint", "newcomers are waiting") and the small markers over its hearth and shelter in the Storm are not on the guest's screen (R-12).
- A guest pressing any of it: its own picks, orders and recipes still change only its own game (C-01 on, V-01 on).

## 2026-11-30: what R-06 to R-08 had not seen: a move, deaths, automatons, the trader, the panels

Game 1.11.5R, mod 0.1.0, Direct transport, port 7790, as the run below (host `MCP Test Tutorial`'s settlement, guest `MCP Test 2`), the host acting through the harness and the game's own debug console (`test_command`). Three runs; the last on the final build.

Seen:

- **A building moved.** The harness had no tool to move one: `build_move` was added to it (ATS_MCP), which runs the game's own mover (the move paid, the original lifted, a copy checked with the game's placing check, the mover's finish) with the field given instead of a click. A finished shelter moved on the host from 62,60 to 59,57 (and back in the last run) was made again on its new field on the guest; a move onto the hearth was refused and the shelter stayed on both.
- **A death and a leaving.** `villager.kill 1` and `villager.leave Beaver 1` on the host: both villagers went from the guest, counts per species equal (3 left). The host's news said "A Human (Builder) died!" and "A Beaver (Woodcutter) left!"; the guest's news has neither (R-12).
- **Automatons.** `effect.add "Spawn Storage Automaton"` and `"Large Automaton in All Woodcutters"` on the host: a hauler cart and a large woodcutter automaton made on the guest and moving there with the host's. The first try failed for the cart (its view lacks the model parts the game's hide expects): it is now shown and hidden by its renderers.
- **The trader.** No trader is a walking character in this game: a visit is trade state, shown at the trading post. The `trade` part was added: `trader.arrive` on the host (a trading post built first) and the guest's trader status said the same trader was there with the same time left (79 s), its portrait over the trading post (the views told of the arrival: the trading post, the trader's panel, the trader indicator); `trader.leave` and both said it had gone, the next coming.
- **The panels.** With both paused, the hearth's, the camp's, the shelter's, the trading post's and the warehouse's status read the same on both (`building_status`); screenshots of the hearth's panel (fuels, sacrifices, hearth level) and the shelter's (residents 3/3, the same names) identical. The camp's panel showed the workers' tasks from the guest's own frozen brains ("Going to a gathering node" where the host's were "Gathering"): a villager's brain is now restored from the host's task stack when it changes (14 restored in the last run), and one of the two workers then read the host's task; the other still read "Going to a gathering node" with its task stack equal to the host's (that task's words come from more than its saved state). The camp's "Effects & Perks" differs (R-10).
- **Paused at the end of the last run**: every part this mod sends equal, the trade part included; only effects, stats and hostility differ (R-10).
- No error or exception from this mod in either log.

Not checked:

- Ore, a lake or a spring used up (none ran out); a tree that grows; one of the game's NPCs (made by an effect: none in this settlement).
- A workshop's recipes and their progress (none built), a camp's mode changed on the host and seen on the guest's panel.
- A guest placing or moving a building itself: it still happens on its own game only (C-01 to C-03 send it to the host).

## 2026-11-30: buildings, the map, villagers (R-06, R-07, R-08)

Game 1.11.5R, mod 0.1.0, Direct transport, port 7790. Host instance 2 on `MCP Test Tutorial` continuing its saved settlement (Royal Woodlands, year 3 Drizzle, 5 villagers, a woodcutters' camp, the warehouse and the hearth), guest instance 3 on `MCP Test 2`, joined at the host's menu; the host pressed Continue with the hold kept. Both copies in the background at about one frame a second (the desktop locked). Four runs: the first found the faults below, the last ran the whole check on the final build.

Seen (the last run unless said):

- **The start.** Every part sent whole as the guest reported the settlement loaded (the map 163 KB deflated, the buildings 1.6 KB, the actors 1.4 KB), and written: `mp_compare` equal, all 30 parts, while held.
- **Buildings (R-06).** On the host a shelter, a second woodcutters' camp and a path of ten fields placed (`build_place`, `road_place`): each appeared on the guest as a site, its scaffolding following the host's progress, and was made again finished when the host's finished (14 made, 12 made again). The shelter demolished on the host (`build_remove`) went from the guest (8 removed with the felled trees). `buildings_list` the same on both; screenshots of both the same.
- **The map (R-07).** The woodcutters cut the two trees of the path to a glade (`glade_path`, the camp staffed): on the guest the same trees fell with the game's animation, the glade opened (its fog gone), and its flax and deposit were shown available (3 unlocked; in the first run they stayed hidden: fixed). The host's autopause for a glade paused both. `world` equal paused.
- **Villagers (R-08).** On both screens the same villagers walked, cut and carried at the same places, a moment apart (the guest plays them about 0.44 s behind: samples 0.26 s apart at that frame rate). Newcomers taken on the host (`pick_newcomers`: a Beaver and the settlement's first Lizard): both arrived on the guest, and its species bar added the Lizard's row (in the second run it did not: the game adds it on its race-revealed event, now raised to the views). Counts per species equal (2 Humans, 4 Beavers, 1 Lizard). **Paused, `actors` equal: every villager's position, rotation and task stack the host's.**
- **Paused at the end**: every part this mod sends equal (objectives, calendar, goods, trends, map, buildings, actors, conditions, the clock); the 5 that differ are later items' (effects, stats, newcomers, hostility, seasonal effects: R-10, R-11).
- **Cost on the host** (each part's look): the map 1.2 ms (the trees 0.85 ms compared by their values, the glades 0.07 ms read only when their signature changed; 20 ms once, on the look the glade opened), buildings 0.8 ms, actors 0.6 ms, trends 0.9 ms; single looks up to 38 ms for trends and actors. In the first run, before the trees were compared by their values, the map took 90 ms a second, then 30 ms with the other members read together.
- No error or exception from this mod in either log.

Found and fixed on the way:

- A villager putting a good away on the guest failed: the game releases the carried item under the good its state names, which the host's state had already changed. The item is now released under the good it was.
- The glade indicators added the glade's exploration to the guest's state when told of the opening, so the guest had it twice: they are no longer told (the host's comes with the map).
- A failing hook made the part ask for itself whole again and again: a hook's failure is now counted apart and leaves the state as written.
- `lastUpdate` and the task stacks were left out of the actors at first, so `actors` differed: both are sent now (a stack written as the list it is saved as).

Not checked:

- A building moved (no harness tool), a death, a villager leaving, automatons, traders (R-11), fire, ore and a lake or spring used up.
- A building's panel and indicators on the guest (R-09): a camp on the guest still shows the game's "no workers" marker where the host's has workers.
- A large late settlement (R-14): hundreds of buildings and villagers.

## 2026-11-30: one clock, the state's transport, goods (R-03, R-04, R-05)

Game 1.11.5R, mod 0.1.0, Direct transport, port 7790. Host instance 2 on `MCP Test Tutorial` with its saved settlement (Royal Woodlands, Forest Map 02, year 1 Clearance at game time 305), guest instance 3 on `MCP Test 2`. The host started at its main menu, hosted, the guest joined, the host pressed Continue with the hold kept; the guest followed. The desktop was locked, so both copies ran in the background at about one frame a second (a game second took several real ones at 1x).

Seen:

- **The start.** As the guest reported the settlement loaded, the host sent the five parts whole (`gameObjectives`, `gameplay`, `goods`, `buildingGoods`, `trends`, 185 to 654 bytes each deflated) and the guest wrote them; `mp_compare` equal, all 30 parts. The host's clock reached the guest held (speed 0) at the same time, 305.35.
- **One clock.** Released and at speed 2, both clocks read the same time and season progress at each look. Paused on the host: both paused at the same time to the thousandth. `mp_compare` then: `gameObjectives`, `gameplay`, `goods`, `trends` and `engine` (time and id counter) equal; the five other parts that differed (buildings, actors, stats, trade, newcomers) are later items'.
- **A year at mixed speeds.** The host at 1, 2, paused, 1.5, 3, then the harness's 8x (`time_fast`) for 200 s: from year 1 Storm through year 2 to year 3 Drizzle (game time 481 to 1,210). At every look the calendars matched (year, season, quarter, progress); at 8x the guest, held to the game's 3, fell more than 1.5 s behind and jumped to the host's time 4 times. **Paused at the end, every synced part equal.** The host's autopause at the Storm's start paused both (its option), and the guest's own autopause did nothing.
- **Nothing else moved on the guest.** The guest's settlement at game time 529 against itself at 1,210: only `engine`, `gameplay`, `gameObjectives`, `trends` and `goods` changed. With its clock running for 680 game seconds, no other part of its state changed (R-02's gates hold with time passing). 14 season or quarter changes of its calendar view skipped, waiting for the host's.
- **The views.** On the guest the calendar's icon and year changed with the host's (Storm, then year III Drizzle), the reputation bar was told 353 times in the first minutes, the time scale buttons 45; the season's music, post-processing, forest animation and season effects HUD were told of each season. Left out, as they would change the state: 14 simulation listeners (cornerstones, payments, resolve, the season effects, trade, the villagers' weather...), the autopause and the Corsair controller (`state_sync {detail}`). Screenshots of both at the end: the same goods bar, year III, Drizzle, reputation and impatience bars.
- **The transport over the run.** 1,040 versions of the objectives, 21 of the calendar, 69 of the main storage, 95 of the buildings' goods, 142 of the trends: every one written on the guest, none out of step, none failed. Bytes from the host for the whole run: 127 KB objectives, 71 KB trends, 19 KB buildings' goods, 10 KB main storage, 3 KB calendar; the clock 2,187 packets.
- **Goods hauled.** A woodcutters' camp placed and staffed on the host (`build_place`, `workers_assign`, `camp_mode None`): wood went from 0 to 68 over the year, then 68, 78, 70 in a last minute at 3x, the guest's main storage the host's at each look (`settlement {dump: "goods"}`); `goods_status` on both the same for every good, with the same made and used per minute (the trends). The main warehouse's panel opened on both (`building_open`): the same numbers. The camp itself is not on the guest (R-06): 94 changes of its goods skipped.
- **Only the host pauses.** The guest's pause key (`clock {key: "switch"}`, as the key does): refused with the failed sound and "Only the host pauses and changes the speed." in the guest's alerts and strip (screenshot); the host's clock untouched. With the host's setting on (`clock {guestsMay: true}`): the guest's pause paused both, its speed 3 set both to 3, pause and unpause went back to 3 (the speed an unpause returns to comes with the clock). Four asks, four done by the host.
- **The host's game menu** opened with its HUD button (`ui_click`): the game ran on at 3x on both, the menu's lock and its popup's own pause left out (`pausesSkipped`). Closed with Back.
- No error or exception from this mod in either log.

Not checked:

- The trader's panel and the feedback screen on the host in a session (no trader came; the same patch as the game menu), and the host losing focus (the desktop was locked, so no focus change came: `pausesSkipped` counted none).
- A real key press and the HUD's speed buttons by hand (the test aid calls the same code as the key).
- A guest on another computer (latency: a guest's clock would run a round trip's half behind, corrected), more than one guest.
- The goods of a building the guest has (only the main warehouse and the hearth were shared: the hearth holds no goods collection), and a good discovered on the host for the first time while the guest watched (wood had been discovered before).

## 2026-11-30: a guest's game decides nothing (R-02)

Game 1.11.5R, mod 0.1.0, Direct transport, port 7790. Host instance 2 on `MCP Test Tutorial` with its saved settlement (Royal Woodlands, Forest Map 02), guest instance 3 on `MCP Test 2`. The host started at its main menu (`MP_HOST_MENU=true`), hosted, the guest joined, the host pressed Continue with the hold kept: the guest followed, and the two settlements were equal (`mp_compare`). Fingerprints of both taken there (`mp_snapshot`).

Seen:

- **The gates.** On the guest 81 update subscriptions of 29 kinds held back (`guest_gates {detail}`, the list in `SETTLEMENT-SYNC.md`): every villager's brain and update, the buildings' update, the game clock, the effects and events controllers, and every simulation service; input, sound, texts, the time scale and the views running.
- **Five minutes of the host.** The hold released, the host's speed set to 3x (`time_set`); its game time went from 5.2 to 350 in five minutes (the copy in the background ran at a low frame rate, so the 3x setting gave about 1.15x of real time), through the season's change from Drizzle to Clearance. Its settlement changed (`buildings`, villagers, goods...). **The guest's fingerprints were those of its load at 1, 3 and 5 minutes: all 30 parts equal**, its game time 5.2 and its clock running (not paused). On screen: the villagers standing at the hearth, rain falling, the HUD up.
- **No error** in the guest's log but the game's own `OperationCanceledException` of the menu at start (seen before).
- **The control.** `guest_gates {enabled: false}` for 20 s: 8 parts of the guest's settlement changed (buildings, actors, stats, engine, objectives, trade, newcomers, trends), its time 18.7; gates on again.

Not checked:

- A large late settlement (more kinds of building, events, rainpunk, trade routes): the gates are by type and namespace, so its other updaters should be caught the same way, but they have not run.
- The guest pressing anything in the settlement (C-01).
- Real 3x play: the background copy's frame rate held the game below the setting.

## 2026-11-30: into the host's settlement (W-04, L-01, R-01)

Game 1.11.5R, mod 0.1.0, Direct transport, port 7790. Host instance 2 on `MCP Test Tutorial`, guest instance 3 on `MCP Test 2`, joined with `join` (the buttons were seen in the runs before).

Seen:

- **A new settlement.** The host embarked from its world map (`world_embark`, Royal Woodlands, Forest Map 02, field -2,2). Once its settlement was up, it sent its world with the settlement's state (4,270,040 bytes, 403,926 deflated); the guest went to the main menu, changed to the session profile and loaded it the way the game's Continue loads a saved one, and stood in the same settlement. Its fingerprints (before the rounding below) differed only in two parts: each villager's rotation in its last float digits, and `engine.unscaledTime`. In that run the hold's and the host's phase packets were not sent (the new service's `Update` hid the framework's, which sends the queue): fixed.
- **The host leaves, the guest follows.** The host's Save and Quit to the main menu: the guest left the settlement for the main menu and loaded the host's world map. Its strip said the host was in the main menu, and its notice "The host is in the main menu: you wait here on their world map."
- **The host's saved settlement continued, with the hold.** Both copies restarted, the host at its main menu, the guest joined (its strip: the host is in the main menu). The host pressed Continue (`menu_continue`), with `settlement_hold {keep: true}`: its clock was held as its settlement came up; the guest followed, its clock held too, and told the host; the host waited for nobody. **`mp_compare`: equal, all 30 parts, the same hash** (the camera, each player's own, apart). `settlement_hold {start: true}`: both clocks ran (time 2.3 and 2.5 six seconds later). The Save and Quit again: the guest followed out.
- **One building on the host alone.** With both held, a shelter placed on the host (`build_place`): `mp_compare` named `buildings` (`houses:209` only on the host) and `engine` (the id counter: 207 on the guest, 209 on the host).
- No exception from this mod in either log. In the first run, five `NullReferenceException`s of the world map's views on the guest: it changed profile with the world map on screen; it now goes to the main menu first, as the game's own profile change does, and they did not come back.

Not checked:

- The hold with a new settlement (seen with a continued one), more than one guest, a guest who never loads ("Start without waiting" was pressed through the tool, not in the window).
- A guest joining while the host is in a settlement (the snapshot carries the settlement now, L-03).
- Anything after the start: the guest's game runs its own copy of the settlement from there (R-02 onwards).

## 2026-11-30: who may join (W-06)

Game 1.11.5R, mod 0.1.0, Direct transport, port 7790. Host instance 2 on `MCP Test Tutorial` (on its world map), guest instance 3 on `MCP Test 2` (at the menu). The Steam account owns both DLCs (Keepers of the Stone, `Frogs`; Nightwatchers, `Bats`), so both copies do.

Seen:

- **A different mod list refused.** The guest started with one more real mod (`JamesGames-EverythingsMoveable` 1.1.0, through `MP_GUEST_PLUGINS`), the host with the API only. The guest pressed Multiplayer and Join: the host refused it, and the guest's screen said "Could not join: the host refused the join: the other mods differ (only you have ATS_EverythingsMoveable 1.1.0): everyone in a session needs the same mods." Join could be pressed again. The host counted one refused join. (The first run said the same in other words; reworded and seen again.)
- **A guest without the host's DLCs.** Both copies restarted with the same mods. On the guest, `test_dlc {owned: "None"}` made the store answer as if it owned no DLC: the game's own check answered false for both on its own profile. Joined by the buttons: the host's log said the guest's game lacked Frogs and Bats; the guest's said it showed the host's DLCs, lent both. On the host's world map the guest's game answered true for both, **no DLC downgrade** (the game's popup never came up, no "downgrade detected" in the log), and the world hash was the host's (`f2c4d37de8e80d2c`).
- **Back home.** The test aid put the store's real answer back, the guest left: on its own profile, its own DLCs, no downgrade, its own world (`650a5add484b94ce`).

Not checked:

- A real player who lacks a DLC (one Steam account owns both): the test aid sets the flag the store's answer sets at start, so the game's code is the same from there, but the store's own answer was not varied.
- What a guest without a DLC sees of it on screen (only the game's answers were read), and a settlement with DLC content (none is shared yet).
- A different game version or mod build refused: the same code as the mod list, not run.

## 2026-11-30: the Multiplayer card and screen (U-01, U-02)

Game 1.11.5R, mod 0.1.0, Direct transport. Both copies started at the main menu: host instance 2 on `MCP Test Tutorial`, guest instance 3 on `MCP Test 2`. Port 7790 (7777 was held by a Tales of the Shire copy again); the guest's Join field set to `127.0.0.1:7790` beforehand (`configure {joinAddress}`), the only tool used besides pressing buttons.

Seen:

- **The card**: a fourth card, second in the row after Play, "Multiplayer" in the game's card font; the Options card's picture with two species crests over its medallion. Made again at each menu load (the start's reloads, the guest's profile changes).
- **The screen**: the menu's Profiles popup's frame, header and close button, its rows copies of a profile slot: Your name, Host a session (this computer's port), Join the host at this address, a status line. Opened by the card (`ui_click "Multiplayer"`), closed by its Back (`popup_close`, through its close button's `BackableButton`, as Esc does) and by its close button. The harness lists it as a tracked popup with the Back key.
- **A failed join**: the guest pressed Join with no host: the screen said "Could not join: … no answer from that address …" and Join was pressable again.
- **Host**: Multiplayer, Host on the host's menu: the room opened at `192.168.68.108:7790` and the host's game went to its world map; the strip there says "Hosting a session at …".
- **Join**: the guest pressed Join again in the same screen: its status line followed the join ("Loading the host's world map…"), then the guest stood on the host's world map. **Both copies on the same world map, hash `f2c4d37de8e80d2c`**, both listing Host and Guest. The guest left (tool) and was back on its own profile at the menu (its own hash `650a5add484b94ce`), with the card there.

In the guest's log, not from this mod: a `NullReferenceException` in the game's `MenuMapGenerator.SetUpCamera` while the menu reloaded for the profile change, and a `MissingFieldException` for `RacesHUD.slots` from a patch of the API mod on `RacesHUD.SetUp` (the menu's background map).

Not checked:

- The card and the screen with the real mouse and keyboard: a click, typing in the two fields (the game's own profile-name field, with its `InputFieldKeysBlocker`), a real Esc.
- The screen opening again by itself on the next menu after a join that fails once the profile has changed (`MultiplayerPopup.ReopenUntil`).
- Another language: the screen's texts are English only.

## 2026-11-30: built from its own repository

The mod moved to its own repository with the shared network code as a submodule (`UnityRealtimeNetworkService`), whose three projects are now compiled against this game's UniTask and Unity version, not the other game's. Built and deployed from here, then two copies as before (host on `MCP Test Tutorial`, guest on `MCP Test 2`): hosted, joined (the same world hash on both, `f2c4d37de8e80d2c`), the host's world sent again after a save and loaded, a guest's save refused, the host closed the session and the guest was back on its own profile.

Found on the way: the first try failed with "Could not open port 7777": another game on this computer (a Tales of the Shire copy hosting over the same Direct transport) held the port. The check ran on port 7790 (`mp_host configure '{"port":7790}'`).

## 2026-11-30: two players on the host's world map (M-01)

Game 1.11.5R, mod 0.1.0, Direct transport on one machine. Host: the harness's instance 2 on `MCP Test Tutorial` (level 3, year 4 of a cycle, the town Harness Win). Guest: instance 3 on `MCP Test 2` (a new profile: level 1, year 0, no town). Each copy ran the API, ATS_Control and this mod only.

Seen:

- **Two copies at once.** The game refuses a second copy ("Another instance is already running": Unity's single-instance mutex). With the harness closing the mutex in the running copy first, both ran side by side, each on its own game profile.
- **Host.** `host` from the world map: the room is this computer's address and port (`192.168.68.108:7777`).
- **Join**, from the guest's main menu and, in a second run, from its own world map: the snapshot (the host's `MetaSave.save` 67 KB and `WorldSave.save` 764 KB), the profile change, the world map. Afterwards both games report the same world: seed, year 4, 2 towns, level 3 and **the same hash of the world's state** (`f2c4d37de8e80d2c`); screenshots of both show the same map with Harness Win and the host's currencies. Both list both players. About 25 s from the join to the map.
- **The host's world again after a save** (`test_host_save`, which writes the host's files as the game does after a change): the guest reloaded and matched again.
- **A guest cannot change the world.** A save on the guest wrote no file; `MainController.LoadGame` was refused and the host's world read again; the embark screen opened for a field, and its Embark (through the harness's `world_embark`, the points question confirmed) was refused with "Only the host can embark.", the guest still in sync.
- **Leaving.** The guest left: its game went back to `MCP Test 2` with its own world (the hash it had before joining), and the session's folder was removed. In another run the host closed the session: the guest was told "The host ended the session. You are back on your own profile." and was back on its own.
- **The window.** Its strip at the top right in the main menu and on the world map; opened, it showed the name, port and address fields in the menu and the session's address and players in a session. Host a session, Join the session and Leave the session were pressed by their labels through the harness (which invokes the buttons' handlers) and did the same as the tools.
- **The harness's startup guard** dropped six callbacks of destroyed menu objects on each copy, and both reached the menu.

Found on the way:

- `UniTask.Delay` in the shared relay layer is missing in this game's UniTask (its parameters differ from the other game's): the first join threw `MissingMethodException` after the room was joined. `HostRelayService.WaitWhile` now yields a frame at a time.
- The game's code never reads Unity's old input, so it runs on the new Input System, where an OnGUI window is expected to get no clicks or keys (not checked with a real key: the desktop was locked). The window was rebuilt from Unity UI components.
- Three starts in a row ended in the game's "Loading Error" at the main menu, with and without this mod: the menu reloads at start (the API mod's texts) while the profile loads, and `GameLogo.SetUpImage` of the first, destroyed menu throws when the profile finishes. A race in the game's start, not this mod's; the harness's plugin now drops such callbacks (`StartupGuard`). A player without the harness is not protected: a fix belongs in the API mod.

Not checked:

- A second machine, the internet (a forwarded port), more than two players.
- The window with a real mouse and keyboard: a click reaching the strip and the buttons, typing in the fields, the F8 key. The desktop was locked during the run, so nothing could be pressed for real.
- The cycle's end refused on a guest (the test profile's cycle cannot end yet), a refused join (two different versions), a drop and the recovery.
