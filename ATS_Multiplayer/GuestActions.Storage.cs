using System;
using System.Collections.Generic;
using ATS_Multiplayer.Services;
using Eremite;
using Eremite.Buildings;
using Eremite.Buildings.UI;
using Eremite.Model;
using Eremite.Services;
using Newtonsoft.Json.Linq;

namespace ATS_Multiplayer;

/// <summary>
/// C-06: storage and delivery on a guest. A product's delivery toggles (once, or always), goods taken out of a
/// building's ingredients, the main storage's limits and tracked goods (kept in the profile's meta: sent by
/// <see cref="StateSync.StoragePrefsPart"/>), and the haulers' work and priorities (the settlement's prefs:
/// <see cref="StateSync.PrefsPart"/>). Each asked of the host, which does what the panel or service does.
/// </summary>
internal static partial class GuestActions
{
    private static IEnumerable<Action> StorageActions() => new[]
    {
        A(typeof(BuildingStorage), nameof(BuildingStorage.SwitchForceDelivery), "change a delivery", null,
            request: (s, a) => Delivery((BuildingStorage)s, (string)a[0], (GoodDeliveryState)a[1], constant: false)),
        A(typeof(BuildingStorage), nameof(BuildingStorage.SwitchConstantForceDelivery), "change a delivery", null,
            request: (s, a) => Delivery((BuildingStorage)s, (string)a[0], (GoodDeliveryState)a[1], constant: true)),

        A(typeof(WorkshopIngredientsStoragePanel), "OnGoodRemoved", "take goods out", null, request: (p, a) => TakeOut(((WorkshopIngredientsStoragePanel)p).workshop, (Good)a[0])),
        A(typeof(InstitutionIngredientsStoragePanel), "OnGoodRemoved", "take goods out", null, request: (p, a) => TakeOut(((InstitutionIngredientsStoragePanel)p).institution, (Good)a[0])),
        A(typeof(BlightPostIngredientsStoragePanel), "OnGoodRemoved", "take goods out", null, request: (p, a) => TakeOut(((BlightPostIngredientsStoragePanel)p).post, (Good)a[0])),

        A(typeof(StoragePrefsService), nameof(StoragePrefsService.EnableLimit), "change a storage limit", null, request: (_, a) => StoragePref("enable", (string)a[0])),
        A(typeof(StoragePrefsService), nameof(StoragePrefsService.DisableLimit), "change a storage limit", null, request: (_, a) => StoragePref("disable", (string)a[0])),
        A(typeof(StoragePrefsService), nameof(StoragePrefsService.SetLimit), "change a storage limit", null, request: (_, a) => StoragePref("set", (string)a[0], (int)a[1])),
        A(typeof(StoragePrefsService), nameof(StoragePrefsService.Track), "track a good", null, request: (_, a) => StoragePref("track", ((Good)a[0]).name)),
        A(typeof(StoragePrefsService), nameof(StoragePrefsService.Untrack), "stop tracking a good", null, request: (_, a) => StoragePref("untrack", ((Good)a[0]).name)),

        A(typeof(StoragePanel), "SetHaulersHaulProducts", "change the haulers' work", null, request: (_, a) => ("haulers", new JObject { ["products"] = (bool)a[0] })),
        A(typeof(StoragePanel), "SetHaulersHaulIngredients", "change the haulers' work", null, request: (_, a) => ("haulers", new JObject { ["ingredients"] = (bool)a[0] })),
        A(typeof(HaulersPriorityPanel), "OnSlotClicked", "change the haulers' priorities", null,
            request: (_, a) => ("haulersPrio", new JObject { ["type"] = a[0].ToString(), ["product"] = (bool)a[1], ["value"] = (int)a[2] })),
    };

    private static (string, JObject) Delivery(BuildingStorage storage, string good, GoodDeliveryState state, bool constant) =>
        storage.Owner == null ? (null, null) : ("delivery", new JObject
        {
            ["id"] = storage.Owner.Id,
            ["good"] = good,
            ["constant"] = constant,
            ["on"] = constant ? !state.constantDeliveryForced : !state.deliveryForced,
        });

    private static (string, JObject) TakeOut(Building building, Good good) =>
        building == null ? (null, null) : ("takeOut", new JObject { ["id"] = building.Id, ["good"] = good.name, ["amount"] = good.amount });

