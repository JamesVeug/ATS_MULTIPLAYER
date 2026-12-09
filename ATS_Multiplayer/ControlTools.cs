using System;
using System.Collections.Generic;
using System.Linq;
using ATS_Multiplayer.Services;
using Cysharp.Threading.Tasks;
using Eremite.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RealtimeService.Scripts;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// Tools for ATS_Control, the localhost control server an agent drives the game through (the ATS_MCP repository; players
/// do not have it). It finds <c>Plugin.RegisterControlTools</c> by name and only BCL types cross, so this mod has no
/// reference to it. Handlers run on the main thread, take and return JSON, and answer at once: a host or join that takes
/// longer is started, and <c>status</c> says how it went.
/// </summary>
internal static class ControlTools
{
    private static string s_LastOperation = "";
    private static string s_LastResult = "";

    public static void Register(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "status", "The session: phase of the game, the profile in use (the player's own or the session's), the room, the players, the join handshake, the last notice, and a fingerprint of the world map to compare two games.", true, null, _ => Status());
        Add(addTool, "host", "Host a session from the main menu or the world map (the Direct transport: the room is this computer's address and port). Answers once the room exists.", false, null, _ => Start("host", () => Session.Instance.Host()));
        Add(addTool, "join", "Join the session at {address} (the host's address, like 127.0.0.1:7777), from the main menu or the world map. Starts the join and answers at once: poll status until sync is Synced or Failed.", false,
            "{\"type\":\"object\",\"properties\":{\"address\":{\"type\":\"string\"}},\"required\":[\"address\"]}",
            args => Start("join", () => Session.Instance.Join(Str(args, "address") ?? throw new ArgumentException("give {address}"))));
        Add(addTool, "leave", "Leave the session (a host closes it). A guest's game goes back to its own profile.", false, null, _ => Start("leave", () => Session.Instance.Leave()));
        Add(addTool, "configure", "Set this copy's player name, the port it hosts on, its player ID (two copies on one machine need different ports to host and different IDs), or the address the Multiplayer screen's Join field starts with ({joinAddress}); {picks}: the host's Picks setting (vote, host or anyone, as its dropdown's choices); {connection: Steam | Photon | Address}, {photonRegion} (N-06: a region's name as the setting's dropdown shows it, like 'Europe'): the Connection setting (N-04), the connection in use at once out of a session (Steam only when Steam runs in this copy); N-02: {roomName} (hosting on Steam), {joinRoom} (the Steam room the Join field starts with), {password} (the session's password: asked when hosting, given when joining; empty for none); B-02: {settlementPointers} (the others' pointers drawn in a settlement).", false,
            "{\"type\":\"object\",\"properties\":{\"name\":{\"type\":\"string\"},\"port\":{\"type\":\"integer\"},\"playerId\":{\"type\":\"string\"},\"joinAddress\":{\"type\":\"string\"},\"picks\":{\"type\":\"string\"},\"connection\":{\"type\":\"string\"},\"photonRegion\":{\"type\":\"string\"},\"roomName\":{\"type\":\"string\"},\"joinRoom\":{\"type\":\"string\"},\"password\":{\"type\":\"string\"},\"settlementPointers\":{\"type\":\"boolean\"}}}",
            Configure);
        Add(addTool, "players", "U-04: the players panel as this game shows it (shown or hidden, its title, each player with the host's mark and the round trip, where the host is, the votes, its buttons, the latest notice); {visible: true|false} shows or hides it, as the Players Key does; {fold: true|false} folds it to its title, as a click on the title does (B-02).", false,
            "{\"type\":\"object\",\"properties\":{\"visible\":{\"type\":\"boolean\"},\"fold\":{\"type\":\"boolean\"}}}",
            args =>
            {
                if (Parse(args).Value<bool?>("visible") is { } visible)
                {
                    PlayersPanel.Instance.Visible = visible;
                }

                // B-02: folded to its title or not, as a click on the title does
                if (Parse(args).Value<bool?>("fold") is { } fold)
                {
                    PlayersPanel.Folded = fold;
                }

                return Json(PlayersPanel.Instance.Report());
            });
        Add(addTool, "avatar", "P-07: this game's avatar (the setting, as the Multiplayer screen shows it: its picture and caption, the picker), every avatar a player may pick (key, name), and the avatar this game holds for each player in the session; {pick: key} opens the Multiplayer screen's picker and presses that portrait as a click does (the main menu, the screen open); {set: key} sets the setting without the screen.", false,
            "{\"type\":\"object\",\"properties\":{\"pick\":{\"type\":\"string\"},\"set\":{\"type\":\"string\"}}}",
            args =>
            {
                JObject json = Parse(args);
                if (json.Value<string>("set") is { } set)
                {
                    Configs.Avatar = set;
                }

                if (json.Value<string>("pick") is { } pick)
                {
                    // PressAvatar answers null when the pick went through: only a missing screen is "not made"
                    string why = MenuDoor.Instance?.Popup is { } popup ? popup.PressAvatar(pick) : "the Multiplayer screen is not made";
                    if (why != null)
                    {
                        throw new InvalidOperationException(why);
                    }
                }

                return Json(new Dictionary<string, object>
                {
                    ["setting"] = Configs.Avatar,
                    ["screen"] = MenuDoor.Instance?.Popup?.AvatarReport(),
                    ["players"] = Session.Instance.Players().Select(p => $"{p.Name}: {Avatars.KeyOf(p)}").ToList(),
                    ["choices"] = Avatars.Offered.Select(c => $"{c.Key} ({c.Name})").ToList(),
                    ["hidden"] = Avatars.All.Where(c => !Avatars.Allowed(c)).Select(c => $"{c.Key} ({c.Dlc})").ToList(),
                });
            });

        Add(addTool, "sessions", "N-05: the open sessions' list as this game keeps it (browsing, the connection, every session seen with its host, players, password, version and whether it can be joined) and the list's screen as shown; {open: true|false} opens or closes the screen as the Multiplayer screen's Find and its close button do (the main menu only); {refresh: true} presses Refresh; {press_join: room} presses that session's Join (its room's name or address); {browse: true|false} keeps the list without the screen.", false,
            "{\"type\":\"object\",\"properties\":{\"open\":{\"type\":\"boolean\"},\"refresh\":{\"type\":\"boolean\"},\"press_join\":{\"type\":\"string\"},\"browse\":{\"type\":\"boolean\"}}}",
            args =>
            {
                JObject json = Parse(args);
                SessionListPopup popup = MenuDoor.Instance?.ListPopup;
                if (json.Value<bool?>("open") is { } open)
                {
                    if (popup == null || GameState.Current != GameState.Phase.Menu)
                    {
                        throw new InvalidOperationException("the list's screen is on the main menu");
                    }

                    if (open)
                    {
                        popup.Show();
                    }
                    else
                    {
                        popup.Hide();
                    }
                }

                if (json.Value<bool?>("browse") is { } browse)
                {
                    if (browse)
                    {
                        SessionList.Start().Forget();
                    }
                    else
                    {
                        SessionList.Stop();
                    }
                }

                if (json.Value<bool?>("refresh") == true)
                {
                    SessionList.Stop();
                    SessionList.Start().Forget();
                }

                if (json.Value<string>("press_join") is { } room)
                {
                    // PressJoin answers null when it joined
                    string why = popup == null ? "the list's screen is not made" : popup.PressJoin(room);
                    if (why != null)
                    {
                        throw new InvalidOperationException(why);
                    }
                }

                return Json(SessionList.Report());
            });

