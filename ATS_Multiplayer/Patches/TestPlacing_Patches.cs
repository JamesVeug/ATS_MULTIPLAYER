using Eremite.Buildings;
using Eremite.Services;
using HarmonyLib;
using UnityEngine;

namespace ATS_Multiplayer.Patches;

/// <summary>
/// TEST AID (B-02): a plan held at a field instead of the mouse's, and the world counted as clicked for one frame, so the
/// build menu's own placing (its click, its repeat of a repeatable building) runs on an unfocused copy the harness moves no
/// mouse on (<c>test_activity {at, click}</c>). Nothing changes while neither is set.
/// </summary>
[HarmonyPatch]
internal static class TestPlacing_Patches
{
    /// <summary>Plans held at this field (their lowest corner) instead of following the mouse.</summary>
    public static Vector2Int? At;

    /// <summary>The world counts as clicked in this frame.</summary>
    public static int ClickFrame = -1;

    [HarmonyPatch(typeof(Building), nameof(Building.SetPointerPosition))]
    [HarmonyPrefix]
    private static bool Hold(Building __instance)
    {
        if (At is not { } field)
        {
            return true;
        }

        __instance.SetPosition(new Vector3(field.x, 0f, field.y));
        __instance.BuildingView.ShowAsPlan(__instance.CanBePlaced(), __instance.ShouldShowEntrance);
        return false;
    }

    [HarmonyPatch(typeof(InputService), nameof(InputService.IsWorldClicked), new System.Type[0])]
    [HarmonyPostfix]
    private static void Click(ref bool __result)
    {
        if (Time.frameCount == ClickFrame)
        {
            __result = true;
        }
    }
}
