# Multiplayer for Against the Storm

A BepInEx 5 mod, early work in progress. The aim: one settlement that every player acts on, with the world map shown to every player and controlled by the host.

**What works now (0.1.0):** the players of a session all see the host's world map (seen with two players, as two copies of the game on one computer). Nothing of a settlement is shared yet.

## Trying it

Everyone needs the same version of the game and of this mod.

1. Start the game. At the main menu or on the world map, press the **Multiplayer** strip at the top right (or F8).
2. **The host** types a name, presses **Host a session**, and tells the others the address the window shows (the host's address on the network, with the port, like `192.168.1.20:7777`). Over the internet the host's router must forward that port (UDP) to the host's computer, and the others use the host's public address.
3. **A guest** types a name and the host's address and presses **Join the session**. After a loading screen the guest is on the host's world map, with the host's progress.

A guest can look at everything (fields, the embark screen, the Smoldering City) but only the host embarks or ends the cycle. A guest's own game is not touched: nothing is saved while in a session, and leaving (or the host closing the session) brings the guest back to their own profile as they left it.

## For developers

`CLAUDE.md` has the build, how the mod works and how to test it with two copies of the game on one machine; `docs/BACKLOG.md` the ordered tasks; `docs/TEST-RUNS.md` what has been seen working.

The mod is built on network code shared with the Tales of the Shire mod, the `UnityRealtimeNetworkService` submodule (run `git submodule update --init` after a clone): the transports (`RealtimeService`, `HostRelayLayer`, `DirectServiceLayer`, with LiteNetLib, MIT) and the framework for rooms, players and packets.
