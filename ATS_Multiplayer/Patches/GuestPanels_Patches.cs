using Eremite.Buildings.UI;
using Eremite.Characters.Behaviours;
using Eremite.Model;
using Eremite.Model.Sound;
using Eremite.Services;
using Eremite.Sound;
using HarmonyLib;

namespace ATS_Multiplayer.Patches;

/// <summary>
/// C-05: what a guest's panels do differently while the host decides. A panel shown again for its object
/// (<see cref="GuestPanels"/>) neither slides in again nor plays its sounds; a recipe's limit field being typed into keeps
/// what is typed (the panel would write the old limit back, as the guest's click changed nothing yet). No-ops elsewhere.
/// </summary>
[HarmonyPatch]
internal static class GuestPanels_Patches
{
    [HarmonyPatch(typeof(PreviewPanel), "Show")]
    [HarmonyPrefix]
    private static bool PanelSlide(PreviewPanel __instance) => !GuestPanels.Redrawing || !__instance.IsActive();

    [HarmonyPatch(typeof(SoundsManager), nameof(SoundsManager.PlaySoundEffect), typeof(SoundModel))]
    [HarmonyPrefix]
    private static bool PanelSound() => !GuestPanels.Redrawing;

    /// <summary>
    /// B-03: a panel shown again is no new panel for the game's modes: its "panel shown" ended the harvest tool picked
    /// beside a camp's panel (each answer to the guest's marks switched the tool off), and would end a move or a plan.
    /// </summary>
    [HarmonyPatch(typeof(ModeService), nameof(ModeService.BuildingPanelShown))]
    [HarmonyPrefix]
    private static bool PanelMode() => !GuestPanels.Redrawing;

    /// <summary>
    /// B-03: a guest's villager in a workshop whose task was restored before the workshop's production came (the actors'
    /// part before the buildings'): its worker slot read the missing production every frame. Nothing to show until it comes.
    /// </summary>
    [HarmonyPatch(typeof(ExecuteProductionInWorkshop), nameof(ExecuteProductionInWorkshop.GetGoodToShow))]
    [HarmonyPrefix]
    private static bool WorkshopGood(ExecuteProductionInWorkshop __instance, ref Good __result)
    {
        if (__instance.production != null || !GuestSimulation.Off)
        {
            return true;
        }

        __result = default;
        return false;
    }

    [HarmonyPatch(typeof(ExecuteProductionInWorkshop), nameof(ExecuteProductionInWorkshop.GetProgress))]
    [HarmonyPrefix]
    private static bool WorkshopProgress(ExecuteProductionInWorkshop __instance, ref float __result)
    {
        if (__instance.production != null || !GuestSimulation.Off)
        {
            return true;
        }

        __result = 0f;
        return false;
    }

    [HarmonyPatch(typeof(BaseRecipeLimitPanel), "SetUpInput")]
    [HarmonyPrefix]
    private static bool LimitTyped(BaseRecipeLimitPanel __instance) => !GuestSimulation.Off || __instance.input == null || !__instance.input.isFocused;
}
