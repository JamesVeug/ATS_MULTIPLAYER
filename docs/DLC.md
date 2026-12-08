# DLCs in a session

## Eremite Games' word

A message from the Eremite Games team about sharing DLCs through multiplayer, received by the author and recorded here on 2026-12-08:

> While we cannot endorse any particular modding project, and we don't know the details of your development, I can say that our team has no objection to multiplayer mods allowing DLC to be experienced by all players during a multiplayer session if the host of that multiplayer session has purchased the DLC, provided that the DLC is not in any way accessed outside of those multiplayer sessions where the host has purchased the DLC.

It is not an endorsement of this mod. It allows one thing, under one condition:

- **Allowed:** every player in a session experiences the DLCs **the host has purchased**, during that session.
- **Condition:** a DLC is **never accessed outside** such a session: not before a join, not after a leave, not on a player's own profile, and never a DLC the host does not own.

## How the mod keeps to it

The DLC cover (`ATS_Multiplayer/DlcCover.cs`, W-06 in `BACKLOG.md`):

- The DLCs lent are the host's own: the host's game reads them from its store (`DLCsService`/the platform's answer) and sends them in the join snapshot. A guest's game answers the game's DLC check (`DLCsService.HasDLC`) with exactly those, no more.
- The cover answers only while the game is on the session profile (`DlcCover.Covering`): the host's DLCs arrive with its snapshot (`SessionSyncService`, `DlcCover.Begin`) while the player's own profile is still up, and are not answered there. The cover ends before the game goes back to the player's own profile (`SessionProfile`, `Session`: `DlcCover.End`), on every way out of a session (leave, kick, the host closing it, a lost connection). (Until 2026-12-08 it answered from the snapshot on: a join from the world map showed the player's own world map and menu with the host's DLCs for a few seconds, where the game's new-DLC popup could mark a DLC as seen in the player's own progress, written if they quit in those seconds.)
- While covered, the guest's game is on the session profile, which is never saved: nothing of the host's DLC is written into the player's own saves, and the session profile's folder is deleted on the way out.
- A DLC only the guest owns is hidden for the session too: the session shows the host's game as the host has it.
- This mod's own use of the game's art follows the same check (`DlcCover.Has`): P-07's avatars offer and show a DLC species' portrait only where the game's DLC check says yes, the player's own DLCs out of a session and the host's in one; elsewhere a player has the default avatar of the species allowed. (Until 2026-12-08 every species was offered to every player, on the main menu out of any session.)

## The rule for new work

Any change that touches DLC ownership must keep both halves: lend only what the host owns, and only while the guest is in that host's session. Nothing may unlock, keep or show a DLC on a player's own profile, outside a session, or from a host that does not own it. Test aids included: `test_dlc` makes a copy own only **fewer** DLCs than it does, and refuses a DLC the copy's store does not own (`DlcCover.TestSetOwned`, since 2026-12-08).
