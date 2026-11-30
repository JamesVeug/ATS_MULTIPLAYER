using System.Collections.Generic;
using ATS_Multiplayer.Services;
using Eremite.Buildings;
using Eremite.Characters.Villagers;
using Eremite.Services;
using Newtonsoft.Json.Linq;

namespace ATS_Multiplayer;

/// <summary>
/// C-04: workers on a guest. Every way a click (a worker slot with a race picked, its radial menu, its right click, the
/// woodcutters' button) or the harness gives a building a worker or takes one away ends in the villagers service or a
/// building's own "all out": guarded there, so the guest's panels and HUD work as always and only the change is asked
/// of the host. A worker is asked as the building, the slot and the species; the host's game picks the villager as the
/// game does (the free one of that species it would pick for that building).
/// </summary>
internal static partial class GuestActions
{
    private static IEnumerable<Action> WorkerActions() => new[]
    {
        A(typeof(VillagersService), nameof(VillagersService.SetProfession), "assign a worker", null,
            request: (_, a) => ("worker", new JObject { ["id"] = IdOf(a[2]), ["slot"] = (int)a[3], ["race"] = ((Villager)a[0]).Race })),
        A(typeof(VillagersService), nameof(VillagersService.ReleaseFromProfession), "free a worker", null,
            request: (_, a) => ("release", new JObject { ["villager"] = ((Villager)a[0]).Id })),
        // The building's own "every worker out" (the slot's with the modifier key); with its automatons killed it is the building's removal, the host's
        A(typeof(ProductionBuilding), nameof(ProductionBuilding.UnassaignAllWorkers), "free all the workers", null,
            request: (b, _) => ("releaseAll", new JObject { ["id"] = IdOf(b) }), when: (_, a) => !(bool)a[0]),
    };

    private static void RegisterWorkerHandlers()
    {
        ActionSyncService.Handle("worker", args =>
        {
            if (BuildingOf(args, out string problem) is not ProductionBuilding building)
            {
                return problem ?? "that building takes no workers";
            }

            int slot = args.Value<int>("slot");
            string race = args.Value<string>("race");
            VillagersService villagers = (VillagersService)Services.VillagersService;
            if (!building.IsFinished())
            {
                return "that building is not built yet";
            }

            if (slot < 0 || slot >= building.Workers.Length)
            {
                return "that building has no such place";
            }

            if (!building.IsWorkplaceFree(slot))
            {
                return "that place is taken";
            }

            if (race == null || !villagers.Races.ContainsKey(race) || villagers.GetDefaultProfessionAmount(race) <= 0)
            {
                return "no villager of that species is free";
            }

            // As the slot does: the free villager of that species the game would pick for this building
            villagers.SetProfession(villagers.GetDefaultProfessionVillager(race, building), building.Profession, building, slot);
            return null;
        });

        ActionSyncService.Handle("release", args =>
        {
            VillagersService villagers = (VillagersService)Services.VillagersService;
            if (!villagers.Villagers.TryGetValue(args.Value<int>("villager"), out Villager villager) || !villager.IsAlive())
            {
                return "that villager is no longer here";
            }

            if (villager.Profession == villagers.DefaultProfession)
            {
                return null;
            }

            villagers.ReleaseFromProfession(villager);
            return null;
        });

        ActionSyncService.Handle("releaseAll", args =>
        {
            if (BuildingOf(args, out string problem) is not ProductionBuilding building)
            {
                return problem ?? "that building takes no workers";
            }

            building.UnassaignAllWorkers();
            return null;
        });
    }
}
