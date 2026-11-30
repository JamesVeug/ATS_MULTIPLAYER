using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ATS_Multiplayer.Services;
using Eremite;
using Eremite.Buildings;
using Eremite.Controller;
using Eremite.Model;
using Eremite.Services;
using Eremite.Services.Monitors;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace ATS_Multiplayer;

/// <summary>
/// C-01: what a guest's player does in the host's settlement. Every game method a click in the settlement calls to
/// change its state (<see cref="Inventory"/>, the audit of 2026-11-30) is stopped on a guest: an action the host can do
/// for it is asked of the host (<see cref="ActionSyncService"/>), any other is refused by name, with a line in the news
/// and the failed sound. So a guest's game never changes the settlement by itself: the host's does, and its state comes
/// back (R-04 on). The guest's own simulation never calls these (R-02's gates), and this mod's own code that must is let
/// through (<see cref="Allowed"/>).
/// </summary>
internal static class GuestActions
{
    /// <summary>One entry of the inventory: a game method a click calls, in the player's words, and how it is asked of the host.</summary>
    internal sealed class Action
    {
        public Type Type;
        /// <summary>The type by its full name, when it is not referenced here (a panel's, a popup's).</summary>
        public string TypeName;
        /// <summary>Stopped on a guest without a word: a side effect of opening something, not a player's action.</summary>
        public bool Silent;
        public string Method;
        /// <summary>The parameters, when the method has overloads; null for every method of that name.</summary>
        public Type[] Parameters;
        /// <summary>What the player did, as a guest is told it ("switch a recipe on or off").</summary>
        public string Words;
        /// <summary>The backlog item that shares it (C-02 to C-12, V-01 to V-05); none when it is shared now.</summary>
        public string Item;
        /// <summary>The request for the host, from the call's instance and arguments; null: refused on a guest.</summary>
        public Func<object, object[], (string kind, JObject args)> Request;
    }

    private static readonly Dictionary<MethodBase, Action> s_ByMethod = new();
    private static readonly Dictionary<string, int> s_Refused = new();
    private static readonly Dictionary<string, float> s_LastSaid = new();
    private static readonly List<string> s_Missing = new();
    private static int s_Asked;

    /// <summary>This mod's own code calling one of the inventory's methods on a guest (nothing does yet).</summary>
    [ThreadStatic] private static bool s_Allowed;

    public static IDisposable Allowed() => new AllowScope();

    private sealed class AllowScope : IDisposable
    {
        private readonly bool m_Was = s_Allowed;

        public AllowScope() => s_Allowed = true;

        public void Dispose() => s_Allowed = m_Was;
    }

    /// <summary>A guest of the host's settlement now, where its own actions must not change the state.</summary>
    private static bool IsGuestInHostSettlement => GuestSimulation.Off;

    // ---- the inventory ----

    private static Action A(Type type, string method, string words, string item, Type[] parameters = null,
        Func<object, object[], (string, JObject)> request = null) =>
        new() { Type = type, Method = method, Words = words, Item = item, Parameters = parameters, Request = request };

    /// <summary>An entry by the type's full name (refused on a guest).</summary>
    private static Action R(string type, string method, string words, string item) => new() { TypeName = type, Method = method, Words = words, Item = item };

    private static int IdOf(object building) => ((Building)building).Id;

