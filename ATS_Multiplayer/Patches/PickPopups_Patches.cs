using Eremite.View.HUD;
using HarmonyLib;

namespace ATS_Multiplayer.Patches;

/// <summary>The pick windows' own set-ups, so <see cref="PickPopups"/> knows which pick each shows. No-ops outside a session.</summary>
[HarmonyPatch]
internal static class PickPopups_Patches
{
    [HarmonyPatch(typeof(RewardPickPopup), nameof(RewardPickPopup.Rebuild), new System.Type[0])]
    [HarmonyPostfix]
    private static void Cornerstones(RewardPickPopup __instance) => PickPopups.SetUp(__instance);

    [HarmonyPatch(typeof(ReputationRewardsPopup), nameof(ReputationRewardsPopup.Show), new System.Type[0])]
    [HarmonyPostfix]
    private static void Blueprints(ReputationRewardsPopup __instance) => PickPopups.SetUp(__instance);

    [HarmonyPatch(typeof(ReputationRewardsPopup), nameof(ReputationRewardsPopup.TryShowingNext))]
    [HarmonyPostfix]
    private static void BlueprintsNext(ReputationRewardsPopup __instance) => PickPopups.SetUp(__instance);

    [HarmonyPatch(typeof(NewcomersPopup), nameof(NewcomersPopup.Show), typeof(System.Collections.Generic.List<Eremite.Model.State.NewcomersGroup>))]
    [HarmonyPostfix]
    private static void Newcomers(NewcomersPopup __instance) => PickPopups.SetUp(__instance);
}
