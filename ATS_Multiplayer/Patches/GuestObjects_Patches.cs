using ATS_Multiplayer.Services;
using ATS_Multiplayer.StateSync;
using Eremite;
using Eremite.Buildings;
using Eremite.Characters;
using Eremite.Characters.Villagers;
using Eremite.Controller;
using Eremite.Services;
using HarmonyLib;

namespace ATS_Multiplayer.Patches;

/// <summary>
/// R-06, R-08: what a guest's buildings and villagers still did by themselves, outside the update service R-02 gates, and
/// what they tell the simulation as they are made from the host's state (<see cref="GuestObjects"/>). Each is a no-op
/// outside a guest's settlement.
/// </summary>
[HarmonyPatch]
internal static class GuestObjects_Patches
{
    /// <summary>A construction site's progress is the host's (it comes with the state): the guest's site only shows it.</summary>
    [HarmonyPatch(typeof(Building), nameof(Building.CalculateProgress))]
    [HarmonyPrefix]
    private static bool NoConstructionProgress() => !GuestSimulation.Off;

    /// <summary>
    /// A site the host finished is made again finished from its state (<see cref="GuestObjects.AfterBuildings"/>); the
    /// guest's own end of construction (its perks, its events) never runs.
    /// </summary>
    [HarmonyPatch(typeof(Building), nameof(Building.FinishConstruction))]
    [HarmonyPrefix]
    private static bool NoConstructionEnd() => !GuestSimulation.Off;

    /// <summary>A building placed or finished on a guest's screen tells the views, not the simulation (the host's hooks have run).</summary>
    [HarmonyPatch(typeof(Building), nameof(Building.FirePlacedEvents))]
    [HarmonyPrefix]
    private static bool PlacedEvents(Building __instance)
    {
        if (!GuestSimulation.Off)
        {
            return true;
        }

        ViewEvents.Raise(GameController.Instance.GameServices.GameBlackboardService.BuildingPlaced, __instance);
        return false;
    }

    [HarmonyPatch(typeof(Building), nameof(Building.FireFinishedEvents))]
    [HarmonyPrefix]
    private static bool FinishedEvents(Building __instance)
    {
        if (!GuestSimulation.Off)
        {
            return true;
        }

        ViewEvents.Raise(GameController.Instance.GameServices.GameBlackboardService.BuildingFinished, __instance);
        return false;
    }

    /// <summary>A villager made on a guest from the host's state is registered with its events to the views only.</summary>
    [HarmonyPatch(typeof(VillagersService), nameof(VillagersService.Register))]
    [HarmonyPrefix]
    private static bool RegisterVillager(VillagersService __instance, Villager villager)
    {
        if (!GuestObjects.MakingActor || !GuestSimulation.Off)
        {
            return true;
        }

        GuestObjects.RegisterVillager(__instance, villager);
        return false;
    }

    /// <summary>A puppet's walking animation follows the speed the guest moves it at (its own path follower stands still).</summary>
    [HarmonyPatch(typeof(Actor), "LateUpdate")]
    [HarmonyPostfix]
    private static void PuppetVelocity(Actor __instance)
    {
        if (GuestSimulation.Off && ActorSyncService.Instance != null)
        {
            __instance.ActorView.ShowVelocity(ActorSyncService.Instance.VelocityOf(__instance.Id));
        }
    }

    /// <summary>
    /// A worker's carried good as its panel shows it, while its task takes goods from a storage: the storage's lock for it is
    /// the host's simulation's, never on a guest's game (locks are not state), so a guest shows no good there instead of
    /// the game's missing key (seen opening the hearth's panel with its firekeeper fetching fuel).
    /// </summary>
    [HarmonyPatch(typeof(LockedGoodsCollection), nameof(LockedGoodsCollection.PeekLockedGood))]
    [HarmonyPrefix]
    private static bool NoLockOnGuest(LockedGoodsCollection __instance, int owner, ref Eremite.Model.Good __result)
    {
        if (!GuestSimulation.Off || __instance.locks.ContainsKey(owner))
        {
            return true;
        }

        __result = Eremite.Model.Good.None;
        return false;
    }
}
