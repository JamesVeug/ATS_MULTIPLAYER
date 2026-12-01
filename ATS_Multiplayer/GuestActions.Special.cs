using System;
using System.Collections.Generic;
using System.Linq;
using ATS_Multiplayer.Services;
using Eremite;
using Eremite.Buildings;
using Eremite.Buildings.UI.Ports;
using Eremite.Buildings.UI.Seals;
using Eremite.Model;
using Eremite.Model.Effects;
using Eremite.Model.Orders;
using Eremite.Services;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// C-13: the special buildings' actions, which C-12 refused on a guest, asked of the host: a building's upgrade (the goods
/// picked for each of its requirements), a port's expedition (its level, goods, blueprint category, start, cancel and
/// rewards), the altar's pick and offerings, a seal's part completed or tracked, the black market's deals and reroll, a
/// shrine's effect, the perk crafter's choices, name, icon and craft, and the poro's goods, feeding and products. Each is
/// done on the host with the building's own method, checked as its panel checks it; a building by its id, its parts by
/// their places in its state, models by name.
/// </summary>
internal static partial class GuestActions
{
    private static IEnumerable<Action> SpecialActions() => new[]
    {
        A(typeof(UpgradableBuilding), nameof(UpgradableBuilding.Upgrade), "upgrade a building", null, request: UpgradeAsk),

        A(typeof(Port), nameof(Port.LockDecision), "send an expedition", null, request: (p, _) => ("port", new JObject { ["id"] = IdOf(p), ["do"] = "start" })),
        A(typeof(Port), nameof(Port.CancelDecision), "cancel an expedition", null, request: (p, _) => ("port", new JObject { ["id"] = IdOf(p), ["do"] = "cancel" })),
        A(typeof(Port), nameof(Port.AcceptRewards), "take an expedition's rewards", null, request: (p, _) => ("port", new JObject { ["id"] = IdOf(p), ["do"] = "rewards" })),
        A(typeof(Port), nameof(Port.ChangeLevel), "change an expedition", null, request: (p, a) => ("port", new JObject { ["id"] = IdOf(p), ["do"] = "level", ["level"] = (int)a[0] })),
        A(typeof(PortRewardsPickPanel), "OnCategoryChanged", "change an expedition", null,
            request: (p, a) => ("portCategory", new JObject { ["id"] = ((PortRewardsPickPanel)p).port.Id, ["category"] = ((BuildingCategoryModel)a[0]).Name })),
        A(typeof(PortBaseGoodsPanel), "OnGoodChanged", "change an expedition's goods", null,
            request: (p, a) => ("portGood", new JObject { ["id"] = ((PortBaseGoodsPanel)p).port.Id, ["crew"] = p is CrewGoodsPanel, ["set"] = (int)a[0], ["good"] = (int)a[1] })),

        A(typeof(AltarService), nameof(AltarService.Pick), "take an altar's effect", null, request: (_, a) => ("altarPick", new JObject { ["effect"] = ((AltarEffectModel)a[0])?.Name })),
        A(typeof(AltarService), nameof(AltarService.Switch), "change the altar's offerings", null, request: AltarSwitchAsk),
        A(typeof(AltarService), nameof(AltarService.SwitchVillagersAllowed), "change the altar's offerings", null,
            request: (_, _) => ("altarSwitch", new JObject { ["villagers"] = !Services.StateService.Altar.villagersAllowed })),

        A(typeof(GameSealService), nameof(GameSealService.CompletePart), "complete a seal's part", null, request: (_, a) => SealAsk("sealPart", (SealKitState)a[0], (int)a[2], new JObject())),
        A(typeof(PartSlot), "OnTrackToggleClicked", "track a seal's part", null, request: (s, a) => SealOrderAsk(((PartSlot)s).order, (bool)a[0])),

        A(typeof(BlackMarket), nameof(BlackMarket.Buy), "buy at the black market", null, request: (b, a) => OfferAsk((BlackMarket)b, (BlackMarketOfferState)a[0], false)),
        A(typeof(BlackMarket), nameof(BlackMarket.BuyOnCredit), "buy at the black market", null, request: (b, a) => OfferAsk((BlackMarket)b, (BlackMarketOfferState)a[0], true)),
        A(typeof(BlackMarket), nameof(BlackMarket.Reroll), "reroll the black market", null, request: (b, _) => ("blackMarketReroll", new JObject { ["id"] = IdOf(b) })),

        A(typeof(Shrine), nameof(Shrine.UseEffect), "use a shrine", null,
            request: (s, a) => ("shrine", new JObject { ["id"] = IdOf(s), ["effects"] = Array.IndexOf(((Shrine)s).state.effects, (ShrineEffectsState)a[0]), ["effect"] = (int)a[2] })),

        A(typeof(PerkCrafter), nameof(PerkCrafter.ChangeHook), "change a crafted perk", null, request: (c, a) => CraftAsk((PerkCrafter)c, "hook", (TierState)a[0])),
        A(typeof(PerkCrafter), nameof(PerkCrafter.ChangePositive), "change a crafted perk", null, request: (c, a) => CraftAsk((PerkCrafter)c, "positive", (TierState)a[0])),
        A(typeof(PerkCrafter), nameof(PerkCrafter.ChangeNegative), "change a crafted perk", null, request: (c, a) => CraftAsk((PerkCrafter)c, "negative", (TierState)a[0])),
        A(typeof(PerkCrafter), nameof(PerkCrafter.CreateCurrentPerk), "craft a perk", null, request: (c, _) => ("perkCraft", new JObject { ["id"] = IdOf(c), ["do"] = "craft" })),
        A(typeof(PerkCrafter), nameof(PerkCrafter.ChangeName), "name a crafted perk", null,
            request: (c, a) => ("perkCraft", new JObject { ["id"] = IdOf(c), ["do"] = "name", ["name"] = (string)a[0], ["localized"] = (bool)a[1] })),
        A(typeof(PerkCrafter), nameof(PerkCrafter.IconChanged), "change a crafted perk", null,
            request: (c, a) => ("perkCraft", new JObject { ["id"] = IdOf(c), ["do"] = "icon", ["icon"] = Array.IndexOf(((PerkCrafter)c).model.effectsElements.icons, (Sprite)a[0]) })),

        A(typeof(Poro), nameof(Poro.Fulfill), "feed the poro", null, request: (p, a) => ("poro", new JObject { ["id"] = IdOf(p), ["do"] = "feed", ["need"] = Array.IndexOf(((Poro)p).state.needs, (PoroNeedState)a[0]) })),
        A(typeof(Poro), nameof(Poro.GoodChanged), "change the poro's goods", null,
            request: (p, a) => ("poro", new JObject { ["id"] = IdOf(p), ["do"] = "good", ["need"] = Array.IndexOf(((Poro)p).state.needs, (PoroNeedState)a[0]), ["good"] = (int)a[1] })),
        A(typeof(Poro), nameof(Poro.GatherProducts), "gather from the poro", null, request: (p, _) => ("poro", new JObject { ["id"] = IdOf(p), ["do"] = "gather" })),
    };

