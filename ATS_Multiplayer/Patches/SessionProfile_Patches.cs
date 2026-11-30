using Cysharp.Threading.Tasks;
using Eremite.Controller;
using Eremite.Services;
using Eremite.WorldMap.UI;
using HarmonyLib;

namespace ATS_Multiplayer.Patches;

/// <summary>
/// What keeps a guest's game from writing or counting anything while it shows the host's world (<see cref="SessionProfile"/>):
/// the session profile's folder, no saves, no achievements, and no settlement or cycle end started from a guest's game.
/// </summary>
[HarmonyPatch]
internal static class SessionProfile_Patches
{
    [HarmonyPatch(typeof(ProfilesService), nameof(ProfilesService.GetProfileFolderPath), typeof(ProfileData))]
    [HarmonyPrefix]
    private static bool ProfileFolder(ProfileData profile, ref string __result)
    {
        if (profile != SessionProfile.Profile)
        {
            return true;
        }

        __result = SessionProfile.Folder;
        return false;
    }

    [HarmonyPatch(typeof(ProfilesService), nameof(ProfilesService.BackupGetProfileFolderPath), typeof(ProfileData))]
    [HarmonyPrefix]
    private static bool BackupFolder(ProfileData profile, ref string __result)
    {
        if (profile != SessionProfile.Profile)
        {
            return true;
        }

        __result = SessionProfile.BackupFolder;
        return false;
    }

    /// <summary>
    /// Only the host writes saves. A guest's copy of the host's files stays as it was received, so reading it again
    /// (a resync) undoes whatever the guest's game changed in memory.
    /// </summary>
    [HarmonyPatch(typeof(SavesIOService), nameof(SavesIOService.SaveToFile))]
    [HarmonyPrefix]
    private static bool NoSavesOnTheSessionProfile(string fileName, SaveLocation location)
    {
        if (location != SaveLocation.Profile || !SessionProfile.Active)
        {
            return true;
        }

        Session.Trace($"Not saving {fileName}: this game shows the host's world, and only the host saves.");
        return false;
    }

    /// <summary>The host's game wrote its progress or its world: the guests get it again.</summary>
    [HarmonyPatch(typeof(SavesIOService), nameof(SavesIOService.SaveToFile))]
    [HarmonyPostfix]
    private static void HostSaved(string fileName, SaveLocation location)
    {
        if (location == SaveLocation.Profile && Session.Instance != null && Session.Instance.IsHost)
        {
            Session.Instance.World.HostSaved(fileName);
        }
    }

    /// <summary>
    /// The game unlocks an achievement for every completed goal of the profile it loads. The host's goals are not this
    /// player's: nothing is unlocked on a guest's account from the host's progress.
    /// </summary>
    [HarmonyPatch(typeof(AchivsService), nameof(AchivsService.Unlock))]
    [HarmonyPrefix]
    private static bool NoAchievementsFromTheHostsProgress(string achivId)
    {
        if (!SessionProfile.Active)
        {
            return true;
        }

        Session.Trace($"Not unlocking achievement {achivId}: it is the host's progress.");
        return false;
    }

    /// <summary>The embark screen's Embark button, before it changes anything: the world map is the host's to control.</summary>
    [HarmonyPatch(typeof(EmbarkScreen), nameof(EmbarkScreen.Embark))]
    [HarmonyPrefix]
    private static bool NoEmbarkFromAGuest()
    {
        if (!SessionProfile.Active)
        {
            return true;
        }

        Session.Tell("Only the host can embark.");
        return false;
    }

    /// <summary>
    /// Every other way into a settlement (daily challenge, custom game, a tutorial): refused, and since those have changed
    /// the profile's state by now, the host's world is read again.
    /// </summary>
    [HarmonyPatch(typeof(MainController), nameof(MainController.LoadGame))]
    [HarmonyPrefix]
    private static bool NoSettlementFromAGuest(ref UniTask __result)
    {
        // L-01: this mod loading the host's settlement
        if (!SessionProfile.Active || ATS_Multiplayer.Services.WorldSyncService.LoadingHostSettlement)
        {
            return true;
        }

        __result = UniTask.CompletedTask;
        Session.GuestTriedHostAction("Only the host can start a settlement.");
        return false;
    }

    /// <summary>The calendar's button: a guest does not end the cycle.</summary>
    [HarmonyPatch(typeof(WorldCalendarDisplay), nameof(WorldCalendarDisplay.OnButtonClicked))]
    [HarmonyPrefix]
    private static bool NoCycleEndFromAGuest()
    {
        if (!SessionProfile.Active)
        {
            return true;
        }

        Session.Tell("Only the host can end the cycle.");
        return false;
    }
}
