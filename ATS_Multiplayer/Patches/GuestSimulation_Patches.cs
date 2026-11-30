using System;
using System.Reflection;
using Eremite;
using Eremite.Characters;
using Eremite.Model;
using Eremite.Services;
using HarmonyLib;

namespace ATS_Multiplayer.Patches;

/// <summary>
/// R-02: the gates that keep a guest's game from stepping the host's settlement (<see cref="GuestSimulation"/>,
/// docs/SETTLEMENT-SYNC.md). Each is a no-op outside a guest's settlement.
/// </summary>
[HarmonyPatch]
internal static class GuestSimulation_Patches
{
    // ---- 1. Subscriptions to the update service, classed by the type that asks for them ----

    [HarmonyPatch(typeof(RXService), nameof(RXService.EveryUpdate))]
    [HarmonyPostfix]
    private static void EveryUpdate(ref IObservable<long> __result) => __result = GuestSimulation.Gate(GuestSimulation.Caller(), __result, "every frame");

    [HarmonyPatch(typeof(RXService), nameof(RXService.EveryEndOfFrame))]
    [HarmonyPostfix]
    private static void EveryEndOfFrame(ref IObservable<long> __result) => __result = GuestSimulation.Gate(GuestSimulation.Caller(), __result, "every end of frame");

    [HarmonyPatch(typeof(RXService), nameof(RXService.Interval))]
    [HarmonyPostfix]
    private static void Interval(ref IObservable<long> __result) => __result = GuestSimulation.Gate(GuestSimulation.Caller(), __result, "interval");

    [HarmonyPatch(typeof(RXService), nameof(RXService.Timer))]
    [HarmonyPostfix]
    private static void Timer(ref IObservable<long> __result) => __result = GuestSimulation.Gate(GuestSimulation.Caller(), __result, "timer");

    [HarmonyPatch(typeof(RXService), nameof(RXService.TimerFrame))]
    [HarmonyPostfix]
    private static void TimerFrame(ref IObservable<long> __result) => __result = GuestSimulation.Gate(GuestSimulation.Caller(), __result, "frame timer");

    // ---- 2. The update helpers: classed by the object they are for ----

    [HarmonyPatch(typeof(GameService), nameof(GameService.SetUpUpdate))]
    [HarmonyPrefix]
    private static void ServiceUpdate(GameService __instance, ref Action updateMethod) => updateMethod = GuestSimulation.Gate(__instance.GetType(), updateMethod, "service update");

    [HarmonyPatch(typeof(GameService), nameof(GameService.SetUpSlowUpdate))]
    [HarmonyPrefix]
    private static void ServiceSlowUpdate(GameService __instance, ref Action updateMethod) => updateMethod = GuestSimulation.Gate(__instance.GetType(), updateMethod, "service slow update");

    [HarmonyPatch(typeof(GameMB), nameof(GameMB.SetUpUpdate))]
    [HarmonyPrefix]
    private static void ObjectUpdate(GameMB __instance, ref Action updateMethod) => updateMethod = GuestSimulation.Gate(__instance.GetType(), updateMethod, "object update");

    [HarmonyPatch(typeof(GameMB), nameof(GameMB.SetUpSlowUpdate))]
    [HarmonyPrefix]
    private static void ObjectSlowUpdate(GameMB __instance, ref Action updateMethod) => updateMethod = GuestSimulation.Gate(__instance.GetType(), updateMethod, "object slow update");

    // ---- 3. What steps outside the update service ----

    /// <summary>A villager's own Unity update: it checks its path and turns to its target.</summary>
    [HarmonyPatch(typeof(ActorNavAgent), "Update")]
    [HarmonyPrefix]
    private static bool ActorMovement() => !GuestSimulation.Off;

    /// <summary>The path follower (A* Pathfinding's AILerp) moves the villager's transform in its own update.</summary>
    [HarmonyPatch]
    private static class PathFollower
    {
        private static MethodBase TargetMethod() => AccessTools.Method(AccessTools.TypeByName("Pathfinding.AILerp"), "Update");

        [HarmonyPrefix]
        private static bool Prefix() => !GuestSimulation.Off;
    }

    /// <summary>Only the host advances the id counter (engine.lastId): a guest's previews take ids of their own.</summary>
    [HarmonyPatch(typeof(StateService), nameof(StateService.GetUniqueId))]
    [HarmonyPrefix]
    private static bool GuestIds(ref int __result)
    {
        if (!GuestSimulation.Off)
        {
            return true;
        }

        __result = GuestSimulation.NextGuestId();
        return false;
    }

    /// <summary>The calendar is advanced by a HUD view (<c>CalendarDisplay</c>), not a service: the season is the host's.</summary>
    [HarmonyPatch(typeof(CalendarService), nameof(CalendarService.SetNewSeason))]
    [HarmonyPrefix]
    private static bool NoSeasonChange() => SkipSeasonChange();

    [HarmonyPatch(typeof(CalendarService), nameof(CalendarService.SetNewQuarter))]
    [HarmonyPrefix]
    private static bool NoQuarterChange() => SkipSeasonChange();

    private static bool SkipSeasonChange()
    {
        if (!GuestSimulation.Off)
        {
            return true;
        }

        GuestSimulation.SeasonChangesSkipped++;
        return false;
    }
}
