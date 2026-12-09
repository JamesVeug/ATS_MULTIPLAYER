using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ATS_Multiplayer.Services;
using Eremite.Buildings;
using Eremite.Buildings.UI;
using Eremite.Buildings.UI.Altars;
using Eremite.Buildings.UI.BlackMarkets;
using Eremite.Buildings.UI.PerkCrafters;
using Eremite.Buildings.UI.Seals;
using Eremite.Buildings.UI.Trade;
using Eremite.Controller;
using Eremite.Model;
using Eremite.Model.State;
using Eremite.Model.Trade;
using Eremite.Services;
using Eremite.View.Popups;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// C-05: a guest's open panel shows what the host did for it (since 2026-12-08 every game's: the host's and the other guests' too). Most panels read their building's state only as they are
/// shown (a recipe's priority, limit and ingredients, a storage's toggles), and a guest's click changes nothing until
/// the host's state comes back. So after the host has done a guest's request, the panel open on the guest is shown
/// again for the same building or map object, as the game shows it when its object is clicked again: twice (the state
/// comes within a second), without its sounds or its slide (<see cref="Patches.GuestPanels_Patches"/>). A building the
/// guest's screen has made again since (R-06) is shown as the new object.
/// </summary>
internal static class GuestPanels
{
    private static readonly List<float> s_RedrawAt = new();
    private static int s_Redrawn;
    private static string s_Last = "";

    /// <summary>A redraw in progress: the panel's show sound and slide are left out.</summary>
    public static bool Redrawing { get; private set; }

    static GuestPanels()
    {
        ActionSyncService.Answered += OnAnswered;
    }

    private static void OnAnswered(int request, bool done, string reason)
    {
        if (done)
        {
            RedrawSoon();
        }
    }

    /// <summary>
    /// The open panel shown again: on the next frame (the host sends what an action changed ahead of its answer:
    /// <see cref="Services.StateSyncService.HostFlushNow"/>), and again twice for what the game finishes a moment later.
    /// On every game in a session's settlement: the asker's, the other guests' and the host's (the user, 2026-12-08: a
    /// guest's fuel switched off on the hearth did not show on the host's open panel).
    /// </summary>
    public static void RedrawSoon()
    {
        float now = Time.unscaledTime;
        s_RedrawAt.Add(now);
        s_RedrawAt.Add(now + 0.6f);
        s_RedrawAt.Add(now + 1.6f);
    }

    /// <summary>Every frame (<see cref="ActionSyncService"/>).</summary>
    public static void Update()
    {
        FollowTrader();
        if (s_RedrawAt.Count == 0)
        {
            return;
        }

        float now = Time.unscaledTime;
        if (s_RedrawAt.RemoveAll(t => t <= now) > 0 && GameState.Current == GameState.Phase.Game && Session.Instance != null && Session.Instance.InRoom)
        {
            Redraw();
        }
    }

    /// <summary>
    /// C-13: the special buildings' popups, which are no preview panels: each redrawn by its own set-up methods when it is
    /// shown (the altar's hides itself when no pick is left, as after its own pick).
    /// </summary>
    private static readonly (Func<Popup> instance, string[] methods)[] Popups =
    {
        (() => AltarPanel.Instance, new[] { "CheckForNextPick" }),
        (() => SealPanel.Instance, new[] { "SetUpSlots", "SetUpGuardianPanel" }),
        (() => BlackMarketPopup.Instance, new[] { "Rebuild" }),
        (() => PerkCrafterPopup.Instance, new[] { "Rebuild" }),
    };

