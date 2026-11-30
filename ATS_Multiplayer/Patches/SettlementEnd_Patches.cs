using Cysharp.Threading.Tasks;
using Eremite.Controller;
using Eremite.Services;
using Eremite.View.HUD.Result;
using Eremite.View.Popups;
using HarmonyLib;

namespace ATS_Multiplayer.Patches;

/// <summary>
/// E-01 to E-03: the end of the host's settlement on every game, and a guest leaving it by the game's own menu
/// (<see cref="SettlementEnd"/>).
/// </summary>
[HarmonyPatch]
internal static class SettlementEnd_Patches
{
    private static bool Hosting => Session.Instance != null && Session.Instance.IsHost;

    /// <summary>E-01: the result screen shown on a guest: its buttons wait for the host.</summary>
    [HarmonyPatch(typeof(GameResultPopup), nameof(GameResultPopup.Show), typeof(bool))]
    [HarmonyPostfix]
    private static void Shown(GameResultPopup __instance) => SettlementEnd.Shown(__instance);

    /// <summary>E-02: the host goes back to the world map from its result screen: the guests are told before its save and load.</summary>
    [HarmonyPatch(typeof(GameResultPopup), nameof(GameResultPopup.BackToWorldMap))]
    [HarmonyPrefix]
    private static void BackToWorldMap()
    {
        if (Hosting)
        {
            SettlementEnd.HostAnswered(SettlementEnd.Choice.WorldMap);
        }
    }

    /// <summary>
    /// E-01: the host keeps playing a won settlement: the game's Continue hides the screen once its question is answered
    /// and the settlement marked finished (GameResultPopup.ContinueGame; nothing else hides it).
    /// </summary>
    [HarmonyPatch(typeof(Popup), nameof(Popup.Hide))]
    [HarmonyPrefix]
    private static void Hidden(Popup __instance)
    {
        if (Hosting && __instance is GameResultPopup { isShown: true } && GameController.IsGameActive &&
            GameController.Instance.GameServices.StateService.GameObjectives.finished)
        {
            SettlementEnd.HostAnswered(SettlementEnd.Choice.KeepPlaying);
        }
    }

    /// <summary>
    /// E-01: a guest's game never wins or loses by itself: its simulation is the host's (R-02), so the two ways left (its
    /// last villager removed as the host's leave or die, and the game's console) would end only the guest's copy.
    /// </summary>
    [HarmonyPatch(typeof(ReputationService), nameof(ReputationService.GameWon))]
    [HarmonyPrefix]
    private static bool GameWon() => Let("won");

    [HarmonyPatch(typeof(ReputationService), nameof(ReputationService.GameLost))]
    [HarmonyPrefix]
    private static bool GameLost() => Let("lost");

    private static bool Let(string what)
    {
        if (!GuestSimulation.Off)
        {
            return true;
        }

        Plugin.Log.LogInfo($"[SettlementEnd] This guest's game would have {what} the host's settlement by itself: left to the host.");
        return false;
    }

    /// <summary>
    /// E-03: a guest's Save &amp; Quit in the host's settlement leaves the session: its game saves nothing there (the session
    /// profile), and Session takes it to the main menu and back to its own profile.
    /// </summary>
    [HarmonyPatch(typeof(QuitGameButton), nameof(QuitGameButton.LoadMenu))]
    [HarmonyPrefix]
    private static bool QuitToMenu(ref UniTaskVoid __result)
    {
        if (Session.Instance == null || !Session.Instance.IsGuest || !SessionProfile.Active)
        {
            return true;
        }

        __result = default;
        Plugin.Log.LogInfo("[SettlementEnd] The guest's Save & Quit: leaving the session (nothing to save here: the host saves).");
        Session.Instance.Leave().Forget();
        return false;
    }
}
