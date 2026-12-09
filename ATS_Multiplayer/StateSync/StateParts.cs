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
using Newtonsoft.Json.Serialization;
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

    /// <summary>The host: the part as last sent, which the next changes are taken against.</summary>
    protected JToken Sent { get; set; }

    /// <summary>The host: the whole part, which the next changes are taken against.</summary>
    public virtual JToken Whole(SettlementState state)
    {
        Sent = Capture(state);
        return Sent;
    }

    /// <summary>The host: what changed since the part was last sent (whole or changed), or null.</summary>
    public virtual JToken Change(SettlementState state)
    {
        JToken now = Capture(state);
        JToken change = Sent == null ? StateJson.Whole(now) : StateJson.Diff(Sent, now);
        Sent = now;
        return change;
    }

    /// <summary>The host: what changed since the part was last sent, the whole part read (not a slice: R-14), or null.</summary>
    public virtual JToken ChangeAll(SettlementState state) => Change(state);

    /// <summary>The host: nothing sent yet (a new settlement).</summary>
    public virtual void Reset() => Sent = null;

    /// <summary>
    /// R-13: how many slices a check of this part comes in (R-14: a large part is checked a slice at a time, so neither game
    /// reads it whole in one frame). Slice <c>k</c> of <c>n</c> is the same things on both games.
    /// </summary>
    public virtual int CheckSlices => 1;

    /// <summary>R-13, the host: the hash of a slice of the part as last sent (the state a guest at the current version holds), or null.</summary>
    public virtual string SentHash(int slice) => Sent == null ? null : StateHash.Of(Sent);

    /// <summary>R-13, a guest: the hash of the same slice of the part as this game holds it, taken the same way as <see cref="SentHash"/>.</summary>
    public virtual string GuestHash(SettlementState state, int slice) => StateHash.Of(Capture(state));

    /// <summary>Which of <paramref name="slices"/> slices a thing of this key is in: the same on every game.</summary>
    public static int SliceOf(string key, int slices) => slices <= 1 ? 0 : (int)(StateHash.Fnv(key) % (ulong)slices);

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

    /// <summary>The part's JSON without what is sent some other way or not at all: each item of its lists through <see cref="FilterItem"/>.</summary>
    protected JToken Filter(JToken token)
    {
        if (token is JObject part)
        {
            foreach (JProperty member in part.Properties())
            {
                FilterList(member.Name, member.Value);
            }
        }

        return token;
    }

    private void FilterList(string member, JToken list)
    {
        if (list is JArray items)
        {
            foreach (JObject item in items.OfType<JObject>())
            {
                FilterItem(member, item);
            }
        }
    }

    /// <summary>An item of the part's list <paramref name="member"/> without what is sent some other way.</summary>
    protected virtual void FilterItem(string member, JObject item)
    {
    }

    // ---- R-14: a large part read a slice at a time ----

    /// <summary>
    /// R-14: in how many slices the part's lists of things with ids (buildings, villagers) are read on the host. Each look
    /// reads one slice of their things again, and the rest of the part, and what was sent is kept in step look by look;
    /// a thing new to a list or gone from it is found at every look. With <c>n</c> slices the part is looked at
    /// <c>n</c> times as often, so each thing is read as often as unsliced, at a <c>1/n</c> of the cost a look.
    /// </summary>
    protected virtual int Slices => 1;

    public override int CheckSlices => Slices;

    private int m_Slice;

    private JsonObjectContract Contract(object part) => StateJson.ObjectContract(part.GetType());

    private HashSet<string> m_KeyedMembers;

    /// <summary>The part's members that are lists of things with ids, by their JSON names: the same on every game.</summary>
    private HashSet<string> KeyedMembers => m_KeyedMembers ??= new HashSet<string>(
        StateJson.ObjectContract(m_Field.FieldType).Properties.Where(p => !p.Ignored && p.Readable && IsKeyedList(p)).Select(p => p.PropertyName));

    private static bool IsKeyedList(JsonProperty property) =>
        typeof(IList).IsAssignableFrom(property.PropertyType) && !property.PropertyType.IsArray && StateJson.HasKey(StateJson.ListElement(property.PropertyType));

    private JToken Item(string member, object item)
    {
        JToken token = StateJson.ToToken(item);
        if (token is JObject obj)
        {
            FilterItem(member, obj);
        }

        return token;
    }

    /// <summary>Every slice read at once: the part captured whole and compared with what was sent.</summary>
    public override JToken ChangeAll(SettlementState state) => base.Change(state);

    public override JToken Change(SettlementState state)
    {
        if (Slices <= 1 || Sent is not JObject sent)
        {
            return base.Change(state);
        }

        object part = m_Field.GetValue(state);
        int slice = m_Slice++ % Slices;
        JObject members = new JObject();
        foreach (JsonProperty property in Contract(part).Properties)
        {
            if (property.Ignored || !property.Readable)
            {
                continue;
            }

            string name = property.PropertyName;
            object value = property.ValueProvider.GetValue(part);
            JToken change = null;
            bool sliced = false;
            if (IsKeyedList(property) && value is IList { Count: > 0 } list && sent[name] is JArray { Count: > 0 } old)
            {
                change = SlicedListChange(name, old, list, slice);
                sliced = m_LastSlicedOk;
            }

            if (!sliced)
            {
                // Any other member, or a list that could not be read by slices: read whole and compared
                JToken now = StateJson.ToToken(value);
                FilterList(name, now);
                change = StateJson.Diff(sent[name], now);
                if (change != null)
                {
                    sent[name] = now;
                }
            }

            if (change != null)
            {
                members[name] = change;
            }
        }

        return members.Count > 0 ? new JObject { [StateJson.Members] = members } : null;
    }

    private bool m_LastSlicedOk;

    /// <summary>
    /// A list of things with ids: the things of this slice read again and compared, the new ones read, the gone ones
    /// removed; <paramref name="old"/> (what was sent) kept in step in place. Null when nothing changed; null with
    /// <see cref="m_LastSlicedOk"/> false when the list cannot be read by slices (an item without an id, two alike).
    /// </summary>
    private JToken SlicedListChange(string member, JArray old, IList list, int slice)
    {
        m_LastSlicedOk = false;
        Dictionary<string, JToken> oldById = new Dictionary<string, JToken>(old.Count);
        List<string> oldIds = new List<string>(old.Count);
        foreach (JToken token in old)
        {
            string id = StateJson.Id(token);
            if (id == null || oldById.ContainsKey(id))
            {
                return null;
            }

            oldById[id] = token;
            oldIds.Add(id);
        }

        JObject changed = new JObject();
        List<string> nowIds = new List<string>(list.Count);
        HashSet<string> seen = new HashSet<string>();
        List<JToken> nowTokens = new List<JToken>(list.Count);
        foreach (object item in list)
        {
            string id = StateJson.IdOf(item);
            if (id == null || !seen.Add(id))
            {
                return null;
            }

            nowIds.Add(id);
            if (!oldById.TryGetValue(id, out JToken was))
            {
                JToken fresh = Item(member, item);
                changed[id] = StateJson.Whole(fresh.DeepClone());
                nowTokens.Add(fresh);
            }
            else if (SliceOf(id, Slices) == slice)
            {
                JToken fresh = Item(member, item);
                if (StateJson.Diff(was, fresh) is { } change)
                {
                    changed[id] = change;
                    nowTokens.Add(fresh);
                }
                else
                {
                    nowTokens.Add(was);
                }
            }
            else
            {
                nowTokens.Add(was);
            }
        }

        m_LastSlicedOk = true;
        JArray removed = new JArray(oldIds.Where(id => !seen.Contains(id)));
        // As StateJson.Diff gives it: the order only when it is not the old one with the new things after it
        List<string> expected = oldIds.Where(seen.Contains).Concat(nowIds.Where(id => !oldById.ContainsKey(id))).ToList();
        JArray order = expected.SequenceEqual(nowIds) ? null : new JArray(nowIds);

        // What was sent, in step: the same tokens where nothing changed (no copy), in the list's order
        old.RemoveAll();
        foreach (JToken token in nowTokens)
        {
            old.Add(token);
        }

        JObject node = new JObject();
        if (changed.Count > 0)
        {
            node[StateJson.Members] = changed;
        }

        if (removed.Count > 0)
        {
            node[StateJson.Removed] = removed;
        }

        if (order != null)
        {
            node[StateJson.Order] = order;
        }

        return node.Count > 0 ? node : null;
    }

    // ---- R-13 with R-14: a check of one slice: the part's other members, and the things of its lists in that slice ----

    public override string SentHash(int slice)
    {
        if (Slices <= 1 || Sent is not JObject sent)
        {
            return base.SentHash(slice);
        }

        StateHash hash = new StateHash();
        foreach (JProperty member in sent.Properties().OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            hash.Add(member.Name);
            if (KeyedMembers.Contains(member.Name) && member.Value is JArray { Count: > 0 } items)
            {
                hash.Add(items.Count);
                foreach (JToken item in items.Where(i => SliceOf(StateJson.Id(i), Slices) == slice))
                {
                    hash.Add(item);
                }
            }
            else
            {
                hash.Add(member.Value);
            }
        }

        return hash.Value;
    }

    public override string GuestHash(SettlementState state, int slice)
    {
        if (Slices <= 1)
        {
            return base.GuestHash(state, slice);
        }

        object part = m_Field.GetValue(state);
        StateHash hash = new StateHash();
        foreach (JsonProperty property in Contract(part).Properties.Where(p => !p.Ignored && p.Readable).OrderBy(p => p.PropertyName, StringComparer.Ordinal))
        {
            string name = property.PropertyName;
            object value = property.ValueProvider.GetValue(part);
            hash.Add(name);
            if (KeyedMembers.Contains(name) && value is IList { Count: > 0 } list)
            {
                hash.Add(list.Count);
                foreach (object item in list)
                {
                    if (SliceOf(StateJson.IdOf(item) ?? "", Slices) == slice)
                    {
                        hash.Add(Item(name, item));
                    }
                }
            }
            else
            {
                JToken token = StateJson.ToToken(value);
                FilterList(name, token);
                hash.Add(token);
            }
        }

        return hash.Value;
    }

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

    public override object Before(SettlementState state) => state.gameObjectives.hasWon || state.gameObjectives.hasLost;

    public override void After(SettlementState state, object before)
    {
        ReputationService reputation = Services.ReputationService as ReputationService;
        ViewEvents.Set(reputation?.Reputation, state.gameObjectives.reputation);
        ViewEvents.Set(reputation?.ReputationPenalty, state.gameObjectives.reputationPenalty);

        // E-01: the host's settlement won or lost: the guest's views hear it as the game's own result (the result screen
        // reads the state by itself; the HUDs and tooltips it hides listen for the result)
        GameObjectivesState objectives = state.gameObjectives;
        if (before is false && (objectives.hasWon || objectives.hasLost) && reputation != null)
        {
            Plugin.Log.LogInfo($"[SettlementEnd] The host's settlement is {(objectives.hasWon ? "won" : "lost")}: telling this game's views.");
            ViewEvents.Raise(reputation.gameResultSubject, objectives.hasWon);
        }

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
    public BuildingsPart() : base(nameof(SettlementState.buildings), 1f / 3f)
    {
    }

    /// <summary>R-14: a third of the buildings read a look, three looks a second.</summary>
    protected override int Slices => 3;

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

        public void AddTo(StateHash hash) =>
            hash.Add(m_Active ? 1 : 0).Add(m_Charges).Add(m_Prefab).Add((m_Marked ? 1 : 0) | (m_Available ? 2 : 0) | (m_Edge ? 4 : 0)).Add(m_Model ?? "").Add(m_Workers);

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

    // ---- R-13: the map's hash, cheaply: its other members as sent (the glades by their signature, which is all a look
    // reads of them unless it changed) and the trees by their few values ----

    /// <summary>R-14: the map is checked in four slices: a quarter of its trees and of its other members each (the glades' signature with the first).</summary>
    public override int CheckSlices => 4;

    private static readonly string[] CheckedMembers = Members.Where(m => m != "naturalResources" && m != "glades").OrderBy(m => m, StringComparer.Ordinal).ToArray();

    private static bool TreeInSlice(Vector2Int field, int slice) => ((field.x * 7919 + field.y) & int.MaxValue) % 4 == slice;

    /// <summary>The trees of a slice, in no order: each tree's own hash, summed.</summary>
    private static ulong TreesSum(IEnumerable<KeyValuePair<Vector2Int, TreeValues>> trees, int slice)
    {
        ulong sum = 0;
        int count = 0;
        foreach (KeyValuePair<Vector2Int, TreeValues> tree in trees)
        {
            if (TreeInSlice(tree.Key, slice))
            {
                StateHash one = new StateHash().Add(tree.Key.x).Add(tree.Key.y);
                tree.Value.AddTo(one);
                sum += one.Raw;
                count++;
            }
        }

        return sum + (ulong)count;
    }

    public override string SentHash(int slice)
    {
        if (m_SentOthers == null)
        {
            return null;
        }

        StateHash hash = new StateHash();
        for (int i = slice; i < CheckedMembers.Length; i += 4)
        {
            hash.Add(CheckedMembers[i]).Add(m_SentOthers[CheckedMembers[i]]);
        }

        if (slice == 0)
        {
            hash.Add(m_GladesSignature ?? "");
        }

        return hash.Add(TreesSum(m_Trees, slice).ToString("x16")).Value;
    }

    public override string GuestHash(SettlementState state, int slice)
    {
        StateHash hash = new StateHash();
        for (int i = slice; i < CheckedMembers.Length; i += 4)
        {
            FieldInfo field = Fields.First(f => f.Name == CheckedMembers[i]);
            hash.Add(field.Name).Add(StateJson.ToToken(field.GetValue(state.world)));
        }

        if (slice == 0)
        {
            hash.Add(GladesSignature(state.world.glades));
        }

        IEnumerable<KeyValuePair<Vector2Int, TreeValues>> trees = state.world.naturalResources.Select(t => new KeyValuePair<Vector2Int, TreeValues>(t.Key, new TreeValues(t.Value)));
        return hash.Add(TreesSum(trees, slice).ToString("x16")).Value;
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

    public ActorsPart() : base(nameof(SettlementState.actors), 1f / 3f)
    {
    }

    /// <summary>R-14: a third of the villagers read a look, three looks a second.</summary>
    protected override int Slices => 3;

    private static readonly HashSet<string> ActorLists = new() { "villagers", "automatons", "npcs" };

    protected override void FilterItem(string member, JObject item)
    {
        if (ActorLists.Contains(member))
        {
            foreach (string own in OwnFields)
            {
                item.Remove(own);
            }
        }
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

/// <summary>
/// R-13: a hash of a part's JSON that two games agree on when their parts are equal: object members (a dictionary's keys)
/// in the order of their names, numbers rounded to 3 decimals (as the fingerprints), FNV-1a over what remains. Not for
/// security: only to notice that two games differ.
/// </summary>
internal sealed class StateHash
{
    private ulong m_Hash = 14695981039346656037UL;

    public string Value => m_Hash.ToString("x16");

    public ulong Raw => m_Hash;

    /// <summary>A key's FNV-1a, the same on every game (unlike <see cref="string.GetHashCode"/>).</summary>
    public static ulong Fnv(string key) => new StateHash().Add(key ?? "").Raw;

    public static string Of(JToken token) => new StateHash().Add(token).Value;

    private void Byte(byte b)
    {
        m_Hash ^= b;
        m_Hash *= 1099511628211UL;
    }

    public StateHash Add(int value)
    {
        for (int i = 0; i < 4; i++)
        {
            Byte((byte)(value >> (i * 8)));
        }

        return this;
    }

    public StateHash Add(string text)
    {
        Add(text.Length);
        foreach (char c in text)
        {
            Byte((byte)c);
            Byte((byte)(c >> 8));
        }

        return this;
    }

    private void Long(long value)
    {
        for (int i = 0; i < 8; i++)
        {
            Byte((byte)(value >> (i * 8)));
        }
    }

    private static readonly Comparison<JProperty> ByName = (a, b) => string.CompareOrdinal(a.Name, b.Name);

    /// <summary>
    /// A JSON value hashed without turning it into text: members in the order of their names, a number by its value
    /// (a float rounded to 3 decimals, by its bits), a string by its characters.
    /// </summary>
    public StateHash Add(JToken token)
    {
        switch (token)
        {
            case null:
                Byte(0);
                return this;
            case JObject obj:
                Byte((byte)'{');
                if (obj.Count > 1)
                {
                    JProperty[] properties = new JProperty[obj.Count];
                    int i = 0;
                    foreach (JProperty property in obj.Properties())
                    {
                        properties[i++] = property;
                    }

                    Array.Sort(properties, ByName);
                    foreach (JProperty property in properties)
                    {
                        Add(property.Name).Add(property.Value);
                    }
                }
                else
                {
                    foreach (JProperty property in obj.Properties())
                    {
                        Add(property.Name).Add(property.Value);
                    }
                }

                Byte((byte)'}');
                return this;
            case JArray array:
                Byte((byte)'[');
                Add(array.Count);
                foreach (JToken item in array)
                {
                    Add(item);
                }

                Byte((byte)']');
                return this;
            case JValue value:
                switch (value.Type)
                {
                    case JTokenType.Float:
                        double rounded = Math.Round(Convert.ToDouble(value.Value, System.Globalization.CultureInfo.InvariantCulture), 3);
                        Byte((byte)'f');
                        Long(BitConverter.DoubleToInt64Bits(rounded == 0d ? 0d : rounded));
                        return this;
                    case JTokenType.Integer:
                        Byte((byte)'i');
                        if (value.Value is ulong large)
                        {
                            Long(unchecked((long)large));
                        }
                        else if (value.Value is IConvertible convertible)
                        {
                            Long(convertible.ToInt64(System.Globalization.CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            Add(value.ToString(Newtonsoft.Json.Formatting.None));
                        }

                        return this;
                    case JTokenType.Boolean:
                        Byte((bool)value.Value ? (byte)'t' : (byte)'n');
                        return this;
                    case JTokenType.Null:
                    case JTokenType.Undefined:
                        Byte(0);
                        return this;
                    case JTokenType.String:
                        Byte((byte)'s');
                        return Add((string)value.Value ?? "");
                    default:
                        Byte((byte)'v');
                        return Add(value.ToString(Newtonsoft.Json.Formatting.None));
                }

            default:
                return Add(token.ToString(Newtonsoft.Json.Formatting.None));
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
        // R-10: the effects in force, and what they keep (the effects made in the settlement first: C-13, their models)
        new DynamicEffectsPart(),
        new EffectsPart(),
        new FieldPart(nameof(SettlementState.hookedEffects), 1f),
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
        // C-06: the settlement's prefs that feed its simulation, and the main storage's limits kept in the profile
        new PrefsPart(),
        new StoragePrefsPart(),
        // C-11: the settlement's conditions (its cycle abilities' charges)
        new FieldPart(nameof(SettlementState.conditions), 2f),
        // V-01: the host's Picks setting and its open votes
        new VotesPart(),
        // C-13: the altar's offerings and pick, the seal's effects
        new AltarPart(),
        new FieldPart(nameof(SettlementState.sealGame), 2f),
    };

    public static StatePart Find(string name) => All.FirstOrDefault(p => p.Name == name);
}
