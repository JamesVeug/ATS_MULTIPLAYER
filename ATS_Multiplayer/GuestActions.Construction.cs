using System.Collections.Generic;
using System.Linq;
using ATS_Multiplayer.Services;
using Eremite;
using Eremite.Buildings;
using Eremite.Controller;
using Eremite.MapObjects;
using Eremite.Model;
using Eremite.Services;
using Eremite.View.HUD;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// C-02 and C-03: building on a guest. The guest's placing works as always up to the click: then the building's model,
/// field, rotation and mirroring go to the host, whose game places it with its own code (the build menu's request once
/// the world is clicked), and the guest's plan stays as a ghost until the site comes (<see cref="GuestGhosts"/>). Roads
/// and farm fields go as the list of fields a drag laid; a removal's question is asked on the asker's game and only the
/// removal itself asked of the host; a move ends on the guest with its copy as the ghost and the original back in place
/// until the host has moved it; a turn or mirroring in place and a site's priority are asked as they are.
/// </summary>
internal static partial class GuestActions
{
    private static IEnumerable<Action> ConstructionActions() => new[]
    {
        // C-02: the build menu's placing (and the harness's build_place) ends in the building's ManualPlacingFinished
        A(typeof(Building), nameof(Building.ManualPlacingFinished), "place a building", null, request: PlaceRequest, stopped: PlaceStopped),

        // C-03: roads and farm fields, a drag's fields at once (the request's Spawn, which the harness's road_place and field_place reach too)
        A(typeof(RoadRequest), "Spawn", "lay roads", null, new[] { typeof(List<Vector2Int>) }, request: GroupRequest),
        A(typeof(FieldRequest), "Spawn", "lay farm fields", null, new[] { typeof(List<Vector2Int>) }, request: GroupRequest),

        // A removal, once the game's question was answered on the guest. Plans and copies are removed by their own code (never placed)
        A(typeof(Building), nameof(Building.Remove), "remove a building", null, new[] { typeof(bool) },
            request: (b, _) => ("remove", new JObject { ["id"] = IdOf(b) }), when: (b, _) => IsPlaced((Building)b)),
        A(typeof(ResourceDeposit), "Deplete", "remove a deposit", null, request: (d, _) => MapObjectRequest("removeDeposit", ((ResourceDeposit)d).Field)),
        A(typeof(Lake), nameof(Lake.Remove), "remove a lake", null, request: (l, _) => MapObjectRequest("removeLake", ((Lake)l).Field)),
        A(typeof(Spring), nameof(Spring.Remove), "remove a spring", null, request: (s, _) => MapObjectRequest("removeSpring", ((Spring)s).Field)),

        // A move: the game's mover runs on the guest (the original lifted, the copy following the pointer) but for its price and its finish
        S("Eremite.Buildings.BuildingMover", "PayForMoving", "pay for a move"),
        S("Eremite.Buildings.BuildingMover", "ResetConstruction", "reset a moved site"),
        A(typeof(BuildingMover), "MoveOriginalToNewLocation", "move a building", null, request: MoveRequest, stopped: MoveStopped),
        A(typeof(BuildingMover), nameof(BuildingMover.RotateBuildingInPlace), "turn a building", null, request: (_, a) => ("rotate", new JObject { ["id"] = IdOf(a[0]) })),
        A(typeof(BuildingMover), nameof(BuildingMover.MirrorBuildingInPlace), "mirror a building", null, request: (_, a) => ("mirror", new JObject { ["id"] = IdOf(a[0]) })),

        // A site's priority, one or every site of its building
        A(typeof(BuildingsService), nameof(BuildingsService.ChangePriorityTo), "change a site's priority", null,
            request: (_, a) => ("priority", new JObject { ["id"] = IdOf(a[0]), ["priority"] = (int)a[1] })),
        A(typeof(BuildingsService), nameof(BuildingsService.ChangeGlobalPriorityTo), "change the sites' priority", null,
            request: (_, a) => ("priority", new JObject { ["id"] = IdOf(a[0]), ["priority"] = (int)a[1], ["all"] = true })),
    };

    /// <summary>A building of the settlement: placed and in the buildings service (not a plan, a mover's copy or a ghost).</summary>
    private static bool IsPlaced(Building building) =>
        building.BuildingState.placed && Services.BuildingsService.Buildings.TryGetValue(building.Id, out Building registered) && registered == building;

    private static (string, JObject) MapObjectRequest(string kind, Vector2Int field) => (kind, new JObject { ["x"] = field.x, ["y"] = field.y });

    private static Vector2Int FieldOf(JObject args) => new(args.Value<int>("x"), args.Value<int>("y"));

    // ---- the guest ----

    private static (string, JObject) PlaceRequest(object plan, object[] _)
    {
        Building building = (Building)plan;
        return ("place", new JObject
        {
            ["model"] = building.ModelName,
            ["x"] = building.Field.x,
            ["y"] = building.Field.y,
            ["rotation"] = building.Rotation,
            ["mirrored"] = building.IsMirrored,
        });
    }