    private static (string, JObject) StoragePref(string action, string good, int amount = 0) =>
        ("storagePref", new JObject { ["action"] = action, ["good"] = good, ["amount"] = amount });

    private static void RegisterStorageHandlers()
    {
        ActionSyncService.Handle("delivery", args =>
        {
            if (BuildingOf(args, out string problem) is not ProductionBuilding building || building.ProductionStorage == null)
            {
                return problem ?? "that building stores no products";
            }

            string good = args.Value<string>("good");
            BuildingStorage storage = building.ProductionStorage;
            GoodDeliveryState state = storage.Goods.GetDeliveryState(good);
            bool constant = args.Value<bool>("constant");
            bool on = args.Value<bool>("on");
            if ((constant ? state.constantDeliveryForced : state.deliveryForced) == on)
            {
                return null;
            }

            if (constant)
            {
                storage.SwitchConstantForceDelivery(good, state);
            }
            else
            {
                storage.SwitchForceDelivery(good, state);
            }

            return null;
        });

        ActionSyncService.Handle("takeOut", args =>
        {
            Building building = BuildingOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            string name = args.Value<string>("good");
            // As the ingredients panel's slot does: the good out of the building's ingredients and into the main storage
            switch (building)
            {
                case Workshop workshop:
                    return TakeOut(workshop.state.ingredientsStorage, name, args, good => Services.StorageService.Store(good, workshop.model.Name, workshop.Id, StorageOperationType.IngredientsReturn));
                case Institution institution:
                    return TakeOut(institution.state.storage, name, args, good => Services.StorageService.Store(good, institution.model.Name, institution.Id, StorageOperationType.ManualIngredientsReturn));
                case BlightPost post:
                    return TakeOut(post.state.ingredientsStorage, name, args, good => Services.StorageService.Store(good, post.model.Name, post.Id, StorageOperationType.ManualIngredientsReturn));
                default:
                    return "that building keeps no ingredients";
            }
        });

        ActionSyncService.Handle("storagePref", args =>
        {
            string good = args.Value<string>("good");
            if (good == null || !MB.Settings.ContainsGood(good))
            {
                return "no such good";
            }

            IStoragePrefsService prefs = Services.StoragePrefsService;
            switch (args.Value<string>("action"))
            {
                case "enable":
                    prefs.EnableLimit(good);
                    break;
                case "disable":
                    prefs.DisableLimit(good);
                    break;
                case "set":
                    prefs.SetLimit(good, Math.Max(0, args.Value<int>("amount")));
                    break;
                case "track":
                    prefs.Track(new Good(good, 0));
                    break;
                case "untrack":
                    prefs.Untrack(new Good(good, 0));
                    break;
                default:
                    return "no such storage setting";
            }

            return null;
        });

        ActionSyncService.Handle("haulers", args =>
        {
            // The storage panel's toggles write the settlement's prefs themselves
            if (args.Value<bool?>("products") is { } products)
            {
                Services.StateService.Prefs.haulersHaulProducts = products;
            }

            if (args.Value<bool?>("ingredients") is { } ingredients)
            {
                Services.StateService.Prefs.haulersHaulIngredients = ingredients;
            }

            return null;
        });

        ActionSyncService.Handle("haulersPrio", args =>
        {
            if (!Enum.TryParse(args.Value<string>("type"), out BuildingType type))
            {
                return "no such kind of building";
            }

            Dictionary<BuildingType, int> priorities = args.Value<bool>("product")
                ? Services.StateService.Prefs.haulersProductsPriorities
                : Services.StateService.Prefs.haulersIngredientsPriorities;
            if (priorities == null || !priorities.ContainsKey(type))
            {
                return "the haulers have no priority for that kind of building";
            }

            // As the haulers' panel's slot does
            priorities[type] = args.Value<int>("value");
            return null;
        });
    }

    private static string TakeOut(GoodsCollection goods, string name, JObject args, Action<Good> store)
    {
        int amount = Math.Min(args.Value<int>("amount"), goods.GetAmount(name));
        if (amount <= 0)
        {
            return "none of that good is left there";
        }

        Good good = new Good(name, amount);
        goods.Remove(good);
        store(good);
        return null;
    }
}
