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
    private static int s_KeptFrame = -1;
    private static int s_Blocked;

    static GuestGhosts()
    {
        ActionSyncService.Answered += OnAnswered;
    }

    /// <summary>The plan of a request asked (id), kept until <paramref name="arrived"/> holds; with no request (0) removed at once.</summary>
    public static void Keep(Building plan, int request, Func<bool> arrived)
    {
        s_KeptFrame = Time.frameCount;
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

    /// <summary>
    /// B-02: whether a plan may not go where it is on a guest, beyond what the game's grid says: over a ghost (the host's
    /// building will stand there), or in the frame a placing was asked. The build menu starts the next of a repeatable
    /// building (a shelter) at once, in that same frame, while the click still counts: on the host the building just placed
    /// takes its fields, so the next waits for another click; on a guest nothing took them, and the next placed itself,
    /// asked, and started the next, for ever (the guest's game froze).
    /// </summary>
    public static bool Blocks(Building plan)
    {
        if (plan == null || !GuestSimulation.Off || IsGhost(plan))
        {
            return false;
        }

        bool blocked = Time.frameCount == s_KeptFrame || s_Ghosts.Any(g => g.Plan != null && Overlap(g.Plan, plan));
        if (blocked)
        {
            s_Blocked++;
        }

        return blocked;
    }

    private static bool Overlap(Building a, Building b)
    {
        Vector2Int fa = a.Field, sa = a.Size, fb = b.Field, sb = b.Size;
        return fa.x < fb.x + sb.x && fb.x < fa.x + sa.x && fa.y < fb.y + sb.y && fb.y < fa.y + sa.y;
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
        ["blocked"] = s_Blocked,
    };
}
