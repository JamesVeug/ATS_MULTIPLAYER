# Test runs

What has been seen working in the running game, newest first. Two copies on one machine through the ATS_MCP harness unless a run says otherwise (`CLAUDE.md`, Testing a change).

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
