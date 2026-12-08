using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Eremite;
using Eremite.Buildings;
using Eremite.Characters;
using Eremite.Characters.Automatons;
using Eremite.Characters.Npcs;
using Eremite.Characters.Villagers;
using Eremite.Controller;
using Eremite.MapObjects;
using Eremite.Model;
using Eremite.Model.State;
using Eremite.Services;
using UniRx;
using UnityEngine;
using Object = UnityEngine.Object;
using SettlementState = Eremite.Model.State.GameState;

namespace ATS_Multiplayer.StateSync;

/// <summary>
/// What a guest's game makes, changes and removes on screen after the host's state is written into it (R-06, R-07,
/// R-08): the game objects that stand for the state's buildings, trees, deposits, glades and villagers. Made by the
/// game's own restore from the state, as its load makes them; removed by the part of the game's removal that concerns
/// the screen and the services' lists, without what the host's game has already done (refunds, effects, the events the
/// simulation listens to: those go to the views only, <see cref="ViewEvents"/>).
/// </summary>
internal static class GuestObjects
{
    public static int Made { get; private set; }
    public static int Remade { get; private set; }
    public static int Removed { get; private set; }
    public static int Failed { get; private set; }
    public static string LastError { get; private set; } = "";

    /// <summary>A guest's game is making a villager from the host's state: its registration tells the views only.</summary>
    public static bool MakingActor { get; private set; }

    private static IGameServices Services => GameController.Instance.GameServices;

    private static void Fail(string what, Exception e)
    {
        Failed++;
        LastError = $"{what}: {e.Message}";
        Plugin.Log.LogWarning($"Could not {what}: {e}");
    }

    // ---- R-06: buildings ----

    private readonly struct ShownBuilding
    {
        public readonly string Model;
        public readonly Vector2Int Field;
        public readonly int Rotation;
        public readonly bool Mirrored;
        public readonly bool Placed;
        public readonly bool Lifted;
        public readonly bool Finished;
        public readonly bool Sleeping;
        public readonly Dictionary<string, int> Delivered;
        public readonly int[] Workers;
        public readonly int Level;
        public readonly string Expedition;

        public ShownBuilding(BuildingState state, int[] workers = null)
        {
            Level = (state as UpgradableBuildingState)?.level ?? -1;
            Expedition = ExpeditionOf(state);
            Workers = workers != null ? (int[])workers.Clone() : null;
            Model = state.model;
            Field = state.field;
            Rotation = state.rotation;
            Mirrored = state.isMirrored;
            Placed = state.placed;
            Lifted = state.lifted;
            Finished = state.finished;
            Sleeping = state.isSleeping;
            Delivered = state.deliveredGoods?.goods != null ? new Dictionary<string, int>(state.deliveredGoods.goods) : new Dictionary<string, int>();
        }

        /// <summary>A change the building on screen cannot take in place: it is made again from its state.</summary>
        public bool NeedsRemaking(BuildingState now) =>
            now.model != Model || now.field != Field || now.rotation != Rotation || now.isMirrored != Mirrored ||
            now.placed != Placed || now.lifted != Lifted || now.finished != Finished;
    }

