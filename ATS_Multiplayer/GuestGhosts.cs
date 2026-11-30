using System;
using System.Collections.Generic;
using System.Linq;
using ATS_Multiplayer.Services;
using Eremite.Buildings;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// C-02, C-03: what a guest sees between its click and the host's answer. A building placed or moved on a guest is asked
/// of the host (<see cref="GuestActions"/>); its plan (the build menu's, or the mover's copy) stays where the player put
/// it, never on the grid nor in the state, until the host's site appears there (written by the state's transport, R-06),
/// the host refuses, or no site comes in time.
/// </summary>
internal static class GuestGhosts
{
    /// <summary>Seconds a ghost waits for its site after the host has done the request.</summary>
    private const float AfterDone = 5f;

    /// <summary>Seconds a ghost waits at most.</summary>
    private const float AtMost = 20f;

    private sealed class Ghost
    {
        public Building Plan;
        public int Request;
        public Func<bool> Arrived;
        public float Since;
        public float DoneAt = -1f;
    }

    private static readonly List<Ghost> s_Ghosts = new();
    private static int s_Kept;
    private static int s_Arrived;
    private static int s_Refused;
    private static int s_Late;

    static GuestGhosts()
    {
        ActionSyncService.Answered += OnAnswered;
    }

    /// <summary>The plan of a request asked (id), kept until <paramref name="arrived"/> holds; with no request (0) removed at once.</summary>
    public static void Keep(Building plan, int request, Func<bool> arrived)
    {
        if (plan == null)
        {
            return;
        }

        if (request == 0)
        {
            Drop(plan);
            return;
        }

        s_Kept++;
        s_Ghosts.Add(new Ghost { Plan = plan, Request = request, Arrived = arrived, Since = Time.unscaledTime });
    }

    /// <summary>A plan kept as a ghost (its own code must not remove it: the mover's clean-up).</summary>
    public static bool IsGhost(Building building) => building != null && s_Ghosts.Any(g => g.Plan == building);

    private static void OnAnswered(int request, bool done, string reason)
    {
        foreach (Ghost ghost in s_Ghosts.Where(g => g.Request == request).ToList())
        {
            if (done)
            {
                ghost.DoneAt = Time.unscaledTime;
            }
            else
            {
                s_Refused++;
                Remove(ghost);
            }
        }
    }

    /// <summary>Every frame on a guest (<see cref="ActionSyncService"/>): a ghost whose site has come, or that waited too long, goes.</summary>
    public static void Update()
    {
        if (s_Ghosts.Count == 0)
        {
            return;
        }

        float now = Time.unscaledTime;
        foreach (Ghost ghost in s_Ghosts.ToList())
        {
            if (ghost.Plan == null)
            {
                s_Ghosts.Remove(ghost);
                continue;
            }

            bool arrived;
            try
            {
                arrived = GuestSimulation.Off && ghost.Arrived();
            }
            catch (Exception)
            {
                arrived = false;
            }

            if (arrived)
            {
                s_Arrived++;
                Remove(ghost);
            }
            else if ((ghost.DoneAt >= 0f && now - ghost.DoneAt > AfterDone) || now - ghost.Since > AtMost || !GuestSimulation.Off)
            {
                s_Late++;
                Remove(ghost);
            }
        }
    }

    private static void Remove(Ghost ghost)
    {
        s_Ghosts.Remove(ghost);
        Drop(ghost.Plan);
    }

    /// <summary>A plan never placed, removed as the build menu removes one it gives up (no refund: nothing was paid).</summary>
    private static void Drop(Building plan)
    {
        if (plan == null || plan.IsRemoved.Value)
        {
            return;
        }

        try
        {
            using (GuestActions.Allowed())
            {
                plan.Remove(refund: false);
            }
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"Could not remove a guest's plan of {plan.ModelName}: {e}");
        }
    }

    public static Dictionary<string, object> Report() => new()
    {
        ["waiting"] = s_Ghosts.Where(g => g.Plan != null).Select(g => $"{g.Plan.ModelName} at {g.Plan.Field.x},{g.Plan.Field.y}").ToList(),
        ["kept"] = s_Kept,
        ["arrived"] = s_Arrived,
        ["refused"] = s_Refused,
        ["late"] = s_Late,
    };
}
