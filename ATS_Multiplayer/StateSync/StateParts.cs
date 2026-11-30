using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Eremite;
using Eremite.Controller;
using Eremite.Model;
using Eremite.Model.State;
using Eremite.Services;
using Eremite.MapObjects;
using Newtonsoft.Json.Linq;
using UnityEngine;
using SettlementState = Eremite.Model.State.GameState;

namespace ATS_Multiplayer.StateSync;

/// <summary>
/// One part of a settlement's state the host sends its guests (R-04): what it is on the host (<see cref="Capture"/>), how
/// a change is written into a guest's state (<see cref="Apply"/>), and what must happen after that on a guest so its views
/// show it (<see cref="Before"/> and <see cref="After"/>: the hook).
/// </summary>
internal abstract class StatePart
{
    public abstract string Name { get; }

    /// <summary>Seconds of real time between two looks at the part on the host.</summary>
    public virtual float Interval => 0.5f;

    public abstract JToken Capture(SettlementState state);

    public abstract void Apply(SettlementState state, JToken change);

    private JToken m_Sent;

    /// <summary>The host: the whole part, which the next changes are taken against.</summary>
    public virtual JToken Whole(SettlementState state)
    {
        m_Sent = Capture(state);
        return m_Sent;
    }

    /// <summary>The host: what changed since the part was last sent (whole or changed), or null.</summary>
    public virtual JToken Change(SettlementState state)
    {
        JToken now = Capture(state);
        JToken change = m_Sent == null ? StateJson.Whole(now) : StateJson.Diff(m_Sent, now);
        m_Sent = now;
        return change;
    }

    /// <summary>The host: nothing sent yet (a new settlement).</summary>
    public virtual void Reset() => m_Sent = null;

    /// <summary>What the hook compares against after the change (on a guest, before it is written).</summary>
    public virtual object Before(SettlementState state) => null;

    public virtual void After(SettlementState state, object before)
    {
    }

    protected static IGameServices Services => GameController.Instance.GameServices;
}

/// <summary>A top-level part of the state (<c>GameState.gameplay</c>...), written into the guest's own object of it.</summary>
internal class FieldPart : StatePart
{
    private readonly FieldInfo m_Field;
    private readonly float m_Interval;

    public FieldPart(string field, float interval = 0.5f)
    {
        m_Field = typeof(SettlementState).GetField(field) ?? throw new ArgumentException(field);
        m_Interval = interval;
    }

    public override string Name => m_Field.Name;

    public override float Interval => m_Interval;

    public override JToken Capture(SettlementState state) => Filter(StateJson.ToToken(m_Field.GetValue(state)));

    /// <summary>The part's JSON without what is sent some other way or not at all.</summary>
    protected virtual JToken Filter(JToken token) => token;

    public override void Apply(SettlementState state, JToken change)
    {
        object before = m_Field.GetValue(state);
        object after = StateJson.Apply(before, m_Field.FieldType, change);
        if (!ReferenceEquals(before, after))
        {
            // Never seen: a part is an object and written in place. Services holding the old one would be left behind
            Plugin.Log.LogWarning($"State part {Name} was replaced, not written in place.");
            m_Field.SetValue(state, after);
        }
    }
}

/// <summary>R-04: reputation, impatience, the win and the loss. The bars listen to the reputation service's two properties.</summary>
internal sealed class ObjectivesPart : FieldPart
{
    public ObjectivesPart() : base(nameof(SettlementState.gameObjectives))
    {
    }

    public override void After(SettlementState state, object before)
    {
        ReputationService reputation = Services.ReputationService as ReputationService;
        ViewEvents.Set(reputation?.Reputation, state.gameObjectives.reputation);
        ViewEvents.Set(reputation?.ReputationPenalty, state.gameObjectives.reputationPenalty);

        // R-11: a blueprint pick comes with reputation, counted by a service a guest's game no longer runs
        ReputationRewardsPart.RefreshWaiting();
    }
}

/// <summary>
/// R-04 and R-03: the year, season and quarter, and the seasons' lengths. The guest's calendar (a HUD view) never moves
/// them itself (R-02's gate); its views hear of a new season, quarter or year as the game's own change tells them.
/// </summary>
internal sealed class CalendarPart : FieldPart
{
    public CalendarPart() : base(nameof(SettlementState.gameplay))
    {
    }

    public override object Before(SettlementState state) => (state.gameplay.year, state.gameplay.season, state.gameplay.quarter);