    private static void RedrawPopups()
    {
        foreach ((Func<Popup> instance, string[] methods) in Popups)
        {
            Popup popup = instance();
            if (popup == null || !popup.IsShown())
            {
                continue;
            }

            Redrawing = true;
            try
            {
                foreach (string name in methods)
                {
                    popup.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null)?.Invoke(popup, null);
                }

                s_Redrawn++;
                s_Last = popup.GetType().Name;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not show {popup.GetType().Name} again: {(e is TargetInvocationException { InnerException: { } inner } ? inner : e)}");
            }
            finally
            {
                Redrawing = false;
            }
        }
    }

    /// <summary>The panel open on this game shown again for its object.</summary>
    public static void Redraw()
    {
        RedrawPopups();
        PreviewPanel panel = PreviewPanel.currentPreview;
        if (panel == null || !panel.IsActive())
        {
            return;
        }

        object target = panel is BuildingPanel ? Current(BuildingPanel.currentBuilding) : panel.GetType().GetField("current", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(panel);
        if (target == null || target is UnityEngine.Object { } dead && dead == null)
        {
            return;
        }

        MethodInfo show = panel.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .FirstOrDefault(m => m.Name == "Show" && m.GetParameters().Length >= 1 && m.GetParameters()[0].ParameterType.IsInstanceOfType(target) && m.GetParameters().Skip(1).All(p => p.IsOptional));
        if (show == null)
        {
            return;
        }

        object[] arguments = show.GetParameters().Select((p, i) => i == 0 ? target : p.DefaultValue).ToArray();
        Redrawing = true;
        try
        {
            show.Invoke(panel, arguments);
            s_Redrawn++;
            s_Last = $"{panel.GetType().Name} for {target}";
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"Could not show {panel.GetType().Name} again for {target}: {(e is TargetInvocationException { InnerException: { } inner } ? inner : e)}");
        }
        finally
        {
            Redrawing = false;
        }
    }

    private static float s_NextTraderLook;
    private static string s_TraderShown;

    /// <summary>
    /// B-03: the trader's panel (a popup, not a building's panel) reads the village's and the trader's goods only as it is
    /// set up and after its own trade, which on a guest is asked of the host: a guest's own trade showed the old goods
    /// until the panel was opened again, and another player's trade never showed. In a session's settlement, while it is
    /// open, both sides' goods (and the trader's perks) are looked at four times a second and, when they change, the panel
    /// is set up again as after its own trade, the goods its player has put on the table kept as far as they still can be.
    /// </summary>
    private static void FollowTrader()
    {
        if (GameState.Current != GameState.Phase.Game || Session.Instance == null || !Session.Instance.InRoom)
        {
            s_TraderShown = null;
            return;
        }

        float now = Time.unscaledTime;
        if (now < s_NextTraderLook)
        {
            return;
        }

        s_NextTraderLook = now + 0.25f;
        TraderPanel panel = ShownTraderPanel();
        if (panel == null)
        {
            s_TraderShown = null;
            return;
        }

        try
        {
            ITradeService trade = GameController.Instance.GameServices.TradeService;
            TraderVisitState visit = VisitNow(trade, panel.visit);
            // The trader's arrival too: a guest's panel opened as the trader came (its state a moment behind) said it was on its way
            bool here = visit != null && (visit.isExtra || trade.IsMainTraderInTheVillage());
            string key = visit == null ? "none" : $"{here}|{visit.GetHashCode()}|{Goods(visit.goods)}|{Goods(trade.GetVillageOffer(visit))}|{string.Join(",", visit.offeredEffects?.Select(e => e.sold ? 1 : 0) ?? Enumerable.Empty<int>())}";
            if (s_TraderShown == null || key == s_TraderShown)
            {
                s_TraderShown = key; // opened since the last look: it shows the goods as they are now
                return;
            }

            s_TraderShown = key;
            RedrawTrader(panel, visit);
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"Could not follow the trader's panel: {e}");
            s_NextTraderLook = now + 5f;
        }
    }

    private static TraderPanel[] s_TraderPanels = Array.Empty<TraderPanel>();

    /// <summary>
    /// The trader's panel on screen. Not the game's <c>TraderPanel.Instance</c>: on a guest it was not the panel shown
    /// (seen 2026-12-09), so the scene's trader panels are found once (again after a scene change) and the shown one taken.
    /// </summary>
    private static TraderPanel ShownTraderPanel()
    {
        if (s_TraderPanels.Length == 0 || s_TraderPanels.Any(p => p == null))
        {
            s_TraderPanels = UnityEngine.Object.FindObjectsOfType<TraderPanel>(true);
        }

        return s_TraderPanels.FirstOrDefault(p => p != null && p.IsShown());
    }

    /// <summary>The visit the panel shows, as the state holds it now (a part sent whole makes new objects).</summary>
    private static TraderVisitState VisitNow(ITradeService trade, TraderVisitState shown) =>
        shown == null ? null : shown.isExtra ? trade.FindVisitBySource(shown.sourceId) ?? shown : trade.GetCurrentMainVisit() ?? shown;

    private static string Goods(IEnumerable<Good> goods) => goods == null ? "" : string.Join(",", goods.Select(g => $"{g.name}:{g.amount}"));

    private static void RedrawTrader(TraderPanel panel, TraderVisitState visit)
    {
        Dictionary<string, int> village = Offered(panel.villagePanel?.Offer);
        Dictionary<string, int> trader = Offered(panel.traderPanel?.Offer);
        Redrawing = true;
        try
        {
            panel.visit = visit;
            panel.SetUpContent();
            if (panel.HasActiveTrader())
            {
                Reoffer(panel.villagePanel, village);
                Reoffer(panel.traderPanel, trader);
                panel.UpdateOffer();
            }

            s_Redrawn++;
            s_TraderRedrawn++;
            s_Last = "TraderPanel";
        }
        finally
        {
            Redrawing = false;
        }
    }

    private static int s_TraderRedrawn;

    private static Dictionary<string, int> Offered(TradingOffer offer) =>
        offer?.goods == null ? new Dictionary<string, int>() : offer.goods.Values.Where(g => g.offeredAmount > 0).ToDictionary(g => g.goodName, g => g.offeredAmount);

    /// <summary>The goods its player had put on the table, put back as far as the side still has them.</summary>
    private static void Reoffer(TradingGoodsPanel side, Dictionary<string, int> offered)
    {
        if (side?.Offer?.goods == null || offered.Count == 0)
        {
            return;
        }

        foreach (TradingGood good in side.Offer.goods.Values)
        {
            if (offered.TryGetValue(good.goodName, out int amount))
            {
                int sum = good.Sum;
                good.offeredAmount = Math.Min(amount, sum);
                good.storageAmount = sum - good.offeredAmount;
            }
        }

        side.Refresh();
    }

    /// <summary>The building on screen now under the panel's building's id (R-06 may have made it again).</summary>
    private static Building Current(Building shown)
    {
        if ((object)shown == null || GameController.Instance?.GameServices?.BuildingsService == null)
        {
            return null;
        }

        return GameController.Instance.GameServices.BuildingsService.Buildings.TryGetValue(shown.BuildingState.id, out Building now) ? now : null;
    }

    public static Dictionary<string, object> Report() => new() { ["redrawn"] = s_Redrawn, ["last"] = s_Last, ["traderRedrawn"] = s_TraderRedrawn, ["traderShown"] = s_TraderShown, ["traderPanels"] = s_TraderPanels.Count(p => p != null) };
}
