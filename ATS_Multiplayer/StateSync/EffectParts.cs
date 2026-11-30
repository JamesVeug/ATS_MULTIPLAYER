using System;
using System.Collections.Generic;
using System.Linq;
using Eremite;
using Eremite.Buildings;
using Eremite.Model;
using Eremite.Model.State;
using Eremite.Services;
using UniRx;
using UnityEngine;
using SettlementState = Eremite.Model.State.GameState;

namespace ATS_Multiplayer.StateSync;

/// <summary>
/// R-10: the effects in force: perks (the modifiers panel), every modifier the effects keep (production, needs, hostility,
/// trade...), and the payments due. A guest's services read these from the state; the hook tells the views that wait for
/// an event: the perks panel, the payments button, the glade information, the construction costs.
/// </summary>
internal sealed class EffectsPart : FieldPart
{
    public EffectsPart() : base(nameof(SettlementState.effects), 1f)
    {
    }

    private sealed class Shown
    {
        public Dictionary<string, int> Perks;
        public string Payments;
        public float ConstructionCost;
        public (int, int) MysteriesShift;
    }

    private static string PaymentsSignature(List<PaymentState> payments) =>
        string.Join(";", payments.Select(p => $"{p.model}/{p.contextId}/{p.payment.name}/{p.payment.amount}/{p.dueDate.year}.{p.dueDate.season}/{p.autoPaymentType}"));

    public override object Before(SettlementState state) => new Shown
    {
        Perks = state.effects.perks.ToDictionary(p => p.Key, p => p.Value.stacks),
        Payments = PaymentsSignature(state.effects.payments),
        ConstructionCost = state.effects.constructionCost,
        MysteriesShift = (state.effects.positiveSeasonalEffectsMinHostilityChange, state.effects.negativeSeasonalEffectsMinHostilityChange),
    };

    public override void After(SettlementState state, object before)
    {
        Shown was = (Shown)before;
        EffectsState effects = state.effects;

        if (Services.PerksService is PerksService perks)
        {
            List<string> removed = was.Perks.Keys.Where(p => !effects.perks.ContainsKey(p)).ToList();
            bool changed = removed.Count > 0 || effects.perks.Any(p => !was.Perks.TryGetValue(p.Key, out int stacks) || stacks != p.Value.stacks);
            if (changed)
            {
                // The panel draws the service's sorted list, which the game keeps beside the state's dictionary
                if (perks.SortedPerks != null)
                {
                    perks.SortedPerks.Clear();
                    perks.SortedPerks.AddRange(effects.perks.Values);
                    perks.Sort();
                }

                ViewEvents.Raise(perks.OnPerksChanged, Unit.Default);
                foreach (string perk in removed)
                {
                    ViewEvents.Raise(perks.OnPerkRemoved, perk);
                }
            }
        }

        if (Services.PaymentsService is PaymentsService payments && PaymentsSignature(effects.payments) != was.Payments)
        {
            ViewEvents.Raise(payments.OnPaymentsChanged, Unit.Default);
        }

        if (Services.EffectsService is EffectsService service)
        {
            // As the effects service sets them when an owner is added or removed
            ViewEvents.Set(service.GladeInfo, effects.gladeInfoOwners.Count > 0);
            ViewEvents.Set(service.DangerousGladeInfo, effects.dangerousGladeInfoBlocksOwners.Count == 0);
            ViewEvents.Set(service.IsHearthSacrificeBlocked, effects.hearthSacrificeBlockOwners.Count > 0);
            ViewEvents.Set(service.IsVillagerDeathEffectBlocked, effects.villagerDeathEffectBlockOwners.Count > 0);
            if (!Mathf.Approximately(was.ConstructionCost, effects.constructionCost))
            {
                ViewEvents.Raise(service.OnConstructionCostsChanged, effects.constructionCost);
            }

            // An effect that moves the hostility level a forest mystery comes in at: the mysteries in force made again
            if (was.MysteriesShift != (effects.positiveSeasonalEffectsMinHostilityChange, effects.negativeSeasonalEffectsMinHostilityChange) &&
                Services.HostilityService is HostilityService hostility)
            {
                hostility.RecalculateEffectsFor(state.hostility.level);
                ViewEvents.Raise(service.OnSeasonalEffectsMinHostilityChanged, effects.positiveSeasonalEffectsMinHostilityChange);
            }
        }
    }
}

/// <summary>R-10: the cornerstones owned and the yearly pick waiting. The season rewards button shows while a pick waits.</summary>
internal sealed class CornerstonesPart : FieldPart
{
    public CornerstonesPart() : base(nameof(SettlementState.cornerstones), 1f)
    {
    }

    public override object Before(SettlementState state) =>
        (string.Join(";", state.cornerstones.currentPicks.Select(p => $"{p.id}:{string.Join(",", p.options)}")), state.cornerstones.activeCornerstones.ToList());