    public override void After(SettlementState state, object before)
    {
        (int year, Season season, SeasonQuarter quarter) = ((int, Season, SeasonQuarter))before;
        GameplayState now = state.gameplay;
        if (Services.CalendarService is not CalendarService calendar)
        {
            return;
        }

        // In the order the game's own change raises them (CalendarService.SetNewSeason)
        if (now.year != year)
        {
            ViewEvents.Raise(calendar.newYearChangedSubject, now.year);
        }

        if (now.season != season)
        {
            ViewEvents.Raise(calendar.seasonChangedSubject, now.season);
        }

        if (now.quarter != quarter || now.season != season)
        {
            ViewEvents.Raise(calendar.quarterChangeSubject, now.quarter);
        }
    }
}

/// <summary>R-05: the main storage (every warehouse shares it). A good it holds for the first time is shown on the goods bar by the game's discovery event.</summary>
internal sealed class MainStoragePart : FieldPart
{
    public MainStoragePart() : base(nameof(SettlementState.goods))
    {
    }

    public override object Before(SettlementState state) => new HashSet<string>(state.goods.goods.goods.Keys);

    public override void After(SettlementState state, object before)
    {
        HashSet<string> known = (HashSet<string>)before;
        foreach (string good in state.goods.goods.goods.Keys.Where(g => !known.Contains(g)).ToList())
        {
            ViewEvents.Raise(Services.GameBlackboardService?.OnGoodDiscovered, good);
        }
    }
}

/// <summary>
/// R-06: the buildings: every building's state by id (with its goods, R-05), roads and fields, the recipes and limits.
/// The hook makes, makes again and removes the buildings on screen (<see cref="GuestObjects"/>).
/// </summary>
internal sealed class BuildingsPart : FieldPart
{
    public BuildingsPart() : base(nameof(SettlementState.buildings), 1f)
    {
    }

    public override object Before(SettlementState state) => GuestObjects.BeforeBuildings();

    public override void After(SettlementState state, object before) => GuestObjects.AfterBuildings(state, before);
}

/// <summary>
/// R-07: the map: trees by field (cut, marked, charges), deposits, ore, springs, lakes, the glades still hidden and what
/// they hold. Not the fields' grid, which a settlement never changes. The hook removes cut trees and used deposits from
/// the screen, shows marks, and opens the glades the host opened.
/// </summary>
internal sealed class MapPart : StatePart
{
    private static readonly string[] Members =
    {
        "naturalResources", "resourcesDeposits", "lakes", "springs", "ore", "glades", "gladesExploration",
        "gladesRewards", "gladesBuildings", "gladesRelics", "landPatches",
    };

    private static readonly FieldInfo[] Fields = Members.Select(m => typeof(GameWorldState).GetField(m) ?? throw new ArgumentException(m)).ToArray();

    public override string Name => "world";

    public override float Interval => 0.5f;

    public override JToken Capture(SettlementState state)
    {
        JObject map = new JObject();
        foreach (FieldInfo field in Fields)
        {
            map[field.Name] = StateJson.ToToken(field.GetValue(state.world));
        }

        return map;
    }

    // ---- the host: a settlement holds thousands of trees, so they are compared by their few values ----

    private JObject m_SentOthers;
    private readonly Dictionary<Vector2Int, TreeValues> m_Trees = new();
    private int m_NextOther;
    private string m_GladesSignature;

    /// <summary>The time each of the map's members took to read on the host when last read (ms).</summary>
    public Dictionary<string, double> MemberMs { get; } = new();

    /// <summary>What can change in a tree, compared without making anything (thousands of trees, twice a second).</summary>
    private readonly struct TreeValues : IEquatable<TreeValues>
    {
        private readonly bool m_Active;
        private readonly int m_Charges;
        private readonly int m_Prefab;
        private readonly bool m_Marked;
        private readonly bool m_Available;
        private readonly bool m_Edge;
        private readonly string m_Model;
        private readonly int m_Workers;

        public TreeValues(NaturalResourceState tree)
        {
            m_Active = tree.isActive;
            m_Charges = tree.chargesLeft;
            m_Prefab = tree.prefabIndex;
            m_Marked = tree.isMarked;
            m_Available = tree.isAvailable;
            m_Edge = tree.isGladeEdge;
            m_Model = tree.model;
            int workers = tree.workers.Count;
            foreach (int worker in tree.workers)
            {
                workers = workers * 31 + worker;
            }

            m_Workers = workers;
        }

        public bool Equals(TreeValues other) =>
            m_Active == other.m_Active && m_Charges == other.m_Charges && m_Prefab == other.m_Prefab && m_Marked == other.m_Marked &&
            m_Available == other.m_Available && m_Edge == other.m_Edge && m_Workers == other.m_Workers && ReferenceEquals(m_Model, other.m_Model);
    }

