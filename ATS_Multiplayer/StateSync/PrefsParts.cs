using System.Collections.Generic;
using System.Linq;
using Eremite.Model.State;
using Eremite.Services;
using Newtonsoft.Json.Linq;
using SettlementState = Eremite.Model.State.GameState;

namespace ATS_Multiplayer.StateSync;

/// <summary>
/// C-06: the settlement's prefs that feed its simulation: the haulers' work and priorities, the hearth's fuels and their
/// order, the trade routes' collecting. Not the rest of <c>GameState.prefs</c>: the news shown (R-12 posts the host's on
/// every game) and which species panels a player keeps open (each player's own).
/// </summary>
internal sealed class PrefsPart : StatePart
{
    private static readonly string[] Members =
    {
        nameof(PrefsState.haulersHaulProducts), nameof(PrefsState.haulersHaulIngredients),
        nameof(PrefsState.haulersProductsPriorities), nameof(PrefsState.haulersIngredientsPriorities),
        nameof(PrefsState.allowedFuels), nameof(PrefsState.fuelsPriority),
        nameof(PrefsState.autoCollectTradeRoutes), nameof(PrefsState.onlyAvailableTradeRoutes),
    };

    public override string Name => "prefs";

    public override float Interval => 1f;

    public override JToken Capture(SettlementState state)
    {
        JObject all = StateJson.ToToken(state.prefs) as JObject ?? new JObject();
        JObject kept = new JObject();
        foreach (string member in Members)
        {
            if (all.TryGetValue(member, out JToken value))
            {
                kept[member] = value;
            }
        }

        return kept;
    }

    public override void Apply(SettlementState state, JToken change)
    {
        object after = StateJson.Apply(state.prefs, typeof(PrefsState), change);
        if (!ReferenceEquals(after, state.prefs))
        {
            state.prefs = (PrefsState)after;
        }
    }
}

/// <summary>
/// C-06: the main storage's limits and tracked goods. The game keeps them in the profile (<c>MetaStateService.Gameplay</c>),
/// which reaches a guest only when the host's game saves it (<c>WorldChanged</c>): sent as a part of its own, written into
/// the session profile's, the goods bar's and the storage panel's views told of each good that changed.
/// </summary>
internal sealed class StoragePrefsPart : StatePart
{
    private static readonly string[] Members =
    {
        nameof(MetaGameplayState.trackedGoods), nameof(MetaGameplayState.mainStoragesLimitsActivation), nameof(MetaGameplayState.mainStoragesLimits),
    };

    public override string Name => "storagePrefs";

    public override float Interval => 1f;

    private static MetaGameplayState Meta => GameState.Meta?.MetaStateService?.Gameplay;

    public override JToken Capture(SettlementState state)
    {
        JObject all = Meta == null ? new JObject() : StateJson.ToToken(Meta) as JObject ?? new JObject();
        JObject kept = new JObject();
        foreach (string member in Members)
        {
            if (all.TryGetValue(member, out JToken value))
            {
                kept[member] = value;
            }
        }

        return kept;
    }

    public override void Apply(SettlementState state, JToken change)
    {
        if (Meta != null)
        {
            StateJson.Apply(Meta, typeof(MetaGameplayState), change);
        }
    }

    public override object Before(SettlementState state) => Snapshot();

    public override void After(SettlementState state, object before)
    {
        if (before is not (HashSet<string> tracked, HashSet<string> active, Dictionary<string, int> limits) || Services.StoragePrefsService is not StoragePrefsService prefs)
        {
            return;
        }

        (HashSet<string> trackedNow, HashSet<string> activeNow, Dictionary<string, int> limitsNow) = Snapshot();
        foreach (string good in tracked.Union(trackedNow).Where(g => tracked.Contains(g) != trackedNow.Contains(g)).ToList())
        {
            ViewEvents.Raise(prefs.OnTrackingChanged, good);
        }

        foreach (string good in active.Union(activeNow).Union(limits.Keys).Union(limitsNow.Keys).Distinct()
                     .Where(g => active.Contains(g) != activeNow.Contains(g) || limits.TryGetValue(g, out int a) != limitsNow.TryGetValue(g, out int b) || a != b).ToList())
        {
            ViewEvents.Raise(prefs.OnLimitChanged, good);
        }
    }

    private static (HashSet<string>, HashSet<string>, Dictionary<string, int>) Snapshot()
    {
        MetaGameplayState meta = Meta;
        return meta == null
            ? (new HashSet<string>(), new HashSet<string>(), new Dictionary<string, int>())
            : (new HashSet<string>(meta.trackedGoods ?? new List<string>()), new HashSet<string>(meta.mainStoragesLimitsActivation ?? new List<string>()),
                new Dictionary<string, int>(meta.mainStoragesLimits ?? new Dictionary<string, int>()));
    }
}

/// <summary>
/// V-01: the host's board of votes (its Picks setting and every open vote with each player's choice), sent whole when it
/// changes; a guest shows it (<see cref="Votes.Shown"/>) and closes a pick's popup whose vote has been decided.
/// </summary>
internal sealed class VotesPart : StatePart
{
    public override string Name => "votes";

    public override JToken Capture(SettlementState state) => StateJson.ToToken(Votes.Current);

    public override JToken Change(SettlementState state)
    {
        JToken now = Capture(state);
        if (Sent != null && JToken.DeepEquals(Sent, now))
        {
            return null;
        }

        Sent = now;
        return StateJson.Whole(now);
    }

    public override void Apply(SettlementState state, JToken change)
    {
        if (change is JObject node && node.TryGetValue(StateJson.Set, out JToken whole))
        {
            Votes.Shown = whole.ToObject<Votes.VoteBoard>(StateJson.Serializer) ?? new Votes.VoteBoard();
        }
    }

    public override object Before(SettlementState state) => Votes.Shown.votes.Select(v => (v.kind, v.key)).ToList();

    public override void After(SettlementState state, object before)
    {
        HashSet<string> open = new HashSet<string>(Votes.Shown.votes.Select(v => v.key));
        foreach ((string kind, string key) in (List<(string, string)>)before)
        {
            if (!open.Contains(key))
            {
                Votes.HidePopups(kind);
            }
        }
    }
}
