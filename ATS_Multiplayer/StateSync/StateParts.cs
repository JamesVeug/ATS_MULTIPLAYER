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
using Newtonsoft.Json.Linq;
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

    public FieldPart(string field)
    {
        m_Field = typeof(SettlementState).GetField(field) ?? throw new ArgumentException(field);
    }

    public override string Name => m_Field.Name;

    public override JToken Capture(SettlementState state) => StateJson.ToToken(m_Field.GetValue(state));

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
/// R-05: every building's own goods (a camp's or workshop's storage, its ingredients, the materials delivered to a
/// construction site), keyed by the building's id and the field: <c>"215.productionStorage"</c>. A building the guest
/// does not have yet (one placed since its load) is skipped until R-06 makes it.
/// </summary>
internal sealed class BuildingGoodsPart : StatePart
{
    public override string Name => "buildingGoods";

    /// <summary>Changes skipped for buildings this game does not have.</summary>
    public int MissingBuildings { get; private set; }

    public override JToken Capture(SettlementState state)
    {
        JObject all = new JObject();
        foreach ((string key, FieldInfo field, object building) in Collections(state))
        {
            all[key] = StateJson.ToToken(field.GetValue(building));
        }

        return all;
    }

    public override void Apply(SettlementState state, JToken change)
    {
        Dictionary<string, (FieldInfo field, object building)> here = Collections(state).ToDictionary(c => c.key, c => (c.field, c.building));
        JObject node = (JObject)change;
        IEnumerable<JProperty> members = node.TryGetValue(StateJson.Set, out JToken whole)
            ? ((JObject)whole).Properties().Select(p => new JProperty(p.Name, StateJson.Whole(p.Value)))
            : (node[StateJson.Members] as JObject)?.Properties() ?? Enumerable.Empty<JProperty>();
        foreach (JProperty member in members.ToList())
        {
            if (!here.TryGetValue(member.Name, out (FieldInfo field, object building) target))
            {
                MissingBuildings++;
                continue;
            }

            object before = target.field.GetValue(target.building);
            object after = StateJson.Apply(before, target.field.FieldType, member.Value);
            if (!ReferenceEquals(before, after))
            {
                target.field.SetValue(target.building, after);
            }
        }
    }

    private static readonly FieldInfo[] BuildingLists = typeof(BuildingsState).GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => typeof(IList).IsAssignableFrom(f.FieldType)).ToArray();
    private static readonly Dictionary<Type, (FieldInfo id, FieldInfo[] goods)> s_Types = new();

    /// <summary>Every goods collection of every building: its key, its field and its building's state.</summary>
    private static IEnumerable<(string key, FieldInfo field, object building)> Collections(SettlementState state)
    {
        foreach (FieldInfo list in BuildingLists)
        {
            if (list.GetValue(state.buildings) is not IList buildings)
            {
                continue;
            }

            foreach (object building in buildings)
            {
                if (building == null)
                {
                    continue;
                }

                (FieldInfo id, FieldInfo[] goods) = Shape(building.GetType());
                if (id == null)
                {
                    continue;
                }

                object buildingId = id.GetValue(building);
                foreach (FieldInfo field in goods)
                {
                    yield return ($"{buildingId}.{field.Name}", field, building);
                }
            }
        }
    }

    private static (FieldInfo id, FieldInfo[] goods) Shape(Type type)
    {
        if (!s_Types.TryGetValue(type, out (FieldInfo id, FieldInfo[] goods) shape))
        {
            FieldInfo[] fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance);
            shape = (fields.FirstOrDefault(f => f.Name == "id" && f.FieldType == typeof(int)),
                fields.Where(f => typeof(GoodsCollection).IsAssignableFrom(f.FieldType)).ToArray());
            s_Types[type] = shape;
        }

        return shape;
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
        new BuildingGoodsPart(),
        new FieldPart(nameof(SettlementState.trends)),
    };

    public static StatePart Find(string name) => All.FirstOrDefault(p => p.Name == name);
}
