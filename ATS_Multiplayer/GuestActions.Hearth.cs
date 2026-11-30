using System;
using System.Collections.Generic;
using ATS_Multiplayer.Services;
using Eremite;
using Eremite.Buildings;
using Eremite.Buildings.UI;
using Eremite.Model;
using Eremite.Model.Orders;
using Eremite.Services;
using Newtonsoft.Json.Linq;

namespace ATS_Multiplayer;

/// <summary>
/// C-09: orders and the hearth on a guest. A finished order delivered and an order tracked (by its place in the current
/// orders: an order's own id comes from each player's profile), the fuels the hearths may burn and their order (the
/// settlement's prefs, <see cref="StateSync.PrefsPart"/>), a sacrifice's level and the hearth's "stop after the storm".
/// </summary>
internal static partial class GuestActions
{
    private static IEnumerable<Action> HearthActions() => new[]
    {
        A(typeof(OrdersService), nameof(OrdersService.CompleteOrder), "deliver an order", null,
            request: (_, a) => OrderAsk("orderDeliver", (OrderState)a[0], new JObject()), when: (_, a) => !(bool)a[2]),
        A(typeof(OrdersService), nameof(OrdersService.SwitchOrderTracking), "track an order", null,
            request: (_, a) => OrderAsk("orderTrack", (OrderState)a[0], new JObject { ["track"] = (bool)a[1] })),

        A(typeof(HearthService), nameof(HearthService.SetCanBeBurned), "change the hearth's fuels", null,
            request: (_, a) => ("fuel", new JObject { ["fuel"] = (string)a[0], ["burn"] = (bool)a[1] })),
        A(typeof(HearthService), nameof(HearthService.SetPriority), "change the hearth's fuels", null,
            request: (_, a) => ("fuelPrio", new JObject { ["fuel"] = (string)a[0], ["prio"] = (int)a[1] })),

        // A sacrifice's button ends in the hearth's level setter; the button's own handler is left to run (its sounds, its icon)
        A(typeof(Hearth), nameof(Hearth.SetSacrificeEffectLevel), "change a sacrifice", null,
            request: (h, a) => ("sacrifice", new JObject
            {
                ["id"] = IdOf(h),
                ["recipe"] = ((Hearth)h).state.sacrificeRecipes.IndexOf((HearthSacrificeState)a[0]),
                ["level"] = (int)a[1],
            })),
        A(typeof(HearthPanel), "OnStormToggleClicked", "change the sacrifices after the storm", null,
            request: (p, a) => ((HearthPanel)p).hearth == null ? (null, null) : ("sacrificeStorm", new JObject { ["id"] = ((HearthPanel)p).hearth.Id, ["stop"] = (bool)a[0] })),
    };

    private static (string, JObject) OrderAsk(string kind, OrderState order, JObject args)
    {
        int index = Services.OrdersService.Orders.IndexOf(order);
        if (index < 0)
        {
            return (null, null);
        }

        args["index"] = index;
        args["model"] = order.model;
        return (kind, args);
    }

    private static OrderState OrderOf(JObject args, out string problem)
    {
        List<OrderState> orders = Services.OrdersService.Orders;
        int index = args.Value<int>("index");
        OrderState order = index >= 0 && index < orders.Count ? orders[index] : null;
        problem = order == null || order.model != args.Value<string>("model") ? "that order is no longer there" : null;
        return problem == null ? order : null;
    }

    private static void RegisterHearthHandlers()
    {
        ActionSyncService.Handle("orderDeliver", args =>
        {
            OrderState order = OrderOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            OrderModel model = MB.Settings.GetOrder(order.model);
            if (order.completed)
            {
                return "that order has been delivered already";
            }

            if (!Services.OrdersService.CanComplete(order, model))
            {
                return "that order is not finished on the host's game";
            }

            Services.OrdersService.CompleteOrder(order, model);
            return null;
        });

        ActionSyncService.Handle("orderTrack", args =>
        {
            OrderState order = OrderOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            Services.OrdersService.SwitchOrderTracking(order, args.Value<bool>("track"));
            return null;
        });

        ActionSyncService.Handle("fuel", args =>
        {
            string fuel = args.Value<string>("fuel");
            if (fuel == null || !MB.Settings.ContainsGood(fuel) || !Services.GoodsService.Fuels.Contains(MB.Settings.GetGood(fuel)))
            {
                return "that is not a fuel";
            }

            Services.HearthService.SetCanBeBurned(fuel, args.Value<bool>("burn"));
            return null;
        });

        ActionSyncService.Handle("fuelPrio", args =>
        {
            string fuel = args.Value<string>("fuel");
            if (fuel == null || !MB.Settings.ContainsGood(fuel))
            {
                return "that is not a fuel";
            }

            Services.HearthService.SetPriority(fuel, args.Value<int>("prio"));
            return null;
        });

        ActionSyncService.Handle("sacrifice", args =>
        {
            if (BuildingOf(args, out string problem) is not Hearth hearth)
            {
                return problem ?? "that building is not a hearth";
            }

            int index = args.Value<int>("recipe");
            if (index < 0 || index >= hearth.state.sacrificeRecipes.Count)
            {
                return "that hearth has no such sacrifice";
            }

            HearthSacrificeState recipe = hearth.state.sacrificeRecipes[index];
            int level = Math.Max(0, Math.Min(hearth.GetMaxLevelFor(recipe), args.Value<int>("level")));
            if (level > 0 && !hearth.IsSacrificeEffectEnabled(recipe) && !hearth.CanEnableSacrificeEffect(recipe))
            {
                return "the host's storage lacks that sacrifice's goods";
            }

            hearth.SetSacrificeEffectLevel(recipe, level);
            return null;
        });

        ActionSyncService.Handle("sacrificeStorm", args =>
        {
            if (BuildingOf(args, out string problem) is not Hearth hearth)
            {
                return problem ?? "that building is not a hearth";
            }

            // As the hearth panel's toggle: written into the hearth's state
            hearth.state.stopSacrificeAfterStorm = args.Value<bool>("stop");
            return null;
        });
    }
}
