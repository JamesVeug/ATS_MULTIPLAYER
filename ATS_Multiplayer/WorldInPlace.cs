using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ATS_Multiplayer.Services;
using ATS_Multiplayer.StateSync;
using Eremite.Controller;
using Eremite.Model;
using Eremite.Model.State;
using Eremite.Services;
using Eremite.Services.World;
using Eremite.WorldMap;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UniRx;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// W-02: the host's world map changes on a guest's world map in place. When the host's progress or world changes while
/// both are on the world map (an upgrade bought in the Smoldering City, a modifier reward picked, a deed claimed...), the
/// guest reads the host's files, finds what differs from its own state (<see cref="StateJson.Diff"/>), writes it into the
/// same state objects the world map's services and views hold (<see cref="StateJson.Apply"/>), and tells the views as the
/// game's own change would: the map's refresh (fields, fog, events, modifiers, the caravan, the seals, the calendar), a new
/// town, a new upgrade, the cycle's perks. A new cycle's map, or anything that cannot be written in place, still goes
/// through the main menu as before (<see cref="WorldSyncService"/>).
/// </summary>
internal static class WorldInPlace
{
    public static int Applied { get; private set; }
    public static int Unchanged { get; private set; }
    public static int Reloads { get; private set; }
    public static string LastReloadWhy { get; private set; } = "";
    public static int LastChanges { get; private set; }

    /// <summary>Takes the host's files in place when this guest can; false: they load through the main menu.</summary>
    public static bool TryApply(Dictionary<string, byte[]> files, GameState.Phase hostPhase, string settlement)
    {
        string why = WhyNot(hostPhase, settlement);
        if (why != null)
        {
            Reload(why);
            return false;
        }

        try
        {
            IMetaServices meta = GameState.Meta;
            MetaState metaNow = meta.MetaStateService.State;
            WorldState worldNow = meta.WorldStateService.WorldState;
            MetaState metaHost = Read<MetaState>(files[WorldSyncService.MetaFile]);
            WorldState worldHost = Read<WorldState>(files[WorldSyncService.WorldFile]);
            if (worldHost.seed != worldNow.seed)
            {
                Reload("the host's world is a new cycle's map");
                return false;
            }

            // What the views are told of afterwards
            HashSet<string> upgradesBefore = new HashSet<string>(metaNow.capitalState.unlockedUpgrades);
            HashSet<Vector3Int> townsBefore = new HashSet<Vector3Int>(worldNow.cities.Keys);
            string perksBefore = StateJson.ToToken(worldNow.effects).ToString(Formatting.None);

            int changes = Write(metaNow, metaHost) + Write(worldNow, worldHost);
            LastChanges = changes;
            if (changes == 0)
            {
                Unchanged++;
                Plugin.Log.LogInfo("[WorldInPlace] The host's world changed nothing this game shows.");
                return true;
            }

            TellViews(upgradesBefore, townsBefore, perksBefore);
            Applied++;
            Plugin.Log.LogInfo($"[WorldInPlace] The host's world written in place ({changes} change(s)): no reload.");
            return true;
        }
        catch (Exception e)
        {
            // Half written is put right by the reload
            Plugin.Log.LogWarning($"[WorldInPlace] Could not write the host's world in place: {e}");
            Reload("it could not be written in place: " + e.Message);
            return false;
        }
    }

    /// <summary>Settlements loaded straight from the world map (B-02).</summary>
    public static int DirectLoads { get; private set; }

    /// <summary>
    /// B-02: the host embarked. Its files are written into this game's state as the world map's changes are, and its
    /// settlement then loads from the world map as the game's own embark does: no main menu, no profile change. No view is
    /// told (the map goes). False when they cannot be written: the settlement loads through the main menu as before.
    /// </summary>
    public static bool TryWriteForSettlement(Dictionary<string, byte[]> files)
    {
        if (!SessionProfile.Active || GameState.Current != GameState.Phase.WorldMap)
        {
            return false;
        }

        try
        {
            IMetaServices meta = GameState.Meta;
            MetaState metaHost = Read<MetaState>(files[WorldSyncService.MetaFile]);
            WorldState worldHost = Read<WorldState>(files[WorldSyncService.WorldFile]);
            if (worldHost.seed != meta.WorldStateService.WorldState.seed)
            {
                Reload("the host's world is a new cycle's map");
                return false;
            }

            int changes = Write(meta.MetaStateService.State, metaHost) + Write(meta.WorldStateService.WorldState, worldHost);
            LastChanges = changes;
            DirectLoads++;
            Plugin.Log.LogInfo($"[WorldInPlace] The host's world written in place ({changes} change(s)) before its settlement loads from the world map.");
            return true;
        }
        catch (Exception e)
        {
            // Half written is put right by the profile's reload
            Plugin.Log.LogWarning($"[WorldInPlace] Could not write the host's world in place before its settlement: {e}");
            Reload("it could not be written in place: " + e.Message);
            return false;
        }
    }

