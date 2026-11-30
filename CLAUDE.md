# CLAUDE.md

Multiplayer for *Against the Storm*: a BepInEx 5 plugin (`ATS_Multiplayer.dll`, GUID `ATS.Multiplayer`, name `Multiplayer`). Its own repository since 2026-11-30 (it began as a folder of the Tales of the Shire mod's repository, `C:\GitProjects\TOTS_Multiplayer`), on the network code it shares with that mod: the `UnityRealtimeNetworkService` submodule. The goal (the user, 2026-11-28): **one settlement that every player acts on; the world map is shown to every player and controlled by the host** (voting on it is a possible later update).

Where it stands (2026-11-30): a Multiplayer card on the main menu opens a screen to host or join; two players in one session both see the host's world map; a guest whose mods differ is refused with which ones, and the host's DLCs cover its guests; the guests follow the host into its settlement and out again, both starting from the same state (equal fingerprints), after which each game runs its own copy (nothing of a running settlement is shared yet). Nothing of a settlement is shared yet. `docs/TEST-RUNS.md` has what has been seen in the running game.

**`docs/BACKLOG.md` is the plan**: the milestone (Multiplayer on the main menu, a room joined, the world map beside the host, one settlement played, back on the world map), the user's decisions of 2026-11-30 (the host decides and guests sync from it, never a loading screen to put a guest right, votes on four kinds of pick, host-only pause with a setting, Direct and Steam...), my assumptions, what the game's code says about a settlement, and the items in the order to do them. Read its Decisions before designing anything, and do not ask the user again what it already answers.

## Build

```
git submodule update --init                                               # after a clone: the shared network code
dotnet build ATS_Multiplayer\ATS_Multiplayer.csproj                       # compile, no deploy
dotnet build ATS_Multiplayer\ATS_Multiplayer.csproj -p:DeployToGame=true  # also copy the plugin and its DLLs into the mod manager's profile
dotnet build ATS_Multiplayer.sln                                          # the plugin and the three shared projects
```

- The game's assemblies come from `$(ATSPath)\Against the Storm_Data\Managed\`; the deploy goes to `$(ATSProfilePath)\BepInEx\plugins\ATS_Multiplayer\` (the mods live in a mod manager's profile, not the game folder). Both have defaults in `Directory.Build.props`; a git-ignored `Directory.Path.props` beside it overrides them.
- `Assembly-CSharp.dll` is referenced with `Publicize="true"` (private members are public, so an override of a game method that was `protected` must be `public` here). The plugin is `net48`, `LangVersion=latest`.
- The API mod's `API.dll` is referenced from the profile (`$(ATSProfilePath)\BepInEx\plugins\ATS_API_Devs-API\`): the API must be installed there to build.
- `Directory.Build.props` also sets `GameManaged` and `UnityModulesVersion`: the submodule's projects read them (its `Game.props`) and so compile against this game's `UniTask.dll` and Unity version. Only this game needs to be installed.
- A deploy needs the game quit (the DLL is locked while it runs). The deploy puts the mod into the player's own mod manager profile: it does nothing there until a session is hosted or joined.
- No tests. Verification means two copies of the game (below). Say plainly when a change is compiled but not run.
- The plugin's version is `<Version>` in the csproj (`Plugin.PLUGIN_VERSION`). Two games in a session must run the same build of this mod, of the game and of every other mod (`BuildIdentity`).

## Shared code: the `UnityRealtimeNetworkService` submodule

A repository of its own (`C:\GitProjects\UnityRealtimeNetworkService`, github.com/JamesVeug/UnityRealtimeNetworkService), carried here and by the Tales of the Shire mod as a git submodule. Its `README.md` says what is in it and its rules; in short:

| What | Where | How this mod uses it |
|---|---|---|
| Transport contracts (`IRealtimeLayer`, `Packet`, `PacketCodes`, `Result`...) | `UnityRealtimeNetworkService\RealtimeService` | Project reference |
| The host-relay protocol and the Direct transport (UDP, LiteNetLib) | `...\HostRelayLayer`, `...\DirectServiceLayer` | Project references |
| The network framework (`RealtimeManager`, `RealtimeConnectionController`, `PlayerManager`, `RoomManager`, `NetworkEventDispatcher`, `ANetworkService`, `SnapshotTransfer`, the generic network events) | `...\Framework` | Source, compiled into this plugin (`Framework.props`, imported by the csproj) |

- **A change inside the submodule is a change to both mods.** It knows no game: never add this game's types there. Commit in the submodule first, then commit the submodule's new commit here; the other mod takes it when its own submodule is moved forward, and must be built and run then.
- Both repositories are on GitHub since 2026-11-30: this one as `JamesVeug/ATS_MULTIPLAYER`, the shared one as `JamesVeug/UnityRealtimeNetworkService` (`C:\GitProjects\UnityRealtimeNetworkService` is a plain clone of it). A fresh `git clone --recurse-submodules` of this repository built that day. Push the submodule's repository before pushing a commit here that points at a new commit of it.
- **The two games ship different versions of UniTask.** The submodule's projects are compiled once per game, so a call one game's version lacks is a compile error in that game's mod: build both mods after a change there. (When they were compiled for the other game only, such a call failed at run time here: `UniTask.Delay`, a `MissingMethodException`, 2026-11-30.)
- The shared enums name the other mod's packets and services. This mod's own are values of the same enums from 150 (packets) and 100 (services): `AtsPackets.cs`.
- The Tales of the Shire mod's `CLAUDE.md` (Architecture) describes the framework: the packet pipeline, sequencing, the join handshake's rule. `SessionSyncService` is this mod's handshake, the same steps as that mod's `SyncPacketService`.