    /// <summary>
    /// What can change in the hidden glades, cheaply: which are left, whether found, their reward chase and how many things
    /// each holds. The glades are read whole (tens of ms) only when it changed.
    /// </summary>
    private static string GladesSignature(List<GladeState> glades)
    {
        System.Text.StringBuilder text = new System.Text.StringBuilder(glades.Count * 24);
        foreach (GladeState glade in glades)
        {
            Vector2Int first = glade.fields != null && glade.fields.Count > 0 ? glade.fields[0] : default;
            text.Append(first.x).Append(',').Append(first.y).Append(glade.wasDiscovered ? 'd' : 'h').Append(glade.hasRewardChase ? 'r' : '-')
                .Append(glade.rewardChaseStart).Append('/').Append(glade.rewardChaseEnd).Append(':')
                .Append(glade.rewards?.Count).Append('.').Append(glade.relics?.Count).Append('.').Append(glade.buildings?.Count).Append('.')
                .Append(glade.deposits?.Count).Append('.').Append(glade.ore?.Count).Append('.').Append(glade.lakes?.Count).Append('.').Append(glade.springs?.Count).Append(';');
        }

        return text.ToString();
    }

    private JObject Others(SettlementState state)
    {
        JObject others = new JObject();
        foreach (FieldInfo field in Fields)
        {
            if (field.Name != "naturalResources")
            {
                others[field.Name] = StateJson.ToToken(field.GetValue(state.world));
            }
        }

        return others;
    }

    public override JToken Whole(SettlementState state)
    {
        m_SentOthers = Others(state);
        m_GladesSignature = GladesSignature(state.world.glades);
        m_Trees.Clear();
        foreach (KeyValuePair<Vector2Int, NaturalResourceState> tree in state.world.naturalResources)
        {
            m_Trees[tree.Key] = new TreeValues(tree.Value);
        }

        JObject whole = (JObject)m_SentOthers.DeepClone();
        whole["naturalResources"] = StateJson.ToToken(state.world.naturalResources);
        return whole;
    }

    public override JToken Change(SettlementState state)
    {
        if (m_SentOthers == null)
        {
            return StateJson.Whole(Whole(state));
        }

        // One of the other members a look, in turn (the glades and deposits are many objects: read together they took tens of ms)
        JObject members = new JObject();
        FieldInfo[] others = Fields.Where(f => f.Name != "naturalResources").ToArray();
        FieldInfo other = others[m_NextOther++ % others.Length];
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        string gladesSignature = other.Name == "glades" ? GladesSignature(state.world.glades) : null;
        if (gladesSignature == null || gladesSignature != m_GladesSignature)
        {
            JToken otherNow = StateJson.ToToken(other.GetValue(state.world));
            if (StateJson.Diff(m_SentOthers[other.Name], otherNow) is { } otherChange)
            {
                members[other.Name] = otherChange;
            }

            m_SentOthers[other.Name] = otherNow;
            if (gladesSignature != null)
            {
                m_GladesSignature = gladesSignature;
            }
        }

        MemberMs[other.Name] = Math.Round(watch.Elapsed.TotalMilliseconds, 2);
        watch.Restart();

        JObject trees = new JObject();
        JArray felled = new JArray();
        Dictionary<Vector2Int, NaturalResourceState> now = state.world.naturalResources;
        foreach (KeyValuePair<Vector2Int, NaturalResourceState> tree in now)
        {
            TreeValues values = new TreeValues(tree.Value);
            if (!m_Trees.TryGetValue(tree.Key, out TreeValues was) || !was.Equals(values))
            {
                m_Trees[tree.Key] = values;
                trees[tree.Key.ToString()] = StateJson.Whole(StateJson.ToToken(tree.Value));
            }
        }

        if (m_Trees.Count > now.Count)
        {
            foreach (Vector2Int gone in m_Trees.Keys.Where(k => !now.ContainsKey(k)).ToList())
            {
                m_Trees.Remove(gone);
                felled.Add(gone.ToString());
            }
        }

        if (trees.Count > 0 || felled.Count > 0)
        {
            JObject treesChange = new JObject();
            if (trees.Count > 0)
            {
                treesChange[StateJson.Members] = trees;
            }

            if (felled.Count > 0)
            {
                treesChange[StateJson.Removed] = felled;
            }

            members["naturalResources"] = treesChange;
        }

        MemberMs["naturalResources"] = Math.Round(watch.Elapsed.TotalMilliseconds, 2);
        return members.Count > 0 ? new JObject { [StateJson.Members] = members } : null;
    }

    public override void Reset()
    {
        m_SentOthers = null;
        m_GladesSignature = null;
        m_Trees.Clear();
    }

