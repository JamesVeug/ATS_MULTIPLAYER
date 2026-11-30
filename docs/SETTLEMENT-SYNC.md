# Settlement sync: a guest's game decides nothing

R-02's write-up (2026-11-30, game 1.11.5R), with R-03's clock, R-04's transport and R-05's goods after it (same day). Two games cannot simulate a settlement alike (BACKLOG, What the game's code says), so a guest's game never steps the host's settlement: it shows the state it was given, and from R-04 on the host's changes are written into that state. This page lists every gate that keeps a guest's game from stepping it, and what each kind of view needs to redraw when the state changes under it. The code is `GuestSimulation.cs` and `Patches/GuestSimulation_Patches.cs`.

## When the gates are shut

`GuestSimulation.Off`: this game is in a settlement (`GameController.IsGameActive`) on the session profile. Any settlement there is the host's: a guest's game cannot start one of its own (`SessionProfile_Patches`). Worked out once a frame. The host's game and a game outside a session are never touched. The test aid `guest_gates {enabled: false}` opens them.

## How the game steps a settlement

Almost all of it goes through the update service, `RXService`:

| How | What uses it |
|---|---|
| `EveryUpdate()` | most services' `Update`, a villager's brain (`ActorBrain`), the monitors of hooked effects |
| `EveryEndOfFrame()` | the game clock (`GameTimeService.UpdateTimes`: `engine.time`, `engine.unscaledTime`) |
| `Interval(s, ignoreTimeScale)` | buildings and villagers every 0.5 s of real time, storage, trade, monitors, alerts |
| `Timer(s)`, `TimerFrame(n)` | one-off delays |
| `GameService.SetUpUpdate` / `SetUpSlowUpdate` | a service's update through the base class's helper |
| `GameMB.SetUpUpdate` / `SetUpSlowUpdate` | a game object's update through its base class's helper (buildings, controllers, and most HUD views too) |

Outside it: Unity's own `Update` on a few objects, the path follower that moves a villager (A* Pathfinding's `AILerp`), and the id counter called wherever something is made.

## The gates

