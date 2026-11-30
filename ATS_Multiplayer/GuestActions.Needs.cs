using System;
using System.Collections.Generic;
using System.Linq;
using ATS_Multiplayer.Services;
using Eremite;
using Eremite.Buildings;
using Eremite.Buildings.UI;
using Eremite.Buildings.UI.Rainpunk;
using Eremite.Model;
using Eremite.Model.Effects;
using Eremite.Model.State;
using Eremite.Services;
using Eremite.View.HUD.Rainpunk;
using Eremite.View.Popups.Recipes;
using Eremite.WorldMap;
using Newtonsoft.Json.Linq;

namespace ATS_Multiplayer;

/// <summary>
/// C-11: needs, favours, rainpunk and payments on a guest. What a species may consume (or a raw food), a species favoured
/// or no longer, a workshop's rain engines installed, their pressure stepped and stopped (one or every workshop's), a
/// fuel rod inserted, the blight post's limit, a payment paid or its automatic payment changed (by its place in the
/// payments due), a cycle ability used (by its place).
/// </summary>
internal static partial class GuestActions
{
    private static IEnumerable<Action> NeedsActions() => new[]
    {
        A(typeof(NeedsService), nameof(NeedsService.SetPermision), "change what a species may consume", null,
            request: (_, a) => a.Length == 2
                ? ("permit", new JObject { ["food"] = (string)a[0], ["on"] = (bool)a[1] })
                : ("permit", new JObject { ["race"] = ((RaceModel)a[0]).Name, ["need"] = ((NeedModel)a[1]).Name, ["on"] = (bool)a[2] })),
        A(typeof(ResolveService), nameof(ResolveService.FavorRace), "favour a species", null, request: (_, a) => ("favor", new JObject { ["race"] = (string)a[0] })),
        A(typeof(ResolveService), nameof(ResolveService.StopFavoringRace), "stop favouring a species", null, request: (_, _) => ("favor", new JObject()),
            when: (_, _) => ((ResolveService)Services.ResolveService).FavoriteRace != null),

        A(typeof(Workshop), nameof(Workshop.UnlockRainpunk), "install rain engines", null, request: (w, _) => ("rainpunk", new JObject { ["id"] = IdOf(w) })),
        A(typeof(EnginePanel), "OnPressureLMB", "change an engine's pressure", null, request: (p, _) => EngineAsk((EnginePanel)p, +1)),
        A(typeof(EnginePanel), "OnPressureRMB", "change an engine's pressure", null, request: (p, _) => EngineAsk((EnginePanel)p, -1)),
        A(typeof(BuildingRainpunkPanel), "OnStopClicked", "stop the engines", null,
            request: (p, _) => ((BuildingRainpunkPanel)p).workshop == null ? (null, null) : ("enginesStop", new JObject { ["id"] = ((BuildingRainpunkPanel)p).workshop.Id })),
        A(typeof(BlightHUD), "StopAllEngines", "stop the engines", null, request: (_, _) => ("enginesStop", new JObject { ["all"] = true })),
        A(typeof(Workshop), nameof(Workshop.InsertFuelRod), "insert a fuel rod", null, request: (w, _) => ("fuelRod", new JObject { ["id"] = IdOf(w) })),
        A(typeof(BlightService), nameof(BlightService.SetBlightPostLimit), "change the blight post's limit", null, request: (_, a) => ("blightLimit", new JObject { ["amount"] = (int)a[0] })),

        A(typeof(PaymentsService), nameof(PaymentsService.Pay), "pay a payment", null, request: (_, a) => PaymentAsk("pay", (PaymentState)a[0], new JObject())),
        A(typeof(PaymentSlot), "OnTypeChanged", "change a payment's automatic payment", null,
            request: (s, a) => PaymentAsk("autoPay", ((PaymentSlot)s).state, new JObject { ["type"] = a[0].ToString() })),
        A(typeof(CycleAbilitiesPanel), "OnAbilityPicked", "use a cycle ability", null,
            request: (_, a) => ("cycleAbility", new JObject { ["index"] = Services.StateService.Conditions.cycleAbilities.IndexOf((CycleAbilityState)a[0]) })),
    };

    private static (string, JObject) EngineAsk(EnginePanel panel, int step)
    {
        if (panel.workshop == null)
        {
            return (null, null);
        }

        int engine = Array.IndexOf(panel.workshop.state.engines, panel.state);
        return engine < 0 ? (null, null) : ("enginePressure", new JObject { ["id"] = panel.workshop.Id, ["engine"] = engine, ["step"] = step });
    }

    private static (string, JObject) PaymentAsk(string kind, PaymentState payment, JObject args)
    {
        int index = Services.StateService.Effects.payments.IndexOf(payment);
        if (index < 0)
        {
            return (null, null);
        }

        args["index"] = index;
        args["payment"] = payment.payment.name;
        return (kind, args);
    }

    private static PaymentState PaymentOf(JObject args, out string problem)
    {
        List<PaymentState> payments = Services.StateService.Effects.payments;
        int index = args.Value<int>("index");
        PaymentState payment = index >= 0 && index < payments.Count ? payments[index] : null;
        problem = payment == null || payment.payment.name != args.Value<string>("payment") ? "that payment is no longer due" : null;
        return problem == null ? payment : null;
    }

