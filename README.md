# Multiplayer for Against the Storm

A BepInEx 5 mod, early work in progress. The aim: one settlement that every player acts on, with the world map shown to every player and controlled by the host.

**What works now (0.1.0):** the players of a session all see the host's world map, follow the host into its settlement and out again, and play that settlement together: everything the host's settlement does shows on every player's screen as it happens, and a guest builds, staffs, sets production, trades, starts glade events and the rest as the host would, the host's game doing it for them. The cornerstones, blueprints, newcomers and orders are chosen as the host sets (below). Seen with two players, as two copies of the game on one computer; buildings that came later in the game (ports, altars, the black market and such) are the host's to use for now.

## Trying it

Everyone needs the same version of the game, of this mod and of every other mod: a guest whose mods differ is told which ones and cannot join. The DLCs are the host's: a guest who does not own one sees it in the host's world for as long as they play together.

1. Start the game. The main menu has a **Multiplayer** card beside Play.
2. **The host** presses it, types a name, presses **Host** and tells the others the address the screen shows (the host's address on the network, with the port, like `192.168.1.20:7777`). The host's game goes to its world map. Over the internet the host's router must forward that port (UDP) to the host's computer, and the others use the host's public address.
3. **A guest** presses Multiplayer, types a name and the host's address, and presses **Join**. After a loading screen the guest is on the host's world map, with the host's progress. If the join fails, the screen says why.

A guest can look at everything (fields, the embark screen, the Smoldering City) but only the host embarks or ends the cycle. When the host goes into a settlement, the guests' games load it too, and the host's game waits for them before its time starts (the host can start without waiting from the Multiplayer window, F8). A guest's own game is not touched: nothing is saved while in a session, and leaving (or the host closing the session) brings the guest back to their own profile as they left it.

## Settings

In the game's options, the Mods tab, under Multiplayer:

- **Picks** (the host's): who chooses the cornerstones, blueprints, newcomers and orders. **Majority vote (host breaks ties)**: every player chooses in the pick's window and can change their mind until everyone has chosen or the host closes the vote (a box at the top right shows every player's choice); the choice of most players wins, and on a tie the host's. **Only the host**: the others see the picks but cannot choose. **Anyone**: the first player to choose decides.
- **Guests May Pause** (the host's): the other players may pause and change the speed too.

## For developers

`CLAUDE.md` has the build, how the mod works and how to test it with two copies of the game on one machine; `docs/BACKLOG.md` the ordered tasks; `docs/TEST-RUNS.md` what has been seen working.

The mod is built on network code shared with the Tales of the Shire mod, the `UnityRealtimeNetworkService` submodule (run `git submodule update --init` after a clone): the transports (`RealtimeService`, `HostRelayLayer`, `DirectServiceLayer`, with LiteNetLib, MIT) and the framework for rooms, players and packets.
