using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Eremite;
using Eremite.Controller;
using Eremite.Services;
using UniRx;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// R-02: a guest's game decides nothing in the host's settlement. Two games cannot simulate alike (BACKLOG, What the
/// game's code says), so a guest's game shows the state it was given and never steps it: its simulation is off while
/// its views, input and sound go on. docs/SETTLEMENT-SYNC.md has every gate and why.
///
/// The game steps a settlement through subscriptions to its update service (<c>RXService</c>: every frame, every end of
/// frame, intervals and timers), made either by the object that owns the work (a service, a villager, a building) or
/// through the helpers <c>GameService.SetUpUpdate</c> and <c>GameMB.SetUpUpdate</c>. So the one gate is at the
/// subscription: one made for a simulation type (<see cref="IsSimulation"/>) ticks only while <see cref="Off"/> is false;
/// a view's ticks always. A few things step outside that and have gates of their own (<c>GuestSimulation_Patches</c>):
/// the villagers' path following, the id counter, the season.
/// </summary>
internal static class GuestSimulation
{
    /// <summary>TEST AID (<c>guest_gates</c>): false lets a guest's game simulate again, to see what the gates hold back.</summary>
    public static bool Enabled { get; set; } = true;

    private static int s_Frame = -1;
    private static bool s_Off;

    /// <summary>
    /// This game is a guest showing the host's settlement, so its own simulation is off. Any settlement on the session
    /// profile is the host's: a guest's game cannot start one of its own there.
    /// </summary>
    public static bool Off
    {
        get
        {
            // Asked by every gated subscription every frame: worked out once a frame
            if (Time.frameCount != s_Frame)
            {
                s_Frame = Time.frameCount;
                s_Off = Enabled && GameController.IsGameActive && SessionProfile.Active;
            }

            return s_Off;
        }
    }

    // ---- which subscriptions are the simulation's ----

    /// <summary>Namespaces whose types own the settlement's state or step it.</summary>
    private static readonly string[] SimulationNamespaces =
    {
        "Eremite.Services",
        "Eremite.Controller.Effects",
        "Eremite.Controller.Events",
        "Eremite.Controller.Buildings",
        "Eremite.Controller.Villagers",
        "Eremite.Controller.AdoptedTown",
        "Eremite.Characters",
        "Eremite.Buildings",
        "Eremite.Glades",
    };

    /// <summary>Namespaces inside those that are views (their panels, markers and counters).</summary>
    private static readonly string[] ViewNamespaces = { ".UI", ".View", "Eremite.Services.Twitch", "Eremite.Services.World", "Eremite.Services.Monitors" };

    /// <summary>Types in a simulation namespace that are views, input or the app's own: they keep running on a guest.</summary>
    private static readonly HashSet<string> ViewTypes = new()
    {
        // The helpers: what they subscribe is classed by the object that asks (the patches on SetUpUpdate)
        "Eremite.Services.GameService", "Eremite.Services.RXService",
        // The game clock: R-03 runs it at the host's speed, pulled to the host's time (ClockSyncService)
        "Eremite.Services.GameTimeService",
        // Input, the back key, texts, the clock's speed keys (R-03), the app and platform
        "Eremite.Services.InputService", "Eremite.Services.GameInputService", "Eremite.Services.BackableService",
        "Eremite.Services.TextsService", "Eremite.Services.TimeScaleService", "Eremite.Services.AchivsService",
        "Eremite.Services.AnalyticsService", "Eremite.Services.SteamService",
        // Views and input in the settlement's controllers and buildings
        "Eremite.Buildings.BuildingPlanOverlay", "Eremite.Buildings.StriderPathController",
        "Eremite.Controller.Buildings.BuildingsInputController", "Eremite.Controller.Buildings.FishingHutsAreaController",
        "Eremite.Controller.Buildings.GathererHutsAreaController", "Eremite.Controller.Buildings.WorkshopsNetworkController",
        "Eremite.Controller.Villagers.VillagersLeavingSoundController", "Eremite.Glades.Controller.GladesIndicatorsController",
        // They draw a building's footprint and its placing dust as it is placed or removed (told by GuestObjects, C-03)
        "Eremite.Controller.Buildings.BuildingsFootprintsController", "Eremite.Controller.Buildings.BuildingsPlacedEffectsController",
        // Its update only draws the trader's timer bar from the trade state
        "Eremite.Buildings.TradingPost",
        // B-02: a glade's danger or info marker (and its tooltip), hidden when the glade is revealed
        "Eremite.Glades.Controller.GladeMarker",
    };