    /// <summary>The audit: every method a click in a settlement calls to change it (docs/SETTLEMENT-SYNC.md, A guest's actions).</summary>
    public static readonly List<Action> Inventory = new()
    {
        // ---- shared now (C-01): asked of the host ----
        A(typeof(Building), nameof(Building.Sleep), "put a building to sleep", null, request: (b, _) => ("sleep", new JObject { ["id"] = IdOf(b), ["sleep"] = true })),
        A(typeof(Building), nameof(Building.WakeUp), "wake a building", null, request: (b, _) => ("sleep", new JObject { ["id"] = IdOf(b), ["sleep"] = false })),
        A(typeof(Workshop), nameof(Workshop.SwitchProductionOf), "switch a recipe on or off", null, request: RecipeRequest),
        A(typeof(Camp), nameof(Camp.SwitchProductionOf), "switch a recipe on or off", null, request: RecipeRequest),
        A(typeof(Farm), nameof(Farm.SwitchProductionOf), "switch a recipe on or off", null, request: RecipeRequest),
        A(typeof(Camp), nameof(Camp.SetMode), "change a camp's mode", null, request: (b, a) => ("campMode", new JObject { ["id"] = IdOf(b), ["mode"] = a[0].ToString() })),
        R("Eremite.Buildings.BlightPost", "SwitchProductionOf", "switch a recipe on or off", null),
        R("Eremite.Buildings.Collector", "SwitchProductionOf", "switch a recipe on or off", null),
        R("Eremite.Buildings.FishingHut", "SwitchProductionOf", "switch a recipe on or off", null),
        R("Eremite.Buildings.GathererHut", "SwitchProductionOf", "switch a recipe on or off", null),
        R("Eremite.Buildings.Mine", "SwitchProductionOf", "switch a recipe on or off", null),
        R("Eremite.Buildings.RainCatcher", "SwitchProductionOf", "switch a recipe on or off", null),

        // ---- the rest of the audit: refused on a guest, by name, until the item named shares it ----
        R("Eremite.View.HUD.BuildingRequest", "PlaceBuilding", "place a building", "C-02"),
        R("Eremite.View.HUD.GroupRequest", "Construct", "lay roads or fields", "C-03"),
        R("Eremite.Buildings.Building", "DestroyBuilding", "remove a building", "C-03"),
        R("Eremite.MapObjects.ResourceDeposit", "RemoveManually", "remove a deposit", "C-03"),
        R("Eremite.MapObjects.Lake", "RemoveManually", "remove a lake", "C-03"),
        R("Eremite.MapObjects.Spring", "RemoveManually", "remove a spring", "C-03"),
        R("Eremite.Buildings.BuildingMover", "MoveBuilding", "move a building", "C-03"),
        R("Eremite.Buildings.BuildingMover", "MoveOriginalToNewLocation", "move a building", "C-03"),
        R("Eremite.Buildings.BuildingMover", "RotateBuildingInPlace", "turn a building", "C-03"),
        R("Eremite.Buildings.BuildingMover", "MirrorBuildingInPlace", "mirror a building", "C-03"),
        R("Eremite.Services.BuildingsService", "ChangePriorityTo", "change a site's priority", "C-03"),
        R("Eremite.Services.BuildingsService", "ChangeGlobalPriorityTo", "change the sites' priority", "C-03"),
        R("Eremite.Buildings.UI.BuildingWorkerSlot", "AssaignRace", "assign a worker", "C-04"),
        R("Eremite.Buildings.UI.BuildingWorkerSlot", "UnassaignVillager", "free a worker", "C-04"),
        R("Eremite.Buildings.UI.BuildingWorkerSlot", "UnassaignAll", "free all the workers", "C-04"),
        R("Eremite.Services.VillagersService", "SetProfession", "assign a worker", "C-04"),
        R("Eremite.Services.VillagersService", "ReleaseFromProfession", "free a worker", "C-04"),
        R("Eremite.Buildings.ProductionBuilding", "UnassaignAllWorkers", "free all the workers", "C-04"),
        R("Eremite.View.HUD.Woodcutters.WoodcuttersHUD", "AssignOne", "add a woodcutter", "C-04"),
        R("Eremite.View.HUD.Woodcutters.WoodcuttersHUD", "RemoveOne", "take a woodcutter off", "C-04"),
        R("Eremite.View.HUD.Woodcutters.WoodcuttersHUD", "RemoveAll", "take the woodcutters off", "C-04"),
        R("Eremite.Buildings.UI.WorkshopRecipePrioPanel", "OnPlusClicked", "change a recipe's priority", "C-05"),
        R("Eremite.Buildings.UI.WorkshopRecipePrioPanel", "OnMinusClicked", "change a recipe's priority", "C-05"),
        R("Eremite.Buildings.UI.RecipePrioPanel", "OnPlusClicked", "change a recipe's priority", "C-05"),
        R("Eremite.Buildings.UI.RecipePrioPanel", "OnMinusClicked", "change a recipe's priority", "C-05"),
        R("Eremite.Buildings.Workshop", "ChangeLimitFor", "change a recipe's limit", "C-05"),
        R("Eremite.Buildings.UI.BaseRecipeLimitPanel", "OnLockClicked", "change a recipe's limit", "C-05"),
        R("Eremite.View.HUD.IngredientsMenu", "OnIngredientClicked", "change the ingredients", "C-05"),
        R("Eremite.Buildings.UI.WorkshopRecipeSlot", "OnIngredientChanged", "change the ingredients", "C-05"),
        R("Eremite.Buildings.UI.BlightPostRecipeSlot", "OnIngredientChanged", "change the ingredients", "C-05"),
        R("Eremite.View.Popups.Recipes.GlobalRecipeSlot", "OnGlobalLimitChanged", "change a global limit", "C-05"),
        R("Eremite.Services.WorkshopsService", "SetGlobalLimitFor", "change a global limit", "C-05"),
        R("Eremite.Services.WorkshopsService", "LoadLimits", "load the saved limits", "C-05"),
        R("Eremite.Buildings.FishingHut", "ChangeMode", "change the fishing bait", "C-05"),
        R("Eremite.Buildings.House", "LockPlace", "lock a place in a house", "C-05"),
        R("Eremite.Buildings.House", "UnlockPlace", "unlock a place in a house", "C-05"),
        R("Eremite.Buildings.Institution", "ChangeIngredientFor", "change an institution's goods", "C-05"),
        R("Eremite.Buildings.BuildingStorage", "SwitchForceDelivery", "change a delivery", "C-06"),
        R("Eremite.Buildings.BuildingStorage", "SwitchConstantForceDelivery", "change a delivery", "C-06"),
        R("Eremite.Buildings.UI.WorkshopIngredientsStoragePanel", "OnGoodRemoved", "take goods out", "C-06"),
        R("Eremite.Buildings.UI.InstitutionIngredientsStoragePanel", "OnGoodRemoved", "take goods out", "C-06"),
        R("Eremite.Buildings.UI.BlightPostIngredientsStoragePanel", "OnGoodRemoved", "take goods out", "C-06"),
        R("Eremite.Services.StoragePrefsService", "EnableLimit", "change a storage limit", "C-06"),
        R("Eremite.Services.StoragePrefsService", "DisableLimit", "change a storage limit", "C-06"),
        R("Eremite.Services.StoragePrefsService", "SetLimit", "change a storage limit", "C-06"),
        R("Eremite.Services.StoragePrefsService", "Track", "track a good", "C-06"),
        R("Eremite.Services.StoragePrefsService", "Untrack", "stop tracking a good", "C-06"),
        R("Eremite.Buildings.UI.StoragePanel", "SetHaulersHaulProducts", "change the haulers' work", "C-06"),
        R("Eremite.Buildings.UI.StoragePanel", "SetHaulersHaulIngredients", "change the haulers' work", "C-06"),
        R("Eremite.Buildings.UI.HaulersPriorityPanel", "OnSlotClicked", "change the haulers' priorities", "C-06"),
        R("Eremite.MapObjects.NaturalResource", "Mark", "mark trees", "C-07"),
        R("Eremite.MapObjects.NaturalResource", "Unmark", "unmark trees", "C-07"),
        R("Eremite.Services.DepositsService", "ChangePriorityTo", "change a deposit's priority", "C-07"),
        R("Eremite.Services.DepositsService", "ChangeGlobalPriorityTo", "change the deposits' priority", "C-07"),
        R("Eremite.Services.LakesService", "ChangePriorityTo", "change a lake's priority", "C-07"),
        R("Eremite.Services.LakesService", "ChangeGlobalPriorityTo", "change the lakes' priority", "C-07"),
        R("Eremite.MapObjects.Lake", "ForceDeplition", "take a lake's nets in", "C-07"),
        R("Eremite.MapObjects.UI.LakePanel", "OnGoodPrioChanged", "change a lake's goods", "C-07"),
        R("Eremite.Buildings.UI.Relics.RelicPanel", "OnDecisionChanged", "choose a glade event's decision", "C-08"),
        R("Eremite.Buildings.UI.Relics.RelicDecisionSlot", "OnGoodChanged", "change a glade event's goods", "C-08"),
        R("Eremite.Buildings.UI.Relics.RelicProgressPanel", "OnGoodChanged", "change a glade event's goods", "C-08"),
        R("Eremite.Buildings.UI.Relics.RelicRewardsPanel", "OnEfffectPrioChanged", "order a glade event's rewards", "C-08"),
        R("Eremite.Buildings.UI.Relics.RelicRewardsSetSlot", "OnEfffectPrioChanged", "order a glade event's rewards", "C-08"),
        R("Eremite.Buildings.UI.RelicStoragePanel", "OnGoodPrioChanged", "order a glade event's goods", "C-08"),
        R("Eremite.Buildings.Relic", "StartInvestigation", "start a glade event", "C-08"),
        R("Eremite.Buildings.Relic", "Cancel", "cancel a glade event", "C-08"),
        R("Eremite.Services.OrdersService", "CompleteOrder", "deliver an order", "C-09"),
        R("Eremite.Services.OrdersService", "SwitchOrderTracking", "track an order", "C-09"),
        R("Eremite.Services.HearthService", "SetCanBeBurned", "change the hearth's fuels", "C-09"),
        R("Eremite.Services.HearthService", "SetPriority", "change the hearth's fuels", "C-09"),
        R("Eremite.Buildings.UI.HearthEffectButton", "OnValueChanged", "change a sacrifice", "C-09"),
        R("Eremite.Buildings.Hearth", "SetSacrificeEffectLevel", "change a sacrifice", "C-09"),
        R("Eremite.Buildings.UI.HearthPanel", "OnStormToggleClicked", "change the sacrifices after the storm", "C-09"),
        R("Eremite.Services.TradeService", "CompleteTrade", "trade with the trader", "C-10"),
        R("Eremite.Services.TradeService", "ForceArrival", "call the trader", "C-10"),
        R("Eremite.Buildings.UI.Trade.TraderPanel", "Assault", "assault the trader", "C-10"),
        R("Eremite.Services.TradeRoutesService", "AcceptOffer", "start a trade route", "C-10"),
        R("Eremite.View.HUD.TradeRoutes.TownOfferSlot", "MoreClicked", "change a trade route", "C-10"),
        R("Eremite.View.HUD.TradeRoutes.TownOfferSlot", "LessClicked", "change a trade route", "C-10"),
        R("Eremite.Services.TradeRoutesService", "ExtendOffer", "extend a town's offers", "C-10"),
        R("Eremite.View.HUD.TradeRoutes.ActiveRouteSlot", "Collect", "collect a trade route", "C-10"),
        R("Eremite.Services.TradeRoutesService", "Collect", "collect a trade route", "C-10"),
        R("Eremite.View.HUD.TradeRoutes.TradeRoutesPopup", "OnAutoCollectClicked", "change the trade routes' collecting", "C-10"),
        R("Eremite.View.HUD.TradeRoutes.TradeRoutesPopup", "OnOnlyAvailableClicked", "change the trade routes' list", "C-10"),
        R("Eremite.Services.NeedsService", "SetPermision", "change what a species may consume", "C-11"),
        R("Eremite.View.HUD.FavoringButton", "OnClick", "favour a species", "C-11"),
        R("Eremite.Services.ResolveService", "FavorRace", "favour a species", "C-11"),
        R("Eremite.Services.ResolveService", "StopFavoringRace", "stop favouring a species", "C-11"),
        R("Eremite.Buildings.Workshop", "UnlockRainpunk", "install rain engines", "C-11"),
        R("Eremite.Buildings.UI.Rainpunk.EnginePanel", "OnPressureLMB", "change an engine's pressure", "C-11"),
        R("Eremite.Buildings.UI.Rainpunk.EnginePanel", "OnPressureRMB", "change an engine's pressure", "C-11"),
        R("Eremite.Buildings.UI.Rainpunk.BuildingRainpunkPanel", "OnStopClicked", "stop the engines", "C-11"),
        R("Eremite.View.HUD.Rainpunk.BlightHUD", "StopAllEngines", "stop the engines", "C-11"),
        R("Eremite.Buildings.Workshop", "InsertFuelRod", "insert a fuel rod", "C-11"),
        R("Eremite.View.Popups.Recipes.PaymentSlot", "OnButtonClicked", "pay a payment", "C-11"),
        R("Eremite.Services.PaymentsService", "Pay", "pay a payment", "C-11"),
        R("Eremite.View.Popups.Recipes.PaymentSlot", "OnTypeChanged", "change a payment's automatic payment", "C-11"),
        R("Eremite.Buildings.UI.CycleAbilitiesPanel", "OnAbilityPicked", "use a cycle ability", "C-11"),
        R("Eremite.Services.BlightService", "SetBlightPostLimit", "change the blight post's limit", "C-11"),
        R("Eremite.Buildings.UpgradableBuilding", "Upgrade", "upgrade a building", "C-12"),
        R("Eremite.Buildings.Port", "LockDecision", "send an expedition", "C-12"),
        R("Eremite.Buildings.Port", "CancelDecision", "cancel an expedition", "C-12"),
        R("Eremite.Buildings.Port", "AcceptRewards", "take an expedition's rewards", "C-12"),
        R("Eremite.Buildings.Port", "ChangeLevel", "change an expedition", "C-12"),
        R("Eremite.Buildings.UI.Ports.PortRewardsPickPanel", "OnCategoryChanged", "change an expedition", "C-12"),
        R("Eremite.Buildings.UI.Ports.PortBaseGoodsPanel", "OnGoodChanged", "change an expedition's goods", "C-12"),
        R("Eremite.Services.AltarService", "Pick", "take an altar's effect", "C-12"),
        R("Eremite.Services.AltarService", "Switch", "change the altar's offerings", "C-12"),
        R("Eremite.Services.AltarService", "SwitchVillagersAllowed", "change the altar's offerings", "C-12"),
        R("Eremite.Services.GameSealService", "CompletePart", "complete a seal's part", "C-12"),
        R("Eremite.Buildings.UI.Seals.PartSlot", "OnTrackToggleClicked", "track a seal's part", "C-12"),
        R("Eremite.Buildings.BlackMarket", "Buy", "buy at the black market", "C-12"),
        R("Eremite.Buildings.BlackMarket", "BuyOnCredit", "buy at the black market", "C-12"),
        R("Eremite.Buildings.BlackMarket", "Reroll", "reroll the black market", "C-12"),
        R("Eremite.Buildings.Shrine", "UseEffect", "use a shrine", "C-12"),
        R("Eremite.Buildings.PerkCrafter", "ChangeHook", "change a crafted perk", "C-12"),
        R("Eremite.Buildings.PerkCrafter", "ChangePositive", "change a crafted perk", "C-12"),
        R("Eremite.Buildings.PerkCrafter", "ChangeNegative", "change a crafted perk", "C-12"),
        R("Eremite.Buildings.PerkCrafter", "CreateCurrentPerk", "craft a perk", "C-12"),
        R("Eremite.Buildings.PerkCrafter", "ChangeName", "name a crafted perk", "C-12"),
        R("Eremite.Buildings.PerkCrafter", "IconChanged", "change a crafted perk", "C-12"),
        R("Eremite.Buildings.Poro", "Fulfill", "feed the poro", "C-12"),
        R("Eremite.Buildings.Poro", "GoodChanged", "change the poro's goods", "C-12"),
        R("Eremite.Buildings.Poro", "GatherProducts", "gather from the poro", "C-12"),
        R("Eremite.Services.CornerstonesService", "Pick", "pick a cornerstone", "V-02"),
        R("Eremite.Services.CornerstonesService", "Reroll", "reroll the cornerstones", "V-02"),
        R("Eremite.Services.CornerstonesService", "Extend", "see more cornerstones", "V-02"),
        R("Eremite.View.Popups.CornerstonesLimitPick.CornerstonesLimitPickPopup", "Confirm", "remove a cornerstone", "V-02"),
        R("Eremite.Services.ReputationRewardsService", "RewardPicked", "pick a blueprint", "V-03"),
        R("Eremite.Services.ReputationRewardsService", "Reroll", "reroll the blueprints", "V-03"),
        R("Eremite.Services.ReputationRewardsService", "Extend", "see more blueprints", "V-03"),
        R("Eremite.View.HUD.WildcardPopup", "Confirm", "pick a wildcard blueprint", "V-03"),
        R("Eremite.Services.NewcomersService", "PickGroup", "take newcomers", "V-04"),
        R("Eremite.Services.OrdersService", "OrderPicked", "pick an order", "V-05"),
        R("Eremite.Services.ReputationService", "Abandon", "abandon the settlement", "E-02"),
        // Opening the blueprints' popup checks its options and swaps a bad one by a draw: the host's are its to check
        new() { TypeName = "Eremite.Services.ReputationRewardsService", Method = "ValidateCurrentOptions", Words = "check the blueprints", Item = "V-03", Silent = true },
    };

