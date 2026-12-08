using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Eremite.Buildings;
using Eremite.Controller;
using Eremite.MapObjects;
using Eremite.Model;
using Eremite.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// TEST AID (C-05 on): one of the game's own methods called on this game as a click calls it, for what the harness has no
/// tool for or reaches another way (it writes a recipe's priority and ingredients itself). On a guest the call meets the
/// guard a click meets (<see cref="GuestActions"/>): asked of the host or refused. See the tool's description for the
/// targets and arguments.
/// </summary>
internal static class TestCall
{
    public const string Description =
        "TEST AID (C-05 on), in a settlement: calls one of the game's own methods as a click calls it, for what the harness has no tool for. " +
        "{on: 'building' | 'storage' (a building's product storage) | 'service' (name: a property of the game's services, e.g. StoragePrefsService) | " +
        "'panel' (name: a UI component's full type name; the first active one ({includeInactive: true}: or not), or the one whose fields match {match: {'state.model': '...'}}) | " +
        "'lake' | 'deposit' | 'tree' (by x, y), id, x, y, name, match, method, args}. Each argument by its parameter's type: a number, bool or string " +
        "(an enum by name), {good, amount}, {effect: name}, {recipe: model} (of building id), {ingredient: good, recipe, set?} (of building id), {delivery: good} " +
        "(of building id), {building: id}, {deposit: [x, y]}, {lake: [x, y]}, {institutionRecipe: index}, {newcomers: true} (the newcomers waiting), {cubic: [x, y, z]} (a world map field, on the world map); C-13: {path: 'a.b.0'} (a member of the target by fields, " +
        "properties, list places and dictionary keys), {race: name}, {currency: name}, {altarEffect: name}, {category: name}, {picker: [good names]} (an upgrade's " +
        "goods picker), null. {method: 'read', args: [path]} returns that member of the target instead of calling anything. Returns what the method returned; " +
        "on a guest see guest_actions for what was asked.";

    private static IGameServices Services => GameController.Instance?.GameServices ?? throw new InvalidOperationException("this game is in no settlement");

    public static string Call(string json)
    {
        JObject args = string.IsNullOrWhiteSpace(json) ? new JObject() : JObject.Parse(json);
        object target = Target(args);
        string name = args.Value<string>("method") ?? throw new ArgumentException("give {method}");
        JArray values = args["args"] as JArray ?? new JArray();
        if (name == "read")
        {
            string path = values.Count > 0 ? values[0].ToString() : "";
            object member = Resolve(target, path);
            return JsonConvert.SerializeObject(new Dictionary<string, object>
            {
                ["read"] = $"{target.GetType().Name}.{path}",
                ["value"] = member is System.Collections.IEnumerable list and not string ? string.Join(", ", list.Cast<object>().Select(o => o?.ToString())) : member?.ToString(),
                ["type"] = member?.GetType().Name,
            });
        }

        MethodInfo method = Hierarchy(target.GetType()).SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                                .Where(m => m.Name == name && m.GetParameters().Count(p => !p.IsOptional) <= values.Count && m.GetParameters().Length >= values.Count)
                                .OrderBy(m => m.GetParameters().Length)
                                .FirstOrDefault()
                            ?? throw new ArgumentException($"{target.GetType().Name} has no method {name} taking {values.Count} argument(s)");
        int? id = args.Value<int?>("id");
        ParameterInfo[] parameters = method.GetParameters();
        object[] arguments = parameters.Select((p, i) => i < values.Count ? Convert(values[i], p.ParameterType, id, target) : p.DefaultValue).ToArray();
        object result;
        try
        {
            result = method.Invoke(method.IsStatic ? null : target, arguments);
        }
        catch (TargetInvocationException e)
        {
            throw new InvalidOperationException($"{target.GetType().Name}.{name} threw: {e.InnerException?.Message}");
        }

        return JsonConvert.SerializeObject(new Dictionary<string, object>
        {
            ["called"] = $"{target.GetType().Name}.{name}",
            ["returned"] = result?.ToString(),
            ["guest"] = GuestSimulation.Off,
        });
    }

