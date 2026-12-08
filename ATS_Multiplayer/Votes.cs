using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using ATS_Multiplayer.Services;
using Cysharp.Threading.Tasks;
using Eremite;
using Eremite.Buildings;
using Eremite.Controller;
using Eremite.Model;
using Eremite.Model.Orders;
using Eremite.Model.State;
using Eremite.Services;
using Eremite.View.HUD;
using Eremite.View.HUD.Orders;
using Eremite.View.Popups;
using Newtonsoft.Json.Linq;
using RealtimeService.Scripts;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>V-01: who chooses the picks in a session, the host's setting (the user, 2026-12-01).</summary>
internal enum PickMode
{
    /// <summary>Every player votes; most votes win, the host's vote breaks a tie.</summary>
    Vote,

    /// <summary>The host alone: a guest's choice is refused.</summary>
    HostOnly,

    /// <summary>Any player: the first choice the host receives stands.</summary>
    Anyone,
}

/// <summary>
/// V-01 to V-05: the picks of a settlement in a session: the yearly cornerstone (with decline, reroll and extend), the
/// blueprints from reputation (with reroll and extend), the newcomers and an order slot's options. A player's choice
/// reaches the game's service from its popup (or the harness); there each game's choice is stopped (<see cref="Patches.Votes_Patches"/>)
/// and goes by the host's setting (<see cref="Configs.Picks"/>): refused on a guest (only the host), asked of the host
/// (anyone: the first stands), or a vote. A vote is the host's: every player's choice, the host's own included, is
/// recorded by the pick's key; once every player in the room has chosen, or the host closes it, the option with most
/// votes wins (a tie: the host's choice, else the earliest), and the host's game applies it with the game's own code.
/// Every game shows the open votes (<see cref="Board"/>, sent as the state part <see cref="StateSync.VotesPart"/>, drawn by
/// the session window). A choice can be changed until the vote closes; a player who leaves loses theirs; a player who
/// joins gets the open votes with the part.
/// </summary>
internal static class Votes
{
    public const string Cornerstone = "cornerstone";
    public const string Blueprint = "blueprint";
    public const string Newcomers = "newcomers";
    public const string Order = "order";

    private sealed class Vote
    {
        public string Kind;
        public int Slot;
        public string Key;
        public readonly Dictionary<int, (string option, float at)> Choices = new();
    }

    /// <summary>The board every game shows: the host's mode and its open votes (a guest holds the host's copy).</summary>
    public sealed class VoteBoard
    {
        public string mode = Configs.PicksVote;
        public List<VoteShown> votes = new();
    }

    public sealed class VoteShown
    {
        public string kind;
        public int slot;
        public string key;
        public string title;
        public int players;
        public List<VoteChoice> choices = new();
        public List<string> waiting = new();
    }

    public sealed class VoteChoice
    {
        public string player;

        /// <summary>P-06: the player's actor, for their pointer's colour on the pick's window.</summary>
        public int actor = -1;
        public string option;
        public string label;
    }

    private static readonly Dictionary<string, Vote> s_Votes = new();
    private static (string kind, int slot, string option)? s_Applying;
    private static float s_NextDraw;
    private static int s_Cast;
    private static int s_Applied;
    private static int s_Asked;
    private static int s_Refused;
    private static string s_Last = "";

    /// <summary>A guest: the host's board as last sent.</summary>
    public static VoteBoard Shown { get; set; } = new();

    private static IGameServices Services => GameController.Instance?.GameServices;

    private static bool IsHost => Session.Instance?.IsHost == true;

    /// <summary>The setting in force: the host's own, or on a guest the host's as sent.</summary>
    public static PickMode Mode => IsHost ? Configs.Picks : Shown.mode switch
    {
        Configs.PicksHost => PickMode.HostOnly,
        Configs.PicksAnyone => PickMode.Anyone,
        _ => PickMode.Vote,
    };

    /// <summary>The board this game shows now.</summary>
    public static VoteBoard Current => IsHost ? Board() : Shown;

    // ---- the guards ----