    public override void Apply(SettlementState state, JToken change)
    {
        JObject node = (JObject)change;
        IEnumerable<JProperty> members = node.TryGetValue(StateJson.Set, out JToken whole)
            ? ((JObject)whole).Properties().Select(p => new JProperty(p.Name, StateJson.Whole(p.Value)))
            : (node[StateJson.Members] as JObject)?.Properties() ?? Enumerable.Empty<JProperty>();
        foreach (JProperty member in members.ToList())
        {
            FieldInfo field = Fields.FirstOrDefault(f => f.Name == member.Name);
            if (field == null)
            {
                continue;
            }

            object before = field.GetValue(state.world);
            object after = StateJson.Apply(before, field.FieldType, member.Value);
            if (!ReferenceEquals(before, after))
            {
                field.SetValue(state.world, after);
            }
        }
    }

    public override object Before(SettlementState state) => GuestObjects.BeforeMap(state);

    public override void After(SettlementState state, object before) => GuestObjects.AfterMap(state, before);
}

/// <summary>
/// R-08: villagers, automatons and traders, and resolve and its effects per species. A villager's position and rotation
/// are left out: where it is and what it does on screen comes several times a second by another way
/// (<see cref="Services.ActorSyncService"/>). The hook makes the villagers who arrived and removes those who died or
/// left, and shows a change of profession and of what one carries.
/// </summary>
internal sealed class ActorsPart : FieldPart
{
    private static readonly string[] OwnFields = { "position", "rotation" };

    public ActorsPart() : base(nameof(SettlementState.actors), 1f)
    {
    }

    protected override JToken Filter(JToken token)
    {
        foreach (string list in new[] { "villagers", "automatons", "npcs" })
        {
            if (token[list] is JArray actors)
            {
                foreach (JObject actor in actors.OfType<JObject>())
                {
                    foreach (string own in OwnFields)
                    {
                        actor.Remove(own);
                    }
                }
            }
        }

        return token;
    }

    public override object Before(SettlementState state) => GuestObjects.BeforeActors();

    public override void After(SettlementState state, object before) => GuestObjects.AfterActors(state, before);
}

/// <summary>
/// The trader's visit (a trader is no walking villager here: its visit is state, shown at the trading post), the extra
/// visits, the trade routes. The hook raises the trader's arrival and departure to the views (the trading post's sound,
/// the alerts, the trader's panel).
/// </summary>
internal sealed class TradePart : FieldPart
{
    public TradePart() : base(nameof(SettlementState.trade), 1f)
    {
    }

    private static bool InVillage(TradeState trade) => trade.visit != null && trade.visit.arrivalTime > trade.lastDeparture;

    public override object Before(SettlementState state) => (InVillage(state.trade), state.trade.visit);

    public override void After(SettlementState state, object before)
    {
        (bool wasHere, TraderVisitState visit) = ((bool, TraderVisitState))before;
        bool here = InVillage(state.trade);
        if (Services.TradeService is not TradeService trade || here == wasHere)
        {
            return;
        }

        if (here)
        {
            ViewEvents.Raise(trade.traderArrivedSubject, state.trade.visit);
        }
        else
        {
            ViewEvents.Raise(trade.traderDeparturedSubject, visit);
        }
    }
}

/// <summary>The parts the host sends, in the order a guest's game takes them.</summary>
internal static class StateParts
{
    public static readonly StatePart[] All =
    {
        // R-04
        new ObjectivesPart(),
        new CalendarPart(),
        // R-05
        new MainStoragePart(),
        new FieldPart(nameof(SettlementState.trends)),
        // R-07, R-06, R-08: the map before the buildings on it, the buildings before the villagers who work in them
        new MapPart(),
        new BuildingsPart(),
        new ActorsPart(),
        // R-10: the effects in force, and what they keep
        new EffectsPart(),
        new FieldPart(nameof(SettlementState.hookedEffects), 1f),
        new FieldPart(nameof(SettlementState.dynamicEffects), 1f),
        new FieldPart(nameof(SettlementState.buildingsEffects), 1f),
        new CornerstonesPart(),
        new FieldPart(nameof(SettlementState.seasonalEffects), 1f),
        new HostilityPart(),
        new BlightPart(),
        new ContentPart(),
        new FieldPart(nameof(SettlementState.stats), 2f),
        // R-11: the trader, orders, blueprints and newcomers
        new TradePart(),
        new OrdersPart(),
        new ReputationRewardsPart(),
        new NewcomersPart(),
    };

    public static StatePart Find(string name) => All.FirstOrDefault(p => p.Name == name);
}
