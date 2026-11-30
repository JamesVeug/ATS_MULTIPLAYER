using System;
using System.Collections.Generic;
using System.Linq;
using ATS_Multiplayer.Services;
using Eremite.Buildings;
using Eremite.Buildings.UI;
using Eremite.Buildings.UI.Relics;
using Eremite.Model;
using Newtonsoft.Json.Linq;

namespace ATS_Multiplayer;

/// <summary>
/// C-08: glade events on a guest. The decision picked, the goods picked for it, the order of its rewards and of the goods
/// it holds (the panels write the event's state themselves), its start and its cancel: each asked of the host by the
/// event's building id. Not voted (the user's decision): the first request the host receives stands, a later one is
/// refused with why (already started, already decided).
/// </summary>
internal static partial class GuestActions
{
    private static IEnumerable<Action> GladeActions() => new[]
    {
        A(typeof(RelicPanel), "OnDecisionChanged", "choose a glade event's decision", null,
            request: (p, a) => RelicAsk(((RelicPanel)p).current, "relicDecision", new JObject { ["decision"] = (int)a[0] })),
        A(typeof(RelicDecisionSlot), "OnGoodChanged", "change a glade event's goods", null,
            request: (s, a) => RelicAsk(((RelicDecisionSlot)s).relic, "relicGood", new JObject { ["decision"] = ((RelicDecisionSlot)s).decisionIndex, ["set"] = (int)a[0], ["good"] = (int)a[1] })),
        A(typeof(RelicProgressPanel), "OnGoodChanged", "change a glade event's goods", null,
            request: (p, a) => RelicAsk(((RelicProgressPanel)p).relic, "relicGood", new JObject { ["decision"] = 0, ["set"] = (int)a[0], ["good"] = (int)a[1] })),
        A(typeof(RelicRewardsPanel), "OnEfffectPrioChanged", "order a glade event's rewards", null,
            request: (p, a) => RelicAsk(((RelicRewardsPanel)p).relic, "relicRewardOrder", new JObject { ["effect"] = ((EffectModel)a[0]).Name, ["up"] = (int)a[1] > 0, ["decision"] = -1 })),
        A(typeof(RelicRewardsSetSlot), "OnEfffectPrioChanged", "order a glade event's rewards", null,
            request: (s, a) => RelicAsk(((RelicRewardsSetSlot)s).relic, "relicRewardOrder", new JObject { ["effect"] = ((EffectModel)a[0]).Name, ["up"] = (int)a[1] > 0, ["decision"] = ((RelicRewardsSetSlot)s).decisionIndex })),
        A(typeof(RelicStoragePanel), "OnGoodPrioChanged", "order a glade event's goods", null,
            request: (p, a) => RelicAsk(RelicHolding(((RelicStoragePanel)p).collection), "relicStorageOrder", new JObject { ["good"] = ((Good)a[0]).name, ["up"] = (int)a[1] > 0 })),
        A(typeof(Relic), nameof(Eremite.Buildings.Relic.StartInvestigation), "start a glade event", null, request: (r, _) => RelicAsk((Relic)r, "relicStart", new JObject())),
        A(typeof(Relic), nameof(Eremite.Buildings.Relic.Cancel), "cancel a glade event", null, request: (r, _) => RelicAsk((Relic)r, "relicCancel", new JObject())),
    };

    private static (string, JObject) RelicAsk(Relic relic, string kind, JObject args)
    {
        if (relic == null)
        {
            return (null, null);
        }

        args["id"] = relic.Id;
        return (kind, args);
    }

    /// <summary>The glade event whose goods a storage panel shows (the panel knows the collection only).</summary>
    private static Relic RelicHolding(object collection) => Services.BuildingsService.Relics.Values.FirstOrDefault(r => ReferenceEquals(r.state.rewards, collection));

    private static Relic RelicOf(JObject args, out string problem)
    {
        Relic relic = BuildingOf(args, out problem) as Relic;
        problem ??= relic == null ? "that is not a glade event" : null;
        return relic;
    }

    private static void RegisterGladeHandlers()
    {
        ActionSyncService.Handle("relicDecision", args =>
        {
            Relic relic = RelicOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            int decision = args.Value<int>("decision");
            if (relic.state.investigationStarted)
            {
                return "that glade event has started already";
            }

            if (decision < 0 || decision >= relic.state.pickedGoods.Length)
            {
                return "that glade event has no such decision";
            }

            // As the panel's pick: the event's decision, written by the panel itself
            relic.state.decisionIndex = decision;
            return null;
        });

        ActionSyncService.Handle("relicGood", args =>
        {
            Relic relic = RelicOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            int decision = args.Value<int>("decision");
            int set = args.Value<int>("set");
            if (relic.state.investigationStarted)
            {
                return "that glade event has started already";
            }

            if (decision < 0 || decision >= relic.state.pickedGoods.Length || set < 0 || set >= relic.state.pickedGoods[decision].Length)
            {
                return "that glade event has no such goods to pick";
            }

            relic.state.pickedGoods[decision][set] = Math.Max(0, args.Value<int>("good"));
            return null;
        });

        ActionSyncService.Handle("relicRewardOrder", args =>
        {
            Relic relic = RelicOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            int decision = args.Value<int>("decision");
            List<string> rewards = decision >= 0
                ? decision < relic.state.rewardsSets.Length ? relic.state.rewardsSets[decision] : null
                : !relic.IsInvestigationFinished() ? relic.state.rewardsTiers.Last() : relic.state.currentDynamicReward >= 0 ? relic.state.rewardsTiers[relic.state.currentDynamicReward] : null;
            string effect = args.Value<string>("effect");
            if (rewards == null || !rewards.Contains(effect))
            {
                return "that glade event has no such reward";
            }

            // As the rewards panel's arrows: the reward a place up or down
            rewards.ShiftElement(effect, args.Value<bool>("up"));
            return null;
        });

        ActionSyncService.Handle("relicStorageOrder", args =>
        {
            Relic relic = RelicOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            string good = args.Value<string>("good");
            if (relic.state.rewards?.goods == null || !relic.state.rewards.goods.ContainsKey(good))
            {
                return "that glade event holds none of that good";
            }

            relic.state.rewards.goods.ShiftElement(good, args.Value<bool>("up"));
            return null;
        });

        ActionSyncService.Handle("relicStart", args =>
        {
            Relic relic = RelicOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            if (relic.state.investigationStarted)
            {
                return "that glade event has started already";
            }

            // The panel's own check (goods, workers, a reward picked, an order), asked of the host's panel for this event
            RelicPanel panel = RelicPanel.Instance;
            if (panel != null)
            {
                Relic shown = panel.current;
                panel.current = relic;
                try
                {
                    if (!panel.CanStartInvestigation())
                    {
                        return "it cannot start yet on the host's game (goods, workers or a reward missing)";
                    }
                }
                finally
                {
                    panel.current = shown;
                }
            }

            relic.StartInvestigation();
            return null;
        });

        ActionSyncService.Handle("relicCancel", args =>
        {
            Relic relic = RelicOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            if (!relic.CanCancel())
            {
                return "that glade event cannot be cancelled now";
            }

            relic.Cancel();
            return null;
        });
    }
}
