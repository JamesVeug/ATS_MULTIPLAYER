using System;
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

    // ---- a villager's brain with no task (the user, 2026-12-08: the guest's "hard lock") ----

    /// <summary>
    /// A guest's villager whose tasks could not be restored yet (<see cref="GuestObjects"/>: what a task names has not come
    /// with its part) has an empty task stack, and the game's views read its top task without a check: the worker slot of a
    /// building's panel threw as the panel opened from a click, inside the game's per-frame pointer update, which UniRx then
    /// dropped for the rest of the settlement (no clicks on the map, no drag). Here such a brain shows as idle (nothing).
    /// </summary>
    private static bool EmptyBrain(ActorBrain brain) => brain.stack.Count == 0 && Session.Instance != null && Session.Instance.InRoom;

    [HarmonyPatch(typeof(ActorBrain), nameof(ActorBrain.GetCurrentIcon))]
    [HarmonyPrefix]
    private static bool NoIcon(ActorBrain __instance, ref UnityEngine.Sprite __result)
    {
        if (!EmptyBrain(__instance) || !__instance.IsAlive())
        {
            return true;
        }

        __result = null;
        return false;
    }

    [HarmonyPatch(typeof(ActorBrain), nameof(ActorBrain.GetCurrentDescription))]
    [HarmonyPrefix]
    private static bool NoDescription(ActorBrain __instance, ref string __result)
    {
        if (!EmptyBrain(__instance) || !__instance.IsAlive())
        {
            return true;
        }

        __result = "";
        return false;
    }

    [HarmonyPatch(typeof(ActorBrain), nameof(ActorBrain.GetCurrentProgress))]
    [HarmonyPrefix]
    private static bool NoProgress(ActorBrain __instance, ref float __result)
    {
        if (!EmptyBrain(__instance) || !__instance.IsAlive())
        {
            return true;
        }

        __result = 0f;
        return false;
    }

    [HarmonyPatch(typeof(ActorBrain), nameof(ActorBrain.GetCurrentGood))]
    [HarmonyPrefix]
    private static bool NoGood(ActorBrain __instance, ref Eremite.Model.Good __result)
    {
        if (!EmptyBrain(__instance) || !__instance.IsAlive())
        {
            return true;
        }

        __result = Eremite.Model.Good.None;
        return false;
    }

    private static int s_PointerFailures;

    /// <summary>
    /// In a session, an exception in the game's per-frame pointer update (a panel that throws as a click opens it) is logged
    /// and the update lives on: UniRx drops an update that throws once, and with it every click on the map and the drag
    /// for the rest of the settlement, while the HUD's buttons still work.
    /// </summary>
    [HarmonyPatch(typeof(GameInputService), nameof(GameInputService.UpdateGamePointer))]
    [HarmonyFinalizer]
    private static Exception KeepPointerAlive(Exception __exception)
    {
        if (__exception == null || Session.Instance == null || !Session.Instance.InRoom)
        {
            return __exception;
        }

        if (s_PointerFailures++ < 20)
        {
            Plugin.Log.LogWarning($"The game's pointer update failed (kept running): {__exception}");
        }

        return null;
    }

    public static int PointerFailures => s_PointerFailures;
}