    public override void After(SettlementState state, object before)
    {
        (string picks, List<string> active) = ((string, List<string>))before;
        CornerstonesState now = state.cornerstones;
        if (Services.CornerstonesService is not CornerstonesService cornerstones)
        {
            return;
        }

        string picksNow = string.Join(";", now.currentPicks.Select(p => $"{p.id}:{string.Join(",", p.options)}"));
        if (picksNow == picks)
        {
            return;
        }

        if (now.currentPicks.Count > 0)
        {
            ViewEvents.Raise(cornerstones.OnPicksChanged, Unit.Default);
            return;
        }

        // The pick was made (or declined): the button hides on the game's picked event
        string picked = now.activeCornerstones.FirstOrDefault(c => !active.Contains(c)) ?? now.activeCornerstones.LastOrDefault();
        EffectModel model = picked != null ? GameMB.Settings.GetEffect(picked) : null;
        ViewEvents.Raise(cornerstones.OnRewardsPicked, model);
    }
}

/// <summary>R-10: hostility, its level and points and their sources. The hostility bar and the season effects follow the service's two properties.</summary>
internal sealed class HostilityPart : FieldPart
{
    public HostilityPart() : base(nameof(SettlementState.hostility))
    {
    }

    public override object Before(SettlementState state) => state.hostility.level;

    public override void After(SettlementState state, object before)
    {
        int level = (int)before;
        if (Services.HostilityService is not HostilityService hostility)
        {
            return;
        }

        // The forest mysteries in force at this level, a list the service keeps beside the state and makes again only on
        // its own level change (the season effects HUD and its tooltips read it)
        hostility.RecalculateEffectsFor(state.hostility.level);

        // The service's own listeners of these two write them back into the state: the views only are told
        ViewEvents.Set(hostility.Points, state.hostility.points);
        ViewEvents.Set(hostility.Level, state.hostility.level);
        if (state.hostility.level > level)
        {
            ViewEvents.Raise(hostility.OnLevelUp, state.hostility.level);
        }
        else if (state.hostility.level < level)
        {
            ViewEvents.Raise(hostility.OnLevelDown, state.hostility.level);
        }
    }
}

/// <summary>R-10: the blight's cysts active or not (the rainpunk's blight, the cysts' look).</summary>
internal sealed class BlightPart : FieldPart
{
    public BlightPart() : base(nameof(SettlementState.blightActivation), 1f)
    {
    }

    public override object Before(SettlementState state) => state.blightActivation.active;

    public override void After(SettlementState state, object before)
    {
        if (Services.BlightService is not BlightService blight || (bool)before == state.blightActivation.active)
        {
            return;
        }

        ViewEvents.Raise(state.blightActivation.active ? blight.OnCystsActivation : blight.OnCystsDeactivation, Unit.Default);
    }
}

/// <summary>
/// R-10: what the settlement has unlocked: buildings (a blueprint picked, a cornerstone's), races, traders, effects. The
/// build menu draws the content service's list of buildings, which the game keeps beside the state (its unlock adds to
/// both): it is made again from the state, a building new to it marked new as the game's unlock marks it, and the views
/// told of the list and of each unlock.
/// </summary>
internal sealed class ContentPart : FieldPart
{
    public ContentPart() : base(nameof(SettlementState.content), 1f)
    {
    }

    public override object Before(SettlementState state) => new HashSet<string>(state.content.buildings);

    public override void After(SettlementState state, object before)
    {
        HashSet<string> known = (HashSet<string>)before;
        if (Services.GameContentService is not GameContentService content || known.SetEquals(state.content.buildings))
        {
            return;
        }

        List<BuildingModel> unlocked = new List<BuildingModel>();
        List<BuildingModel> all = new List<BuildingModel>();
        foreach (string building in state.content.buildings)
        {
            BuildingModel model = Model(building);
            if (model == null)
            {
                continue;
            }

            all.Add(model);
            if (!known.Contains(building))
            {
                unlocked.Add(model);
            }
        }

        foreach (string building in known.Where(b => !state.content.buildings.Contains(b)))
        {
            if (Model(building) is { } locked)
            {
                content.NewBuildings.Remove(locked);
            }
        }

        content.NewBuildings.AddRange(unlocked.Where(m => !content.NewBuildings.Contains(m)));
        ViewEvents.Set(content.Buildings, all.OrderBy(b => b.Order).ToList());
        foreach (BuildingModel model in unlocked)
        {
            ViewEvents.Raise(content.OnBuildingUnlocked, model);
        }
    }

    private static BuildingModel Model(string building)
    {
        try
        {
            return GameMB.Settings.GetBuilding(building);
        }
        catch (Exception)
        {
            // A building this game's data does not have: nothing to show
            return null;
        }
    }
}
