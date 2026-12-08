# Multiplayer for Against the Storm

A BepInEx 5 mod, early work in progress. The aim: one settlement that every player acts on, with the world map shown to every player and controlled by the host.

**What works now (0.1.0):** the players of a session all see the host's world map, follow the host into its settlement and out again, and play that settlement together: everything the host's settlement does shows on every player's screen as it happens, and a guest builds, staffs, sets production, trades, starts glade events and the rest as the host would, the host's game doing it for them. The cornerstones, blueprints, newcomers and orders are chosen as the host sets (below). Seen with two players, as two copies of the game on one computer, through a whole settlement: hosted and joined from the Multiplayer screen, played together from the first camp to "Settlement Complete!" in year 6 on Settler (with a guest leaving and coming back in the middle), and both back on the world map. The special buildings (upgrades, ports, the altar, seals, the black market, shrines, the forge and the poro) work for every player too.

## Trying it

Everyone needs the same version of the game, of this mod and of every other mod: a guest whose mods differ is told which ones and cannot join. The DLCs are the host's: a guest who does not own one sees it in the host's world for as long as they play together, and never outside that session (Eremite Games' word on this: [docs/DLC.md](docs/DLC.md)).

1. Start the game. The main menu has a **Multiplayer** card beside Play. In its screen, **Picture** (beside your name) lets you pick the picture the others see beside your name: one of the game's species or traders.
2. **The host** presses it, types a name, presses **Host** and tells the others the address the screen shows (the host's address on the network, with the port, like `192.168.1.20:7777`). The host's game goes to its world map. Over the internet the host's router must forward that port (UDP) to the host's computer, and the others use the host's public address.
3. **A guest** presses Multiplayer, types a name and the host's address, and presses **Join**. After a loading screen the guest is on the host's world map, with the host's progress. If the join fails, the screen says why.

Instead of typing an address or a room's name, a guest can press **Find** in the Multiplayer screen: it lists the sessions others host (on Steam every listed one, on the address those on your local network with the same port), with the host's name, the players and whether it has a password. Press **Join** beside one. A session with a password still needs it in the Password field.

The first row of the Multiplayer screen, **How you connect**, chooses between **Steam** and the host's address (**Use Steam** or **Use address**). Steam is the usual way when everyone plays through Steam; the address is for a local network, or when the host can open a port on their router. The steps above are for the address.

A guest can look at everything (fields, the embark screen, the Smoldering City) but only the host embarks or ends the cycle. When the host goes into a settlement, the guests' games load it too, and the host's game waits for them before its time starts (the host can start without waiting from the box at the top right). A guest's own game is not touched: nothing is saved while in a session, and leaving (or the host closing the session) brings the guest back to their own profile as they left it.

**Seeing each other**: every player's pointer shows on the others' screens with their name, on the world map and in the settlement. In the settlement you also see what the others are doing, in their colour: a frame round the building they have selected, the building they are about to place (its footprint, edged in red where it cannot go), a red frame round what their remove tool points at, and their circle while they mark or unmark trees.

**Chat**: press Enter in a session (in the main menu, on the world map or in a settlement, even with a window open), type a line and press Enter to send it to the others (Esc closes the box). The chat at the bottom left also tells you what the others do in the settlement ("Guest placed a building: Woodcutters' Camp") and what they choose: each player's vote on a cornerstone, blueprint, newcomers or order, the result of the vote, and a pick made without a vote. The game's news says the same. While a vote is open, the pick's own window shows each player's vote on the option they chose, with their name in their colour (and the box at the top right lists every vote).

**The Players menu** (F8, or **Players** in the game menu on the world map and in a settlement): every player in the session, where they are (world map, settlement, loading), how long they have been in and their delay to the host. The host has **Kick** beside each other player (pressed twice): that player goes back to their own profile, told why, and may join again. The menu also shows or hides the box at the top right.

**A password**: type one in the Multiplayer screen's Password field before hosting, and the others must type the same to join (a wrong or missing one is refused, with the reason). The password itself is never sent over the network.

**Over Steam** (not tried with two players yet: it needs two Steam accounts on two computers): the host names a room in the Multiplayer screen (or leaves it empty for a random name) and presses Host; the others type that name and press Join. No address or open port is needed. In a session, **Invite Steam friends** in the Players menu opens Steam's invite window, and friends can also use **Join Game** on any player in the session in Steam's friends list. Accepting brings a friend's game into the session from wherever it is: from the main menu at once (the game starts if it was closed), and from a settlement or another session after asking (Yes saves the settlement and leaves it). A room with a password still asks for it.

## Settings

In the game's options, the Mods tab, under Multiplayer:

- **Connection**: **Steam** (a room's name and Steam friends; the usual choice) or **Address** (the host's address, as above); the Multiplayer screen's first row changes it too. When the game does not run through Steam, the address is used.
- **Room Name**, **Room To Join**, **Room Password**: what the Multiplayer screen's fields start with.
- **Picks** (the host's): who chooses the cornerstones, blueprints, newcomers and orders. **Majority vote (host breaks ties)**: every player chooses in the pick's window and can change their mind until everyone has chosen or the host closes the vote (a box at the top right shows every player's choice); the choice of most players wins, and on a tie the host's. **Only the host**: the others see the picks but cannot choose. **Anyone**: the first player to choose decides.
- **List My Session** (on): when you host, your session is in the others' list of open sessions (Find). Off: they join with the room's name or your address only.
- **Guests May Pause** (the host's): the other players may pause and change the speed too.
- **Avatar**: your picture (set by the Multiplayer screen's Picture button).
- **Players Key** (F8): opens the Players menu.
- **Chat Key** (Enter): opens the chat.
- **Action Notices** (on): tells you in the chat and the news what the other players do.

## For developers

`CLAUDE.md` has the build, how the mod works and how to test it with two copies of the game on one machine; `docs/BACKLOG.md` the ordered tasks; `docs/TEST-RUNS.md` what has been seen working.

The mod is built on network code shared with the Tales of the Shire mod, the `UnityRealtimeNetworkService` submodule (run `git submodule update --init` after a clone): the transports (`RealtimeService`, `HostRelayLayer`, `DirectServiceLayer`, with LiteNetLib, MIT) and the framework for rooms, players and packets.
