using Eremite.View.Menu.Pick;
using Eremite.WorldMap.UI;
using HarmonyLib;

namespace ATS_Multiplayer.Patches;

/// <summary>W-05: on a guest the embark screen's picks are the host's (<see cref="EmbarkMirror"/>).</summary>
[HarmonyPatch]
internal static class EmbarkMirror_Patches
{
    private const string Bonuses = "choose the embark goods and effects";

    // The screen's own set-up as it opens draws a town name: not a player's click
    private static bool s_Showing;

    [HarmonyPatch(typeof(EmbarkScreen), nameof(EmbarkScreen.Show))]
    [HarmonyPrefix]
    private static void Showing() => s_Showing = true;

    [HarmonyPatch(typeof(EmbarkScreen), nameof(EmbarkScreen.Show))]
    [HarmonyFinalizer]
    private static void Shown() => s_Showing = false;

    [HarmonyPatch(typeof(EmbarkScreen), nameof(EmbarkScreen.CancelClicked))]
    [HarmonyPrefix]
    private static void Closing(EmbarkScreen __instance) => EmbarkMirror.ClosedByPlayer(__instance);

    [HarmonyPatch(typeof(BuildingsPickScreen), nameof(BuildingsPickScreen.OnOfferRewardClicked))]
    [HarmonyPrefix]
    private static bool OfferReward() => EmbarkMirror.LetGuestPick(Bonuses);

    [HarmonyPatch(typeof(BuildingsPickScreen), nameof(BuildingsPickScreen.OnOfferGoodClicked))]
    [HarmonyPrefix]
    private static bool OfferGood() => EmbarkMirror.LetGuestPick(Bonuses);

    [HarmonyPatch(typeof(BuildingsPickScreen), nameof(BuildingsPickScreen.OnPickedRewardClicked))]
    [HarmonyPrefix]
    private static bool PickedReward() => EmbarkMirror.LetGuestPick(Bonuses);

    [HarmonyPatch(typeof(BuildingsPickScreen), nameof(BuildingsPickScreen.OnPickedGoodClicked))]
    [HarmonyPrefix]
    private static bool PickedGood() => EmbarkMirror.LetGuestPick(Bonuses);

    [HarmonyPatch(typeof(CaravanPickSlot), nameof(CaravanPickSlot.OnClick))]
    [HarmonyPrefix]
    private static bool Caravan() => EmbarkMirror.LetGuestPick("choose the caravan");

    /// <summary>The embark screen's difficulty dropdown (the daily and training expeditions' own are left alone: their start is refused).</summary>
    [HarmonyPatch(typeof(DifficultyPicker), nameof(DifficultyPicker.DifficultyChanged), typeof(int))]
    [HarmonyPrefix]
    private static bool Difficulty(DifficultyPicker __instance)
    {
        if (__instance is not EmbarkDifficultyPicker || EmbarkMirror.LetGuestPick("choose the difficulty"))
        {
            return true;
        }

        __instance.dropdown.SetValueWithoutNotify(__instance.GetDifficulties().IndexOf(__instance.GetPickedDifficulty()));
        return false;
    }

    [HarmonyPatch(typeof(TownNamePanel), nameof(TownNamePanel.Randomize))]
    [HarmonyPrefix]
    private static bool TownName() => s_Showing || EmbarkMirror.LetGuestPick("name the town");

    [HarmonyPatch(typeof(TownNamePanel), nameof(TownNamePanel.OnValueSubmited))]
    [HarmonyPrefix]
    private static bool TownNameTyped(TownNamePanel __instance)
    {
        if (EmbarkMirror.LetGuestPick("name the town"))
        {
            return true;
        }

        __instance.SetUpValue();
        return false;
    }
}
