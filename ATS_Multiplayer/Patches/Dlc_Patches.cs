using Eremite.Model;
using Eremite.Services;
using HarmonyLib;

namespace ATS_Multiplayer.Patches;

/// <summary>W-06: a guest's game answers the game's one DLC check with the host's DLCs (<see cref="DlcCover"/>).</summary>
[HarmonyPatch]
internal static class Dlc_Patches
{
    [HarmonyPatch(typeof(DLCsService), nameof(DLCsService.HasDLC))]
    [HarmonyPrefix]
    private static bool HostsDLCs(DLCType dlc, ref bool __result)
    {
        if (!DlcCover.Covering)
        {
            return true;
        }

        __result = dlc == DLCType.None || (DlcCover.Host.Value & dlc) == dlc;
        return false;
    }
}