    /// <summary>The plan, not placed: its placing ended as the game ends one it gives up (a camp's area, an extractor's springs put back), kept as the ghost.</summary>
    private static void PlaceStopped(object plan, object[] _, int asked)
    {
        Building building = (Building)plan;
        building.OnPlacingCanceled();
        building.FirePlacingCanceledEvents();
        if (asked > 0)
        {
            building.PlayPlacedSound();
        }

        string model = building.ModelName;
        Vector2Int field = building.Field;
        GuestGhosts.Keep(building, asked, () => Services.BuildingsService.Buildings.Values.Any(b => b.ModelName == model && b.Field == field));
    }

    private static (string, JObject) GroupRequest(object request, object[] args)
    {
        BuildingModel model = ((IBuildingRequest)request).Model;
        List<Vector2Int> fields = (List<Vector2Int>)args[0];
        return ("group", new JObject { ["model"] = model.Name, ["fields"] = new JArray(fields.Select(f => new JArray(f.x, f.y))) });
    }

    private static (string, JObject) MoveRequest(object moverObject, object[] _)
    {
        BuildingMover mover = (BuildingMover)moverObject;
        Building copy = mover.copy;
        return ("move", new JObject
        {
            ["id"] = mover.original.Id,
            ["x"] = copy.Field.x,
            ["y"] = copy.Field.y,
            ["rotation"] = copy.Rotation,
            ["mirrored"] = copy.IsMirrored,
        });
    }

    /// <summary>The mover's copy kept as the ghost where the player put it (its clean-up leaves it: <see cref="Patches.GuestPlacing_Patches"/>); the original goes back in place until the host's move comes.</summary>
    private static void MoveStopped(object moverObject, object[] _, int asked)
    {
        BuildingMover mover = (BuildingMover)moverObject;
        Building copy = mover.copy;
        if (asked == 0 || copy == null)
        {
            return;
        }

        int id = mover.original.Id;
        Vector2Int field = copy.Field;
        int rotation = copy.Rotation;
        GuestGhosts.Keep(copy, asked, () => Services.BuildingsService.Buildings.TryGetValue(id, out Building moved) && moved.Field == field && moved.Rotation == rotation);
    }

    // ---- the host ----

    private static void RegisterConstructionHandlers()
    {
        ActionSyncService.Handle("place", Place);
        ActionSyncService.Handle("group", Group);
        ActionSyncService.Handle("remove", args =>
        {
            Building building = BuildingOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            if (!building.CanBeDestroyed())
            {
                return "that building cannot be removed";
            }

            // As the destruction mode's click does once its question is answered
            MB.SoundsManager.Play3DSoundEffect(MB.Sounds.BuildingDestroyed, building.Position);
            building.Remove(refund: true);
            return null;
        });
        ActionSyncService.Handle("removeDeposit", args =>
        {
            DepositsService deposits = (DepositsService)Services.DepositsService;
            if (!deposits.Deposits.TryGetValue(FieldOf(args), out ResourceDeposit deposit) || !deposit.State.isAvailable)
            {
                return "that deposit is no longer there";
            }

            deposit.Deplete();
            return null;
        });
        ActionSyncService.Handle("removeLake", args =>
        {
            LakesService lakes = (LakesService)Services.LakesService;
            if (!lakes.Lakes.TryGetValue(FieldOf(args), out Lake lake) || !lake.State.isAvailable)
            {
                return "that lake is no longer there";
            }

            lake.Remove();
            return null;
        });
        ActionSyncService.Handle("removeSpring", args =>
        {
            SpringsService springs = (SpringsService)Services.SpringsService;
            if (!springs.Springs.TryGetValue(FieldOf(args), out Spring spring) || !spring.State.isAvailable)
            {
                return "that spring is no longer there";
            }

            spring.Remove();
            return null;
        });
        ActionSyncService.Handle("move", Move);
        ActionSyncService.Handle("rotate", args => InPlace(args, mirror: false));
        ActionSyncService.Handle("mirror", args => InPlace(args, mirror: true));
        ActionSyncService.Handle("priority", args =>
        {
            Building building = BuildingOf(args, out string problem);
            if (problem != null)
            {
                return problem;
            }

            if (!Services.BuildingsService.Constructions.ContainsKey(building.Id))
            {
                return "that is no longer a construction site";
            }

            int priority = args.Value<int>("priority");
            if (args.Value<bool?>("all") == true)
            {
                Services.BuildingsService.ChangeGlobalPriorityTo(building, priority);
            }
            else
            {
                Services.BuildingsService.ChangePriorityTo(building, priority);
            }

            return null;
        });
    }