    /// <summary>
    /// A pick reaching its service on this game: true lets it run (outside a session, the host applying a result, the
    /// host's game when its choice is not a vote, the game's own calls); false when it was refused, asked or voted.
    /// </summary>
    public static bool Let(string kind, int slot, string option)
    {
        if (Session.Instance == null || !Session.Instance.InRoom || Services == null)
        {
            return true;
        }

        if (s_Applying is { } applying && applying.kind == kind && applying.slot == slot && applying.option == option)
        {
            s_Applying = null;
            return true;
        }

        if (GuestSimulation.Off)
        {
            string key = Key(kind, slot);
            switch (Mode)
            {
                case PickMode.HostOnly:
                    s_Refused++;
                    GuestActions.SayRefused($"Only the host chooses {What(kind)}: the host's setting.");
                    return false;
                case PickMode.Anyone:
                    s_Asked++;
                    Session.Instance.Actions?.Ask("pick", Args(kind, slot, key, option), $"choose {What(kind)}");
                    return false;
                default:
                    s_Cast++;
                    Session.Instance.Actions?.Ask("vote", Args(kind, slot, key, option), $"vote on {What(kind)}");
                    Session.Tell($"Your vote on {What(kind)}: {Label(kind, slot, option)}.");
                    return false;
            }
        }

        if (!IsHost || Session.Instance.Players().Count < 2 || !FromPlayer())
        {
            return true;
        }

        if (Mode != PickMode.Vote)
        {
            // P-05: the host's own choice, when it is not a vote, told to the others
            IPlayer me = Session.Instance.Layer.GetLocalPlayer();
            ChatService.Instance?.HostTell(Chose(me?.Name, kind, slot, option), me?.ActorID ?? -1, me?.ActorID ?? -1, false);
            return true;
        }

        // The host's own choice is its vote
        Cast(Session.Instance.Layer.GetLocalPlayer().ActorID, kind, slot, Key(kind, slot), option, out string _);
        Session.Tell($"Your vote on {What(kind)}: {Label(kind, slot, option)}.");
        return false;
    }

    /// <summary>A call from a player's hand on the host's game (a popup, the harness, the test aid), not from the game's own logic.</summary>
    private static bool FromPlayer()
    {
        foreach (StackFrame frame in new StackTrace(2, false).GetFrames() ?? Array.Empty<StackFrame>())
        {
            Type type = frame.GetMethod()?.DeclaringType;
            string ns = type?.Namespace ?? "";
            if (ns.StartsWith("Eremite.View") || ns.StartsWith("ATS_Control") || type == typeof(TestCall))
            {
                return true;
            }
        }

        return false;
    }

    private static JObject Args(string kind, int slot, string key, string option) => new() { ["kind"] = kind, ["slot"] = slot, ["key"] = key, ["option"] = option };

    // ---- the picks on this game ----

    /// <summary>What a pick is known by on every game (its state's id, or an order slot's drawn options); null when there is none.</summary>
    public static string Key(string kind, int slot)
    {
        IGameServices game = Services;
        if (game == null)
        {
            return null;
        }

        switch (kind)
        {
            case Cornerstone:
                return game.CornerstonesService.GetCurrentPick() is { } pick ? $"{Cornerstone}:{pick.id}" : null;
            case Blueprint:
                return game.StateService.ReputationRewards.currentPick is { } blueprints ? $"{Blueprint}:{blueprints.id}" : null;
            case Newcomers:
                return game.StateService.Newcomers.current is { Count: > 0 } ? $"{Newcomers}:{game.StateService.Newcomers.id}" : null;
            case Order:
                List<OrderState> orders = game.OrdersService.Orders;
                OrderState order = slot >= 0 && slot < orders.Count ? orders[slot] : null;
                return order is { picked: false, picks: { Count: > 0 } } ? $"{Order}:{slot}:{string.Join(",", order.picks.Select(p => p.model))}" : null;
            default:
                return null;
        }
    }

    public static string What(string kind) => kind switch
    {
        Cornerstone => "the cornerstone",
        Blueprint => "the blueprint",
        Newcomers => "the newcomers",
        Order => "the order",
        _ => kind,
    };

