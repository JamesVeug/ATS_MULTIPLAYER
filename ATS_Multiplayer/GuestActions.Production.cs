using System;
using System.Collections.Generic;
using System.Linq;
using ATS_Multiplayer.Services;
using Eremite;
using Eremite.Buildings;
using Eremite.Buildings.UI;
using Eremite.Model;
using Eremite.Services;
using Eremite.View.HUD;
using Eremite.View.Popups.Recipes;
using Newtonsoft.Json.Linq;

namespace ATS_Multiplayer;

/// <summary>
/// C-05: production settings on a guest. A recipe's priority (its panel writes the recipe itself), a workshop's local
/// limit and its lock, the ingredients a recipe may use, the global limits and their loading, a fishing hut's bait, a
/// house's locked places and an institution's goods: each asked of the host by the building's id and the recipe's model
/// (or index), the host doing what the panel or the building's own method does.
/// </summary>
internal static partial class GuestActions
{
    private static IEnumerable<Action> ProductionActions() => new[]
    {
        A(typeof(WorkshopRecipePrioPanel), "OnPlusClicked", "change a recipe's priority", null, request: (p, _) => RecipePrio(((WorkshopRecipePrioPanel)p).state, +1)),
        A(typeof(WorkshopRecipePrioPanel), "OnMinusClicked", "change a recipe's priority", null, request: (p, _) => RecipePrio(((WorkshopRecipePrioPanel)p).state, -1)),
        A(typeof(RecipePrioPanel), "OnPlusClicked", "change a recipe's priority", null, request: (p, _) => RecipePrio(((RecipePrioPanel)p).state, +1)),
        A(typeof(RecipePrioPanel), "OnMinusClicked", "change a recipe's priority", null, request: (p, _) => RecipePrio(((RecipePrioPanel)p).state, -1)),

        // A local limit typed or stepped, and the lock between local and global (both end here or in the lock's handler)
        A(typeof(Workshop), nameof(Workshop.ChangeLimitFor), "change a recipe's limit", null,
            request: (w, a) => ("limit", new JObject { ["id"] = IdOf(w), ["recipe"] = ((WorkshopRecipeState)a[0]).model, ["amount"] = (int)a[1], ["local"] = (bool)a[2] }),
            when: (_, a) => ((WorkshopRecipeState)a[0]).limit != (int)a[1] || ((WorkshopRecipeState)a[0]).isLimitLocal != (bool)a[2]),
        A(typeof(BaseRecipeLimitPanel), "OnLockClicked", "change a recipe's limit", null, request: LimitLock),

        // The ingredients menu's click (with the modifier: the good's priority); the recipe slots' callbacks after it never run on a guest
        A(typeof(IngredientsMenu), "OnIngredientClicked", "change the ingredients", null, request: IngredientRequest),
        S("Eremite.Buildings.UI.WorkshopRecipeSlot", "OnIngredientChanged", "change the ingredients"),
        S("Eremite.Buildings.UI.BlightPostRecipeSlot", "OnIngredientChanged", "change the ingredients"),

        // The recipes popup's global limit (every workshop recipe following it), the service's own setter, the saved limits loaded
        A(typeof(GlobalRecipeSlot), "OnGlobalLimitChanged", "change a global limit", null,
            request: (s, a) => ("globalLimit", new JObject { ["good"] = ((GlobalRecipeSlot)s).good, ["limit"] = (int)a[0] })),
        A(typeof(WorkshopsService), nameof(WorkshopsService.SetGlobalLimitFor), "change a global limit", null,
            request: (_, a) => ("globalLimit", new JObject { ["good"] = (string)a[0], ["limit"] = (int)a[1] })),
        A(typeof(WorkshopsService), nameof(WorkshopsService.LoadLimits), "load the saved limits", null, request: (_, _) => ("loadLimits", new JObject())),

        A(typeof(FishingHut), nameof(FishingHut.ChangeMode), "change the fishing bait", null,
            request: (h, a) => ("bait", new JObject { ["id"] = IdOf(h), ["mode"] = a[0].ToString() })),
        A(typeof(House), nameof(House.LockPlace), "lock a place in a house", null, request: (h, _) => ("housePlace", new JObject { ["id"] = IdOf(h), ["lock"] = true })),
        A(typeof(House), nameof(House.UnlockPlace), "unlock a place in a house", null, request: (h, _) => ("housePlace", new JObject { ["id"] = IdOf(h), ["lock"] = false })),
        A(typeof(Institution), nameof(Institution.ChangeIngredientFor), "change an institution's goods", null,
            request: (i, a) => ("institutionGood", new JObject
            {
                ["id"] = IdOf(i),
                ["recipe"] = ((Institution)i).state.recipes.IndexOf((InstitutionRecipeState)a[0]),
                ["good"] = (int)a[1],
            })),
    };

