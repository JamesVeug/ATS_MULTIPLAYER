using Cysharp.Threading.Tasks;
using Eremite.Controller;
using Eremite.Model;
using Eremite.Services.World;
using Eremite.View.HUD;
using Eremite.WorldMap.UI;
using Eremite.WorldMap.UI.CustomGames;
using Eremite.WorldMap.UI.Goals;
using Eremite.WorldMap.UI.WorldEvents;
using HarmonyLib;

namespace ATS_Multiplayer.Patches;

/// <summary>
/// W-03: what only the host does on the world map, refused on a guest where it is pressed, before it changes anything (a
/// guest's game shows the host's world on the session profile: <see cref="SessionProfile"/>). Already refused elsewhere:
/// the embark (<see cref="SessionProfile_Patches"/>), the cycle's end, any settlement load. The world map's own popups that
/// would hand the host's rewards out on a guest (modifier rewards, world events' rewards) do not open there by themselves.
/// </summary>
[HarmonyPatch]
internal static class WorldGuest_Patches
{
    private static bool Guest => SessionProfile.Active;

    private static int s_Refused;

    public static int Refused => s_Refused;

    /// <summary>Refused on a guest with a line saying why: false skips the game's method.</summary>
    private static bool Let(string words)
    {
        if (!Guest)
        {
            return true;
        }

        s_Refused++;
        GameState.Main?.SoundsManager?.PlayFailedSound();
        Plugin.Log.LogInfo($"[WorldGuest] Refused on a guest: {words}.");
        Session.Tell($"Only the host can {words}.");
        return false;
    }

    /// <summary>W-02: the host did it: its world is sent to the guests once quiet (these change it in memory, unsaved).</summary>
    private static void HostDid(string what, float settleSeconds = 0f)
    {
        if (Session.Instance != null && Session.Instance.IsHost)
        {
            Session.Instance.World.HostChanged(what, settleSeconds);
        }
    }

    // ---- the Smoldering City ----

    [HarmonyPatch(typeof(CapitalUpgradePopup), nameof(CapitalUpgradePopup.BuyUpgrade))]
    [HarmonyPrefix]
    private static bool BuyUpgrade() => Let("buy an upgrade in the Smoldering City");

    [HarmonyPatch(typeof(CapitalUpgradePopup), nameof(CapitalUpgradePopup.BuyUpgrade))]
    [HarmonyPostfix]
    private static void BoughtUpgrade() => HostDid("an upgrade bought");

    [HarmonyPatch(typeof(IronmanUpgradePopup), nameof(IronmanUpgradePopup.BuyUpgrade))]
    [HarmonyPrefix]
    private static bool BuyIronmanUpgrade() => Let("buy an upgrade in the Smoldering City");

    [HarmonyPatch(typeof(IronmanUpgradePopup), nameof(IronmanUpgradePopup.BuyUpgrade))]
    [HarmonyPostfix]
    private static void BoughtIronmanUpgrade() => HostDid("an upgrade bought");

    // ---- the cycle's end ----

    /// <summary>
    /// The host's cycle ended: its new world map is built in memory and nothing is saved until later, so the guests were
    /// left on the old map until the host's next save (found 2026-12-01). Raised by the game once the new map's fields are
    /// built (<c>WorldMap.RegenerateMapAsync</c>); sent once quiet, after the animation's last second. A guest's own cycle
    /// end is refused where its calendar's button is pressed (<see cref="SessionProfile_Patches"/>).
    /// </summary>
    [HarmonyPatch(typeof(Eremite.WorldMap.WorldMap), nameof(Eremite.WorldMap.WorldMap.CallCycleEndEvent))]
    [HarmonyPostfix]
    private static void CycleEnded() => HostDid("the cycle ended", 2f);

    // ---- modifier rewards ----

    /// <summary>Opened by itself as the map loads when rewards wait: the host's to pick, not shown on a guest.</summary>
    [HarmonyPatch(typeof(ModifiersRewardsPopup), nameof(ModifiersRewardsPopup.SetUp))]
    [HarmonyPrefix]
    private static bool ModifierRewardsAtLoad() => !Guest;

    /// <summary>The HUD's button (and the embark screen's reminder) asks for the popup.</summary>
    [HarmonyPatch(typeof(ModifiersRewardsPopup), nameof(ModifiersRewardsPopup.ModifiersRewardsPopupRequested))]
    [HarmonyPrefix]
    private static bool ModifierRewards() => Let("pick the modifier rewards");

    [HarmonyPatch(typeof(ModifiersRewardsPopup), nameof(ModifiersRewardsPopup.OnEffectPicked))]
    [HarmonyPrefix]
    private static bool ModifierRewardPicked() => Let("pick the modifier rewards");