    /// <summary>An option in the player's words (a cornerstone's or building's name, a group of newcomers, an order).</summary>
    public static string Label(string kind, int slot, string option)
    {
        try
        {
            switch (option)
            {
                case "decline":
                    return "decline";
                case "reroll":
                    return "reroll";
                case "extend":
                    return "see more";
            }

            IGameServices game = Services;
            switch (kind)
            {
                case Cornerstone:
                    return GameMB.Settings.GetEffect(option).DisplayName;
                case Blueprint:
                    return GameMB.Settings.GetBuilding(option).displayName.Text;
                case Newcomers:
                    NewcomersGroup group = game.StateService.Newcomers.current[int.Parse(option.Substring("group:".Length))];
                    return string.Join(", ", group.races.Select(r => $"{r.Value} {GameMB.Settings.GetRace(r.Key).displayName.Text}"));
                case Order:
                    OrderPickState pick = game.OrdersService.Orders[slot].picks[int.Parse(option.Substring("pick:".Length))];
                    return GameMB.Settings.GetOrder(pick.model).displayName.Text;
            }
        }
        catch (Exception)
        {
            // A label is only for the eye: the option's own name will do
        }

        return option;
    }

    /// <summary>P-05: an option as a notice says it: its name, or what declining, rerolling or seeing more does.</summary>
    private static string Choice(string kind, int slot, string option) => option switch
    {
        "decline" => "decline",
        "reroll" => "reroll",
        "extend" => "see more",
        _ => Label(kind, slot, option),
    };

    /// <summary>P-05: a player's pick in words ("Guest chose Lumber Mill as the blueprint", "Host rerolled the cornerstone").</summary>
    private static string Chose(string name, string kind, int slot, string option) => option switch
    {
        "decline" => $"{name ?? "Someone"} declined {What(kind)}.",
        "reroll" => $"{name ?? "Someone"} rerolled {What(kind)}.",
        "extend" => $"{name ?? "Someone"} asked to see more for {What(kind)}.",
        _ => $"{name ?? "Someone"} chose {Label(kind, slot, option)} as {What(kind)}.",
    };

    // ---- the host ----

    public static void RegisterHostHandlers()
    {
        ActionSyncService.Handle("vote", (args, asker) =>
        {
            string kind = args.Value<string>("kind");
            int slot = args.Value<int>("slot");
            string option = args.Value<string>("option");
            switch (Configs.Picks)
            {
                case PickMode.HostOnly:
                    return "only the host chooses now (the host's setting)";
                case PickMode.Anyone:
                    return ChooseAndTell(asker, kind, slot, args.Value<string>("key"), option);
                default:
                    return asker == null ? "no one asked" : Cast(asker.ActorID, kind, slot, args.Value<string>("key"), option, out string problem) ? null : problem;
            }
        });

        ActionSyncService.Handle("pick", (args, asker) =>
        {
            if (Configs.Picks == PickMode.HostOnly)
            {
                return "only the host chooses now (the host's setting)";
            }

            return ChooseAndTell(asker, args.Value<string>("kind"), args.Value<int>("slot"), args.Value<string>("key"), args.Value<string>("option"));
        });
    }

    /// <summary>P-05: a guest's pick applied (anyone), and who chose what told to the others (the chooser's game knows).</summary>
    private static string ChooseAndTell(IPlayer asker, string kind, int slot, string key, string option)
    {
        string words = Chose(asker?.Name, kind, slot, option);
        string problem = Choose(kind, slot, key, option);
        if (problem == null)
        {
            ChatService.Instance?.HostTell(words, asker?.ActorID ?? -1, asker?.ActorID ?? -1, false);
        }

        return problem;
    }

    /// <summary>Anyone: the choice applied at once if its pick is still open (the first stands).</summary>
    private static string Choose(string kind, int slot, string key, string option)
    {
        if (key == null || key != Key(kind, slot))
        {
            return $"{What(kind)} has been chosen already";
        }

        return Apply(kind, slot, option);
    }