    static GuestActions()
    {
        // The other buildings' recipe switches are asked of the host the same way as a workshop's
        foreach (Action recipe in Inventory.Where(a => a.Method == "SwitchProductionOf" && a.TypeName != null))
        {
            recipe.Request = RecipeRequest;
        }
    }

    private static (string, JObject) RecipeRequest(object building, object[] args)
    {
        RecipeState recipe = (RecipeState)args[0];
        return ("recipe", new JObject { ["id"] = IdOf(building), ["recipe"] = recipe.model, ["active"] = !recipe.active });
    }

    /// <summary>Patches every method of the inventory (Plugin.Awake). A method the game does not have is listed, not fatal.</summary>
    public static void Patch(Harmony harmony)
    {
        HarmonyMethod voidPrefix = new HarmonyMethod(typeof(GuestActions), nameof(Prefix));
        HarmonyMethod boolPrefix = new HarmonyMethod(typeof(GuestActions), nameof(PrefixBool));
        HarmonyMethod taskPrefix = new HarmonyMethod(typeof(GuestActions), nameof(PrefixTask));
        HarmonyMethod taskVoidPrefix = new HarmonyMethod(typeof(GuestActions), nameof(PrefixTaskVoid));
        foreach (Action action in Inventory)
        {
            action.Type ??= AccessTools.TypeByName(action.TypeName);
            if (action.Type == null)
            {
                s_Missing.Add($"{action.TypeName}.{action.Method} (no such type)");
                continue;
            }

            List<MethodInfo> methods = action.Type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(m => m.Name == action.Method && !m.IsAbstract && (action.Parameters == null || m.GetParameters().Select(p => p.ParameterType).SequenceEqual(action.Parameters)))
                .ToList();
            if (methods.Count == 0)
            {
                s_Missing.Add($"{action.Type.Name}.{action.Method}");
                continue;
            }

            foreach (MethodInfo method in methods)
            {
                if (s_ByMethod.ContainsKey(method))
                {
                    continue;
                }

                HarmonyMethod prefix = method.ReturnType == typeof(void) ? voidPrefix
                    : method.ReturnType == typeof(bool) ? boolPrefix
                    : method.ReturnType == typeof(Cysharp.Threading.Tasks.UniTask) ? taskPrefix
                    : method.ReturnType == typeof(Cysharp.Threading.Tasks.UniTaskVoid) ? taskVoidPrefix
                    : null;
                if (prefix == null)
                {
                    s_Missing.Add($"{action.Type.Name}.{action.Method} (returns {method.ReturnType.Name})");
                    continue;
                }

                s_ByMethod[method] = action;
                try
                {
                    harmony.Patch(method, prefix: prefix);
                }
                catch (Exception e)
                {
                    s_ByMethod.Remove(method);
                    s_Missing.Add($"{action.Type.Name}.{action.Method} ({e.GetType().Name})");
                }
            }
        }

        if (s_Missing.Count > 0)
        {
            Plugin.Log.LogWarning($"Guest actions not guarded (not found in this game): {string.Join(", ", s_Missing)}");
        }

        RegisterHostHandlers();
    }

