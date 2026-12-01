using System;
using System.Collections.Generic;
using System.Linq;
using Eremite.Buildings;
using Eremite.Model;
using Eremite.Model.Effects;
using Eremite.Services;
using Newtonsoft.Json;
using UniRx;
using SettlementState = Eremite.Model.State.GameState;

namespace ATS_Multiplayer.StateSync;

/// <summary>
/// C-13: the altar's state (its offerings allowed, its current pick), which the altar's panel and the HUD read; the hook
/// tells the panel's listeners and the HUD of the pick.
/// </summary>
internal sealed class AltarPart : FieldPart
{
    public AltarPart() : base(nameof(SettlementState.altar), 1f)
    {
    }

    private static string Signature(SettlementState state) => JsonConvert.SerializeObject(state.altar);

    public override object Before(SettlementState state) => (Signature(state), state.altar.villagersAllowed);

    public override void After(SettlementState state, object before)
    {
        (string was, bool villagers) = ((string, bool))before;
        if (was == Signature(state) || Services.AltarService is not AltarService altar)
        {
            return;
        }

        ViewEvents.Raise(altar.OnAllowedResourcesChanged, Unit.Default);
        ViewEvents.Raise(altar.OnPickChanged, Unit.Default);
        if (villagers != state.altar.villagersAllowed)
        {
            ViewEvents.Raise(altar.OnVillagersAllowedChanged, state.altar.villagersAllowed);
        }
    }
}

/// <summary>
/// R-10's dynamic effects with C-13's hook: an effect made in the settlement (the perk crafter's perk) is a model the game
/// builds from its state and registers by name. A guest's game builds the model of each effect new to the state, rebuilds
/// one whose state changed (the crafter's choices, name and icon), and points each perk crafter at its current perk's state.
/// </summary>
internal sealed class DynamicEffectsPart : FieldPart
{
    public DynamicEffectsPart() : base(nameof(SettlementState.dynamicEffects), 1f)
    {
    }

    private static Dictionary<string, string> Signatures(SettlementState state) =>
        state.dynamicEffects.effects.ToDictionary(p => p.Key, p => JsonConvert.SerializeObject(p.Value));

    public override object Before(SettlementState state) => Signatures(state);

    public override void After(SettlementState state, object before)
    {
        Dictionary<string, string> was = (Dictionary<string, string>)before;
        if (Services.GameModelService is not GameModelService models || Services.CraftedEffectsService is not CraftedEffectsService crafted)
        {
            return;
        }

        bool changed = false;
        foreach (KeyValuePair<string, DynamicEffectState> effect in state.dynamicEffects.effects)
        {
            if (was.TryGetValue(effect.Key, out string signature) && signature == JsonConvert.SerializeObject(effect.Value))
            {
                continue;
            }

            changed = true;
            try
            {
                if (models.dynamicEffects.TryGetValue(effect.Key, out EffectModel model) && model is HookedEffectModel hooked)
                {
                    crafted.RebuildDynamicHookedEffect(hooked, effect.Value);
                }
                else
                {
                    models.Register(crafted.creator.Create(effect.Value));
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not build the crafted effect {effect.Key} on this guest: {e.Message}");
            }
        }

        if (!changed)
        {
            return;
        }

        // A perk crafter keeps its current perk's state beside its own; a new perk (after a craft) is a new state
        foreach (PerkCrafter crafter in Services.BuildingsService.Buildings.Values.OfType<PerkCrafter>())
        {
            string current = crafter.state.crafting?.resultName;
            if (current != null && state.dynamicEffects.effects.TryGetValue(current, out DynamicEffectState result))
            {
                crafter.resultState = result;
            }
        }
    }
}