    /// <summary>A player's vote recorded (a later one replaces theirs).</summary>
    private static bool Cast(int voter, string kind, int slot, string key, string option, out string problem)
    {
        problem = null;
        if (key == null || key != Key(kind, slot))
        {
            problem = $"{What(kind)} has been chosen already";
            return false;
        }

        if (!s_Votes.TryGetValue(key, out Vote vote))
        {
            vote = new Vote { Kind = kind, Slot = slot, Key = key };
            s_Votes[key] = vote;
            ChatService.Instance?.HostTell($"A vote on {What(kind)} is open: choose in its window.", -1, -1, true);
        }

        bool changed = vote.Choices.TryGetValue(voter, out (string option, float at) before);
        if (!changed || before.option != option)
        {
            // P-05: each player's vote told to the others (the voter's game says it to its player)
            string name = Session.Instance.Players().FirstOrDefault(p => p.ActorID == voter)?.Name ?? "Someone";
            string choice = Choice(kind, slot, option);
            ChatService.Instance?.HostTell(changed ? $"{name} changed their vote on {What(kind)}: {choice}." : $"{name} voted on {What(kind)}: {choice}.", voter, voter, false);
        }

        vote.Choices[voter] = (option, Time.unscaledTime);
        s_Cast++;
        return true;
    }

    /// <summary>Every frame (<see cref="ActionSyncService"/>): the host draws order slots' options, drops stale votes and closes those everyone has voted in.</summary>
    public static void Update()
    {
        if (!IsHost || Services == null)
        {
            s_Votes.Clear();
            return;
        }

        // Not while the settlement loads: drawing an order's options reads services that are not up yet
        if (Time.unscaledTime >= s_NextDraw && Services.Loaded && GameState.Current == GameState.Phase.Game)
        {
            s_NextDraw = Time.unscaledTime + 1f;
            DrawOrderOptions();
        }

        if (s_Votes.Count == 0)
        {
            return;
        }

        if (Configs.Picks != PickMode.Vote)
        {
            s_Votes.Clear();
            return;
        }

        HashSet<int> present = new HashSet<int>(Session.Instance.Players().Select(p => p.ActorID));
        foreach (Vote vote in s_Votes.Values.ToList())
        {
            if (vote.Key != Key(vote.Kind, vote.Slot))
            {
                s_Votes.Remove(vote.Key);
                continue;
            }

            foreach (int gone in vote.Choices.Keys.Where(v => !present.Contains(v)).ToList())
            {
                vote.Choices.Remove(gone);
            }

            if (present.All(vote.Choices.ContainsKey))
            {
                Resolve(vote);
            }
        }
    }

    /// <summary>
    /// V-05: an order slot's options drawn by the host as soon as it can be picked (the game draws them as the slot's popup
    /// first opens: a guest's game must not draw them, so the host's are drawn first and come as state).
    /// </summary>
    private static void DrawOrderOptions()
    {
        foreach (OrderState order in Services.OrdersService.Orders)
        {
            if (order.started && !order.picked && order.picks == null)
            {
                Services.OrdersService.GetPicksFor(order);
            }
        }
    }

    /// <summary>The host closes every open vote now, with the votes cast (one with none stays open).</summary>
    public static int CloseAll()
    {
        int closed = 0;
        foreach (Vote vote in s_Votes.Values.ToList())
        {
            if (vote.Choices.Count > 0 && vote.Key == Key(vote.Kind, vote.Slot))
            {
                Resolve(vote);
                closed++;
            }
        }

        return closed;
    }