    /// <summary>An upgrade: the level, the option and the good picked for each of the level's requirements (the panel's picker).</summary>
    private static (string, JObject) UpgradeAsk(object building, object[] a)
    {
        int level = (int)a[0];
        Func<int, Good> picker = (Func<int, Good>)a[2];
        int sets = ((Building)building).UpgradableModel.levels[level].requiredGoods.Length;
        return ("upgrade", new JObject
        {
            ["id"] = IdOf(building), ["level"] = level, ["option"] = (int)a[1],
            ["goods"] = new JArray(Enumerable.Range(0, sets).Select(i => picker(i).name)),
        });
    }

    private static (string, JObject) AltarSwitchAsk(object _, object[] a) => a[0] switch
    {
        RaceModel race => ("altarSwitch", new JObject { ["race"] = race.Name, ["allowed"] = !Services.AltarService.IsAllowed(race) }),
        MetaCurrencyModel currency => ("altarSwitch", new JObject { ["currency"] = currency.Name, ["allowed"] = !Services.AltarService.IsAllowed(currency) }),
        _ => (null, null),
    };

    private static Seal TheSeal => Services.BuildingsService.Seals.Values.FirstOrDefault();

    private static (string, JObject) SealAsk(string kind, SealKitState kit, int part, JObject args)
    {
        int index = TheSeal == null ? -1 : Array.IndexOf(TheSeal.state.kits, kit);
        if (index < 0)
        {
            return (null, null);
        }

        args["kit"] = index;
        args["part"] = part;
        return (kind, args);
    }

    private static (string, JObject) SealOrderAsk(OrderState order, bool tracked)
    {
        SealKitState[] kits = TheSeal?.state.kits ?? Array.Empty<SealKitState>();
        foreach (SealKitState kit in kits)
        {
            int part = Array.IndexOf(kit.orders, order);
            if (part >= 0)
            {
                return SealAsk("sealTrack", kit, part, new JObject { ["tracked"] = tracked });
            }
        }

        return (null, null);
    }

