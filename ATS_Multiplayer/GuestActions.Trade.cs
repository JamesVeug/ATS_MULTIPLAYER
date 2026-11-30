using System;
using System.Collections.Generic;
using System.Linq;
using ATS_Multiplayer.Services;
using Eremite;
using Eremite.Buildings.UI.Trade;
using Eremite.Model;
using Eremite.Model.State;
using Eremite.Model.Trade;
using Eremite.Services;
using Eremite.View.HUD.TradeRoutes;
using Newtonsoft.Json.Linq;

namespace ATS_Multiplayer;

/// <summary>
/// C-10: trade on a guest. A deal (the goods offered on each side), a trader's perk bought, the trader called early, the
/// assault, and the trade routes (an offer accepted or its amount changed, a town's offers extended, a route collected,
/// the routes' options). Not voted (the user's decision): the first request the host receives stands. A visit is the main
/// one (-1) or an extra one by its place; a town and its offers by their places.
/// </summary>
internal static partial class GuestActions
{
    private static IEnumerable<Action> TradeActions() => new[]
    {
        A(typeof(TradeService), nameof(TradeService.CompleteTrade), "trade with the trader", null, request: TradeAsk),
        A(typeof(TradeService), nameof(TradeService.ForceArrival), "call the trader", null, request: (_, _) => ("traderCall", new JObject())),
        A(typeof(TraderPanel), "Assault", "assault the trader", null, request: (p, _) => ("traderAssault", new JObject { ["visit"] = VisitIndex(((TraderPanel)p).visit) })),

        A(typeof(TradeRoutesService), nameof(TradeRoutesService.AcceptOffer), "start a trade route", null, request: (_, a) => OfferAsk("routeAccept", (TownOfferState)a[0], new JObject())),
        A(typeof(TownOfferSlot), "MoreClicked", "change a trade route", null, request: (s, _) => OfferAsk("routeAmount", ((TownOfferSlot)s).state, new JObject { ["step"] = 1 })),
        A(typeof(TownOfferSlot), "LessClicked", "change a trade route", null, request: (s, _) => OfferAsk("routeAmount", ((TownOfferSlot)s).state, new JObject { ["step"] = -1 })),
        A(typeof(TradeRoutesService), nameof(TradeRoutesService.ExtendOffer), "extend a town's offers", null,
            request: (_, a) => ("routeExtend", new JObject { ["town"] = Services.StateService.Trade.tradeTowns.IndexOf((TradeTownState)a[0]) })),
        A(typeof(TradeRoutesService), nameof(TradeRoutesService.Collect), "collect a trade route", null,
            request: (_, a) => ("routeCollect", new JObject { ["route"] = Services.StateService.Trade.routes.IndexOf((RouteState)a[0]) })),
        A(typeof(TradeRoutesPopup), "OnAutoCollectClicked", "change the trade routes' collecting", null, request: (_, a) => ("routePrefs", new JObject { ["autoCollect"] = (bool)a[0] })),
        A(typeof(TradeRoutesPopup), "OnOnlyAvailableClicked", "change the trade routes' list", null, request: (_, a) => ("routePrefs", new JObject { ["onlyAvailable"] = (bool)a[0] })),
    };

    private static int VisitIndex(TraderVisitState visit)
    {
        TradeState trade = Services.StateService.Trade;
        return ReferenceEquals(visit, trade.visit) ? -1 : trade.extraVisits.IndexOf(visit) is var i and >= 0 ? i : -2;
    }

    private static TraderVisitState VisitOf(JObject args, out string problem)
    {
        TradeState trade = Services.StateService.Trade;
        int index = args.Value<int>("visit");
        TraderVisitState visit = index == -1 ? trade.visit : index >= 0 && index < trade.extraVisits.Count ? trade.extraVisits[index] : null;
        problem = visit == null || !Services.TradeService.IsMainTraderInTheVillage() && index == -1 ? "that trader is no longer here" : null;
        return problem == null ? visit : null;
    }

    /// <summary>A deal (the offers' goods with their amounts) or a perk (its place among the visit's perks).</summary>
    private static (string, JObject) TradeAsk(object _, object[] a)
    {
        TraderVisitState visit = (TraderVisitState)a[0];
        if (a.Length == 2)
        {
            return ("traderPerk", new JObject { ["visit"] = VisitIndex(visit), ["perk"] = visit.offeredEffects.IndexOf((TraderEffectState)a[1]) });
        }

        JObject Offered(TradingOffer offer) => new(offer.goods.Values.Where(g => g.offeredAmount > 0).Select(g => new JProperty(g.goodName, g.offeredAmount)));
        return ("trade", new JObject { ["visit"] = VisitIndex(visit), ["village"] = Offered((TradingOffer)a[1]), ["trader"] = Offered((TradingOffer)a[2]) });
    }

    private static (string, JObject) OfferAsk(string kind, TownOfferState offer, JObject args)
    {
        List<TradeTownState> towns = Services.StateService.Trade.tradeTowns;
        for (int town = 0; town < towns.Count; town++)
        {
            int index = towns[town].offers.IndexOf(offer);
            if (index >= 0)
            {
                args["town"] = town;
                args["offer"] = index;
                return (kind, args);
            }
        }

        return (null, null);
    }