    private static void Resolve(Vote vote)
    {
        s_Votes.Remove(vote.Key);
        int host = Session.Instance.Layer.GetLocalPlayer().ActorID;
        List<IGrouping<string, KeyValuePair<int, (string option, float at)>>> counted = vote.Choices.GroupBy(c => c.Value.option).ToList();
        int most = counted.Max(g => g.Count());
        List<IGrouping<string, KeyValuePair<int, (string option, float at)>>> tied = counted.Where(g => g.Count() == most).ToList();
        string winner = tied.Count == 1 ? tied[0].Key
            : vote.Choices.TryGetValue(host, out (string option, float at) hostChoice) && tied.Any(g => g.Key == hostChoice.option) ? hostChoice.option
            : tied.OrderBy(g => g.Min(c => c.Value.at)).First().Key;
        string label = Label(vote.Kind, vote.Slot, winner);
        // P-05: the count in words, before the pick it names is applied and gone
        string tally = string.Join(", ", counted.OrderByDescending(g => g.Count()).ThenBy(g => g.Key == winner ? 0 : 1).Select(g => $"{Choice(vote.Kind, vote.Slot, g.Key)} {g.Count()}"));
        string problem = Apply(vote.Kind, vote.Slot, winner);
        s_Last = $"{vote.Kind}: {winner} ({most} of {vote.Choices.Count}){(problem != null ? ": " + problem : "")}";
        // P-05: the result and the count, on every game's chat and news (each its own)
        ChatService.Instance?.HostTell(problem == null ? $"The vote on {What(vote.Kind)}: {label} ({tally})." : $"The vote on {What(vote.Kind)} chose {label}, but {problem}.", -1, -1, true);
    }

    /// <summary>A choice applied on the host with the game's own code, as its popup applies it.</summary>
    private static string Apply(string kind, int slot, string option)
    {
        IGameServices game = Services;
        s_Applying = (kind, slot, option);
        try
        {
            switch (kind)
            {
                case Cornerstone:
                    if (game.CornerstonesService.GetCurrentPick() == null)
                    {
                        return "there is no cornerstone to choose";
                    }

                    switch (option)
                    {
                        case "decline":
                            game.CornerstonesService.Pick(null);
                            break;
                        case "reroll":
                            if (game.CornerstonesService.GetRerollsLeft() <= 0)
                            {
                                return "no reroll is left";
                            }

                            game.CornerstonesService.Reroll();
                            break;
                        case "extend":
                            if (!game.CornerstonesService.CanExtend())
                            {
                                return "no more cornerstones can be shown";
                            }

                            game.CornerstonesService.Extend();
                            break;
                        default:
                            EffectModel effect = GameMB.Settings.GetEffect(option);
                            if (effect == null || !game.CornerstonesService.GetCurrentPick().options.Contains(option))
                            {
                                return "that cornerstone is not offered";
                            }

                            if (CornerstoneLimitReached())
                            {
                                // As the popup's pick at the limit: the host's game asks which cornerstone goes first
                                s_Applying = null;
                                PickAtLimit(effect, slot).Forget();
                                return null;
                            }

                            game.CornerstonesService.Pick(effect);
                            break;
                    }

                    break;
                case Blueprint:
                    if (game.StateService.ReputationRewards.currentPick == null)
                    {
                        return "there is no blueprint to choose";
                    }

                    switch (option)
                    {
                        case "reroll":
                            if (!game.ReputationRewardsService.CanAffordReroll())
                            {
                                return "the host's storage cannot pay for a reroll";
                            }

                            game.ReputationRewardsService.Reroll();
                            break;
                        case "extend":
                            if (!game.ReputationRewardsService.CanExtend())
                            {
                                return "no more blueprints can be shown";
                            }

                            game.ReputationRewardsService.Extend();
                            break;
                        default:
                            if (!game.ReputationRewardsService.GetCurrentPicks().Any(r => r.building == option))
                            {
                                return "that blueprint is not offered";
                            }

                            game.ReputationRewardsService.RewardPicked(GameMB.Settings.GetBuilding(option));
                            break;
                    }

                    break;
                case Newcomers:
                    List<NewcomersGroup> groups = game.StateService.Newcomers.current;
                    int group = option.StartsWith("group:") && int.TryParse(option.Substring(6), out int g) ? g : -1;
                    if (groups == null || group < 0 || group >= groups.Count)
                    {
                        return "those newcomers are not waiting";
                    }

                    game.NewcomersService.PickGroup(groups[group]);
                    break;
                case Order:
                    List<OrderState> orders = game.OrdersService.Orders;
                    OrderState order = slot >= 0 && slot < orders.Count ? orders[slot] : null;
                    int pick = option.StartsWith("pick:") && int.TryParse(option.Substring(5), out int p) ? p : -1;
                    if (order == null || order.picked || order.picks == null || pick < 0 || pick >= order.picks.Count)
                    {
                        return "that order cannot be chosen";
                    }

                    game.OrdersService.OrderPicked(order, order.picks[pick]);
                    break;
                default:
                    return "no such pick";
            }

            s_Applied++;
            HidePopups(kind);
            return null;
        }
        finally
        {
            s_Applying = null;
        }
    }