## Game code

The game's code (ILSpy output, game 1.11.5R) is in the harness's repository: `C:\GitProjects\ATS_MCP\Decompiled\Assembly-CSharp\`, one file per type, a folder per namespace. Copyrighted: never commit it or copy game code into the plugin. **Read the game's implementation before writing a patch.** `ATS_MCP\CLAUDE.md` (Game code) is the short tour: `MainController` (app services, scene loads: 0 menu, 1 settlement, 3 world map), `MetaController` (the profile's services: `MetaStateService`, `WorldStateService`, `GameSaveService`), `WorldController` (the world map's), `GameController` (a settlement's).

## How it works

- **A session** (`Session.cs`): hosted from the main menu or the world map, joined from there too, over the Direct transport (the room is the host's address and port; no service). `Plugin.CreateRealtimeManager` builds the framework in code; the `AddComponent` order matters, as in the other mod.
- **The join** (`Services/SessionSyncService.cs`): a guest parks incoming packets, asks the host for the snapshot with its build, gets every service's part in pieces (`SnapshotTransfer`), applies them (the world last), and replays the parked packets once the host's world map is up.
- **Who may join** (`BuildIdentity.cs`, W-06): the host refuses a guest (`JoinRefused`, the reason in words for the guest: which mods only one of them has, or in which versions) whose build differs: this mod's version and the hash of its assemblies, the game's version and `Assembly-CSharp`, and every other BepInEx plugin by GUID and version (the harness's `ATS.Control` left out); the guest checks the host's in the snapshot too.
- **Where the host is, and its settlement** (`Services/SettlementSyncService.cs`, W-04, L-01): the host tells the guests its phase as it changes (`HostPhase`); the host's world message (`WorldSyncService`, layout 2) carries its settlement's state (`Save.save`, serialized live) while it is in one, sent once as it enters (not at its autosaves) and the world map again as it leaves. A guest goes to the main menu (the game changes profile from there only), changes to the session profile and loads the settlement as the menu's Continue does (`GameSaveService.RequestLoading`, `MainController.LoadGame`, let through by `WorldSyncService.LoadingHostSettlement`), or the world map. As the host's settlement's services come up with guests in the room, its clock is held (the game's `TimeScaleService.Lock`) until every guest there reports it loaded (`SettlementReady`) or the host starts without waiting (its window's button); a guest's clock is held as long as the host's (`SettlementHold`). A settlement is known by its key (biome, map, seed, field).
- **Fingerprints** (`SettlementFingerprint.cs`, R-01): each part of the settlement's state hashed as the game would save it, numbers rounded to 3 decimals, `engine.unscaledTime` and the camera left out; buildings and actors by id; one part dumped as JSON. `mp_compare` in `scripts/dev.sh` compares host and guest.
- **The DLCs are the host's** (`DlcCover.cs`, `Patches/Dlc_Patches.cs`, W-06): every DLC's content is in every copy of the game and ownership is one flag the store sets at start, read only through `DLCsService.HasDLC`. A guest's game answers it with the host's DLCs (in the snapshot) from the snapshot until it is back on its own profile, so the host's world shows whole and the session profile's load sees no DLC downgrade (whose popup would wait for the player).
- **The world** (`Services/WorldSyncService.cs`): the host's profile as the two files the game keeps it in, `MetaSave.save` (progress) and `WorldSave.save` (the world map), written from the host's memory as the game's `JsonIO` writes them. In the join snapshot, and again as `WorldChanged` (Host-sequenced, deflated) about 1.5 s after the host's game saves either file (a postfix on `SavesIOService.SaveToFile`). A guest loads them through the game's own loading code.
- **A guest's game is on the session profile** (`SessionProfile.cs`, `Patches/SessionProfile_Patches.cs`): a `ProfileData` of this mod's that is never in the game's list of profiles (so `Profiles.save` never names it), with its folder beside the game's save folder (`...\Against the Storm Multiplayer\Session-<player id>`, outside Steam's cloud). The guest writes the host's files there and changes profile the game's way (`ProfilesService.PerformLogout`: the profile's services are destroyed and the menu loads), then loads the world map. While on it: no save is written (`SavesIOService.SaveToFile` skipped), no achievement is unlocked (the game unlocks one per completed goal of the profile it loads: those are the host's), the Embark button, the calendar's cycle end and every `MainController.LoadGame` are refused. Out of the room, `Session.Update` takes the game back to the player's own profile, which was never written, and deletes the folder.
- **The main menu's door** (`MenuDoor.cs`, `MultiplayerPopup.cs`, U-01, U-02): a Multiplayer card second in the menu's row (a copy of the Options card, its `OptionsButton` taken off under an inactive holder before it starts, two species crests over the Options medallion), opening the Multiplayer screen: a copy of the menu's Profiles popup (`ProfilesPopup` swapped for `MultiplayerPopup : Popup` with the same popup settings, so it animates, blends and closes as the game's popups do; Esc through the close button's `BackableButton`), its rows copies of a profile slot: Your name, Host (this computer's port; Close once hosting), Join with the host's address, and a status line (the join's steps, the last notice, why the buttons are greyed). Host opens the session and then the profile's world map; a join that fails after the profile changed opens the screen again on the next menu with why (`MultiplayerPopup.ReopenUntil`). Made again at every menu load, once the menu stands still. The screen's texts are keys added through the API's `LocalizationManager` (`Words.cs`, English only); the session's notices are still English strings.
- **The window** (`SessionWindow.cs`): a placeholder made of Unity UI components in code (the game uses the new Input System only, where a player's `OnGUI` is expected to get no input): a strip at the top right on the world map (in the menu while the card is missing), and F8, open it. It is made once the menu or world map stands still (see Rules). U-04 replaces it.
- **Tools for the harness** (`ControlTools.cs`): `multiplayer_status` (with a fingerprint of the world map to compare two games, and the menu's card and screen), `host`, `join`, `leave`, `configure` (also the Join field's address), `window`, `ui_tree` (any loaded object's subtree, objects by path or component, sprites by name: for building UI from the game's parts; `UiTree.cs`), `settlement` (R-01's fingerprints, `{detail}`, `{dump, id}`), `settlement_hold` (`{start}`, and the test aid `{keep}`), and the test aids `test_host_save`, `test_guest_action` and `test_dlc` (this copy's store answers as if it owned other DLCs; the cover off). The status has the build (with the other mods and the DLCs) and `dlc` (owned, the host's, the game's answers). ATS_Control finds `Plugin.RegisterControlTools` by name; only BCL types cross, so this mod has no reference to it and must keep it that way.

## Testing a change

Two copies of the game on one machine, driven through the ATS_MCP harness (`C:\GitProjects\ATS_MCP`; read its `CLAUDE.md` first). `source scripts/dev.sh` (Git Bash; its header lists the helpers):

```
mp_start                                       # quit both, build + deploy, host copy on the world map, guest copy at the menu
mp_host host; mp_wait host "| host"
mp_guest join '{"address":"127.0.0.1:7777"}'; mp_wait guest "last join ok" 180
mp_line host; mp_line guest                    # one line each: the world fingerprints must match
mp_shot guest                                  # a screenshot's path: read the file
mp_quit
```

- The host is the harness's instance 2 on `MCP Test Tutorial`, the guest instance 3 on `MCP Test 2`: the harness's own game profiles, never the player's. Each copy runs only the API, ATS_Control and this mod. `MP_GUEST_PLUGINS` gives the guest another list of mods, `MP_HOST_MENU=true` leaves the host at its main menu (to Continue a saved settlement), `MP_PORT` another port (another game on this computer sometimes holds 7777); `test_dlc` makes a copy own fewer DLCs.
- The game refuses a second copy (Unity's single-instance mutex). The harness closes that mutex in every running copy before it starts another (`/game/single_instance/release`, a test aid): start copies through the harness.
- `mp_start` takes about three minutes. A run in the background is safer than a ten-minute foreground wait.
- The harness's `/ui/click` presses this mod's buttons by their label (it invokes `onClick`; it does not prove the pointer reaches them). The game's own embark button is not a plain `Button`: use the harness's `world_embark {force: true}`.

## Rules

- **The player's own profile is never written by a session.** A guest's game shows the host's world through the session profile only; anything that would save, unlock or start something from a guest's game is refused or goes nowhere. Keep every new feature inside that: only the host writes saves.
- The host decides. The world map is the host's to control; a guest's game changes nothing and is told why.
- Do nothing heavy while the game starts: build UI and do slow work once `GameState.Current` is `Menu` or `WorldMap`. The game's start is a race of its own: with the API mod the menu loads again while the profile loads, and when the profile finishes after the first menu's objects are destroyed, their callbacks throw and the game shows "Loading Error" (seen 2026-11-30 three starts in a row, with and without this mod, the desktop locked). The harness's plugin guards against it (ATS_Control's `StartupGuard`); a player without the harness has no guard, and the fix belongs in the API mod.
- Never act on "the menu is up" from the scene alone: `GameState.Current` stays `Loading` while a scene load is in flight or ended less than a second ago (the harness's rule, for the same reason).
- Act through the game's own code (its loading, its profile change, its buttons' handlers), not by writing its state.
- Tests play on the harness's test profiles. Do not embark, abandon or end a settlement on the player's own profile without being asked.
- Depends on the user's ATS API mod (`API`, a hard dependency since U-01: the texts; support the API needs goes on a new branch of its repository, `C:\GitProjects\AgainstTheStormAPI`).
