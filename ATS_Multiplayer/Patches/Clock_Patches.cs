using System.Collections.Generic;
using ATS_Multiplayer.Services;
using Eremite.Buildings.UI.Trade;
using Eremite.Controller;
using Eremite.Services;
using Eremite.View.Popups;
using HarmonyLib;

namespace ATS_Multiplayer.Patches;

/// <summary>
/// R-03: who pauses in a session (the user's decisions of 2026-11-30, BACKLOG). The host's autopause options still pause,
/// for everyone (its clock is everyone's, <see cref="ClockSyncService"/>). The host's game menu, the trader's panel, the
/// feedback screen, a popup that pauses and losing focus no longer pause its game while it hosts. On a guest showing the
/// host's settlement no change of its own goes ahead (<see cref="ClockSyncService.AllowChange"/>) and its autopause does
/// nothing (the host's has paused or will).
/// </summary>
[HarmonyPatch]
internal static class Clock_Patches
{
    /// <summary>Pauses left out, by what would have paused: for the status.</summary>
    public static readonly Dictionary<string, int> Skipped = new();

    private static bool Hosting => Session.Instance != null && Session.Instance.IsHost;

    private static void Count(string what) => Skipped[what] = Skipped.TryGetValue(what, out int count) ? count + 1 : 1;

    [HarmonyPatch(typeof(TimeScaleService), nameof(TimeScaleService.Change))]
    [HarmonyPrefix]
    private static bool Change(float scale, bool userBased) => ClockSyncService.AllowChange(scale, userBased);

    /// <summary>The host's menus and the trader's panel lock the clock (and so pause) only outside a session.</summary>
    [HarmonyPatch(typeof(TimeScaleService), nameof(TimeScaleService.Lock))]
    [HarmonyPrefix]
    private static bool Lock(object owner)
    {
        if (!Hosting || owner is not (GameMenuPopup or TraderPanel or ReportController))
        {
            return true;
        }

        Count(owner.GetType().Name);
        return false;
    }

    /// <summary>A popup that pauses the game as it opens (its <c>autoPause</c>) does not while hosting.</summary>
    [HarmonyPatch(typeof(Popup), nameof(Popup.TryToPause))]
    [HarmonyPrefix]
    private static bool PopupPause(Popup __instance)
    {
        if (!Hosting || !__instance.autoPause)
        {
            return true;
        }

        Count("Popup " + __instance.GetType().Name);
        return false;
    }

    /// <summary>The host's game going to the background does not pause it while hosting.</summary>
    [HarmonyPatch(typeof(AutopauseController), nameof(AutopauseController.OnApplicationFocusChanged))]
    [HarmonyPrefix]
    private static bool FocusPause(bool hasFocus)
    {
        if (!Hosting)
        {
            return true;
        }

        if (!hasFocus)
        {
            Count("focus lost");
        }

        return false;
    }

    /// <summary>A guest's autopause neither pauses nor publishes its news: the host's game pauses everyone.</summary>
    [HarmonyPatch(typeof(AutopauseController), nameof(AutopauseController.Pause))]
    [HarmonyPrefix]
    private static bool GuestAutopause() => !GuestSimulation.Off;
}