    private static void RegisterNeedsHandlers()
    {
        ActionSyncService.Handle("permit", args =>
        {
            bool on = args.Value<bool>("on");
            if (args.Value<string>("food") is { } food)
            {
                Services.NeedsService.SetPermision(food, on);
                return null;
            }

            RaceModel race = MB.Settings.GetRace(args.Value<string>("race"));
            string needName = args.Value<string>("need");
            NeedModel need = MB.Settings.Needs.FirstOrDefault(n => n.Name == needName);
            if (race == null || need == null)
            {
                return "no such species or need";
            }

            Services.NeedsService.SetPermision(race, need, on);
            return null;
        });

        ActionSyncService.Handle("favor", args =>
        {
            // As the favouring button: any species favoured stops first, then the new one starts unless favouring is on its cooldown
            Services.ResolveService.StopFavoringRace();
            string race = args.Value<string>("race");
            if (race == null)
            {
                return null;
            }

            // The favouring button's checks (it is greyed otherwise): the species can be favoured and has villagers, another revealed
            // species has some, favouring is not blocked by an effect nor on its cooldown
            RaceModel model = MB.Settings.GetRace(race);
            VillagersService villagers = (VillagersService)Services.VillagersService;
            if (model == null || !model.canBeFavored || villagers.GetRaceAmount(race) <= 0)
            {
                return "that species cannot be favoured";
            }

            if (!Services.RacesService.GetRevealedRaces().Any(r => r != race && villagers.GetRaceAmount(r) > 0))
            {
                return "at least two species are needed to favour one";
            }

            if (Services.EffectsService.IsFavoringBlocked())
            {
                return "favouring is blocked";
            }

            if (Services.ResolveService.IsFavoringOnCooldown())
            {
                return "favouring is on its cooldown";
            }

            Services.ResolveService.FavorRace(race);
            return null;
        });

        ActionSyncService.Handle("rainpunk", args =>
        {
            if (BuildingOf(args, out string problem) is not Workshop workshop)
            {
                return problem ?? "that building is not a workshop";
            }

            if (workshop.state.rainpunkUnlocked)
            {
                return "its engines are installed already";
            }

            if (!Services.StorageService.Main.IsAvailable(workshop.GetRainpunkUnlockPrice()))
            {
                return "the host's storage cannot pay for the engines";
            }

            workshop.UnlockRainpunk();
            return null;
        });

        ActionSyncService.Handle("enginePressure", args =>
        {
            if (BuildingOf(args, out string problem) is not Workshop workshop)
            {
                return problem ?? "that building is not a workshop";
            }

            int engine = args.Value<int>("engine");
            if (workshop.state.engines == null || engine < 0 || engine >= workshop.state.engines.Length)
            {
                return "that workshop has no such engine";
            }

            // As the engine panel's clicks: the requested pressure a step up or down, between 0 and the engine's most
            RainpunkEngineState state = workshop.state.engines[engine];
            state.requestedLevel = Math.Max(0, Math.Min(workshop.model.GetEngineFor(engine).maxLevel, state.requestedLevel + args.Value<int>("step")));
            return null;
        });

        ActionSyncService.Handle("enginesStop", args =>
        {
            IEnumerable<Workshop> workshops = args.Value<bool?>("all") == true
                ? Services.BuildingsService.Workshops.Values.Where(w => w.IsFinished() && w.HasRainpunk())
                : BuildingOf(args, out string problem) is Workshop one ? new[] { one } : null;
            if (workshops == null)
            {
                return "that building is not a workshop";
            }

            // As the engines' stop buttons: every engine's requested pressure to 0
            foreach (RainpunkEngineState engine in workshops.SelectMany(w => w.state.engines ?? Array.Empty<RainpunkEngineState>()))
            {
                engine.requestedLevel = 0;
            }

            return null;
        });

        ActionSyncService.Handle("fuelRod", args =>
        {
            if (BuildingOf(args, out string problem) is not Workshop workshop)
            {
                return problem ?? "that building is not a workshop";
            }

            if (!Services.StorageService.Main.IsAvailable(MB.Settings.fuelRodsConfig.price.ToGood()))
            {
                return "the host's storage has no fuel rod";
            }

            workshop.InsertFuelRod();
            return null;
        });

        ActionSyncService.Handle("blightLimit", args =>
        {
            Services.BlightService.SetBlightPostLimit(Math.Max(0, args.Value<int>("amount")));
            return null;
        });

        ActionSyncService.Handle("pay", args =>
        {
            PaymentState payment = PaymentOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            if (!Services.PaymentsService.CanPay(payment))
            {
                return "the host's storage cannot pay it";
            }

            Services.PaymentsService.Pay(payment);
            return null;
        });

        ActionSyncService.Handle("autoPay", args =>
        {
            PaymentState payment = PaymentOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            if (!Enum.TryParse(args.Value<string>("type"), out AutoPaymentType type))
            {
                return "no such automatic payment";
            }

            // As the payment slot's choice: written into the payment
            payment.autoPaymentType = type;
            return null;
        });

        ActionSyncService.Handle("cycleAbility", args =>
        {
            List<CycleAbilityState> abilities = Services.StateService.Conditions.cycleAbilities;
            int index = args.Value<int>("index");
            CycleAbilityState ability = index >= 0 && index < abilities.Count ? abilities[index] : null;
            if (ability == null || ability.charges <= 0)
            {
                return "that ability has no charge left";
            }

            // As the cycle abilities panel's pick: a charge used, the ability's effect applied to the main storage
            ability.charges--;
            Services.GameModelService.GetEffect(ability.gameEffect).Apply(EffectContextType.Building, Services.StorageService.Main.ModelName, Services.StorageService.Main.Id);
            return null;
        });
    }
}
