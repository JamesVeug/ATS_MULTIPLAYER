using System.Collections.Generic;
using Eremite.Buildings;
using Eremite.Controller;
using Eremite.Model;
using Eremite.Model.Orders;
using Eremite.Model.State;
using Eremite.Services;
using Eremite.View.HUD;
using HarmonyLib;

namespace ATS_Multiplayer.Patches;

/// <summary>
/// V-01 to V-05: the picks stopped where every way to them meets (the popups' clicks and the harness end in these
/// services), on the host and on the guests; <see cref="Votes.Let"/> decides by the host's setting. No-ops outside a
/// session.
/// </summary>
[HarmonyPatch]
internal static class Votes_Patches
{
    // ---- V-02, the cornerstones ----

    [HarmonyPatch(typeof(CornerstonesService), nameof(CornerstonesService.Pick))]
    [HarmonyPrefix]
    private static bool CornerstonePick(EffectModel reward) => Votes.Let(Votes.Cornerstone, -1, reward?.Name ?? "decline");

    [HarmonyPatch(typeof(CornerstonesService), nameof(CornerstonesService.Reroll))]
    [HarmonyPrefix]
    private static bool CornerstoneReroll() => Votes.Let(Votes.Cornerstone, -1, "reroll");

    [HarmonyPatch(typeof(CornerstonesService), nameof(CornerstonesService.Extend))]
    [HarmonyPrefix]
    private static bool CornerstoneExtend() => Votes.Let(Votes.Cornerstone, -1, "extend");

    /// <summary>A guest's pick at the cornerstones' limit goes straight to its vote: which one goes is asked on the host's game as the result is applied.</summary>
    [HarmonyPatch(typeof(RewardPickPopup), "ShouldLimitPick")]
    [HarmonyPrefix]
    private static bool NoLimitOnGuest(ref bool __result)
    {
        if (!GuestSimulation.Off)
        {
            return true;
        }

        __result = false;
        return false;
    }

    // ---- V-03, the blueprints ----

    [HarmonyPatch(typeof(ReputationRewardsService), nameof(ReputationRewardsService.RewardPicked))]
    [HarmonyPrefix]
    private static bool BlueprintPick(BuildingModel building) => Votes.Let(Votes.Blueprint, -1, building?.Name);

    [HarmonyPatch(typeof(ReputationRewardsService), nameof(ReputationRewardsService.Reroll))]
    [HarmonyPrefix]
    private static bool BlueprintReroll() => Votes.Let(Votes.Blueprint, -1, "reroll");

    [HarmonyPatch(typeof(ReputationRewardsService), nameof(ReputationRewardsService.Extend))]
    [HarmonyPrefix]
    private static bool BlueprintExtend() => Votes.Let(Votes.Blueprint, -1, "extend");

    // ---- V-04, the newcomers ----

    [HarmonyPatch(typeof(NewcomersService), nameof(NewcomersService.PickGroup))]
    [HarmonyPrefix]
    private static bool NewcomersPick(NewcomersGroup group)
    {
        List<NewcomersGroup> groups = GameController.Instance?.GameServices?.StateService?.Newcomers?.current;
        return Votes.Let(Votes.Newcomers, -1, $"group:{groups?.IndexOf(group) ?? -1}");
    }

    // ---- V-05, an order slot ----

    [HarmonyPatch(typeof(OrdersService), nameof(OrdersService.OrderPicked))]
    [HarmonyPrefix]
    private static bool OrderPick(OrdersService __instance, OrderState order, OrderPickState pick) =>
        Votes.Let(Votes.Order, __instance.Orders.IndexOf(order), $"pick:{order.picks?.IndexOf(pick) ?? -1}");

    /// <summary>A guest's game never draws an order slot's options (the host's are drawn as the slot opens and come as state): none until then.</summary>
    [HarmonyPatch(typeof(OrdersService), nameof(OrdersService.GetPicksFor))]
    [HarmonyPrefix]
    private static bool NoDrawOnGuest(OrderState order, ref List<OrderPickState> __result)
    {
        if (!GuestSimulation.Off || order.picks != null)
        {
            return true;
        }

        __result = new List<OrderPickState>();
        return false;
    }
}
