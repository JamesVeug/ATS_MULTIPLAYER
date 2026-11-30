using Eremite.Buildings.UI;
using Eremite.Model.Sound;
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

    [HarmonyPatch(typeof(BaseRecipeLimitPanel), "SetUpInput")]
    [HarmonyPrefix]
    private static bool LimitTyped(BaseRecipeLimitPanel __instance) => !GuestSimulation.Off || __instance.input == null || !__instance.input.isFocused;
}