    // ---- the guest ----

    /// <summary>The building whose state holds this recipe state (a panel knows the recipe, not its building).</summary>
    private static Building OwnerOf(RecipeState recipe) =>
        recipe == null ? null : Services.BuildingsService.Buildings.Values.FirstOrDefault(b => Recipes(b).Any(r => ReferenceEquals(r, recipe)));

    private static (string, JObject) RecipePrio(RecipeState recipe, int step)
    {
        Building owner = OwnerOf(recipe);
        // A step, not a value: two clicks before the host's state comes back are two steps
        return owner == null ? (null, null) : ("recipePrio", new JObject { ["id"] = owner.Id, ["recipe"] = recipe.model, ["step"] = step });
    }

    /// <summary>The lock: a local limit goes back to the global one, a global one becomes the building's own (a blight post's lock is C-11's).</summary>
    private static (string, JObject) LimitLock(object panel, object[] _)
    {
        if (panel is not WorkshopRecipeLimitPanel limits || limits.workshop?.Base == null)
        {
            return (null, null);
        }

        WorkshopRecipeState recipe = limits.state;
        bool wasLocal = recipe.isLimitLocal;
        return ("limit", new JObject
        {
            ["id"] = limits.workshop.Base.Id,
            ["recipe"] = recipe.model,
            ["amount"] = wasLocal ? limits.GetGlobalLimit() : recipe.limit,
            ["local"] = !wasLocal,
        });
    }

    private static (string, JObject) IngredientRequest(object menu, object[] args)
    {
        IngredientState ingredient = (IngredientState)args[0];
        foreach (Building building in Services.BuildingsService.Buildings.Values)
        {
            if (building is not IWorkshop workshop)
            {
                continue;
            }

            foreach (WorkshopRecipeState recipe in workshop.Recipes)
            {
                for (int set = 0; set < recipe.ingredients.Length; set++)
                {
                    int index = Array.IndexOf(recipe.ingredients[set], ingredient);
                    if (index < 0)
                    {
                        continue;
                    }

                    // As the menu's click: with the modifier the priority steps round 0..3 and the good is allowed; without, allowed switches
                    bool modifier = MB.InputService.IsTriggering(MB.InputConfig.InputModifierMore);
                    return ("ingredient", new JObject
                    {
                        ["id"] = building.Id,
                        ["recipe"] = recipe.model,
                        ["set"] = set,
                        ["index"] = index,
                        ["allowed"] = modifier || !ingredient.allowed,
                        ["priority"] = modifier ? (ingredient.priority + 1) % 4 : ingredient.priority,
                    });
                }
            }
        }

        return (null, null);
    }

    // ---- the host ----

    private static WorkshopRecipeState WorkshopRecipe(JObject args, out IWorkshop workshop, out string problem)
    {
        workshop = BuildingOf(args, out problem) as IWorkshop;
        if (workshop == null)
        {
            problem ??= "that building has no recipes of a workshop";
            return null;
        }

        string model = args.Value<string>("recipe");
        WorkshopRecipeState recipe = workshop.Recipes.FirstOrDefault(r => r.model == model);
        problem = recipe == null ? "that building has no such recipe" : null;
        return recipe;
    }