        Add(addTool, "chat", "P-04: the chat as this game shows it (open, the lines, the field's keyboard lock) and the counts of lines and action notices sent and received; {open: true|false} opens or closes the field as the Chat Key and Esc do; {type: text} types a line into the field and submits it as Enter does (the harness has no keyboard); {say: text} sends a line without the field.", false,
            "{\"type\":\"object\",\"properties\":{\"open\":{\"type\":\"boolean\"},\"type\":{\"type\":\"string\"},\"say\":{\"type\":\"string\"}}}",
            args =>
            {
                JObject json = Parse(args);
                if (json.Value<bool?>("open") is { } open)
                {
                    if (open && !ChatWindow.Instance.Open())
                    {
                        throw new InvalidOperationException("the chat opens only in a session, on the world map or in the settlement");
                    }

                    if (!open)
                    {
                        ChatWindow.Instance.Close();
                    }
                }

                if (json.Value<string>("type") is { } typed && !ChatWindow.Instance.TypeAndSubmit(typed))
                {
                    throw new InvalidOperationException("the chat opens only in a session, on the world map or in the settlement");
                }

                if (json.Value<string>("say") is { } said && !ChatService.Instance.Say(said))
                {
                    throw new InvalidOperationException("nothing to say, or not in a session");
                }

                return Json(ChatService.Instance.Report());
            });
        Add(addTool, "players_menu","U-05: the Players menu as this game shows it (open or not, each row: the player, where they are, how long in, round trip, the host's Kick button and its label), the roster's counts; {open: true|false} opens or closes it as the game menu's Players button does; {press_kick: actor} presses that row's Kick as a click does (twice within 4 s kicks); {toggle_panel: true} presses its corner-list button; {press_invite: true} presses Invite Steam friends (N-03, shown in a session on Steam).", false,
            "{\"type\":\"object\",\"properties\":{\"open\":{\"type\":\"boolean\"},\"press_kick\":{\"type\":\"integer\"},\"toggle_panel\":{\"type\":\"boolean\"},\"press_invite\":{\"type\":\"boolean\"}}}",
            args =>
            {
                JObject json = Parse(args);
                string why = null;
                if (json.Value<bool?>("open") is { } open)
                {
                    if (open)
                    {
                        why = PlayersMenu.Current != null && PlayersMenu.Current.Open ? null : PlayersMenu.Show();
                    }
                    else
                    {
                        PlayersMenu.CloseIfOpen();
                    }
                }

                if (why == null && json.Value<int?>("press_kick") is { } actor)
                {
                    why = PlayersMenu.PressKick(actor);
                }

                if (why == null && json.Value<bool?>("press_invite") == true)
                {
                    why = PlayersMenu.PressInvite();
                }

                if (why == null && json.Value<bool?>("toggle_panel") == true)
                {
                    PlayersPanel.Instance.Visible = !PlayersPanel.Instance.Visible;
                }

                if (why != null)
                {
                    throw new InvalidOperationException(why);
                }

                Dictionary<string, object> report = PlayersMenu.Report();
                report["roster"] = Session.Instance.Roster.Report();
                report["panelVisible"] = PlayersPanel.Instance.Visible;
                return Json(report);
            });
        Add(addTool, "steam", "N-01, N-03: the Steam connection whichever is in use: whether Steam runs, this account, the lobby of the room hosted or joined (and its room name), the connections, messages and bytes over Steam, the last lobby search, and its friends (whether invites can be sent, the overlay, the rich presence friends read, the friends' requests and the last); {loopback: [sizes], reliable: true} sends messages of those sizes through a pair of Steam connections inside this game (Steam's own loopback) with the layer's send and receive code and compares them; {invite: true} opens Steam's invite dialog for the room; TEST AID {friendJoin: '<lobby id>', allowOwnAccount: true}: a friend's request for that lobby as Steam makes one for an invite or Join Game (allowOwnAccount: a room of this Steam account goes on to the join, which refuses it: two copies on one computer share one account). With the game's handling of it (friend_joins).", false,
            "{\"type\":\"object\",\"properties\":{\"loopback\":{\"type\":\"array\",\"items\":{\"type\":\"integer\"}},\"reliable\":{\"type\":\"boolean\"},\"invite\":{\"type\":\"boolean\"},\"friendJoin\":{\"type\":\"string\"},\"allowOwnAccount\":{\"type\":\"boolean\"},\"source\":{\"type\":\"string\"}}}",
            args =>
            {
                RealtimeService.Scripts.SteamworksNetLayer.SteamService steam = TransportSwitch.Instance.SteamLayer;
                if (!TransportSwitch.SteamRunning)
                {
                    throw new InvalidOperationException("Steam is not running in this game");
                }

                JObject json = Parse(args);
                Dictionary<string, object> report = steam.Report();
                report["inUse"] = TransportSwitch.UsingSteam;
                if (json["loopback"] is JArray sizes)
                {
                    report["loopback"] = steam.Loopback(sizes.Select(t => (int)t).ToArray(), json.Value<bool?>("reliable") ?? true);
                }

                if (json.Value<bool?>("invite") == true)
                {
                    report["inviteDialogOpened"] = TransportSwitch.Instance.OpenInviteDialog();
                }

                if (json.Value<string>("friendJoin") is { } lobby)
                {
                    if (!ulong.TryParse(lobby, out ulong lobbyId) || lobbyId == 0)
                    {
                        throw new ArgumentException("friendJoin: a lobby's id (the host's steam report: lobby)");
                    }

                    steam.RequestFriendJoin(lobbyId, json.Value<string>("source"), json.Value<bool?>("allowOwnAccount") == true);
                    report["friendJoinRequested"] = lobby;
                }

                return Json(report);
            });
        Add(addTool, "friend_joins", "N-03: the game's handling of friends' requests to join (Steam invites, Join Game, a start by Steam): what it is waiting to join, what it asked the player, how many came and were joined, and the last events.", true, null, _ => Json(FriendJoins.Report()));
        Add(addTool, "test_host_save", "TEST AID: on the host, write the profile's progress and world map as the game does after a change (nothing is changed), so the guests are sent the world again.", false, null, TestHostSave);
        Add(addTool, "test_guest_action", "TEST AID: on a guest, try what only the host may do ({action: 'load_game' | 'save'}) and report whether it was refused.", false,
            "{\"type\":\"object\",\"properties\":{\"action\":{\"type\":\"string\"}},\"required\":[\"action\"]}",
            TestGuestAction);
        Add(addTool, "pointers", "P-01, P-02: this game's pointer (where it is: the world map, a settlement or hidden, and its ground position) and the other players' as this game shows them (their place, position, how long ago, whether shown and where on the screen).", true, null, _ => Json(Session.Instance.Pointers.Report()));
        Add(addTool, "test_activity", "TEST AID (P-03), in a settlement: this game's player does something the others see, through the game's own controls (the harness moves no mouse on an unfocused copy): {pick: id} a building picked as a click does (its panel opens; 0 closes it), {harvest: true, cancel: false} the harvest panel's first slot of that kind clicked (its circle follows this game's mouse; false leaves the tool), {plan: 'building'} the build menu's building clicked (its plan follows the mouse; '' gives it up), {remove: true} the remove tool's button (false leaves it), {hover: id} that building counted as under the pointer by the remove tool's indicator (the game sets its hover from the real mouse every frame; 0: the mouse's again); B-02: {at: [x, y]} plans held at that field instead of the mouse's ([] the mouse again), {click: true} the world counted as clicked in this frame (before {plan}: the build menu places it there and, for a repeatable building, starts the next at once as a real click does). Answers with pointers (this game's activity and the others' as shown) and the ghosts.", false,
            "{\"type\":\"object\",\"properties\":{\"pick\":{\"type\":\"integer\"},\"harvest\":{\"type\":\"boolean\"},\"cancel\":{\"type\":\"boolean\"},\"plan\":{\"type\":\"string\"},\"remove\":{\"type\":\"boolean\"},\"hover\":{\"type\":\"integer\"},\"at\":{\"type\":\"array\",\"items\":{\"type\":\"integer\"}},\"click\":{\"type\":\"boolean\"}}}",
            args =>
            {
                JObject json = Parse(args);
                IGameServices game = Eremite.Controller.GameController.Instance?.GameServices ?? throw new InvalidOperationException("this game is in no settlement");
                List<string> done = new List<string>();
                Eremite.Buildings.Building Building(int id) =>
                    game.BuildingsService.Buildings.TryGetValue(id, out Eremite.Buildings.Building b) ? b
                    : game.BuildingsService.Constructions.TryGetValue(id, out b) ? b
                    : throw new ArgumentException($"no building with id {id}");

                if (json.Value<int?>("pick") is { } pick)
                {
                    game.GameInputService.Pick(pick == 0 ? null : Building(pick));
                    done.Add(pick == 0 ? "unpicked" : $"picked {pick}");
                }

                if (json.Value<bool?>("harvest") is { } harvest)
                {
                    if (harvest)
                    {
                        Eremite.View.HUD.HarvestPanel panel = UnityEngine.Object.FindObjectOfType<Eremite.View.HUD.HarvestPanel>(true) ?? throw new InvalidOperationException("no harvest panel in this scene");
                        bool cancel = json.Value<bool?>("cancel") ?? false;
                        Eremite.View.HUD.HarvestSlot slot = panel.slots.FirstOrDefault(x => x != null && x.gameObject.activeInHierarchy && x.IsCancel == cancel)
                                                            ?? panel.slots.FirstOrDefault(x => x != null && x.IsCancel == cancel)
                                                            ?? throw new InvalidOperationException("no harvest slot of that kind");
                        panel.OnClick(slot);
                        if (!game.ModeService.HarvestMode.Value)
                        {
                            panel.OnClick(slot);
                        }

                        done.Add($"harvest slot clicked ({slot.Model.Name}, cancel {cancel})");
                    }
                    else
                    {
                        game.ModeService.HarvestSlotUnselected();
                        done.Add("harvest tool left");
                    }
                }

                // B-02: plans held at a field instead of the mouse ([] lets them follow it again); the world clicked in this frame
                if (json["at"] is JArray at)
                {
                    Patches.TestPlacing_Patches.At = at.Count >= 2 ? new Vector2Int((int)at[0], (int)at[1]) : null;
                    done.Add(at.Count >= 2 ? $"plans held at {at[0]},{at[1]}" : "plans follow the mouse");
                }

                if (json.Value<bool?>("click") == true)
                {
                    Patches.TestPlacing_Patches.ClickFrame = Time.frameCount;
                    done.Add("the world clicked in this frame");
                }

                if (json.Value<string>("plan") is { } plan)
                {
                    Eremite.View.HUD.Construction.BuildingsPanel panel = ActivityState.Panel() ?? throw new InvalidOperationException("no build menu in this scene");
                    if (plan.Length == 0)
                    {
                        game.ModeService.Back();
                        done.Add("plan given up");
                    }
                    else
                    {
                        Eremite.Buildings.BuildingModel model = Eremite.MB.Settings.Buildings.FirstOrDefault(b => string.Equals(b.Name, plan, StringComparison.OrdinalIgnoreCase)
                                                                                                              || string.Equals(b.displayName?.Text, plan, StringComparison.OrdinalIgnoreCase))
                                                                ?? throw new ArgumentException($"no building '{plan}'");
                        panel.OnBuildingClicked(model);
                        done.Add($"build menu: {model.Name}");
                    }
                }

                if (json.Value<bool?>("remove") is { } remove)
                {
                    if (remove)
                    {
                        game.ModeService.BuildingDestructionButtonClicked();
                        done.Add("remove tool");
                    }
                    else
                    {
                        game.ModeService.Back();
                        done.Add("remove tool left");
                    }
                }

                if (json.Value<int?>("hover") is { } hover)
                {
                    ActivityState.TestHover = hover == 0 ? 0 : Building(hover).Id;
                    done.Add(hover == 0 ? "the mouse's hover again" : $"{hover} held under the pointer for the remove tool");
                }

                Dictionary<string, object> report = Session.Instance.Pointers.Report();
                report["done"] = done;
                report["ghosts"] = GuestGhosts.Report();
                return Json(report);
            });
        Add(addTool, "test_pointer", "TEST AID (P-01, P-02): this game's pointer put at the ground position {x, y, z} (the world map's plane is z = 0, a settlement's y = 0) instead of the mouse's, sent even while the window is unfocused; {clear: true} the mouse again. Answers with pointers.", false,
            "{\"type\":\"object\",\"properties\":{\"x\":{\"type\":\"number\"},\"y\":{\"type\":\"number\"},\"z\":{\"type\":\"number\"},\"clear\":{\"type\":\"boolean\"}}}",
            args =>
            {
                JObject json = Parse(args);
                Session.Instance.Pointers.TestPosition = json.Value<bool?>("clear") == true ? null
                    : new Vector3(json.Value<float?>("x") ?? 0f, json.Value<float?>("y") ?? 0f, json.Value<float?>("z") ?? 0f);
                return Json(Session.Instance.Pointers.Report());
            });
        Add(addTool, "window", "TEST AID, for a person playing two copies: this game's window made {width} x {height} pixels (default 1920 x 1080) and windowed, then moved to {x, y} (pixels from the top left of display {display}: an index in the answer's displays, by default the one it is on) when either is given. For this run only: the game's own settings (Options) keep their resolution. {read: true} changes nothing. Answers with the window and the displays.", false,
            "{\"type\":\"object\",\"properties\":{\"width\":{\"type\":\"integer\"},\"height\":{\"type\":\"integer\"},\"x\":{\"type\":\"integer\"},\"y\":{\"type\":\"integer\"},\"display\":{\"type\":\"integer\"},\"read\":{\"type\":\"boolean\"}}}",
            args =>
            {
                JObject json = Parse(args);
                if (json.Value<bool?>("read") != true)
                {
                    Screen.SetResolution(json.Value<int?>("width") ?? 1920, json.Value<int?>("height") ?? 1080, FullScreenMode.Windowed);
                    int? x = json.Value<int?>("x"), y = json.Value<int?>("y");
                    if (x.HasValue || y.HasValue)
                    {
                        MoveWindowLater(json.Value<int?>("display"), new Vector2Int(x ?? 0, y ?? 0)).Forget();
                    }
                }

                return Json(WindowReport());
            });
        Add(addTool, "embark_mirror", "W-05: the embark screen this game shows (closed, or its field, difficulty, caravan, effects and goods picked, town name) and, on a guest, the host's as last received, whether they are the same, and how many of the guest's own picks were refused.", true, null, _ => Json(EmbarkMirror.Report()));
        Add(addTool, "test_drop", "TEST AID (E-03), on a guest: its connection to the host lost as a network failure would (the socket closed without a word), and the network kept away for {seconds} (default 10). The game tries to get back in (status: recovery) and, once in, is sent the host's world and settlement again.", false,
            "{\"type\":\"object\",\"properties\":{\"seconds\":{\"type\":\"number\"}}}",
            args =>
            {
                float seconds = Parse(args).Value<float?>("seconds") ?? 10f;
                bool dropped = TransportSwitch.Instance.Active switch
                {
                    RealtimeService.Scripts.DirectLayer.DirectService direct => direct.SimulateDrop(seconds),
                    RealtimeService.Scripts.PhotonService.PhotonService photon => photon.SimulateDrop(seconds), // N-06
                    _ => throw new InvalidOperationException("only the Direct and Photon connections can lose their connection on purpose"),
                };
                if (!dropped)
                {
                    throw new InvalidOperationException("this game is no guest in a session");
                }

                return Json(new Dictionary<string, object> { ["dropped"] = true, ["seconds"] = seconds });
            });
        Add(addTool, "settlement", "R-01: this game's settlement as fingerprints to compare with another game's: a count and a hash per part of the settlement's state (as the game would save it), the whole's hash (every part but the camera), and with {detail: true} every building and actor by id; {dump: part, id: 'villagers:200'} returns one part, or one building or actor of it, as the game would save it. Null when this game is in no settlement. scripts/dev.sh's mp_compare compares host and guest.", true,
            "{\"type\":\"object\",\"properties\":{\"detail\":{\"type\":\"boolean\"},\"dump\":{\"type\":\"string\"},\"id\":{\"type\":\"string\"}}}",
            args =>
            {
                JObject json = Parse(args);
                if (json.Value<string>("dump") is { } part)
                {
                    return SettlementFingerprint.Dump(part, json.Value<string>("id")) ?? "null";
                }

                return Json(SettlementFingerprint.Take(json.Value<bool?>("detail") ?? false));
            });
        Add(addTool, "settlement_hold", "L-01, on the host: {start: true} starts its settlement's clock without waiting for the guests any longer (as its window's button does); TEST AID {keep: true} keeps the clock held once every guest is in (to compare fingerprints at the start), {keep: false} lets it go when they are.", false,
            "{\"type\":\"object\",\"properties\":{\"start\":{\"type\":\"boolean\"},\"keep\":{\"type\":\"boolean\"}}}",
            args =>
            {
                JObject json = Parse(args);
                SettlementSyncService settlement = Session.Instance.Settlement;
                if (json.Value<bool?>("keep") is { } keep)
                {
                    settlement.KeepHolding = keep;
                }

                if (json.Value<bool?>("start") == true)
                {
                    settlement.StartNow();
                }

                return Json(settlement.Report());
            });
        Add(addTool, "guest_gates", "R-02: what keeps a guest's game from stepping the host's settlement: whether its simulation is off now, how many update subscriptions are held back and of which types ({detail: true} lists them, and the subscriptions that run), the ids its previews took, the season changes skipped. TEST AID {enabled: false} lets the guest's game simulate again (true: gated again).", false,
            "{\"type\":\"object\",\"properties\":{\"detail\":{\"type\":\"boolean\"},\"enabled\":{\"type\":\"boolean\"}}}",
            args =>
            {
                JObject json = Parse(args);
                if (json.Value<bool?>("enabled") is { } enabled)
                {
                    GuestSimulation.Enabled = enabled;
                }

                return Json(GuestSimulation.Report(json.Value<bool?>("detail") ?? false));
            });
        Add(addTool, "state_sync", "R-04, R-05: the host's settlement sent to the guests part by part (objectives, calendar, main storage, buildings' goods, trends): on the host each part's version, changes and wholes sent and bytes; on a guest the version it holds, changes and wholes written, changes out of step, failures. {detail: true} adds which views were told of the host's changes and which listeners were left out. TEST AID {whole: true}: the host sends every part whole (a guest asks for them).", false,
            "{\"type\":\"object\",\"properties\":{\"detail\":{\"type\":\"boolean\"},\"whole\":{\"type\":\"boolean\"}}}",
            args =>
            {
                JObject json = Parse(args);
                if (json.Value<bool?>("whole") == true)
                {
                    Session.Instance.State.TestSendWhole();
                }

                return Json(Session.Instance.State.Report(json.Value<bool?>("detail") ?? false));
            });
        Add(addTool, "guest_actions", "C-01: what a guest's player may do in the host's settlement: the game methods guarded (the audit), those asked of the host now and those refused by name, what was asked, done and refused on each side.", true,
            null, _ => Json(GuestActions.Report()));
        Add(addTool, "test_building_action", "TEST AID (C-03), in a settlement, for what the harness has no tool for: {action: 'rotate' | 'mirror', id} turns or mirrors building id in place as the game's key does (its checks, then the game's mover); {action: 'remove_resource', x, y} removes the deposit, lake or spring on that field as the destruction mode's click does (its question opens: answer it with the harness's ui_decision). On a guest each is asked of the host.", false,
            "{\"type\":\"object\",\"properties\":{\"action\":{\"type\":\"string\"},\"id\":{\"type\":\"integer\"},\"x\":{\"type\":\"integer\"},\"y\":{\"type\":\"integer\"}},\"required\":[\"action\"]}",
            TestBuildingAction);
        Add(addTool, "test_call", TestCall.Description, false,
            "{\"type\":\"object\",\"properties\":{\"on\":{\"type\":\"string\"},\"id\":{\"type\":\"integer\"},\"x\":{\"type\":\"integer\"},\"y\":{\"type\":\"integer\"},\"name\":{\"type\":\"string\"},\"match\":{\"type\":\"object\"},\"includeInactive\":{\"type\":\"boolean\"},\"method\":{\"type\":\"string\"},\"args\":{\"type\":\"array\"}},\"required\":[\"on\",\"method\"]}",
            TestCall.Call);
        Add(addTool, "test_spawn_building", "TEST AID (C-08), on the host in a settlement: a finished building of {model} on the field {x, y} made as the game makes one outside the build menu (a glade's event, a building an effect spawns: BuildingCreator.CreateCompletedBuilding); without {model}, the glade events' models and (C-13) the special buildings'.", false,
            "{\"type\":\"object\",\"properties\":{\"model\":{\"type\":\"string\"},\"x\":{\"type\":\"integer\"},\"y\":{\"type\":\"integer\"}}}",
            TestSpawnBuilding);
        Add(addTool, "votes", "V-01: the picks in a session: the host's Picks setting (vote, host only, anyone) as this game holds it, the open votes with each player's choice and who has not chosen, what was cast, asked, refused and applied; on the host {close: true} closes every open vote now, as the votes panel's button does.", false,
            "{\"type\":\"object\",\"properties\":{\"close\":{\"type\":\"boolean\"}}}",
            args =>
            {
                Dictionary<string, object> report = Votes.Report();
                if (Parse(args).Value<bool?>("close") == true)
                {
                    if (!(Session.Instance?.IsHost ?? false))
                    {
                        throw new InvalidOperationException("only the host closes the votes");
                    }

                    report["closed"] = Votes.CloseAll();
                }

                return Json(report);
            });
        Add(addTool, "test_state_damage", "TEST AID (R-13), on a guest in the host's settlement: changes one part of this game's state by hand, as a fault would ({part}: gameObjectives, goods, hostility, effects or buildings); the checks find it within seconds and put it right with the host's part, written in place (state_sync: repairs).", false,
            "{\"type\":\"object\",\"properties\":{\"part\":{\"type\":\"string\"}},\"required\":[\"part\"]}",
            args => Json(new Dictionary<string, object> { ["done"] = Session.Instance.State.TestDamage(Parse(args).Value<string>("part")) }));
        Add(addTool, "clock", "R-03: this game's settlement clock (time, speed, pause, lock, the calendar) and the host's as last sent or heard, the guest's corrections and its pause and speed asked or refused, and the pauses the host's game left out in a session. {guestsMay: bool} sets the host's setting (guests may pause and change the speed). TEST AID {key: 'pause'|'unpause'|'switch'|'speed', scale}: what the player's key or button does on this game.", false,
            "{\"type\":\"object\",\"properties\":{\"guestsMay\":{\"type\":\"boolean\"},\"key\":{\"type\":\"string\"},\"scale\":{\"type\":\"number\"}}}",
            args =>
            {
                JObject json = Parse(args);
                if (json.Value<bool?>("guestsMay") is { } guestsMay)
                {
                    Configs.GuestsControlSpeed = guestsMay;
                }

                object scaleAfterKey = null;
                if (json.Value<string>("key") is { } key)
                {
                    scaleAfterKey = ClockSyncService.TestKey(key, json.Value<float?>("scale") ?? 1f);
                }

                Dictionary<string, object> report = Session.Instance.Clock.Report();
                report["scaleAfterKey"] = scaleAfterKey;
                return Json(report);
            });
        Add(addTool, "test_dlc", "TEST AID: both copies run on one Steam account, so they own the same DLCs. {owned: 'None' | 'Frogs' | 'Bats' | 'All'} makes this game's store answer as if it owned those ('real': what it owns), as the store's answer at start would; only fewer than it really owns, never more (docs/DLC.md); {cover: false} turns the host's DLC cover off on a guest (true: on again). Set it at the menu, on the player's own profile, and put it back before going home: the game's own profile load takes fewer DLCs than its profile had for a downgrade.", false,
            "{\"type\":\"object\",\"properties\":{\"owned\":{\"type\":\"string\"},\"cover\":{\"type\":\"boolean\"}}}",
            args =>
            {
                JObject json = Parse(args);
                if (json.Value<string>("owned") is { } owned)
                {
                    DlcCover.TestSetOwned(owned == "real" ? null : (Eremite.Model.DLCType)Enum.Parse(typeof(Eremite.Model.DLCType), owned, true));
                }

                if (json.Value<bool?>("cover") is { } cover)
                {
                    DlcCover.Enabled = cover;
                }

                return Json(new Dictionary<string, object> { ["owned"] = DlcCover.Describe(DlcCover.Owned), ["coverEnabled"] = DlcCover.Enabled, ["covering"] = DlcCover.Covering });
            });
        Add(addTool, "ui_scroll", "TEST AID (U-03), for looking at a long panel the harness cannot scroll: every active scroll view whose path contains {path} (default all) scrolled to {position} (0 the bottom, 1 the top), as a drag of its bar would. Answers with the paths scrolled.", false,
            "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"},\"position\":{\"type\":\"number\"}}}",
            args =>
            {
                JObject json = Parse(args);
                string filter = json.Value<string>("path") ?? "";
                float position = json.Value<float?>("position") ?? 0f;
                List<string> scrolled = new List<string>();
                foreach (UnityEngine.UI.ScrollRect scroll in UnityEngine.Object.FindObjectsOfType<UnityEngine.UI.ScrollRect>())
                {
                    string path = UiTree.Path(scroll.transform);
                    if (path.Contains(filter))
                    {
                        scroll.verticalNormalizedPosition = Mathf.Clamp01(position);
                        scrolled.Add(path);
                    }
                }

                return Json(new Dictionary<string, object> { ["scrolled"] = scrolled });
            });
        Add(addTool, "ui_tree", "TEST AID, read-only: for building this mod's UI from the game's parts. {find: text} lists loaded objects (inactive too) whose path contains it; {component: type name} those with such a component; {sprites: text} the loaded sprites whose name contains it; {path} (a path as find gives) dumps that object's subtree to {depth: 3} levels with components, rects, texts and localisation keys ({inactive: true} includes switched-off children).", true,
            "{\"type\":\"object\",\"properties\":{\"find\":{\"type\":\"string\"},\"component\":{\"type\":\"string\"},\"sprites\":{\"type\":\"string\"},\"path\":{\"type\":\"string\"},\"depth\":{\"type\":\"integer\"},\"inactive\":{\"type\":\"boolean\"},\"limit\":{\"type\":\"integer\"}}}",
            args =>
            {
                JObject json = Parse(args);
                int limit = json.Value<int?>("limit") ?? 40;
                if (json.Value<string>("find") is { } find)
                {
                    return Json(new Dictionary<string, object> { ["paths"] = UiTree.Find(find, limit) });
                }

                if (json.Value<string>("component") is { } component)
                {
                    return Json(new Dictionary<string, object> { ["paths"] = UiTree.WithComponent(component, limit) });
                }

                if (json.Value<string>("sprites") is { } sprites)
                {
                    return Json(new Dictionary<string, object> { ["sprites"] = UiTree.Sprites(sprites, limit) });
                }

                string path = json.Value<string>("path") ?? throw new ArgumentException("give {find} or {path}");
                return Json(new Dictionary<string, object> { ["tree"] = UiTree.Dump(path, json.Value<int?>("depth") ?? 3, json.Value<bool?>("inactive") ?? false) });
            });
    }

    /// <summary>The host's game writes its progress and world as it does after any change: the guests get the world again.</summary>
    private static string TestHostSave(string args)
    {
        if (!Session.Instance.IsHost)
        {
            throw new InvalidOperationException("this game hosts no session");
        }

        if (GameState.Meta == null)
        {
            throw new InvalidOperationException("this game's profile has not loaded");
        }

        GameState.Meta.MetaStateService.SaveState();
        GameState.Meta.WorldStateService.SaveState();
        return Json(new Dictionary<string, object> { ["saved"] = true, ["worldsSent"] = Session.Instance.World.WorldsSent });
    }

    private static void Add(Action<IDictionary<string, object>> addTool, string name, string description, bool readOnly, string schema, Func<string, string> handler)
    {
        Dictionary<string, object> tool = new Dictionary<string, object>
        {
            ["name"] = name,
            ["description"] = description,
            ["readOnly"] = readOnly,
            ["handler"] = (Func<string, string>)(args =>
            {
                if (Session.Instance == null)
                {
                    throw new InvalidOperationException("the multiplayer mod has not started");
                }

                return handler(args);
            }),
        };
        if (schema != null)
        {
            tool["inputSchema"] = schema;
        }

        addTool(tool);
    }

    private static JObject Parse(string args) => string.IsNullOrWhiteSpace(args) ? new JObject() : JObject.Parse(args);

    private static string Str(string args, string key) => Parse(args).Value<string>(key);

    private static string Json(object value) => JsonConvert.SerializeObject(value);

    /// <summary>The window tool's move: a few frames after the resize, which Unity applies at the end of its frame.</summary>
    private static async UniTaskVoid MoveWindowLater(int? display, Vector2Int at)
    {
        await UniTask.DelayFrame(5);
        List<DisplayInfo> displays = new List<DisplayInfo>();
        Screen.GetDisplayLayout(displays);
        DisplayInfo target = display is int i && i >= 0 && i < displays.Count ? displays[i] : Screen.mainWindowDisplayInfo;
        Screen.MoveMainWindowTo(target, at);
    }

    private static Dictionary<string, object> WindowReport()
    {
        List<DisplayInfo> displays = new List<DisplayInfo>();
        Screen.GetDisplayLayout(displays);
        return new Dictionary<string, object>
        {
            ["width"] = Screen.width,
            ["height"] = Screen.height,
            ["mode"] = Screen.fullScreenMode.ToString(),
            ["position"] = new[] { Screen.mainWindowPosition.x, Screen.mainWindowPosition.y },
            ["display"] = Screen.mainWindowDisplayInfo.name,
            ["displays"] = displays.Select(d => new Dictionary<string, object>
            {
                ["name"] = d.name,
                ["size"] = new[] { d.width, d.height },
                ["workArea"] = new[] { d.workArea.x, d.workArea.y, d.workArea.width, d.workArea.height },
            }).ToList(),
        };
    }

    /// <summary>Starts a host, join or leave; its outcome shows in status (lastOperation, lastResult).</summary>
    private static string Start(string name, Func<UniTask<Result>> operation)
    {
        Session session = Session.Instance;
        string why = name == "leave" ? (session.InRoom ? null : "this game is in no session") : session.WhyNot(name == "host");
        if (why != null)
        {
            throw new InvalidOperationException(why);
        }

        s_LastOperation = name;
        s_LastResult = "running";
        Run(name, operation).Forget();
        return Json(new Dictionary<string, object> { ["started"] = name });
    }

    private static async UniTaskVoid Run(string name, Func<UniTask<Result>> operation)
    {
        try
        {
            Result result = await operation();
            s_LastResult = result.Successful ? "ok" : "failed: " + result.Message;
        }
        catch (Exception e)
        {
            s_LastResult = "failed: " + e.Message;
            Plugin.Log.LogError($"{name} failed: {e}");
        }
    }

    private static string Configure(string args)
    {
        JObject json = Parse(args);
        if (json.Value<string>("name") is { } name)
        {
            Configs.PlayerName = name;
        }

        if (json.Value<int?>("port") is { } port)
        {
            if (port < 1024 || port > 65535)
            {
                throw new ArgumentException("port: 1024 to 65535");
            }

            Configs.Port = port;
        }

        if (json.Value<string>("playerId") is { } id)
        {
            if (Session.Instance.InRoom || SessionProfile.Active)
            {
                throw new InvalidOperationException("the player ID changes outside a session only");
            }

            Configs.PlayerId = id;
        }

        if (json.Value<string>("picks") is { } picks)
        {
            // V-01: the host's Picks setting by one of its dropdown's choices, or vote / host / anyone
            Configs.SetPicks(picks);
        }

        if (json.Value<string>("joinAddress") is { } address)
        {
            Configs.JoinAddress = address;
        }

        // N-02: the room's name when hosting on Steam, the room joined on Steam, the session's password
        if (json.Value<string>("roomName") is { } roomName)
        {
            Configs.RoomName = roomName;
        }

        // N-05: the hosted session in the open sessions' list or not (from the next host)
        if (json.Value<bool?>("listSession") is { } listSession)
        {
            Configs.ListSession = listSession;
        }

        // B-02: the other players' pointers in a settlement
        if (json.Value<bool?>("settlementPointers") is { } settlementPointers)
        {
            Configs.SettlementPointers = settlementPointers;
        }

        if (json.Value<string>("joinRoom") is { } joinRoom)
        {
            Configs.JoinRoom = joinRoom;
        }

        if (json.Value<string>("password") is { } password)
        {
            Configs.RoomPassword = password;
        }

        if (json.Value<string>("photonRegion") is { } region)
        {
            // N-06: a region's name, or its code
            Configs.PhotonRegion = Configs.PhotonRegions.FirstOrDefault(r => r.Name.Equals(region, StringComparison.OrdinalIgnoreCase) || r.Code.Equals(region, StringComparison.OrdinalIgnoreCase)).Name
                ?? throw new ArgumentException("photonRegion: one of " + string.Join(", ", Configs.PhotonRegions.Select(r => r.Name)));
        }

        if (json.Value<string>("connection") is { } connection)
        {
            // N-04: the setting, made the connection in use at once when nothing is under way (Session.SelectTransport)
            Configs.Connection = connection.Equals("steam", StringComparison.OrdinalIgnoreCase) ? Configs.ConnectionSteam
                : connection.Equals("photon", StringComparison.OrdinalIgnoreCase) ? Configs.ConnectionPhoton
                : connection.Equals("address", StringComparison.OrdinalIgnoreCase) || connection.Equals("direct", StringComparison.OrdinalIgnoreCase) ? Configs.ConnectionAddress
                : throw new ArgumentException("connection: Steam, Photon or Address");
            Session.Instance.SelectTransport().Forget();
        }

        return Json(new Dictionary<string, object>
        {
            ["name"] = Configs.PlayerName, ["port"] = Configs.Port, ["playerId"] = Configs.PlayerId, ["joinAddress"] = Configs.JoinAddress,
            ["roomName"] = Configs.RoomName, ["joinRoom"] = Configs.JoinRoom, ["passwordSet"] = RoomPassword.IsSet, ["listSession"] = Configs.ListSession,
            ["connection"] = Configs.Connection, ["transport"] = Configs.ConnectionName(TransportSwitch.InUse), ["photonRegion"] = Configs.PhotonRegion, ["photonAppIdSet"] = Configs.PhotonAppId.Length > 0, ["steamRunning"] = TransportSwitch.SteamRunning,
            ["settlementPointers"] = Configs.SettlementPointers,
            ["modsTab"] = ModsTab.Report(),
        });
    }

    private static string Status()
    {
        Session session = Session.Instance;
        ProfilesService profiles = GameState.Profiles;
        Dictionary<string, object> status = new Dictionary<string, object>
        {
            ["version"] = Plugin.PLUGIN_VERSION,
            ["build"] = BuildIdentity.Local().Report(),
            ["phase"] = GameState.Current.ToString(),
            ["profile"] = profiles != null ? profiles.GetProfileDisplayName() : null,
            ["onSessionProfile"] = SessionProfile.Active,
            ["ownProfile"] = SessionProfile.Own != null && profiles != null ? profiles.GetProfileDisplayName(SessionProfile.Own) : null,
            ["profileFolder"] = profiles != null ? profiles.GetProfileFolderPath() : null,
            ["inRoom"] = session.InRoom,
            ["isHost"] = session.IsHost,
            ["room"] = session.RoomName,
            ["transport"] = Configs.ConnectionName(TransportSwitch.InUse),
            ["connectionSetting"] = Configs.Connection,
            // N-06: Photon's region as set and as connected (null out of Photon)
            ["photonRegion"] = Configs.PhotonRegion,
            ["photonConnectedRegion"] = TransportSwitch.Instance.PhotonLayer.ConnectedRegion,
            ["connection"] = session.Connection.CurrentState.ToString(),
            // E-03: getting back in after a drop
            ["recovery"] = new Dictionary<string, object>
            {
                ["running"] = session.Connection.IsRecovering,
                ["last"] = session.Connection.LastRecovery.ToString(),
                ["tries"] = session.Connection.RecoveryTries,
                ["lastError"] = session.Connection.RecoveryLastError,
            },
            ["busy"] = session.Busy,
            ["lastOperation"] = s_LastOperation,
            ["lastResult"] = s_LastResult,
            ["notice"] = session.Notice,
            ["noticeSecondsAgo"] = session.Notice.Length > 0 ? Math.Round(Time.realtimeSinceStartup - session.NoticeAt, 1) : (object)null,
            ["name"] = Configs.PlayerName,
            ["port"] = Configs.Port,
            ["players"] = session.Players().Select(p => new Dictionary<string, object>
            {
                ["name"] = p.Name,
                ["actor"] = p.ActorID,
                ["host"] = p.IsHost,
                ["local"] = p.IsLocal,
                ["userId"] = p.UserID,
            }).ToList(),
            ["sync"] = new Dictionary<string, object>
            {
                ["phase"] = session.Sync.Phase.ToString(),
                ["failReason"] = session.Sync.FailReason,
                ["hostBuild"] = session.Sync.HostIdentity?.Report(),
                ["snapshotsSent"] = session.Sync.SnapshotsSent,
                ["joinsRefused"] = session.Sync.JoinsRefused,
                ["passwordSet"] = RoomPassword.IsSet,
                ["refusedPasswordMissing"] = RoomPassword.RefusedMissing,
                ["refusedPasswordWrong"] = RoomPassword.RefusedWrong,
            },
            ["worldSync"] = new Dictionary<string, object>
            {
                ["worldLoaded"] = session.World.WorldLoaded,
                ["loading"] = session.World.Loading,
                ["loadError"] = session.World.LoadError,
                ["hostPhase"] = session.IsGuest ? session.World.HostPhase.ToString() : null,
                ["worldsSent"] = session.World.WorldsSent,
                ["worldsLoaded"] = session.World.WorldsLoaded,
                ["hostSettlement"] = session.IsGuest ? session.World.HostSettlement : null,
                ["settlementsLoaded"] = session.World.SettlementsLoaded,
                ["inPlace"] = WorldInPlace.Report(),
                ["refusedOnTheMap"] = Patches.WorldGuest_Patches.Refused,
            },
            ["dlc"] = new Dictionary<string, object>
            {
                ["owned"] = DlcCover.Describe(DlcCover.Owned),
                ["host"] = DlcCover.Host is { } host ? DlcCover.Describe(host) : null,
                ["covering"] = DlcCover.Covering,
                ["coverEnabled"] = DlcCover.Enabled,
                ["answers"] = GameState.Meta?.DLCsService is { } dlcs ? new Dictionary<string, object>
                {
                    ["Frogs"] = dlcs.HasDLC(Eremite.Model.DLCType.Frogs),
                    ["Bats"] = dlcs.HasDLC(Eremite.Model.DLCType.Bats),
                } : null,
                ["downgradePopupWaiting"] = GameState.Meta?.DLCsService?.DowngradeTask.Value != null,
            },
            ["settlement"] = session.Settlement.Report(),
            ["guestSimulation"] = GuestSimulation.Report(false),
            ["world"] = WorldSyncService.Fingerprint(),
            ["menu"] = new Dictionary<string, object>
            {
                ["card"] = MenuDoor.CardShown,
                ["screenOpen"] = MenuDoor.Instance != null && MenuDoor.Instance.Popup != null && MenuDoor.Instance.Popup.Open,
            },
        };
        return Json(status);
    }

    private static string TestSpawnBuilding(string args)
    {
        if (GuestSimulation.Off)
        {
            throw new InvalidOperationException("only the host's game makes buildings");
        }

        if (Eremite.Controller.GameController.Instance?.GameServices == null)
        {
            throw new InvalidOperationException("this game is in no settlement");
        }

        JObject json = Parse(args);
        string name = json.Value<string>("model");
        if (name == null)
        {
            return Json(new Dictionary<string, object>
            {
                ["relics"] = Eremite.GameMB.Settings.Relics.Select(r => r.Name).ToList(),
                // C-13: the special buildings, by their models' kinds
                ["special"] = Eremite.GameMB.Settings.Buildings
                    .Where(b => b is Eremite.Buildings.BlackMarketModel or Eremite.Buildings.ShrineModel or Eremite.Buildings.PoroModel or Eremite.Buildings.PerkCrafterModel
                        or Eremite.Buildings.AltarModel or Eremite.Buildings.SealModel or Eremite.Buildings.PortModel)
                    .Select(b => $"{b.Name} ({b.GetType().Name.Replace("Model", "")}, {b.size.x}x{b.size.y})").ToList(),
            });
        }

        Eremite.Buildings.BuildingModel model = Eremite.GameMB.Settings.GetBuilding(name) ?? throw new ArgumentException($"no building {name}");
        Eremite.Buildings.Building building = new Eremite.Buildings.BuildingCreator().CreateCompletedBuilding(model, new Vector2Int(json.Value<int>("x"), json.Value<int>("y")));
        return Json(new Dictionary<string, object> { ["made"] = building.Id, ["model"] = model.Name, ["field"] = new[] { building.Field.x, building.Field.y } });
    }

    private static string TestBuildingAction(string args)
    {
        Eremite.Services.IGameServices game = Eremite.Controller.GameController.Instance?.GameServices
            ?? throw new InvalidOperationException("this game is in no settlement");
        JObject json = Parse(args);
        string action = json.Value<string>("action");
        switch (action)
        {
            case "rotate":
            case "mirror":
            {
                int id = json.Value<int>("id");
                if (!game.BuildingsService.Buildings.TryGetValue(id, out Eremite.Buildings.Building building))
                {
                    throw new ArgumentException($"no building {id}");
                }

                Eremite.Buildings.BuildingModel model = building.BuildingModel;
                bool can = action == "rotate"
                    ? model.canRotate && game.ConstructionService.CanBeRotatedInPlace(building)
                    : model.canRotate && model.canBeMirrored && game.ConstructionService.CanBeMirroredInPlace(building);
                if (!can)
                {
                    throw new InvalidOperationException($"{building.ModelName} {id} cannot be {(action == "rotate" ? "turned" : "mirrored")} where it stands (the game's key refuses it)");
                }

                if (action == "rotate")
                {
                    new Eremite.Buildings.BuildingMover().RotateBuildingInPlace(building);
                }
                else
                {
                    new Eremite.Buildings.BuildingMover().MirrorBuildingInPlace(building);
                }

                return Json(new Dictionary<string, object> { ["action"] = action, ["id"] = id, ["rotation"] = building.Rotation, ["mirrored"] = building.IsMirrored });
            }
            case "remove_resource":
            {
                Vector2Int field = new(json.Value<int>("x"), json.Value<int>("y"));
                if (((Eremite.Services.DepositsService)game.DepositsService).Deposits.TryGetValue(field, out Eremite.MapObjects.ResourceDeposit deposit))
                {
                    deposit.RemoveManually();
                    return Json(new Dictionary<string, object> { ["action"] = action, ["question"] = $"remove the deposit {deposit.Model.Name}?" });
                }

                if (((Eremite.Services.LakesService)game.LakesService).Lakes.TryGetValue(field, out Eremite.MapObjects.Lake lake))
                {
                    lake.RemoveManually();
                    return Json(new Dictionary<string, object> { ["action"] = action, ["question"] = $"remove the lake {lake.Model.Name}?" });
                }

                if (((Eremite.Services.SpringsService)game.SpringsService).Springs.TryGetValue(field, out Eremite.MapObjects.Spring spring))
                {
                    spring.RemoveManually();
                    return Json(new Dictionary<string, object> { ["action"] = action, ["question"] = $"remove the spring {spring.Model.Name}?" });
                }

                throw new ArgumentException($"no deposit, lake or spring at {field.x},{field.y}");
            }
            default:
                throw new ArgumentException("action: rotate, mirror or remove_resource");
        }
    }

    private static string TestGuestAction(string args)
    {
        if (!SessionProfile.Active)
        {
            throw new InvalidOperationException("this game is not a guest on the session's profile");
        }

        string action = Str(args, "action");
        string noticeBefore = Session.Instance.Notice;
        float noticeAtBefore = Session.Instance.NoticeAt;
        switch (action)
        {
            case "load_game":
                GameState.Main.LoadGame().Forget();
                break;
            case "save":
                string path = System.IO.Path.Combine(SessionProfile.Folder, WorldSyncService.MetaFile);
                DateTime before = System.IO.File.GetLastWriteTimeUtc(path);
                GameState.Meta.MetaStateService.SaveState();
                GameState.Meta.WorldStateService.SaveState();
                DateTime after = System.IO.File.GetLastWriteTimeUtc(path);
                return Json(new Dictionary<string, object> { ["action"] = action, ["refused"] = before == after, ["fileWritten"] = before != after });
            default:
                throw new ArgumentException("action: load_game or save");
        }

        return Json(new Dictionary<string, object>
        {
            ["action"] = action,
            ["refused"] = Session.Instance.NoticeAt > noticeAtBefore,
            ["notice"] = Session.Instance.Notice,
            ["phase"] = GameState.Current.ToString(),
        });
    }
}
