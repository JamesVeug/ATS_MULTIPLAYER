using System.Collections.Generic;
using ATS_Multiplayer.Services;
using Eremite.Controller;
using Eremite.Services;
using Eremite.View.HUD.Result;
using RealtimeService;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// E-01 and E-02: the end of the host's settlement on every game. Only the host's game decides it: a guest's
/// <c>ReputationService</c> never wins or loses (its simulation is the host's, R-02; <c>Patches/SettlementEnd_Patches.cs</c>
/// stops the last two ways), and the host's win or loss reaches a guest as the <c>gameObjectives</c> part (R-04), whose hook
/// tells the guest's views as the game's own result would (<see cref="StateSync.ObjectivesPart"/>). The game's result
/// screen reads that state by itself and shows on the guest with the host's numbers. Its buttons are the host's: on a
/// guest they wait, with a line saying for whom, and follow the host's answer (<see cref="SettlementEndNetworkEvent"/>):
/// keep playing closes the guest's screen as the game's own Continue does; back to the world map is followed by the host's
/// world, which the guest loads once the host is there (<see cref="WorldSyncService"/>). The experience, currencies and
/// rewards the screen adds go to the host's profile: a guest's are added to the session profile's copy of the host's, which
/// is never saved and is read again from the host's files on the world map.
/// </summary>
internal static class SettlementEnd
{
    public enum Choice : byte
    {
        None = 0,
        KeepPlaying = 1,
        WorldMap = 2,
    }

    /// <summary>A guest: the host's last answer, and the settlement it was for.</summary>
    public static Choice HostChoice { get; private set; }
    private static string s_ChoiceKey = "";

    private static readonly Dictionary<string, int> s_Counts = new();

    private static void Count(string what) => s_Counts[what] = s_Counts.TryGetValue(what, out int count) ? count + 1 : 1;

    private static bool IsGuest => Session.Instance != null && Session.Instance.IsGuest && GuestSimulation.Off;

    private static string HostName => Session.Instance?.Layer?.GetHostPlayer()?.Name ?? "the host";

    // ---- the host ----

    /// <summary>The host answered its result screen: the guests follow.</summary>
    public static void HostAnswered(Choice choice)
    {
        if (Session.Instance == null || !Session.Instance.IsHost)
        {
            return;
        }

        string key = SettlementSyncService.SettlementKey() ?? "";
        Count("host " + choice);
        Plugin.Log.LogInfo($"[SettlementEnd] The host's answer to the result screen: {choice}. Telling the guests.");
        SettlementEndNetworkEvent.Broadcast((byte)choice, key);
    }

    // ---- a guest ----

    /// <summary>The host's answer reached this guest.</summary>
    public static void OnHostAnswer(Choice choice, string key)
    {
        string here = SettlementSyncService.SettlementKey() ?? "";
        HostChoice = choice;
        s_ChoiceKey = key;
        Count("guest " + choice);
        if (key != here)
        {
            Plugin.Log.LogInfo($"[SettlementEnd] The host answered its result screen ({choice}) for {key}; this game shows {(here.Length > 0 ? here : "no settlement")}.");
            return;
        }

        GameResultPopup popup = ShownPopup();
        Plugin.Log.LogInfo($"[SettlementEnd] The host answered its result screen: {choice}" + (popup == null ? " (no result screen shown here)." : "."));
        if (popup == null)
        {
            return;
        }

        if (choice == Choice.KeepPlaying)
        {
            Close(popup);
            Session.Tell($"{HostName} plays on in the settlement.");
        }
        else if (choice == Choice.WorldMap)
        {
            Wait(popup);
            Session.Tell($"{HostName} is going back to the world map: you follow.");
        }
    }

    /// <summary>The game's result screen was shown on a guest: its buttons wait for the host.</summary>
    public static void Shown(GameResultPopup popup)
    {
        if (!IsGuest)
        {
            return;
        }

        Count("shown");
        Plugin.Log.LogInfo($"[SettlementEnd] The result screen is shown ({(popup.HasWon() ? "won" : "lost")}): its buttons wait for the host.");
        Wait(popup);
    }

    private static void Wait(GameResultPopup popup)
    {
        bool leaving = HostChoice == Choice.WorldMap && s_ChoiceKey == (SettlementSyncService.SettlementKey() ?? "");
        popup.menuButton.interactable = false;
        popup.continueButton.gameObject.SetActive(false);
        popup.menuButtonText.text = Words.Get(leaving ? Words.ResultHostLeaving : Words.ResultWaiting, HostName);
    }

    /// <summary>As the game's own Continue closes the screen (GameResultPopup.ContinueGame), without its save: the host saves.</summary>
    private static void Close(GameResultPopup popup)
    {
        IGameServices services = GameController.Instance?.GameServices;
        services?.TimeScaleService?.Release(popup);
        GameState.Main?.AppServices?.BackableService?.Unregister(popup);
        popup.Hide();
        popup.Destroy();
        Count("closed");
    }

    /// <summary>The result screen this game shows, or null.</summary>
    public static GameResultPopup ShownPopup()
    {
        if (!GameController.IsGameActive)
        {
            return null;
        }

        foreach (GameResultPopup popup in Object.FindObjectsOfType<GameResultPopup>())
        {
            if (popup != null && popup.isShown)
            {
                return popup;
            }
        }

        return null;
    }

    /// <summary>A guest's player pressed a result button the host answers (the harness's press, or a key).</summary>
    public static void Refused(string what)
    {
        Count("refused " + what);
        Session.Tell($"Only {HostName} can {what}: you follow their choice.");
    }

    public static Dictionary<string, object> Report()
    {
        GameResultPopup popup = ShownPopup();
        Eremite.Model.State.GameObjectivesState objectives = GameController.IsGameActive && GameController.Instance?.GameServices?.Loaded == true
            ? GameController.Instance.GameServices.StateService.GameObjectives
            : null;
        return new Dictionary<string, object>
        {
            ["won"] = objectives?.hasWon,
            ["lost"] = objectives?.hasLost,
            ["finished"] = objectives?.finished,
            ["resultShown"] = popup != null,
            ["menuButton"] = popup == null ? null : new Dictionary<string, object>
            {
                ["text"] = popup.menuButtonText.text,
                ["interactable"] = popup.menuButton.interactable,
            },
            ["continueButton"] = popup?.continueButton.gameObject.activeSelf,
            ["hostChoice"] = HostChoice.ToString(),
            ["hostChoiceFor"] = s_ChoiceKey,
            ["counts"] = new Dictionary<string, int>(s_Counts),
        };
    }
}