    private static string WhyNot(GameState.Phase hostPhase, string settlement)
    {
        if (!SessionProfile.Active)
        {
            return "this game is not on the session's profile yet";
        }

        if (GameState.Current != GameState.Phase.WorldMap)
        {
            return $"this game is not on the world map ({GameState.Current})";
        }

        if (hostPhase != GameState.Phase.WorldMap || settlement.Length > 0)
        {
            return $"the host is {SettlementSyncService.Describe(hostPhase)}";
        }

        IWorldServices world = WorldController.Instance?.WorldServices;
        return world == null || !world.Loaded ? "this game's world map is not loaded" : null;
    }

    private static void Reload(string why)
    {
        Reloads++;
        LastReloadWhy = why;
        Plugin.Log.LogInfo($"[WorldInPlace] The host's world loads through the main menu: {why}.");
    }

    /// <summary>As the game's JsonIO reads a save file.</summary>
    private static T Read<T>(byte[] bytes)
    {
        using JsonTextReader reader = new JsonTextReader(new StreamReader(new MemoryStream(bytes), Encoding.UTF8));
        return (T)new JsonSerializer().Deserialize(reader, typeof(T));
    }

    /// <summary>The host's state written into this game's, member by member: how many values changed.</summary>
    private static int Write<T>(T current, T host)
    {
        JToken diff = StateJson.Diff(StateJson.ToToken(current), StateJson.ToToken(host));
        if (diff == null)
        {
            return 0;
        }

        object written = StateJson.Apply(current, typeof(T), diff);
        if (!ReferenceEquals(written, current))
        {
            throw new InvalidOperationException($"the {typeof(T).Name} was replaced, not written in place");
        }

        return Math.Max(1, diff is JContainer container ? container.Descendants().OfType<JValue>().Count() : 1);
    }

    private static void TellViews(HashSet<string> upgradesBefore, HashSet<Vector3Int> townsBefore, string perksBefore)
    {
        IWorldServices world = WorldController.Instance.WorldServices;
        IMetaServices meta = GameState.Meta;
        WorldState state = meta.WorldStateService.WorldState;

        // A town the host's map has made since (the town's hex; its field's view comes with the refresh)
        foreach (KeyValuePair<Vector3Int, WorldCityState> town in state.cities.Where(c => !townsBefore.Contains(c.Key)))
        {
            Safely("a new town", () => world.WorldBlackboardService.OnNewCity.OnNext(town.Value));
        }

        // The map's own refresh: every field's view and borders, the fog, events, modifiers, the caravan, the seals, the calendar
        Safely("the map's refresh", () => world.WorldBlackboardService.MapDebugRefreshRequested.OnNext(Unit.Default));

        // An upgrade bought in the Smoldering City: its structure, slots, badges and the HUD's buttons
        foreach (string upgrade in meta.MetaStateService.State.capitalState.unlockedUpgrades.Where(u => !upgradesBefore.Contains(u)).ToList())
        {
            CapitalUpgradeModel model = GameState.Main.Settings.GetCapitalUpgrade(upgrade);
            if (model != null)
            {
                Safely("an upgrade", () => world.WorldBlackboardService.CapitalUpgradeUnlocked.OnNext(model));
            }
        }

        // The cycle's perks (a modifier reward picked)
        if (StateJson.ToToken(state.effects).ToString(Formatting.None) != perksBefore && world.CyclePerksService is CyclePerksService perks)
        {
            Safely("the cycle's perks", () => perks.OnPerksChanged.OnNext(Unit.Default));
        }
    }

    private static void Safely(string what, Action tell)
    {
        try
        {
            tell();
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"[WorldInPlace] A view failed on {what}: {e.Message}");
        }
    }

    public static Dictionary<string, object> Report() => new()
    {
        ["applied"] = Applied,
        ["unchanged"] = Unchanged,
        ["reloads"] = Reloads,
        ["lastReloadWhy"] = LastReloadWhy,
        ["lastChanges"] = LastChanges,
        ["directLoads"] = DirectLoads,
    };
}