    /// <summary>
    /// A building a guest placed, as the build menu's request places one once the world is clicked: its plan made (the
    /// game's creator, the host's id), its placing begun (an extractor lifts the springs it stands on), set on the field
    /// with the guest's rotation and mirroring, the game's own check, then the game's ManualPlacingFinished.
    /// </summary>
    private static string Place(JObject args)
    {
        BuildingModel model = GameMB.Settings.GetBuilding(args.Value<string>("model"));
        if (model == null)
        {
            return "the host's game has no such building";
        }

        if (model is RoadModel or FarmfieldModel)
        {
            return Group(new JObject { ["model"] = model.Name, ["fields"] = new JArray { new JArray(args.Value<int>("x"), args.Value<int>("y")) } });
        }

        if (!Services.GameContentService.IsUnlocked(model))
        {
            return "that building is not unlocked in this settlement";
        }

        if (!Services.ConstructionService.CanConstruct(model))
        {
            return "no more of that building can be built";
        }

        int rotation = ((args.Value<int>("rotation") % 4) + 4) % 4;
        Vector2Int field = FieldOf(args);
        Building plan = new BuildingCreator().CreateBuilding(model, rotation);
        plan.SetInitialRotation(rotation, args.Value<bool>("mirrored"));
        plan.OnPlacingStarted();
        plan.FirePlacingEvents();
        plan.transform.position = field.ToWorld();
        plan.SetPosition(plan.transform.position);
        if (!Services.ConstructionService.InBounds(plan, field) || !plan.CanBePlaced())
        {
            plan.OnPlacingCanceled();
            plan.FirePlacingCanceledEvents();
            plan.Remove(refund: false);
            return "it no longer fits there";
        }

        plan.ManualPlacingFinished();
        return null;
    }

    /// <summary>Roads or farm fields a guest laid: the game's own request's Spawn over the drag's fields (its checks: terrain, fog, empty or a road to upgrade).</summary>
    private static string Group(JObject args)
    {
        BuildingModel model = GameMB.Settings.GetBuilding(args.Value<string>("model"));
        if (model == null)
        {
            return "the host's game has no such building";
        }

        if (!Services.GameContentService.IsUnlocked(model))
        {
            return "that is not unlocked in this settlement";
        }

        List<Vector2Int> fields = (args["fields"] as JArray ?? new JArray())
            .OfType<JArray>()
            .Select(f => new Vector2Int(f.Value<int>(0), f.Value<int>(1)))
            .Where(f => Services.MapService.InBounds(f))
            .Distinct()
            .Take(1000)
            .ToList();
        switch (model)
        {
            case RoadModel road:
                new RoadRequest(road, null, null).Spawn(fields);
                return null;
            case FarmfieldModel farmfield:
                new FieldRequest(farmfield, null, null).Spawn(fields);
                return null;
            default:
                return "that is neither a road nor a farm field";
        }
    }

    /// <summary>
    /// A building a guest moved, as the game's mover moves it once the world is clicked (without its mode, which is the
    /// host player's own): the move paid for and the original lifted, a copy set on the field with the guest's rotation,
    /// the game's own check, then the mover's finish (the original set on its new field, its workers sent back to work, a
    /// site's construction reset where the game resets it), or its cancel (refunded, the original back where it was).
    /// </summary>
    private static string Move(JObject args)
    {
        Building building = BuildingOf(args, out string problem);
        if (problem != null)
        {
            return problem;
        }

        if (building.BuildingState.lifted)
        {
            return "that building is being moved on the host's game";
        }

        if (!Services.ConstructionService.CanBeMoved(building))
        {
            return "that building cannot be moved";
        }

        if (!Services.ConstructionService.CanAffordMove(building))
        {
            return "the storage lacks the moving cost";
        }

        Vector2Int field = FieldOf(args);
        int rotation = ((args.Value<int>("rotation") % 4) + 4) % 4;
        BuildingMover mover = new BuildingMover();
        mover.PayForMoving(building);
        mover.PrepareOriginal(building);
        mover.PrepareCopy();
        mover.DispatchStartEvent();

        Building copy = mover.copy;
        copy.SetInitialRotation(rotation, args.Value<bool>("mirrored"));
        copy.OnPlacingStarted();
        copy.FirePlacingEvents();
        copy.transform.position = field.ToWorld();
        copy.SetPosition(copy.transform.position);
        if (!Services.ConstructionService.InBounds(copy, field) || !copy.CanBePlaced())
        {
            copy.OnPlacingCanceled();
            copy.FirePlacingCanceledEvents();
            mover.completed = true;
            mover.RefundMoving(building);
            mover.DispatchCanceledEvent();
            mover.Dispose();
            return "it does not fit there";
        }

        mover.completed = true;
        mover.MoveOriginalToNewLocation();
        mover.DispatchFinishedEvent();
        mover.ResetConstruction();
        mover.Dispose();
        return null;
    }

    /// <summary>A turn or mirroring in place, after the checks of the game's key for it.</summary>
    private static string InPlace(JObject args, bool mirror)
    {
        Building building = BuildingOf(args, out string problem);
        if (problem != null)
        {
            return problem;
        }

        BuildingModel model = building.BuildingModel;
        if (mirror ? !model.canRotate || !model.canBeMirrored || !Services.ConstructionService.CanBeMirroredInPlace(building)
                   : !model.canRotate || !Services.ConstructionService.CanBeRotatedInPlace(building))
        {
            return mirror ? "that building cannot be mirrored where it stands" : "that building cannot be turned where it stands";
        }

        if (mirror)
        {
            new BuildingMover().MirrorBuildingInPlace(building);
        }
        else
        {
            new BuildingMover().RotateBuildingInPlace(building);
        }

        return null;
    }
}