    /// <summary>A type and its bases, the type's own first (a panel's handler is often its base class's private method).</summary>
    private static IEnumerable<Type> Hierarchy(Type type)
    {
        for (Type t = type; t != null && t != typeof(object); t = t.BaseType)
        {
            yield return t;
        }
    }

    private static object Target(JObject args)
    {
        switch (args.Value<string>("on"))
        {
            case "building":
                return Building(args.Value<int>("id"));
            case "storage":
                return (Building(args.Value<int>("id")) as ProductionBuilding)?.ProductionStorage ?? throw new ArgumentException("that building has no product storage");
            case "service":
            {
                string name = args.Value<string>("name");
                PropertyInfo property = typeof(IGameServices).GetProperty(name ?? "") ?? throw new ArgumentException($"no game service {name}");
                return property.GetValue(Services) ?? throw new InvalidOperationException($"{name} is not up");
            }
            case "panel":
            {
                string name = args.Value<string>("name");
                Type type = HarmonyLib.AccessTools.TypeByName(name ?? "") ?? throw new ArgumentException($"no type {name}");
                JObject match = args["match"] as JObject;
                bool inactive = args.Value<bool?>("includeInactive") == true;
                return Resources.FindObjectsOfTypeAll(type).OfType<Component>()
                           .Where(c => c.gameObject.scene.IsValid() && (inactive || c.gameObject.activeInHierarchy))
                           .FirstOrDefault(c => match == null || match.Properties().All(p => Equals(Path(c, p.Name)?.ToString(), p.Value.ToString())))
                       ?? throw new InvalidOperationException($"no active {type.Name}{(match != null ? " matching " + match.ToString(Formatting.None) : "")} (open its panel first)");
            }
            case "lake":
                return ((LakesService)Services.LakesService).Lakes.TryGetValue(Field(args), out Lake lake) ? lake : throw new ArgumentException("no lake there");
            case "deposit":
                return ((DepositsService)Services.DepositsService).Deposits.TryGetValue(Field(args), out ResourceDeposit deposit) ? deposit : throw new ArgumentException("no deposit there");
            case "tree":
                return ((ResourcesService)Services.ResourcesService).NaturalResources.TryGetValue(Field(args), out NaturalResource tree) ? tree : throw new ArgumentException("no tree there");
            default:
                throw new ArgumentException("on: building, storage, service, panel, lake, deposit or tree");
        }
    }

    private static Vector2Int Field(JObject args) => new(args.Value<int>("x"), args.Value<int>("y"));

    private static Building Building(int id) => Services.BuildingsService.Buildings.TryGetValue(id, out Building building) ? building : throw new ArgumentException($"no building {id}");

    /// <summary>A member path (fields or properties, dotted) read from an object.</summary>
    private static object Path(object from, string path)
    {
        foreach (string part in path.Split('.'))
        {
            if (from == null)
            {
                return null;
            }

            Type type = from.GetType();
            FieldInfo field = HarmonyLib.AccessTools.Field(type, part);
            PropertyInfo property = field == null ? HarmonyLib.AccessTools.Property(type, part) : null;
            from = field != null ? field.GetValue(from) : property?.GetValue(from);
        }

        return from;
    }

    /// <summary>C-13: a member of <paramref name="root"/> by a dotted path of fields, properties, list places and dictionary keys.</summary>
    private static object Resolve(object root, string path)
    {
        object current = root;
        foreach (string part in path.Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (current == null)
            {
                throw new ArgumentException($"{path}: nothing at {part}");
            }

            if (current is System.Collections.IDictionary map)
            {
                current = map[part];
                continue;
            }

            if (current is System.Collections.IList list && int.TryParse(part, out int index))
            {
                current = list[index];
                continue;
            }

            Type type = current.GetType();
            FieldInfo field = Hierarchy(type).Select(t => t.GetField(part, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)).FirstOrDefault(f => f != null);
            if (field != null)
            {
                current = field.GetValue(current);
                continue;
            }

            PropertyInfo property = Hierarchy(type).Select(t => t.GetProperty(part, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)).FirstOrDefault(p => p != null)
                                    ?? throw new ArgumentException($"{path}: {type.Name} has no member {part}");
            current = property.GetValue(current);
        }