    private static bool CornerstoneLimitReached()
    {
        int limit = Services.StateService.Effects.cornerstonesLimit;
        return limit > 0 && Services.StateService.Cornerstones.activeCornerstones.Count >= limit;
    }

    private static async UniTaskVoid PickAtLimit(EffectModel effect, int slot)
    {
        UniTaskCompletionSource<bool> removed = new UniTaskCompletionSource<bool>();
        Services.GameBlackboardService.CornerstonesLimitPickPopupRequested.OnNext(removed);
        if (!await removed.Task)
        {
            NewsSyncService.PublishOwn("The voted cornerstone waits: the host kept every cornerstone.", Eremite.Services.Monitors.AlertSeverity.Warning);
            return;
        }

        s_Applying = (Cornerstone, slot, effect.Name);
        try
        {
            Services.CornerstonesService.Pick(effect);
            s_Applied++;
            HidePopups(Cornerstone);
        }
        finally
        {
            s_Applying = null;
        }
    }

    /// <summary>
    /// An order slot's pick window open on this game shows a pick that is gone: closed (the next opens from its alert).
    /// B-03: the cornerstones', blueprints' and newcomers' windows follow their pick themselves (<see cref="PickPopups"/>:
    /// set up again for a reroll, more options or the next pick, closed when none waits); closing them here closed the
    /// host's blueprints when a guest rerolled them.
    /// </summary>
    public static void HidePopups(string kind)
    {
        Popup popup = kind == Order ? UnityEngine.Object.FindObjectOfType<OrderPickPopup>() : null;

        try
        {
            if (popup != null && popup.IsShown())
            {
                popup.Hide();
            }
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"Could not close the {kind} popup: {e.Message}");
        }
    }

    /// <summary>The host's board: its mode and every open vote with each player's choice and who has not chosen.</summary>
    public static VoteBoard Board()
    {
        VoteBoard board = new VoteBoard { mode = Configs.Picks switch { PickMode.HostOnly => Configs.PicksHost, PickMode.Anyone => Configs.PicksAnyone, _ => Configs.PicksVote } };
        if (Session.Instance == null || !Session.Instance.InRoom)
        {
            return board;
        }

        List<IPlayer> players = Session.Instance.Players();
        foreach (Vote vote in s_Votes.Values.OrderBy(v => v.Key))
        {
            VoteShown shown = new VoteShown { kind = vote.Kind, slot = vote.Slot, key = vote.Key, title = What(vote.Kind), players = players.Count };
            foreach (IPlayer player in players)
            {
                if (vote.Choices.TryGetValue(player.ActorID, out (string option, float at) choice))
                {
                    shown.choices.Add(new VoteChoice { player = player.Name, actor = player.ActorID, option = choice.option, label = Label(vote.Kind, vote.Slot, choice.option) });
                }
                else
                {
                    shown.waiting.Add(player.Name);
                }
            }

            board.votes.Add(shown);
        }

        return board;
    }

    /// <summary>One line per open vote, for the session window and the harness.</summary>
    public static List<string> Lines() => Current.votes.Select(v =>
        $"Vote on {v.title} ({v.choices.Count} of {v.players}): " +
        string.Join("; ", v.choices.Select(c => $"{c.player}: {c.label}").Concat(v.waiting.Select(w => $"{w}: not yet")))).ToList();

    public static Dictionary<string, object> Report() => new()
    {
        ["mode"] = Mode.ToString(),
        ["open"] = Lines(),
        ["cast"] = s_Cast,
        ["asked"] = s_Asked,
        ["refused"] = s_Refused,
        ["applied"] = s_Applied,
        ["marks"] = VoteMarks.Report(),
        ["last"] = s_Last,
    };
}
