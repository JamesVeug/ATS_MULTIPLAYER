using Eremite.Buildings;
using HarmonyLib;

namespace ATS_Multiplayer.Patches;

/// <summary>P-03: the copy the game's building mover makes of a building being moved, which follows the pointer (<see cref="ActivityState"/>).</summary>
[HarmonyPatch]
internal static class Activity_Patches
{
    [HarmonyPostfix]
    [HarmonyPatch(typeof(BuildingMover), nameof(BuildingMover.PrepareCopy))]
    private static void MovingCopyMade(BuildingMover __instance)
    {
        ActivityState.MovingCopy = __instance.copy;
    }
}