    private static (string, JObject) OfferAsk(BlackMarket market, BlackMarketOfferState offer, bool credit) =>
        ("blackMarket", new JObject { ["id"] = market.Id, ["offer"] = market.state.offers.IndexOf(offer), ["credit"] = credit });

    private static (string, JObject) CraftAsk(PerkCrafter crafter, string which, TierState option)
    {
        PerkCraftingState crafting = crafter.state.crafting;
        TierState[] options = which == "hook" ? crafting.hooks : which == "positive" ? crafting.positiveEffects : crafting.negativeEffects;
        return ("perkCraft", new JObject { ["id"] = crafter.Id, ["do"] = which, ["option"] = option == null ? -1 : Array.IndexOf(options, option) });
    }

    private static T Special<T>(JObject args, string what, out string problem) where T : Building
    {
        Building building = BuildingOf(args, out problem);
        if (problem == null && building is not T)
        {
            problem = $"that building is not {what}";
        }

        return problem == null ? (T)building : null;
    }

    private static void RegisterSpecialHandlers()
    {
        ActionSyncService.Handle("upgrade", args =>
        {
            Building building = BuildingOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            if (building is not UpgradableBuilding upgradable || !upgradable.HasUpgrades)
            {
                return "that building has no upgrades";
            }

            int level = args.Value<int>("level");
            int option = args.Value<int>("option");
            if (level < 0 || level >= upgradable.UpgradableModel.levels.Length || option < 0 || option >= upgradable.UpgradableModel.levels[level].options.Length)
            {
                return "no such upgrade";
            }

            // The panel's picker: each requirement's good by name among that requirement's choices
            GoodsSet[] sets = upgradable.UpgradableModel.levels[level].requiredGoods;
            List<string> picked = args["goods"]?.ToObject<List<string>>() ?? new List<string>();
            Good[] goods = new Good[sets.Length];
            for (int i = 0; i < sets.Length; i++)
            {
                GoodRef choice = i < picked.Count ? sets[i].goods.FirstOrDefault(g => g.Name == picked[i]) : null;
                if (choice == null)
                {
                    return "those goods are not what that upgrade asks for";
                }

                goods[i] = choice.ToGood();
            }

            Func<int, Good> picker = i => goods[i];
            if (!upgradable.CanUpgrade(level, option, picker))
            {
                return upgradable.GetCurrentLevel() != level - 1 || upgradable.IsUpgraded(level, option) ? "that upgrade is done or not next" : "the host's storage lacks the goods for that upgrade";
            }

            upgradable.Upgrade(level, option, picker);
            return null;
        });

        ActionSyncService.Handle("port", args =>
        {
            Port port = Special<Port>(args, "a port", out string problem);
            if (problem != null)
            {
                return problem;
            }

            switch (args.Value<string>("do"))
            {
                case "start":
                    if (port.WasDecisionMade() || port.AreRewardsWaiting() || port.AreAllExpeditionsCompleted())
                    {
                        return "that expedition cannot be sent now";
                    }

                    if (port.IsBlockedByUnpickedCategory())
                    {
                        return "pick the blueprints' category first";
                    }

                    port.LockDecision();
                    return null;
                case "cancel":
                    if (!port.WasDecisionMade() || port.WasExpeditionStarted())
                    {
                        return "that expedition cannot be cancelled now";
                    }

                    port.CancelDecision();
                    return null;
                case "rewards":
                    if (!port.AreRewardsWaiting())
                    {
                        return "no rewards are waiting at that port";
                    }

                    port.AcceptRewards();
                    return null;
                case "level":
                    int level = args.Value<int>("level");
                    if (port.WasDecisionMade() || level < 1)
                    {
                        return "that expedition cannot be changed now";
                    }

                    port.ChangeLevel(level);
                    return null;
                default:
                    return "no such port action";
            }
        });

        ActionSyncService.Handle("portCategory", args =>
        {
            Port port = Special<Port>(args, "a port", out string problem);
            if (problem != null)
            {
                return problem;
            }

            BuildingCategoryModel category = MB.Settings.GetBuildingCategory(args.Value<string>("category"));
            if (category == null || port.WasDecisionMade())
            {
                return "that expedition cannot be changed now";
            }

            // As the rewards panel's category button: the port's state
            port.state.pickedCategory = category.Name;
            return null;
        });

        ActionSyncService.Handle("portGood", args =>
        {
            Port port = Special<Port>(args, "a port", out string problem);
            if (problem != null)
            {
                return problem;
            }

            if (port.WasDecisionMade())
            {
                return "that expedition cannot be changed now";
            }

            bool crew = args.Value<bool>("crew");
            List<int> picked = crew ? port.state.crewPickedGoods : port.state.striderPickedGoods;
            GoodsSet[] sets = crew ? port.GetCurrentExpedition().crewGoods : port.GetCurrentExpedition().striderGoods;
            int set = args.Value<int>("set");
            int good = args.Value<int>("good");
            if (set < 0 || set >= picked.Count || set >= sets.Length || good < 0 || good >= sets[set].goods.Length)
            {
                return "no such good for that expedition";
            }

            // As the goods panel's slot: the picked good's place in its set
            picked[set] = good;
            return null;
        });

        ActionSyncService.Handle("altarPick", args =>
        {
            AltarService altar = (AltarService)Services.AltarService;
            if (!altar.HasActivePick())
            {
                return "the altar has nothing to pick now";
            }

            string name = args.Value<string>("effect");
            AltarEffectModel effect = name == null ? null : MB.Settings.GetAltarEffect(name);
            if (name != null && (effect == null || !altar.State.currentPick.Contains(name)))
            {
                return "that effect is not on the altar";
            }

            if (effect != null && !altar.CanBuy(effect))
            {
                return "the host cannot pay the altar for that effect";
            }

            altar.Pick(effect);
            return null;
        });

        ActionSyncService.Handle("altarSwitch", args =>
        {
            IAltarService altar = Services.AltarService;
            bool allowed = args.Value<bool?>("allowed") ?? true;
            if (args.Value<string>("race") is { } raceName)
            {
                RaceModel race = MB.Settings.GetRace(raceName);
                if (race == null)
                {
                    return "no such species";
                }

                if (altar.IsAllowed(race) != allowed)
                {
                    altar.Switch(race);
                }

                return null;
            }

            if (args.Value<string>("currency") is { } currencyName)
            {
                MetaCurrencyModel currency = MB.Settings.GetMetaCurrency(currencyName);
                if (currency == null)
                {
                    return "no such currency";
                }

                if (altar.IsAllowed(currency) != allowed)
                {
                    altar.Switch(currency);
                }

                return null;
            }

            if (args.Value<bool?>("villagers") is { } villagers && altar.AreVillagersAllowed() != villagers)
            {
                altar.SwitchVillagersAllowed();
            }

            return null;
        });

        ActionSyncService.Handle("sealPart", args =>
        {
            Seal seal = TheSeal;
            int kitIndex = args.Value<int>("kit");
            int part = args.Value<int>("part");
            SealKitState kit = seal?.GetFirstUncompletedKit();
            if (seal == null || kit == null || Array.IndexOf(seal.state.kits, kit) != kitIndex)
            {
                return "that part of the seal is not the one to complete now";
            }

            SealKitModel model = seal.GetModelFor(kit);
            if (part < 0 || part >= kit.orders.Length || kit.completedIndex >= 0)
            {
                return "that part of the seal is done or not there";
            }

            OrderState order = kit.orders[part];
            if (!Services.OrdersService.CanComplete(order, MB.Settings.GetOrder(order.model)))
            {
                return "that part's tasks are not done on the host's game";
            }

            Services.GameSealService.CompletePart(kit, model, part);
            return null;
        });

        ActionSyncService.Handle("sealTrack", args =>
        {
            Seal seal = TheSeal;
            int kitIndex = args.Value<int>("kit");
            int part = args.Value<int>("part");
            if (seal == null || kitIndex < 0 || kitIndex >= seal.state.kits.Length || part < 0 || part >= seal.state.kits[kitIndex].orders.Length)
            {
                return "that part of the seal is not there";
            }

            // As the part's track toggle: the order's state and the event its tracker listens for
            OrderState order = seal.state.kits[kitIndex].orders[part];
            order.tracked = args.Value<bool>("tracked");
            GameMB.GameBlackboardService.OnExternalOrderTrackingChanged.OnNext(order);
            return null;
        });

        ActionSyncService.Handle("blackMarket", args =>
        {
            BlackMarket market = Special<BlackMarket>(args, "a black market", out string problem);
            if (problem != null)
            {
                return problem;
            }

            int index = args.Value<int>("offer");
            BlackMarketOfferState offer = index >= 0 && index < market.state.offers.Count ? market.state.offers[index] : null;
            if (offer == null || offer.bought || Services.GameTimeService.Time >= offer.endTime)
            {
                return "that offer is sold or gone";
            }

            if (args.Value<bool>("credit"))
            {
                market.BuyOnCredit(offer);
                return null;
            }

            if (!Services.StorageService.Main.IsAvailable(offer.buyPrice))
            {
                return "the host's storage cannot pay for that offer";
            }

            market.Buy(offer);
            return null;
        });

        ActionSyncService.Handle("blackMarketReroll", args =>
        {
            BlackMarket market = Special<BlackMarket>(args, "a black market", out string problem);
            if (problem != null)
            {
                return problem;
            }

            if (market.IsRerollOnCooldown() || !Services.StorageService.Main.IsAvailable(market.model.rerollPrice.ToGood()))
            {
                return "the black market cannot be rerolled now";
            }

            market.Reroll();
            return null;
        });

        ActionSyncService.Handle("shrine", args =>
        {
            Shrine shrine = Special<Shrine>(args, "a shrine", out string problem);
            if (problem != null)
            {
                return problem;
            }

            int set = args.Value<int>("effects");
            int effect = args.Value<int>("effect");
            if (set < 0 || set >= shrine.state.effects.Length || set >= shrine.model.effects.Length || effect < 0 || effect >= shrine.model.effects[set].effects.Length)
            {
                return "no such effect at that shrine";
            }

            ShrineEffectsModel model = shrine.model.effects[set];
            ShrineEffectsState state = shrine.state.effects[set];
            // As the shrine's panel: a set with charges takes an effect only while one is left
            if (model.charges > 0 && state.chargesLeft <= 0)
            {
                return "that shrine has no charges left";
            }

            shrine.UseEffect(state, model, effect);
            return null;
        });

        ActionSyncService.Handle("perkCraft", args =>
        {
            PerkCrafter crafter = Special<PerkCrafter>(args, "a perk crafter", out string problem);
            if (problem != null)
            {
                return problem;
            }

            PerkCraftingState crafting = crafter.state.crafting;
            if (crafter.HasUsedAllCharges() || crafting == null)
            {
                return "that perk crafter has no charges left";
            }

            string what = args.Value<string>("do");
            switch (what)
            {
                case "hook":
                case "positive":
                case "negative":
                    TierState[] options = what == "hook" ? crafting.hooks : what == "positive" ? crafting.positiveEffects : crafting.negativeEffects;
                    int index = args.Value<int>("option");
                    if (index < -1 || index >= options.Length || index == -1 && what != "negative")
                    {
                        return "no such choice at that perk crafter";
                    }

                    TierState option = index < 0 ? null : options[index];
                    if (what == "hook")
                    {
                        crafter.ChangeHook(option);
                    }
                    else if (what == "positive")
                    {
                        crafter.ChangePositive(option);
                    }
                    else
                    {
                        crafter.ChangeNegative(option);
                    }

                    return null;
                case "craft":
                    if (!Services.StorageService.Main.IsAvailable(crafter.model.price.ToGood()))
                    {
                        return "the host's storage cannot pay for that perk";
                    }

                    crafter.CreateCurrentPerk();
                    return null;
                case "name":
                    crafter.ChangeName(args.Value<string>("name") ?? "", args.Value<bool>("localized"));
                    return null;
                case "icon":
                    Sprite[] icons = crafter.model.effectsElements.icons;
                    int icon = args.Value<int>("icon");
                    if (icon < 0 || icon >= icons.Length)
                    {
                        return "no such icon";
                    }

                    crafter.IconChanged(icons[icon]);
                    return null;
                default:
                    return "no such perk crafter action";
            }
        });

        ActionSyncService.Handle("poro", args =>
        {
            Poro poro = Special<Poro>(args, "a poro", out string problem);
            if (problem != null)
            {
                return problem;
            }

            string what = args.Value<string>("do");
            if (what == "gather")
            {
                if (!poro.CanGatherProducts())
                {
                    return "the poro has nothing to gather";
                }

                poro.GatherProducts();
                return null;
            }

            int need = args.Value<int>("need");
            if (need < 0 || need >= poro.state.needs.Length || need >= poro.model.needs.Length)
            {
                return "the poro has no such need";
            }

            PoroNeedState state = poro.state.needs[need];
            PoroNeedModel model = poro.model.needs[need];
            if (what == "good")
            {
                int good = args.Value<int>("good");
                if (good < 0 || good >= poro.GetSetFor(model).goods.Length)
                {
                    return "no such good for the poro";
                }

                poro.GoodChanged(state, good);
                return null;
            }

            if (what != "feed")
            {
                return "no such poro action";
            }

            if (!poro.CanFulfill(state, model))
            {
                return "the poro cannot be fed that now";
            }

            poro.Fulfill(state, model);
            return null;
        });
    }
}
