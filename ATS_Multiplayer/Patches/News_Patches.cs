using ATS_Multiplayer.Services;
using Eremite;
using Eremite.Services;
using Eremite.Services.Monitors;
using HarmonyLib;
using UnityEngine;

namespace ATS_Multiplayer.Patches;

/// <summary>
/// R-12: the host's news go to its guests; a guest's own news in the host's settlement are dropped (its simulation, which
/// posts them, no longer runs: the host's come instead). The shorter overload calls this one.
/// </summary>
[HarmonyPatch(typeof(NewsService), nameof(NewsService.PublishNews), typeof(string), typeof(string), typeof(AlertSeverity), typeof(Sprite), typeof(IBroadcaster))]
internal static class News_Patches
{
    private static bool Prefix() => NewsSyncService.BeforePublish();

    private static void Postfix(string content, string description, AlertSeverity severity, Sprite icon, IBroadcaster broadcaster) =>
        NewsSyncService.AfterPublish(content, description, severity, icon, broadcaster);
}