    private static void RegisterProductionHandlers()
    {
        ActionSyncService.Handle("recipePrio", args =>
        {
            Building building = BuildingOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            string model = args.Value<string>("recipe");
            RecipeState recipe = Recipes(building).FirstOrDefault(r => r.model == model);
            if (recipe == null)
            {
                return "that building has no such recipe";
            }

            // The priority panels write it themselves, a step at a time, between 0 and 3 (their buttons stop there)
            recipe.prio = Math.Max(0, Math.Min(3, recipe.prio + args.Value<int>("step")));
            return null;
        });

        ActionSyncService.Handle("limit", args =>
        {
            WorkshopRecipeState recipe = WorkshopRecipe(args, out IWorkshop workshop, out string problem);
            if (problem != null)
            {
                return problem;
            }

            workshop.ChangeLimitFor(recipe, Math.Max(0, Math.Min(MB.Settings.maxProductionLimit, args.Value<int>("amount"))), args.Value<bool>("local"));
            return null;
        });

        ActionSyncService.Handle("ingredient", args =>
        {
            WorkshopRecipeState recipe = WorkshopRecipe(args, out IWorkshop workshop, out string problem);
            if (problem != null)
            {
                return problem;
            }

            int set = args.Value<int>("set");
            int index = args.Value<int>("index");
            if (set < 0 || set >= recipe.ingredients.Length || index < 0 || index >= recipe.ingredients[set].Length)
            {
                return "that recipe has no such ingredient";
            }

            IngredientState ingredient = recipe.ingredients[set][index];
            bool wasAllowed = ingredient.allowed;
            ingredient.allowed = args.Value<bool>("allowed");
            ingredient.priority = Math.Max(0, Math.Min(3, args.Value<int>("priority")));
            if (wasAllowed && !ingredient.allowed)
            {
                IngredientDisabled(workshop, ingredient);
            }

            return null;
        });

        ActionSyncService.Handle("globalLimit", args =>
        {
            string good = args.Value<string>("good");
            if (good == null || !MB.Settings.ContainsGood(good))
            {
                return "no such good";
            }

            int limit = Math.Max(0, Math.Min(MB.Settings.maxProductionLimit, args.Value<int>("limit")));
            // As the recipes popup's global limit: every workshop recipe making that good and following the global limit takes it
            foreach (Workshop workshop in Services.BuildingsService.Workshops.Values)
            {
                foreach (WorkshopRecipeState recipe in workshop.state.recipes.Where(r => !r.isLimitLocal && r.productName == good))
                {
                    workshop.ChangeLimitFor(recipe, limit, isLocalChange: false);
                }
            }

            Services.WorkshopsService.SetGlobalLimitFor(good, limit);
            return null;
        });

        ActionSyncService.Handle("loadLimits", _ =>
        {
            Services.WorkshopsService.LoadLimits();
            return null;
        });

        ActionSyncService.Handle("bait", args =>
        {
            if (BuildingOf(args, out string problem) is not FishingHut hut)
            {
                return problem ?? "that building is not a fishing hut";
            }

            if (!Enum.TryParse(args.Value<string>("mode"), out FishmanBaitMode mode))
            {
                return "no such bait";
            }

            hut.ChangeMode(mode);
            return null;
        });

        ActionSyncService.Handle("housePlace", args =>
        {
            if (BuildingOf(args, out string problem) is not House house)
            {
                return problem ?? "that building is not a house";
            }

            if (args.Value<bool>("lock"))
            {
                if (house.GetHousingPlaces() <= 0)
                {
                    return "every place in that house is locked";
                }

                house.LockPlace();
            }
            else
            {
                if (house.state.lockedPlaces <= 0)
                {
                    return "no place in that house is locked";
                }

                house.UnlockPlace();
            }

            return null;
        });

        ActionSyncService.Handle("institutionGood", args =>
        {
            if (BuildingOf(args, out string problem) is not Institution institution)
            {
                return problem ?? "that building is not an institution";
            }

            int index = args.Value<int>("recipe");
            if (index < 0 || index >= institution.state.recipes.Count)
            {
                return "that building has no such service";
            }

            institution.ChangeIngredientFor(institution.state.recipes[index], args.Value<int>("good"));
            return null;
        });
    }

    /// <summary>
    /// A good no longer allowed, as the recipe slot's callback goes on after the menu (with the host's option to take a
    /// disabled good out): a workshop's goods of it back to the storage when no active recipe still uses it, and the
    /// workers using it stopped; a blight post's always.
    /// </summary>
    private static void IngredientDisabled(IWorkshop workshop, IngredientState ingredient)
    {
        if (!MB.ClientPrefsService.AutoRemoveDisabledIngredients.Value)
        {
            return;
        }

        string name = ingredient.good.name;
        if (workshop is Workshop && workshop.Recipes.Any(r => r.active && r.ingredients.Any(set => set.Any(i => i.allowed && i.good.name == name))))
        {
            return;
        }

        Good good = new Good(name, workshop.IngredientsStorage.goods.GetAmount(name));
        Services.StorageService.Store(good, workshop.Base.ModelName, workshop.Base.Id, StorageOperationType.IngredientsReturn);
        workshop.IngredientsStorage.goods.Remove(good);
        workshop.IngredientsStorage.OnIngredientDisabled.OnNext(name);
    }
}
