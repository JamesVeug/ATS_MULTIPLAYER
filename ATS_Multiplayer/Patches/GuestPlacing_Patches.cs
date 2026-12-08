using Eremite.Buildings;
using Eremite.Services;
using HarmonyLib;

namespace ATS_Multiplayer.Patches;

/// <summary>
/// C-03: a move on a guest ends with the mover's copy kept as the ghost where the player put it (<see cref="GuestGhosts"/>):
/// the mover's clean-up, which removes its copy, leaves a ghost to the ghosts. A no-op for any other mover.
/// </summary>
[HarmonyPatch]
internal static class GuestPlacing_Patches
{
    [HarmonyPatch(typeof(BuildingMover), nameof(BuildingMover.Dispose))]
    [HarmonyPrefix]
    private static void MoverDispose(BuildingMover __instance)
    {
        if (__instance.copy != null && GuestGhosts.IsGhost(__instance.copy))
        {
            __instance.copy = null;
        }
    }

    /// <summary>B-02: a plan on a guest cannot go over a ghost, nor in the frame a placing was asked (<see cref="GuestGhosts.Blocks"/>).</summary>
    [HarmonyPatch(typeof(ConstructionService), nameof(ConstructionService.CanPlaceOnGrid), typeof(Building))]
    [HarmonyPostfix]
    private static void CanPlaceOnGrid(Building mapObject, ref bool __result)
    {
        if (__result && GuestGhosts.Blocks(mapObject))
        {
            __result = false;
        }
    }
}