    private static bool Prefix(MethodBase __originalMethod, object __instance, object[] __args) => Let(__originalMethod, __instance, __args);

    private static bool PrefixBool(MethodBase __originalMethod, object __instance, object[] __args, ref bool __result)
    {
        __result = false;
        return Let(__originalMethod, __instance, __args);
    }

    private static bool PrefixTask(MethodBase __originalMethod, object __instance, object[] __args, ref Cysharp.Threading.Tasks.UniTask __result)
    {
        __result = Cysharp.Threading.Tasks.UniTask.CompletedTask;
        return Let(__originalMethod, __instance, __args);
    }

    private static bool PrefixTaskVoid(MethodBase __originalMethod, object __instance, object[] __args, ref Cysharp.Threading.Tasks.UniTaskVoid __result)
    {
        __result = default;
        return Let(__originalMethod, __instance, __args);
    }

    /// <summary>True lets the game's method run: anywhere but on a guest in the host's settlement, or for this mod's own code.</summary>
    private static bool Let(MethodBase method, object instance, object[] args)
    {
        if (!IsGuestInHostSettlement || s_Allowed || !s_ByMethod.TryGetValue(method, out Action action))
        {
            return true;
        }

        if (action.Request != null)
        {
            try
            {
                (string kind, JObject request) = action.Request(instance, args);
                if (Session.Instance?.Actions != null && Session.Instance.Actions.Ask(kind, request, action.Words))
                {
                    s_Asked++;
                    return false;
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not ask the host to {action.Words}: {e}");
            }
        }

        if (action.Silent)
        {
            s_Silenced++;
            return false;
        }

        Refuse(action);
        return false;
    }

    private static int s_Silenced;

    private static void Refuse(Action action)
    {
        s_Refused[action.Words] = (s_Refused.TryGetValue(action.Words, out int n) ? n : 0) + 1;
        Plugin.Log.LogInfo($"A guest's action refused: {action.Words} ({action.Type.Name}.{action.Method}, shared with {action.Item ?? "nothing yet"}).");
        SayRefused($"Only the host can {action.Words} for now.");
    }

    /// <summary>A refusal said on a guest's game: in its news (once in two seconds for the same words), with the failed sound.</summary>
    public static void SayRefused(string line)
    {
        GameState.Main?.SoundsManager?.PlayFailedSound();
        float now = UnityEngine.Time.unscaledTime;
        if (s_LastSaid.TryGetValue(line, out float last) && now - last < 2f)
        {
            return;
        }

        s_LastSaid[line] = now;
        NewsSyncService.PublishOwn(line, AlertSeverity.Warning);
        Session.Tell(line);
    }

    // ---- the host: doing what a guest asked, with the game's own code ----

    private static IGameServices Services => GameController.Instance.GameServices;

    private static Building BuildingOf(JObject args, out string problem)
    {
        int id = args.Value<int>("id");
        problem = Services.BuildingsService.Buildings.TryGetValue(id, out Building building) ? null : "that building is no longer there";
        return building;
    }

    private static void RegisterHostHandlers()
    {
        ActionSyncService.Handle("sleep", args =>
        {
            Building building = BuildingOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            bool sleep = args.Value<bool>("sleep");
            if (building.IsSleeping.Value == sleep)
            {
                return null;
            }

            if (!building.CanSleep())
            {
                return "that building cannot be put to sleep";
            }

            if (sleep)
            {
                building.Sleep();
            }
            else
            {
                building.WakeUp();
            }

            return null;
        });

        ActionSyncService.Handle("recipe", args =>
        {
            Building building = BuildingOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            string model = args.Value<string>("recipe");
            RecipeState recipe = Recipes(building).FirstOrDefault(r => r.model == model);
            MethodInfo switcher = building.GetType().GetMethod("SwitchProductionOf", new[] { typeof(RecipeState) });
            if (recipe == null || switcher == null)
            {
                return "that building has no such recipe";
            }

            if (recipe.active != args.Value<bool>("active"))
            {
                switcher.Invoke(building, new object[] { recipe });
            }

            return null;
        });

        ActionSyncService.Handle("campMode", args =>
        {
            if (BuildingOf(args, out string problem) is not Camp camp)
            {
                return problem ?? "that building is not a camp";
            }

            if (!Enum.TryParse(args.Value<string>("mode"), out CampMode mode))
            {
                return "no such mode";
            }

            camp.SetMode(mode);
            return null;
        });
    }

    /// <summary>A building's recipe states, wherever its state keeps them (a list or an array of recipe states).</summary>
    private static IEnumerable<RecipeState> Recipes(Building building)
    {
        object state = building.BuildingState;
        foreach (FieldInfo field in state.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            if (field.GetValue(state) is IEnumerable items and not string)
            {
                foreach (object item in items)
                {
                    if (item is RecipeState recipe)
                    {
                        yield return recipe;
                    }
                }
            }
        }
    }

    public static Dictionary<string, object> Report() => new()
    {
        ["guarded"] = s_ByMethod.Count,
        ["actions"] = Inventory.Count,
        ["sharedNow"] = Inventory.Where(a => a.Request != null).Select(a => a.Words).Distinct().ToList(),
        ["notGuarded"] = s_Missing,
        ["asked"] = s_Asked,
        ["silenced"] = s_Silenced,
        ["byItem"] = Inventory.GroupBy(a => a.Request != null ? "shared now" : a.Item ?? "?").ToDictionary(g => g.Key, g => (object)g.Select(a => a.Words).Distinct().Count()),
        ["refused"] = s_Refused.ToDictionary(p => p.Key, p => (object)p.Value),
        ["host"] = Session.Instance?.Actions?.Report(),
    };
}