    private static TownOfferState OfferOf(JObject args, out string problem)
    {
        List<TradeTownState> towns = Services.StateService.Trade.tradeTowns;
        int town = args.Value<int>("town");
        int index = args.Value<int>("offer");
        TownOfferState offer = town >= 0 && town < towns.Count && index >= 0 && index < towns[town].offers.Count ? towns[town].offers[index] : null;
        problem = offer == null ? "that town's offer is no longer there" : null;
        return offer;
    }

    private static void RegisterTradeHandlers()
    {
        ActionSyncService.Handle("trade", args =>
        {
            TraderVisitState visit = VisitOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            // The two offers as the trader panel's sides hold them: every good the side can give, with what is offered of it
            TradingOffer village = Offer(args["village"] as JObject, good => Services.StorageService.Main.GetAmount(good), out problem);
            if (problem != null)
            {
                return problem;
            }

            TradingOffer trader = Offer(args["trader"] as JObject, good => visit.goods.Where(g => g.name == good).Sum(g => g.amount), out problem);
            if (problem != null)
            {
                return problem;
            }

            if (!((TradeService)Services.TradeService).CanCompleteTrade(village, trader))
            {
                return "the trader does not take that deal on the host's game";
            }

            Services.TradeService.CompleteTrade(visit, village, trader);
            return null;
        });

        ActionSyncService.Handle("traderPerk", args =>
        {
            TraderVisitState visit = VisitOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            int index = args.Value<int>("perk");
            TraderEffectState perk = index >= 0 && index < visit.offeredEffects.Count ? visit.offeredEffects[index] : null;
            if (perk == null || perk.sold)
            {
                return "that perk is sold or gone";
            }

            TradeService trade = (TradeService)Services.TradeService;
            if (!Services.StorageService.Main.IsAvailable(trade.PriceToCurrency(trade.GetValueInCurrency(perk))))
            {
                return "the host's storage cannot pay for that perk";
            }

            Services.TradeService.CompleteTrade(visit, perk);
            return null;
        });

        ActionSyncService.Handle("traderCall", _ =>
        {
            if (!Services.TradeService.CanForceArrival())
            {
                return "the trader cannot be called now";
            }

            Services.TradeService.ForceArrival();
            return null;
        });

        ActionSyncService.Handle("traderAssault", args =>
        {
            TraderVisitState visit = VisitOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            if (!Services.EffectsService.CanAttackTrader(Services.TradeService.GetTrader(visit)))
            {
                return "that trader cannot be assaulted";
            }

            // As the trader panel's assault, the result told on the host's game
            GameMB.GameBlackboardService.TraderAssaultResultPopupRequested.OnNext(Services.TradeService.AssaultTrader(visit));
            return null;
        });

        ActionSyncService.Handle("routeAccept", args =>
        {
            TownOfferState offer = OfferOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            if (!Services.TradeRoutesService.CanAccept(offer))
            {
                return "that route cannot be started on the host's game";
            }

            Services.TradeRoutesService.AcceptOffer(offer);
            return null;
        });

        ActionSyncService.Handle("routeAmount", args =>
        {
            TownOfferState offer = OfferOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            if (offer.accpeted)
            {
                return "that route has started already";
            }

            // As the offer's arrows: between 1 and the routes' most
            offer.amount = Math.Max(1, Math.Min(MB.Settings.tradeRoutesConfig.maxOfferAmount, offer.amount + args.Value<int>("step")));
            return null;
        });

        ActionSyncService.Handle("routeExtend", args =>
        {
            List<TradeTownState> towns = Services.StateService.Trade.tradeTowns;
            int index = args.Value<int>("town");
            if (index < 0 || index >= towns.Count)
            {
                return "that town is no longer there";
            }

            if (!Services.TradeRoutesService.CanExtendOffer(towns[index]))
            {
                return "that town's offers cannot be extended now";
            }

            Services.TradeRoutesService.ExtendOffer(towns[index]);
            return null;
        });

        ActionSyncService.Handle("routeCollect", args =>
        {
            List<RouteState> routes = Services.StateService.Trade.routes;
            int index = args.Value<int>("route");
            if (index < 0 || index >= routes.Count || !Services.TradeRoutesService.CanCollect(routes[index]))
            {
                return "that route is not ready to collect";
            }

            Services.TradeRoutesService.Collect(routes[index]);
            return null;
        });

        ActionSyncService.Handle("routePrefs", args =>
        {
            // As the trade routes popup's toggles: the settlement's prefs
            if (args.Value<bool?>("autoCollect") is { } auto)
            {
                Services.StateService.Prefs.autoCollectTradeRoutes = auto;
            }

            if (args.Value<bool?>("onlyAvailable") is { } only)
            {
                Services.StateService.Prefs.onlyAvailableTradeRoutes = only;
            }

            return null;
        });
    }

    /// <summary>One side of a deal: each good offered, refused when the side has less of it than offered.</summary>
    private static TradingOffer Offer(JObject offered, Func<string, int> held, out string problem)
    {
        problem = null;
        List<Good> goods = new();
        foreach (JProperty good in offered?.Properties() ?? Enumerable.Empty<JProperty>())
        {
            int amount = (int)good.Value;
            int has = held(good.Name);
            if (amount <= 0 || amount > has)
            {
                problem = $"not enough {good.Name} for that deal on the host's game";
                return null;
            }

            goods.Add(new Good(good.Name, has - amount));
        }

        TradingOffer offer = new TradingOffer(goods.ToArray());
        foreach (JProperty good in offered?.Properties() ?? Enumerable.Empty<JProperty>())
        {
            offer.goods[good.Name].offeredAmount = (int)good.Value;
        }

        return offer;
    }
}