    [HarmonyPatch(typeof(ModifiersRewardsPopup), nameof(ModifiersRewardsPopup.OnEffectPicked))]
    [HarmonyPostfix]
    private static void PickedModifierReward() => HostDid("a modifier reward picked");

    // ---- expeditions and tutorials ----

    [HarmonyPatch(typeof(DailyChallengePopup), nameof(DailyChallengePopup.Confirm))]
    [HarmonyPrefix]
    private static bool DailyExpedition() => Let("start the daily expedition");

    [HarmonyPatch(typeof(CustomGamePopup), nameof(CustomGamePopup.Confirm))]
    [HarmonyPrefix]
    private static bool TrainingExpedition() => Let("start a training expedition");

    [HarmonyPatch(typeof(WorldTutorialService), nameof(WorldTutorialService.StartTutorial))]
    [HarmonyPrefix]
    private static bool Tutorial() => Let("start a tutorial");

    /// <summary>The tutorial's intro, as a tutorial starts (any other start is refused before it).</summary>
    [HarmonyPatch(typeof(MainController), nameof(MainController.LoadIntro))]
    [HarmonyPrefix]
    private static bool Intro(ref UniTask __result)
    {
        if (!Guest)
        {
            return true;
        }

        __result = UniTask.CompletedTask;
        return Let("start a tutorial");
    }

    // ---- world events and their rewards ----

    [HarmonyPatch(typeof(WorldEventPopup), nameof(WorldEventPopup.OnButtonClicked))]
    [HarmonyPrefix]
    private static bool WorldEventDecision() => Let("decide a world event");

    /// <summary>A decision runs on (an effect applied, a pick, the embark screen): sent once it has settled.</summary>
    [HarmonyPatch(typeof(WorldEventPopup), nameof(WorldEventPopup.OnButtonClicked))]
    [HarmonyPostfix]
    private static void DecidedWorldEvent() => HostDid("a world event decided", 3f);

    [HarmonyPatch(typeof(WorldEventRewardsPopup), nameof(WorldEventRewardsPopup.Hide))]
    [HarmonyPostfix]
    private static void TookWorldEventRewards() => HostDid("a world event's rewards taken");

    /// <summary>A world event's rewards, shown by themselves as the map loads and handed out as they close: the host's.</summary>
    [HarmonyPatch(typeof(WorldEventRewardsPopup), nameof(WorldEventRewardsPopup.CheckForEventsToReward))]
    [HarmonyPrefix]
    private static bool WorldEventRewardsAtLoad() => !Guest;

    // ---- deeds and seals ----

    [HarmonyPatch(typeof(GoalSlot), nameof(GoalSlot.Complete))]
    [HarmonyPrefix]
    private static bool CompleteDeed() => Let("claim a deed's reward");

    [HarmonyPatch(typeof(GoalSlot), nameof(GoalSlot.Complete))]
    [HarmonyPostfix]
    private static void CompletedDeed() => HostDid("a deed's reward claimed");

    /// <summary>A deed tracked or not: the toggle is put back. The slot's own set-up (the same value) goes ahead.</summary>
    [HarmonyPatch(typeof(GoalSlot), nameof(GoalSlot.SwitchTracking))]
    [HarmonyPrefix]
    private static bool TrackDeed(GoalSlot __instance, bool isOn)
    {
        if (!Guest || __instance.state == null || __instance.state.tracked == isOn)
        {
            if (__instance.state != null && __instance.state.tracked != isOn)
            {
                HostDid("a deed tracked");
            }

            return true;
        }

        __instance.trackToggle.SetIsOnWithoutNotify(__instance.state.tracked);
        return Let("track a deed");
    }

    [HarmonyPatch(typeof(SealContractSlot), nameof(SealContractSlot.OnToggleClicked))]
    [HarmonyPrefix]
    private static bool SealContract(SealContractSlot __instance)
    {
        if (!Guest)
        {
            HostDid("the seals contracted");
            return true;
        }

        // The toggle has already switched on screen: shown again as the state has it
        __instance.SetUpPicked();
        __instance.SetUpToggle();
        return Let("choose the seals to contract");
    }

    // ---- leaving ----

    /// <summary>A guest's Quit to the main menu leaves the session: its game saves nothing here, and goes home by the menu.</summary>
    [HarmonyPatch(typeof(QuitWorldButton), nameof(QuitWorldButton.LoadMenu))]
    [HarmonyPrefix]
    private static bool QuitToMenu()
    {
        if (!Guest || Session.Instance == null || !Session.Instance.IsGuest)
        {
            return true;
        }

        Plugin.Log.LogInfo("[WorldGuest] The guest's Quit from the world map: leaving the session.");
        Session.Instance.Leave().Forget();
        return false;
    }
}