        return current;
    }

    private static object Convert(JToken value, Type type, int? id, object target)
    {
        if (value.Type == JTokenType.Null)
        {
            return null;
        }

        if (value is JObject special)
        {
            if (special["path"] != null)
            {
                return Resolve(target, special.Value<string>("path"));
            }

            if (special["race"] != null)
            {
                return Eremite.GameMB.Settings.GetRace(special.Value<string>("race"));
            }

            if (special["currency"] != null)
            {
                return Eremite.GameMB.Settings.GetMetaCurrency(special.Value<string>("currency"));
            }

            if (special["altarEffect"] != null)
            {
                return Eremite.GameMB.Settings.GetAltarEffect(special.Value<string>("altarEffect"));
            }

            if (special["category"] != null)
            {
                return Eremite.GameMB.Settings.GetBuildingCategory(special.Value<string>("category"));
            }

            // The newcomers waiting (the newcomers window's Show takes them)
            if (special["newcomers"] != null)
            {
                return Services.NewcomersService.GetCurrentNewcomers();
            }

            // A world map field by its cubic position (the world map's own click passes it so)
            if (special["cubic"] is JArray cubic)
            {
                Vector3Int position = new(cubic.Value<int>(0), cubic.Value<int>(1), cubic.Value<int>(2));
                return type == typeof(Eremite.WorldMap.WorldField)
                    ? Eremite.Controller.WorldController.Instance.WorldServices.WorldMapService.GetField(position)
                    : position;
            }

            if (special["picker"] is JArray picked)
            {
                List<string> names = picked.Select(n => n.ToString()).ToList();
                Func<int, Good> picker = i => new Good(names[i], 1);
                return picker;
            }
        }

        if (value is JObject spec)
        {
            if (spec["good"] != null && type == typeof(Good))
            {
                return new Good(spec.Value<string>("good"), spec.Value<int?>("amount") ?? 1);
            }

            if (spec["effect"] != null)
            {
                return Eremite.GameMB.Settings.GetEffect(spec.Value<string>("effect"));
            }

            if (spec["building"] != null)
            {
                return Building(spec.Value<int>("building"));
            }

            if (spec["deposit"] is JArray d)
            {
                return ((DepositsService)Services.DepositsService).Deposits[new Vector2Int(d.Value<int>(0), d.Value<int>(1))];
            }

            if (spec["lake"] is JArray l)
            {
                return ((LakesService)Services.LakesService).Lakes[new Vector2Int(l.Value<int>(0), l.Value<int>(1))];
            }

            Building building = Building(spec.Value<int?>("id") ?? id ?? throw new ArgumentException("give the building's {id}"));
            if (spec["institutionRecipe"] != null)
            {
                return ((Institution)building).state.recipes[spec.Value<int>("institutionRecipe")];
            }

            if (spec["delivery"] != null)
            {
                return ((ProductionBuilding)building).ProductionStorage.Goods.GetDeliveryState(spec.Value<string>("delivery"));
            }

            string recipeModel = spec.Value<string>("recipe");
            RecipeState recipe = RecipesOf(building).FirstOrDefault(r => r.model == recipeModel && type.IsInstanceOfType(r))
                                 ?? RecipesOf(building).FirstOrDefault(r => r.model == recipeModel);
            if (spec["ingredient"] != null)
            {
                string good = spec.Value<string>("ingredient");
                IngredientState[][] sets = (recipe as WorkshopRecipeState)?.ingredients ?? throw new ArgumentException($"no workshop recipe {recipeModel}");
                return sets.SelectMany(s => s).FirstOrDefault(i => i.good.name == good) ?? throw new ArgumentException($"{recipeModel} takes no {good}");
            }

            return recipe ?? throw new ArgumentException($"building {building.Id} has no recipe {recipeModel}");
        }

        if (type.IsEnum)
        {
            return Enum.Parse(type, value.ToString());
        }

        return value.ToObject(type);
    }

    private static IEnumerable<RecipeState> RecipesOf(Building building)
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
}
