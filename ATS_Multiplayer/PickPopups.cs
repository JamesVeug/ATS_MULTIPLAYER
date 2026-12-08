using System;
using System.Collections.Generic;
using System.Linq;
using Eremite.Controller;
using Eremite.Model;
using Eremite.Model.State;
using Eremite.Services;
using Eremite.View.HUD;
using Eremite.View.Popups;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// V-02 to V-04, the user's 2026-12-08 bugs: an open pick window (the cornerstones', the blueprints', the newcomers') follows
/// the pick it shows, on every game in a session. The game's window reads its pick as it is set up and again only after its
/// own click; in a session the pick is the host's to make, so it changes under the window: a guest's choice is asked of the
/// host (its window redrew the same options at once), another player's choice or a vote's result is applied on the host
/// and comes to the guests as state. Here, when the pick a window was set up for is no longer the pick waiting, the window
/// is set up again for the next one (as the game does after a choice), or closed when none waits.
/// </summary>
internal static class PickPopups
{
    private sealed class Watched<T> where T : Popup
    {
        public T Popup;
        public string Shown;
        public readonly Func<IGameServices, string> Key;
        public readonly Action<T> Refresh;

        public Watched(Func<IGameServices, string> key, Action<T> refresh)
        {
            Key = key;
            Refresh = refresh;
        }

        public T Find()
        {
            if (Popup == null)
            {
                Popup = UnityEngine.Object.FindObjectOfType<T>(true);
            }

            return Popup;
        }
    }

    private static readonly Watched<RewardPickPopup> s_Cornerstones = new(CornerstoneKey, p => p.Rebuild());
    private static readonly Watched<ReputationRewardsPopup> s_Blueprints = new(BlueprintKey, p => p.TryShowingNext());
    private static readonly Watched<NewcomersPopup> s_Newcomers = new(NewcomersKey, RefreshNewcomers);

    private static float s_NextLook;
    public static int Refreshed { get; private set; }
    public static int Closed { get; private set; }
    public static string Last { get; private set; } = "";

    /// <summary>The cornerstone pick waiting, with its options (a reroll changes them), or null.</summary>
    private static string CornerstoneKey(IGameServices game) =>
        game.CornerstonesService.GetCurrentPick() is { } pick ? $"{pick.id}:{string.Join(",", pick.options ?? new List<string>())}" : null;

    /// <summary>The blueprint pick waiting, with its options and how many wait, or null.</summary>
    private static string BlueprintKey(IGameServices game)
    {
        ReputationRewardsService rewards = game.ReputationRewardsService as ReputationRewardsService;
        if (rewards == null || rewards.RewardsToCollect.Value <= 0 || game.StateService.ReputationRewards.currentPick is not { } pick)
        {
            return null;
        }

        return $"{pick.id}:{string.Join(",", pick.options?.Select(o => o.building) ?? Enumerable.Empty<string>())}:{rewards.RewardsToCollect.Value}";
    }

    /// <summary>The newcomers waiting, or null.</summary>
    private static string NewcomersKey(IGameServices game) =>
        game.StateService.Newcomers.current is { Count: > 0 } ? game.StateService.Newcomers.id.ToString() : null;

    private static void RefreshNewcomers(NewcomersPopup popup)
    {
        List<NewcomersGroup> groups = GameController.Instance.GameServices.StateService.Newcomers.current;
        popup.SetUpSlots(groups);
        popup.SetUpPollPanel();
    }

    /// <summary>Every frame (<see cref="Services.ActionSyncService"/>); looks ten times a second in a session's settlement.</summary>
    public static void Update()
    {
        if (GameState.Current != GameState.Phase.Game || Session.Instance == null || !Session.Instance.InRoom)
        {
            s_Cornerstones.Shown = s_Blueprints.Shown = s_Newcomers.Shown = null;
            return;
        }

        float now = Time.unscaledTime;
        if (now < s_NextLook)
        {
            return;
        }

        s_NextLook = now + 0.1f;
        IGameServices game = GameController.Instance?.GameServices;
        if (game == null || !game.Loaded)
        {
            return;
        }

        Follow(s_Cornerstones, game, "cornerstones");
        Follow(s_Blueprints, game, "blueprints");
        Follow(s_Newcomers, game, "newcomers");
    }

    /// <summary>A window set up (shown, or set up again after its own click): the pick it shows now.</summary>
    public static void SetUp(Popup popup)
    {
        IGameServices game = GameController.Instance?.GameServices;
        if (game == null || Session.Instance == null || !Session.Instance.InRoom)
        {
            return;
        }

        try
        {
            switch (popup)
            {
                case RewardPickPopup:
                    s_Cornerstones.Shown = CornerstoneKey(game);
                    break;
                case ReputationRewardsPopup:
                    s_Blueprints.Shown = BlueprintKey(game);
                    break;
                case NewcomersPopup:
                    s_Newcomers.Shown = NewcomersKey(game);
                    break;
            }
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"[PickPopups] {e.Message}");
        }
    }

    private static void Follow<T>(Watched<T> watched, IGameServices game, string what) where T : Popup
    {
        T popup = watched.Find();
        if (popup == null || !popup.IsShown())
        {
            watched.Shown = null;
            return;
        }

        string key;
        try
        {
            key = watched.Key(game);
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"[PickPopups] Could not read the {what} pick: {e.Message}");
            return;
        }

        if (watched.Shown == null)
        {
            watched.Shown = key; // opened since the last look: shows the pick waiting now
            return;
        }

        if (key == watched.Shown)
        {
            return;
        }

        watched.Shown = key;
        try
        {
            if (key == null)
            {
                popup.Hide();
                Closed++;
                Last = $"{what}: closed (chosen)";
            }
            else
            {
                watched.Refresh(popup);
                Refreshed++;
                Last = $"{what}: the next pick";
            }
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"[PickPopups] Could not follow the {what} pick: {e}");
        }
    }

    public static Dictionary<string, object> Report() => new()
    {
        ["refreshed"] = Refreshed,
        ["closed"] = Closed,
        ["last"] = Last,
        ["cornerstones"] = s_Cornerstones.Shown,
        ["blueprints"] = s_Blueprints.Shown,
        ["newcomers"] = s_Newcomers.Shown,
    };
}