    private static readonly FieldInfo[] BuildingLists = typeof(BuildingsState).GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => typeof(IList).IsAssignableFrom(f.FieldType) && f.FieldType.IsGenericType && typeof(BuildingState).IsAssignableFrom(f.FieldType.GetGenericArguments()[0])).ToArray();

    /// <summary>Every building state of the settlement, by id.</summary>
    public static Dictionary<int, BuildingState> BuildingStates(SettlementState state)
    {
        Dictionary<int, BuildingState> all = new Dictionary<int, BuildingState>();
        foreach (FieldInfo list in BuildingLists)
        {
            if (list.GetValue(state.buildings) is IList buildings)
            {
                foreach (BuildingState building in buildings.OfType<BuildingState>())
                {
                    all[building.id] = building;
                }
            }
        }

        return all;
    }

    public static object BeforeBuildings() => Services.BuildingsService.Buildings.ToDictionary(p => p.Key, p => new ShownBuilding(p.Value.BuildingState, (p.Value as ProductionBuilding)?.Workers));

    public static void AfterBuildings(SettlementState state, object beforeObject)
    {
        Dictionary<int, ShownBuilding> before = (Dictionary<int, ShownBuilding>)beforeObject;
        Dictionary<int, BuildingState> now = BuildingStates(state);
        Dictionary<int, Building> shown = new Dictionary<int, Building>(Services.BuildingsService.Buildings);

        foreach (KeyValuePair<int, Building> pair in shown)
        {
            if (!now.ContainsKey(pair.Key))
            {
                Dismantle(pair.Value, before.TryGetValue(pair.Key, out ShownBuilding was) ? was : new ShownBuilding(pair.Value.BuildingState));
                Removed++;
            }
        }

        foreach (KeyValuePair<int, BuildingState> pair in now)
        {
            BuildingState building = pair.Value;
            if (!shown.TryGetValue(pair.Key, out Building onScreen))
            {
                if (!building.lifted && Make(building))
                {
                    Made++;
                }

                continue;
            }

            ShownBuilding was = before.TryGetValue(pair.Key, out ShownBuilding b) ? b : new ShownBuilding(building);
            if (was.NeedsRemaking(building) || !ReferenceEquals(onScreen.BuildingState, building))
            {
                Dismantle(onScreen, was);
                if (!building.lifted && Make(building))
                {
                    Remade++;
                }

                continue;
            }

            if (was.Sleeping != building.isSleeping)
            {
                onScreen.BuildingView.ShowSleeping(building.isSleeping);
                ViewEvents.Set(onScreen.IsSleeping, building.isSleeping);
            }

            RefreshView(onScreen);

            // C-13: an upgrade's look on the building, and a port's expedition, which the port makes from its state when it is set up
            try
            {
                if (onScreen is UpgradableBuilding upgradable && building is UpgradableBuildingState upgraded && upgraded.level != was.Level)
                {
                    upgradable.ShowUpgradesLevel();
                }

                if (onScreen is Port port && ExpeditionOf(building) != was.Expedition)
                {
                    port.RebuildCurrent();
                }
            }
            catch (Exception e)
            {
                Fail($"show the upgrade or expedition of building {building.id}", e);
            }

            // The marker over a building with no workers is redrawn by the game as its workers change, which a guest never does;
            // a glade event's also as its investigation starts and ends (the user, 2026-12-08: a burrow's marker stayed)
            if (onScreen is ProductionBuilding production && (onScreen is Relic || was.Sleeping != building.isSleeping || !SameWorkers(was.Workers, production.Workers)))
            {
                try
                {
                    production.UpdateWorkersIndicator();
                }
                catch (Exception e)
                {
                    Fail($"show the workers of building {building.id}", e);
                }
            }

            if (!building.finished && building.deliveredGoods?.goods != null)
            {
                foreach (KeyValuePair<string, int> good in building.deliveredGoods.goods)
                {
                    if (!was.Delivered.TryGetValue(good.Key, out int amount) || amount != good.Value)
                    {
                        onScreen.BuildingView.ShowGoodDelivered(good.Key, good.Value, building.field, onScreen.Size);
                    }
                }
            }
        }
    }

    /// <summary>C-13: what a port's expedition is made from (its level, how many were done, its seed).</summary>
    private static string ExpeditionOf(BuildingState state) => state is PortState port ? $"{port.expeditionLevel}/{port.finishedExpeditions}/{port.currentSeed}" : null;

    private static readonly Dictionary<Type, MethodInfo[]> s_ViewRefresh = new();

    /// <summary>
    /// The methods a building's own update redraws its look with: <c>UpdateView</c>, and the poro's two (C-13); B-03: the
    /// hearth's shield while a fuel is sacrificed, which only its own sacrifice switch redraws (the game's spelling).
    /// </summary>
    private static readonly string[] ViewRefreshers = { "UpdateView", "UpdateFullView", "UpdateHappyView", "UpdateSacraficeView" };

    /// <summary>
    /// What a building's own update redraws from its state every half second (the hearth's flames and fuel, a house's
    /// residents and hearth status, an institution's look: their <c>UpdateView</c>), which a guest's gates hold back with the
    /// rest of that update: redrawn after each change of the buildings.
    /// </summary>
    private static void RefreshView(Building building)
    {
        Type type = building.GetType();
        if (!s_ViewRefresh.TryGetValue(type, out MethodInfo[] refresh))
        {
            refresh = ViewRefreshers.Select(name => type.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null)).Where(m => m != null).ToArray();
            s_ViewRefresh[type] = refresh;
        }

        if (!building.BuildingState.finished)
        {
            return;
        }

        try
        {
            // R-09: the idle marker over a production building and a workshop's low-water marker, which its own update draws
            if (building is ProductionBuilding production)
            {
                production.ProductionView?.ShowIdleStatus(production.IsIdle);
            }

            if (building is Workshop workshop && workshop.view != null)
            {
                workshop.view.ShowLowWater(!workshop.IsSleeping.Value && workshop.HasLowWater());
            }

            foreach (MethodInfo method in refresh)
            {
                method.Invoke(building, null);
            }
        }
        catch (Exception e)
        {
            Fail($"redraw building {building.Id}", e is TargetInvocationException { InnerException: { } inner } ? inner : e);
        }
    }

    private static bool SameWorkers(int[] a, int[] b) => a == null || b == null ? a == b : a.SequenceEqual(b);

    /// <summary>A building made from its state as the game's load makes it: its model's prefab, restored.</summary>
    private static bool Make(BuildingState state)
    {
        Component instance = null;
        try
        {
            BuildingModel model = GameMB.Settings.GetBuilding(state.model);
            Component prefab = model.GetType().GetField("prefab", BindingFlags.Public | BindingFlags.Instance)?.GetValue(model) as Component
                               ?? throw new InvalidOperationException($"no prefab for {state.model}");
            instance = Object.Instantiate(prefab);
            MethodInfo restore = instance.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                                     .FirstOrDefault(m => m.Name == "Restore" && m.GetParameters().Length == 2 && m.GetParameters()[1].ParameterType.IsInstanceOfType(state))
                                 ?? throw new InvalidOperationException($"no Restore on {instance.GetType().Name}");
            restore.Invoke(instance, new object[] { model, state });
            // The views that redraw as a building is placed (the grass and ore under it hidden, its footprint, the placing dust)
            if (instance is Building building)
            {
                ViewEvents.Raise(Services.GameBlackboardService.BuildingPlaced, building);
            }

            return true;
        }
        catch (Exception e)
        {
            if (instance != null)
            {
                Object.Destroy(instance.gameObject);
            }

            Fail($"make building {state.model} {state.id}", e is TargetInvocationException { InnerException: { } inner } ? inner : e);
            return false;
        }
    }

    /// <summary>
    /// A building taken off the screen and out of the services' lists, as the game's removal does it, without its refund,
    /// its workers' release or its events (the host's game has done those; what they changed comes as state).
    /// </summary>
    private static void Dismantle(Building building, ShownBuilding was)
    {
        try
        {
            ViewEvents.Set(building.IsRemoved, true);
            building.BuildingView.Dispose();
            if (was.Placed && !was.Lifted)
            {
                RemoveFromGridWhereItWas(building, was);
            }

            if (was.Placed)
            {
                building.Unregister();
            }

            BuildingsService buildings = (BuildingsService)Services.BuildingsService;
            buildings.Buildings.Remove(building.Id);
            buildings.UnregisterConstruction(building);
            StorageService storage = (StorageService)Services.StorageService;
            storage.LocalStorages.Remove(building.Id);
            storage.IngredientsStorages.Remove(building.Id);

            // The views that redraw as a building is removed (the grass and ore under it shown again, its footprint), as its removal tells them
            if (was.Finished)
            {
                ViewEvents.Raise(Services.GameBlackboardService.FinishedBuildingRemoved, building);
            }
            else if (was.Placed)
            {
                ViewEvents.Raise(Services.GameBlackboardService.UnfinishedBuildingRemoved, building);
            }
        }
        catch (Exception e)
        {
            Fail($"remove building {building.BuildingState?.model} {building.Id}", e);
        }

        Object.Destroy(building.gameObject);
    }

    /// <summary>
    /// B-03: a building's fields freed where it stood. The grid reads its field, turn and mirroring from its state, which
    /// already holds the host's when it was moved or turned: the old fields stayed taken on a guest (a road could not go
    /// where a moved building had stood) and the new ones were freed.
    /// </summary>
    private static void RemoveFromGridWhereItWas(Building building, ShownBuilding was)
    {
        BuildingState state = building.BuildingState;
        Vector2Int field = state.field;
        int rotation = state.rotation;
        bool mirrored = state.isMirrored;
        state.field = was.Field;
        state.rotation = was.Rotation;
        state.isMirrored = was.Mirrored;
        try
        {
            Services.ConstructionService.RemoveFromGrid(building);
        }
        finally
        {
            state.field = field;
            state.rotation = rotation;
            state.isMirrored = mirrored;
        }
    }

    // ---- R-07: the map ----

    private sealed class ShownMap
    {
        public Dictionary<Vector2Int, bool> Marked;
        public List<GladeState> Glades;
        public HashSet<Vector2Int> DepositsAvailable;
        public HashSet<Vector2Int> LakesAvailable;
        public HashSet<Vector2Int> SpringsAvailable;
    }

    public static object BeforeMap(SettlementState state) => new ShownMap
    {
        Marked = Services.ResourcesService.NaturalResources.ToDictionary(p => p.Key, p => p.Value.State.isMarked),
        Glades = state.world.glades.ToList(),
        DepositsAvailable = new HashSet<Vector2Int>(state.world.resourcesDeposits.Where(p => p.Value.isAvailable).Select(p => p.Key)),
        LakesAvailable = new HashSet<Vector2Int>(state.world.lakes.Where(p => p.Value.isAvailable).Select(p => p.Key)),
        SpringsAvailable = new HashSet<Vector2Int>(state.world.springs.Where(p => p.Value.isAvailable).Select(p => p.Key)),
    };

    public static void AfterMap(SettlementState state, object beforeObject)
    {
        ShownMap before = (ShownMap)beforeObject;
        ResourcesService resources = (ResourcesService)Services.ResourcesService;

        // Trees cut, marked or unmarked
        foreach (KeyValuePair<Vector2Int, NaturalResource> pair in resources.NaturalResources.ToList())
        {
            if (!state.world.naturalResources.TryGetValue(pair.Key, out NaturalResourceState tree))
            {
                RemoveTree(resources, pair.Value);
                continue;
            }

            if (!ReferenceEquals(tree, pair.Value.State))
            {
                pair.Value.State = tree;
            }

            if (before.Marked.TryGetValue(pair.Key, out bool wasMarked) && wasMarked != tree.isMarked)
            {
                if (tree.isMarked)
                {
                    pair.Value.HighlightForHarvest();
                }
                else
                {
                    pair.Value.UnHighlightFromHarvest();
                }
            }
        }

        // Trees new to this game (an effect that grows them)
        foreach (KeyValuePair<Vector2Int, NaturalResourceState> pair in state.world.naturalResources)
        {
            if (!resources.NaturalResources.ContainsKey(pair.Key))
            {
                MakeTree(pair.Value);
            }
        }

        // Deposits used up
        DepositsService deposits = (DepositsService)Services.DepositsService;
        foreach (KeyValuePair<Vector2Int, ResourceDeposit> pair in deposits.Deposits.ToList())
        {
            if (!state.world.resourcesDeposits.ContainsKey(pair.Key))
            {
                try
                {
                    ViewEvents.Set(pair.Value.IsRemoved, true);
                    deposits.UnregisterDeposit(pair.Value);
                    Removed++;
                }
                catch (Exception e)
                {
                    Fail($"remove deposit at {pair.Key}", e);
                }

                Object.Destroy(pair.Value.gameObject);
            }
        }

        // Lakes, springs and ore used up: off the grid and the services' lists, as their removal does it, without its events
        LakesService lakes = (LakesService)Services.LakesService;
        foreach (KeyValuePair<Vector2Int, Lake> pair in lakes.Lakes.ToList())
        {
            if (!state.world.lakes.ContainsKey(pair.Key))
            {
                RemoveMapObject($"lake at {pair.Key}", pair.Value.gameObject, () =>
                {
                    ViewEvents.Set(pair.Value.IsRemoved, true);
                    lakes.UnregisterLake(pair.Value);
                });
            }
        }

        SpringsService springs = (SpringsService)Services.SpringsService;
        foreach (KeyValuePair<Vector2Int, Spring> pair in springs.Springs.ToList())
        {
            if (!state.world.springs.ContainsKey(pair.Key))
            {
                RemoveMapObject($"spring at {pair.Key}", pair.Value.gameObject, () => springs.UnregisterSpring(pair.Value));
            }
        }

        OreService ore = (OreService)Services.OreService;
        foreach (KeyValuePair<Vector2Int, Ore> pair in ore.Ore.ToList())
        {
            if (!state.world.ore.ContainsKey(pair.Key))
            {
                RemoveMapObject($"ore at {pair.Key}", pair.Value.gameObject, () => ore.Unregister(pair.Value));
            }
        }

        // Deposits, lakes and springs made available (in an opened glade): shown as the game's unlocking shows them, and put
        // in the service's lists of available ones (the camps' markers and range read them; the game's unlock runs from the
        // glade's event, whose service listeners a guest's view events leave out)
        foreach (KeyValuePair<Vector2Int, ResourceDeposit> pair in deposits.Deposits)
        {
            if (!pair.Value.State.isAvailable)
            {
                continue;
            }

            bool listed = AddAvailable(deposits.AvailableDeposits, pair.Value.Model.GoodName, pair.Value);
            if (listed || !before.DepositsAvailable.Contains(pair.Key))
            {
                pair.Value.View.ShowAvailable(isAvailable: true);
                Unlocked++;
            }
        }

        foreach (KeyValuePair<Vector2Int, Lake> pair in lakes.Lakes)
        {
            if (!pair.Value.State.isAvailable)
            {
                continue;
            }

            bool listed = AddAvailable(lakes.AvailableLakes, pair.Value.Model.GoodName, pair.Value);
            if (listed || !before.LakesAvailable.Contains(pair.Key))
            {
                pair.Value.View.ShowAvailable(isAvailable: true);
                Unlocked++;
            }
        }

        foreach (KeyValuePair<Vector2Int, Spring> pair in springs.Springs)
        {
            if (!pair.Value.State.isAvailable)
            {
                continue;
            }

            bool listed = AddAvailable(springs.AvailableSprings, pair.Value.Model.WaterType, pair.Value);
            if (listed || !before.SpringsAvailable.Contains(pair.Key))
            {
                pair.Value.View.ShowAvailable(isAvailable: true);
                Unlocked++;
            }
        }

        // Glades opened: taken out of the state's list of glades still hidden
        HashSet<GladeState> hidden = new HashSet<GladeState>(state.world.glades);
        foreach (GladeState glade in before.Glades)
        {
            if (!hidden.Contains(glade) || glade.wasDiscovered)
            {
                ShowGladeOpened(glade);
            }
        }
    }

    /// <summary>Puts a map object in its service's list of available ones by its good; true when it was not there.</summary>
    private static bool AddAvailable<T>(Dictionary<string, List<T>> available, string key, T item)
    {
        if (!available.TryGetValue(key, out List<T> list))
        {
            list = new List<T>();
            available.Add(key, list);
        }

        if (list.Contains(item))
        {
            return false;
        }

        list.Add(item);
        return true;
    }

    private static void RemoveMapObject(string what, GameObject gameObject, Action unregister)
    {
        try
        {
            unregister();
            Removed++;
        }
        catch (Exception e)
        {
            Fail($"remove {what}", e);
        }

        Object.Destroy(gameObject);
    }

    private static void RemoveTree(ResourcesService resources, NaturalResource tree)
    {
        try
        {
            Services.MapService.RemoveFromGrid(tree);
            Services.MapService.SetTraversable(tree.Field, traversable: true);
            resources.NaturalResources.Remove(tree.Field);
            if (resources.AvailableResources.TryGetValue(tree.Model.RefGoodName, out List<NaturalResource> available))
            {
                available.Remove(tree);
            }

            resources.LastRemovedResource = tree.Field;
            ViewEvents.Set(tree.IsRemoved, true);
            ViewEvents.Raise(resources.resourceRemovedSubject, tree);
            tree.view.ShowDepleted();
            tree.PlayDepletedSound();
            tree.DestroyResource(tree.depletionAnimLength).Forget();
            Removed++;
        }
        catch (Exception e)
        {
            Fail($"remove tree at {tree.Field}", e);
            Object.Destroy(tree.gameObject);
        }
    }

    private static void MakeTree(NaturalResourceState state)
    {
        try
        {
            NaturalResource[] prefabs = GameMB.Settings.GetNaturalResource(state.model).prefabs;
            NaturalResource prefab = prefabs[state.prefabIndex >= 0 && state.prefabIndex < prefabs.Length ? state.prefabIndex : 0];
            Object.Instantiate(prefab).SetUp(state);
            Made++;
        }
        catch (Exception e)
        {
            Fail($"make tree {state.model} at {state.position}", e);
        }
    }

    /// <summary>A glade the host opened: its fields walkable, and the views (its fog, the forest's shadows, its marker) told.</summary>
    private static void ShowGladeOpened(GladeState glade)
    {
        try
        {
            Services.MapService.SetTraversable(glade.fields, traversable: true);
            ViewEvents.Raise(((GladesService)Services.GladesService).gladeRevealedSubject, glade);
            GladesOpened++;
        }
        catch (Exception e)
        {
            Fail($"open glade {glade.model}", e);
        }
    }

    public static int GladesOpened { get; private set; }

    public static int Unlocked { get; private set; }

    // ---- R-08: villagers and automatons ----

    private readonly struct ShownActor
    {
        public readonly string Profession;
        public readonly bool Alive;
        public readonly Good Carried;
        public readonly string Tasks;

        public ShownActor(ActorState state)
        {
            Profession = state.profession;
            Alive = state.isAlive;
            Carried = state.carriedGood;
            Tasks = TasksOf(state);
        }
    }

    private static string TasksOf(ActorState state) =>
        state.behaviour + ":" + string.Join(",", state.tasksStack.Select(t => $"{t.type}{(t.started ? "s" : "")}{(t.completed ? "c" : "")}"));

    /// <summary>
    /// The villager's brain made again from the task stack the host's state has, as the game's load restores it
    /// (<c>ActorBrain.RestoreStack</c>), so its panel and its worker slot read the host's task: what it is doing, its icon,
    /// its progress. A guest's brain never runs those tasks (R-02's gate); the old ones only drop their subscriptions.
    /// </summary>
    private static void RefreshBrain(Actor actor)
    {
        ActorBrain brain = actor.brain;
        ActorState state = actor.ActorState;
        foreach (ActorTask task in brain.stack)
        {
            task?.Dispose();
        }

        brain.stack.Clear();

        // Set up anew each time: its tasks find their workplace as they are set up (a workshop's production task keeps
        // the workshop), and the villager's workplace may have been made since (R-09)
        brain.behaviour?.Dispose();
        brain.SetUpBehaviour();

        List<ActorTask> tasks = new List<ActorTask>();
        for (int i = 0; i < state.tasksStack.Count; i++)
        {
            tasks.Add(null);
        }

        brain.behaviour.RestoreStack(tasks, state.tasksStack);
        if (tasks.Any(t => t == null))
        {
            // A task its behaviour does not hold: the brain is left without tasks rather than half made
            throw new InvalidOperationException($"its behaviour {state.behaviour} has no task for {string.Join(", ", state.tasksStack.Where((_, i) => tasks[i] == null).Select(t => t.type))}");
        }

        for (int i = tasks.Count - 1; i >= 0; i--)
        {
            brain.stack.Push(tasks[i]);
        }

        // Each task's state injected as the game's load does (from the top), every one tried: when one fails (what it names
        // has not come with its part yet: a tree, a deposit) the brain keeps the tasks under the lowest that failed, never
        // an empty stack the game's views would read the top of (the user, 2026-12-08: a panel's worker slot threw on a guest)
        ActorTaskState[] states = state.tasksStack.ToArray();
        Exception failure = null;
        int lowestFailed = -1;
        for (int i = 0; i < tasks.Count; i++)
        {
            try
            {
                tasks[i].InjectState(states[i]);
            }
            catch (Exception e)
            {
                failure ??= e;
                lowestFailed = i;
            }
        }

        if (failure != null)
        {
            for (int i = 0; i <= lowestFailed && brain.stack.Count > 0; i++)
            {
                brain.stack.Pop()?.Dispose();
            }

            throw failure;
        }

        BrainsRefreshed++;
    }

    public static int BrainsRefreshed { get; private set; }

    /// <summary>
    /// Actors whose brain could not be restored at the last try: tried again at the next write of the actors even
    /// without a new task. Their task can name what another part has not brought yet (a camp's production for the
    /// worker, which comes with the buildings).
    /// </summary>
    private static readonly HashSet<int> s_RetryBrains = new();

    public static int BrainsRetried { get; private set; }

    private static void TryRefreshBrain(Actor actor, string what)
    {
        bool retry = s_RetryBrains.Remove(actor.Id);
        try
        {
            RefreshBrain(actor);
            if (retry)
            {
                BrainsRetried++;
            }
        }
        catch (Exception e)
        {
            if (retry)
            {
                Fail($"restore the tasks of {what} {actor.Id}", e);
                return;
            }

            s_RetryBrains.Add(actor.Id);
            Plugin.Log.LogInfo($"The tasks of {what} {actor.Id} could not be restored yet ({e.GetType().Name}): trying again with the next change.");
        }
    }

    /// <summary>Each automaton's task stack as its brain shows it, before the actors part is written.</summary>
    private static Dictionary<int, string> s_AutomatonTasks = new();

    public static object BeforeActors()
    {
        s_AutomatonTasks = ((AutomatonsService)Services.AutomatonsService).Automatons.ToDictionary(p => p.Key, p => TasksOf(p.Value.ActorState));
        return Services.VillagersService.Villagers.ToDictionary(p => p.Key, p => new ShownActor(p.Value.state));
    }

    public static void AfterActors(SettlementState state, object beforeObject)
    {
        Dictionary<int, ShownActor> before = (Dictionary<int, ShownActor>)beforeObject;
        VillagersService villagers = (VillagersService)Services.VillagersService;
        Dictionary<int, VillagerState> now = state.actors.villagers.ToDictionary(v => v.id);

        foreach (Villager villager in villagers.Villagers.Values.ToList())
        {
            try
            {
                UpdateVillager(villagers, villager, now, before);
            }
            catch (Exception e)
            {
                Fail($"show villager {villager.Id}", e);
            }
        }

        foreach (VillagerState villagerState in now.Values)
        {
            if (!villagers.Villagers.ContainsKey(villagerState.id) && villagerState.isAlive)
            {
                MakeVillager(villagerState);
            }
        }

        AfterAutomatons(state);
        AfterNpcs(state);
    }

    /// <summary>The traders (the game's NPCs): one arrived made from its state and hidden until its first position, one gone removed.</summary>
    private static void AfterNpcs(SettlementState state)
    {
        NpcsService npcs = (NpcsService)Services.NpcsService;
        Dictionary<int, GameNpcState> now = state.actors.npcs.ToDictionary(n => n.id);
        foreach (GameNpc npc in npcs.Npcs.Values.ToList())
        {
            if (!now.ContainsKey(npc.Id))
            {
                try
                {
                    npcs.Npcs.Remove(npc.Id);
                    npc.mainRoutine?.Dispose();
                    npc.navAgent.SetMovementEnabled(isOn: false);
                    Removed++;
                }
                catch (Exception e)
                {
                    Fail($"remove trader {npc.Id}", e);
                }

                Object.Destroy(npc.gameObject);
            }
            else if (!ReferenceEquals(npc.state, now[npc.Id]))
            {
                npc.state = now[npc.Id];
            }
        }

        foreach (GameNpcState npc in now.Values)
        {
            if (!npcs.Npcs.ContainsKey(npc.id) && npc.isAlive)
            {
                try
                {
                    MakingActor = true;
                    GameNpc made = Object.Instantiate(GameMB.Settings.GetNpc(npc.model).prefab);
                    made.Restore(npc);
                    ATS_Multiplayer.Services.ActorSyncService.Show(made, false);
                    Made++;
                }
                catch (Exception e)
                {
                    Fail($"make trader {npc.id} {npc.model}", e);
                }
                finally
                {
                    MakingActor = false;
                }
            }
        }
    }

    private static void UpdateVillager(VillagersService villagers, Villager villager, Dictionary<int, VillagerState> now, Dictionary<int, ShownActor> before)
    {
        {
            if (!now.TryGetValue(villager.Id, out VillagerState villagerState))
            {
                RemoveVillager(villagers, villager);
                return;
            }

            if (!ReferenceEquals(villager.state, villagerState))
            {
                villager.state = villagerState;
            }

            ShownActor was = before.TryGetValue(villager.Id, out ShownActor b) ? b : new ShownActor(villagerState);
            if (was.Profession != villagerState.profession)
            {
                if (was.Profession != null && villagers.Professions.TryGetValue(was.Profession, out List<Villager> old))
                {
                    old.Remove(villager);
                }

                villagers.Professions.AddSafe(villagerState.profession, villager);
                villager.SetUpProfessionModel();
            }

            if (was.Alive && !villagerState.isAlive)
            {
                villager.view.ShowDying(true, null);
            }

            if (villagerState.isAlive && (was.Tasks != TasksOf(villagerState) || s_RetryBrains.Contains(villager.Id)))
            {
                TryRefreshBrain(villager, "villager");
            }

            if (was.Carried.name != villagerState.carriedGood.name || was.Carried.amount != villagerState.carriedGood.amount)
            {
                // The game puts the item away under the good its state names, which is the new one now
                if (villager.carriedItem != null)
                {
                    if (!string.IsNullOrEmpty(was.Carried.name))
                    {
                        Services.ItemsPoolService.ReleaseGood(was.Carried.name, villager.carriedItem);
                    }
                    else
                    {
                        Object.Destroy(villager.carriedItem);
                    }

                    villager.carriedItem = null;
                }

                if (!villagerState.carriedGood.IsNone() && !string.IsNullOrEmpty(villagerState.carriedGood.name))
                {
                    villager.ShowCarring(villagerState.carriedGood);
                }
            }
        }
    }

    private static void AfterAutomatons(SettlementState state)
    {
        AutomatonsService automatons = (AutomatonsService)Services.AutomatonsService;
        Dictionary<int, AutomatonState> machines = state.actors.automatons.ToDictionary(a => a.id);
        foreach (Automaton automaton in automatons.Automatons.Values.ToList())
        {
            if (!machines.ContainsKey(automaton.Id))
            {
                automatons.Automatons.Remove(automaton.Id);
                Object.Destroy(automaton.gameObject);
                Removed++;
            }
        }

        foreach (AutomatonState automaton in machines.Values)
        {
            // R-09: an automaton's brain restored from the host's task stack, as a villager's, so its worker slot reads its task
            if (automatons.Automatons.TryGetValue(automaton.id, out Automaton shown) && automaton.isAlive &&
                ((s_AutomatonTasks.TryGetValue(automaton.id, out string tasks) && tasks != TasksOf(automaton)) || s_RetryBrains.Contains(automaton.id)))
            {
                TryRefreshBrain(shown, "automaton");
            }

            if (!automatons.Automatons.ContainsKey(automaton.id) && automaton.isAlive)
            {
                try
                {
                    MakingActor = true;
                    Automaton made = Object.Instantiate(GameMB.Settings.GetAutomaton(automaton.model).prefab);
                    made.Restore(automaton);
                    ATS_Multiplayer.Services.ActorSyncService.Show(made, false);
                    Made++;
                }
                catch (Exception e)
                {
                    Fail($"make automaton {automaton.id}", e);
                }
                finally
                {
                    MakingActor = false;
                }
            }
        }
    }

    private static void MakeVillager(VillagerState state)
    {
        try
        {
            MakingActor = true;
            Villager villager = Object.Instantiate(GameMB.Settings.GetRace(state.race).GetPrefabFor(state.isMale));
            villager.Restore(state);
            // Hidden until its first position from the host (ActorSyncService)
            ATS_Multiplayer.Services.ActorSyncService.Show(villager, false);
            Made++;
            RevealRace(villager);
        }
        catch (Exception e)
        {
            Fail($"make villager {state.id}", e);
        }
        finally
        {
            MakingActor = false;
        }
    }

    /// <summary>
    /// A species new to the settlement is revealed as the game's arrival reveals it (<c>RacesService.OnNewVillager</c>):
    /// the species bar adds its row on that event.
    /// </summary>
    private static void RevealRace(Villager villager)
    {
        RacesService races = (RacesService)Services.RacesService;
        if (races.IsRevealed(villager.Race))
        {
            return;
        }

        races.RevealedRacesNames.Add(villager.Race);
        races.ReaveledRaces.Add(villager.raceModel);
        ViewEvents.Raise(races.OnRaceRevealed, villager.raceModel);
    }

    /// <summary>A villager's registration, as <c>VillagersService.Register</c> does it, with its events to the views only.</summary>
    public static void RegisterVillager(VillagersService villagers, Villager villager)
    {
        villagers.Villagers[villager.Id] = villager;
        villagers.Races.AddSafe(villager.Race, villager);
        villagers.Professions.AddSafe(villager.Profession, villager);
        ViewEvents.Raise(villagers.villagersChangedSubject, Unit.Default);
    }

    /// <summary>A villager who died or left on the host: out of the lists, the dying shown when it died, and gone.</summary>
    private static void RemoveVillager(VillagersService villagers, Villager villager)
    {
        try
        {
            villagers.Villagers.Remove(villager.Id);
            if (villagers.Races.TryGetValue(villager.Race, out List<Villager> race))
            {
                race.Remove(villager);
            }

            foreach (List<Villager> profession in villagers.Professions.Values)
            {
                profession.Remove(villager);
            }

            ViewEvents.Raise(villagers.villagerRemovedSubject, villager);
            ViewEvents.Raise(villagers.villagersChangedSubject, Unit.Default);
            villager.mainRoutine?.Dispose();
            villager.navAgent.SetMovementEnabled(isOn: false);
            Removed++;
        }
        catch (Exception e)
        {
            Fail($"remove villager {villager.Id}", e);
        }

        bool died = !villager.state.isAlive && villager.state.lossType == VillagerLossType.Death;
        if (died)
        {
            villager.view.ShowDying(true, null);
        }

        Object.Destroy(villager.gameObject, died ? 25f : 0f);
    }

    public static Dictionary<string, object> Report() => new()
    {
        ["made"] = Made,
        ["remade"] = Remade,
        ["removed"] = Removed,
        ["gladesOpened"] = GladesOpened,
        ["unlocked"] = Unlocked,
        ["brainsRefreshed"] = BrainsRefreshed,
        ["brainsRetried"] = BrainsRetried,
        ["brainsWaiting"] = s_RetryBrains.Count,
        ["failed"] = Failed,
        ["lastError"] = LastError,
    };
}