    private static readonly Dictionary<Type, bool> s_Classified = new();
    private static readonly Dictionary<string, int> s_Gated = new();
    private static readonly HashSet<string> s_Running = new();

    /// <summary>Whether a type's updates are the simulation's (gated on a guest) or a view's.</summary>
    public static bool IsSimulation(Type type)
    {
        if (type == null)
        {
            return false;
        }

        // A lambda's or an iterator's class is nested in the type that wrote it
        while (type.DeclaringType != null)
        {
            type = type.DeclaringType;
        }

        if (s_Classified.TryGetValue(type, out bool simulation))
        {
            return simulation;
        }

        string name = type.FullName ?? "";
        string ns = type.Namespace ?? "";
        simulation = !ViewTypes.Contains(name) &&
                     SimulationNamespaces.Any(n => ns == n || ns.StartsWith(n + ".", StringComparison.Ordinal)) &&
                     !ViewNamespaces.Any(v => ns.Contains(v));
        s_Classified[type] = simulation;
        return simulation;
    }

    /// <summary>The subscription's ticks, held back while a guest's simulation is off when <paramref name="owner"/> is a simulation type.</summary>
    public static IObservable<T> Gate<T>(Type owner, IObservable<T> source, string how)
    {
        if (!IsSimulation(owner))
        {
            if (owner != null)
            {
                s_Running.Add(Outer(owner).FullName + " " + how);
            }

            return source;
        }

        Count(owner, how);
        return source.Where(_ => !Off);
    }

    /// <summary>The update method, skipped while a guest's simulation is off when <paramref name="owner"/> is a simulation type.</summary>
    public static Action Gate(Type owner, Action update, string how)
    {
        if (update == null || !IsSimulation(owner))
        {
            if (owner != null)
            {
                s_Running.Add(Outer(owner).FullName + " " + how);
            }

            return update;
        }

        Count(owner, how);
        return () =>
        {
            if (!Off)
            {
                update();
            }
        };
    }

    private static void Count(Type owner, string how)
    {
        string key = Outer(owner).FullName + " " + how;
        s_Gated[key] = s_Gated.TryGetValue(key, out int count) ? count + 1 : 1;
    }

    private static Type Outer(Type type)
    {
        while (type.DeclaringType != null)
        {
            type = type.DeclaringType;
        }

        return type;
    }

    /// <summary>The type whose code asked the update service for a subscription: the first frame outside it, this mod and the libraries.</summary>
    public static Type Caller()
    {
        StackFrame[] frames = new StackTrace(2, false).GetFrames();
        if (frames == null)
        {
            return null;
        }

        foreach (StackFrame frame in frames)
        {
            Type type = frame.GetMethod()?.DeclaringType;
            if (type == null || type == typeof(RXService) || type.Assembly == typeof(GuestSimulation).Assembly)
            {
                continue;
            }

            string ns = type.Namespace ?? "";
            if (ns.StartsWith("UniRx", StringComparison.Ordinal) || ns.StartsWith("System", StringComparison.Ordinal) ||
                ns.StartsWith("HarmonyLib", StringComparison.Ordinal) || ns.StartsWith("MonoMod", StringComparison.Ordinal))
            {
                continue;
            }

            return type;
        }

        return null;
    }

    // ---- the ids a guest's game makes ----

    // Far above any settlement's own counter: a guest's previews (the build menu's plan, a building being moved) take their
    // ids from here, never from the state's engine.lastId, which only the host advances
    private const int FirstGuestId = 1_500_000_000;
    private static int s_NextGuestId = FirstGuestId;

    public static int GuestIdsGiven => s_NextGuestId - FirstGuestId;

    public static int NextGuestId() => s_NextGuestId++;

    // ---- the report ----

    public static int SeasonChangesSkipped { get; set; }

    public static Dictionary<string, object> Report(bool detail) => new()
    {
        ["enabled"] = Enabled,
        ["off"] = Off,
        ["gatedSubscriptions"] = s_Gated.Values.Sum(),
        ["gatedTypes"] = s_Gated.Keys.Select(k => k.Split(' ')[0]).Distinct().Count(),
        ["guestIdsGiven"] = GuestIdsGiven,
        ["seasonChangesSkipped"] = SeasonChangesSkipped,
        ["gated"] = detail ? s_Gated.OrderBy(p => p.Key).ToDictionary(p => p.Key, p => (object)p.Value) : null,
        ["running"] = detail ? s_Running.OrderBy(s => s).ToList() : null,
    };
}
