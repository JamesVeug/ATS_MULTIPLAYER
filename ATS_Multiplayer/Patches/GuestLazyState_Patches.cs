using System.Collections.Generic;
using Eremite;
using Eremite.Services;
using HarmonyLib;

namespace ATS_Multiplayer.Patches;

/// <summary>
/// C-01: getters that fill the state the first time a view asks them (a cache kept in the state). On a guest in the host's
/// settlement they answer without writing: the state is the host's, and its own copy comes when the host fills it.
/// </summary>
internal static class GuestLazyState_Patches
{
    /// <summary>
    /// A building's recipes, added to the state on first asking (the blueprints' popup asks for the buildings it offers):
    /// on a guest the same list, from the game's data, not stored.
    /// </summary>
    [HarmonyPatch(typeof(RecipesService), nameof(RecipesService.GetRecipesFor))]
    private static class GetRecipesFor
    {
        private static bool Prefix(RecipesService __instance, string building, ref List<string> __result)
        {
            if (!GuestSimulation.Off || __instance.Recipes.ContainsKey(building))
            {
                return true;
            }

            __result = __instance.GetInitialRecipes(GameMB.Settings.GetBuilding(building));
            return false;
        }
    }
}