1. **Subscriptions, by who asks for them.** A postfix on each of `RXService.EveryUpdate`, `EveryEndOfFrame`, `Interval`, `Timer` and `TimerFrame` finds the type whose code asked (the first frame of the stack outside the update service, this mod and the libraries; a lambda's class is taken as the type it is nested in). When that type is the simulation's, the subscription is returned wrapped: its ticks are dropped while the gates are shut. The stack is read once per subscription, not per tick. Prefixes on the four helpers wrap the update method the same way, classed by the object they are for (`__instance`).
2. **What is the simulation's** (`GuestSimulation.IsSimulation`): types in `Eremite.Services`, `Eremite.Controller.Effects`, `.Events`, `.Buildings`, `.Villagers`, `.AdoptedTown`, `Eremite.Characters`, `Eremite.Buildings` and `Eremite.Glades`, but not their `.UI` namespaces, not `Eremite.Services.World` or `.Twitch`, and not these, which keep running: input (`InputService`, `GameInputService`, `BackableService`, `BuildingsInputController`), texts, the clock's speed keys (`TimeScaleService`) and the game clock (`GameTimeService`, both R-03's), achievements, analytics and Steam, the build-plan overlay and the area displays of huts and workshops, the leaving villagers' sound, the glade indicators, and the helpers themselves (`GameService`, classed by their object). Everything else, the views, sound and camera included, runs.
3. **A villager's movement**: `ActorNavAgent.Update` (reaching its spot, turning) and `Pathfinding.AILerp.Update` (moving the transform along its path) are skipped. Villagers stand where the state has them, their animations playing.
4. **The id counter**: `StateService.GetUniqueId` gives a guest ids of its own from 1,500,000,000 up and never advances `engine.lastId`, which only the host advances (a click on the build menu and a move attempt take an id: `BuildingRequest.CreateBuilding`, `BuildingMover.PrepareCopy`).
5. **The season**: a HUD view, `CalendarDisplay.SelfUpdate`, changes the season and the quarter (`CalendarService.SetNewSeason`, `SetNewQuarter`); both are skipped on a guest, whose clock runs at the host's time since R-03: the season, quarter and year come with the host's state (R-04's `gameplay` part).

Seen in a new settlement (TEST-RUNS, 2026-11-30): 81 subscriptions of 29 kinds held back: every villager's brain (each frame and every 0.1 s) and its 0.5 s update, the buildings' 0.5 s update, the game clock, `HookedEffectsController`, `BlightController`, `HubsController`, the flood, forest eater and rewards chase controllers, the villagers' weather effects, and the services: cornerstones, goals, hostility, the alerts' monitors (30), newcomers, orders and their monitor, payments, rainpunk, reputation, resolve, season effects, storage, trade routes, trade (two), trends. Running: input, texts, sound, music, the time scale, autopause, the report key, the field marker, the glade indicators, the screenshot tool, the profile's play time, Twitch.

## What a guest's own options write

Nothing at a load. The game reads the player's options into a settlement's state only in a new game, which a guest never runs: `GameLoader.SetUpInitialState` (the haulers' and trade routes' defaults), `StoragePrefsService.CheckForReset`, `WorkshopsService` (saved limits) and `RacesService` all check `!WasLoaded`. Other reads apply as new things are made (an order tracked, a payment's automatic type, a camp's mode, `ProductionStoragesService`'s delivery defaults): on a guest those come from the host's state from R-04 on, and a guest's own action that would make them goes to the host (C-01).

## What each kind of view needs to redraw

When the host's changes are written into a guest's state (R-04 on), a view shows them in one of three ways:

- **Views that poll.** About 130 of the game's ~460 view files (HUD, building panels, villager panels) read the services every frame or on an interval (`GameMB.SetUpUpdate`, `RXService.Interval`, Unity's `Update`): the goods bar, the reputation and impatience bars, resolve counters, the calendar, production bars. They redraw by themselves once the state object they read has the new values. These keep running on a guest (gate 2 classes them as views). Writing into the existing state objects, never replacing them, is what keeps them right: they and the services hold references to those very objects.
- **Views that wait for an event.** The others redraw on a service's event (the services expose about 190 `On…` observables: a season changed, a building finished, goods changed, a villager arrived) or when they are opened. A part written into the state must raise the events its service raises for that change, or those views keep the old picture: that is R-04's "hook per part".
- **The world's objects.** Buildings, villagers, trees, deposits, ore, springs, lakes and fields are game objects made from the state at the load (`GameLoader.CreateFromState`). A building or villager new to the state, or gone from it, needs its object made or removed by the game's own code for that (R-06, R-07, R-08); one that changed needs the object told (a building's panel reads its state, a villager's position is its transform).

## The state's transport (R-04)

`Services/StateSyncService.cs`, `StateSync/`. The host's settlement goes to the guests part by part (`StateParts.All`): each part is read on the host every half second of real time as JSON (`StateJson.Serializer`: the game's serializer, but dictionaries written as objects keyed by their keys instead of the game's lists of pairs), compared with the JSON it sent last, and what changed is sent (`StatePart`, packet 154) with the version it changes and the version it makes; the whole part the first time, when a guest reports the settlement loaded (`SettlementReady`), and when a guest asks (`StateRequest`, 155). Not sequenced: a guest checks the versions itself.

- **A change** is JSON: `{"=": value}` replaces; `{"~": {member: change}, "-": [member]}` changes an object's members or a dictionary's keys; a list of things that all have an `id` is changed by id (`"~"`, `"-"`, and `"o"`, the new order of the ids when it is not the obvious one). Any other list goes whole.
- **Written in place.** A guest writes a change into the very objects its services and views hold (`StateJson.Apply`): an object member by member, a dictionary by key, a list of things with ids by id (the same objects kept), any other list position by position. Only a number, a string or an array of another length is replaced. A part's own object is never replaced.
- **Never half applied.** A change whose base is not the version the guest holds (a whole never had, one lost) is not written: the guest asks for the whole part. A part that throws while written is asked for whole too. A guest asks for any part it has not had whole three seconds into a settlement.
- **The hooks** (`StatePart.Before`/`After`): after a part is written, the views that wait for an event are told, through `ViewEvents`: each listener of the game's subject or reactive property is followed to the code that subscribed it (through UniRx's operators and the game's `UniRxExtensions`) and told only when that code is a view's (gate 2's rule); the simulation's listeners, which would change the guest's state by themselves, are not. `AutopauseController` and the Corsair controller are never told. `state_sync {detail}` lists both sides.
- **Where**: only while this game shows the host's settlement (`GuestSimulation.Off`, the same settlement key as the host's). Packets for another settlement, or before the load, are dropped and counted.

| Part | What | Its hook |
|---|---|---|
| `gameObjectives` | reputation, impatience, the grace period, won and lost | the reputation service's `Reputation` and `ReputationPenalty` properties set, their view listeners told (the reputation bar animates) |
| `gameplay` | year, season, quarter, the last season change, the seasons' lengths, the last newcomers | a new year, season or quarter raised to the views as `CalendarService.SetNewSeason` raises them (the calendar's icon and year, the season's music and post-processing, the forest's animation, the season effects HUD) |
| `goods` | the main storage (every warehouse's goods, and the goods locked for haulers) | a good held for the first time raised as discovered (the goods bar adds it) |
| `buildingGoods` | every building's goods collections by building id and field (a camp's storage, a workshop's ingredients and products, the materials delivered to a site): `"215.productionStorage"` | none: the panels read the collection their building holds |
| `trends` | the goods' trends and storage operations (the trends popup, the goods' made and used per minute) | none: read when shown |

## The clock (R-03)

`Services/ClockSyncService.cs`, `Patches/Clock_Patches.cs`.

- **The host's clock** (`HostClock`, packet 156) goes to the guests as its speed changes and twice a second: its game time, speed, the speed an unpause goes back to, the saved speed, and the id counter (`engine.lastId`, which a guest never advances: gate 4).
- **A guest's clock runs** at the host's speed (`TimeScaleService.SetScale`, so Unity's time scale too: animations at the host's speed) and its game time is pulled to the host's: it jumps to the host's time while paused, on the first clock of a settlement and when more than 1.5 s apart; otherwise the difference is closed over a fraction of a second. A settlement just loaded stands until the host's clock comes (the save's own speed would run it).
- **Only the host pauses** (the user's decision). On a guest, `TimeScaleService.Change` goes ahead for no change of its own: a player's key or speed button is refused with the game's failed sound and the line "Only the host pauses and changes the speed." in the game's alerts (and the session strip), or, with the host's setting **Guests May Pause** on, sent to the host (`ClockRequest`, 157), whose game changes its speed under its own rules (a lock or an effect that blocks pausing refuses it); the game's own pauses (autopause, a popup's, a lock's) do nothing. The guest's autopause neither pauses nor posts its news.
- **The host's pauses in a session.** Its autopause options (a new season, newcomers, the trader, a glade opened...) pause it, and so everyone. Its game menu, the trader's panel and the feedback screen no longer lock (and so pause) the clock, a popup that pauses as it opens (`Popup.autoPause`) no longer does, and its game going to the background no longer pauses it. `clock` reports what was left out (`pausesSkipped`).
- The L-01 hold is still the host's lock on its own clock; a guest's hold is now its clock at the host's speed (0).

## Not yet

- Async work the services start with `UniTask` delays, and Unity coroutines, are not gated; none ran in the test.
- Inlining: a subscription made from a method the runtime inlined is classed by the method it was inlined into; none was seen misclassed.
- The guest's own actions (placing, workers, recipes...) still change its state: C-01 sends them to the host or refuses them.
- `engine.unscaledTime` and the camera are each game's own and left out of the fingerprints (`SettlementFingerprint`).
- A building the guest does not have yet (placed since its load) gets no goods until R-06 makes it (`state_sync`'s `missingBuildings` counts the changes skipped).
- The parts are read and compared as JSON every half second: cheap for these five; R-14 measures it for the large parts to come (buildings, actors).
