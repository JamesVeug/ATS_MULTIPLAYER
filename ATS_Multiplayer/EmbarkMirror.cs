using System;
using System.Collections.Generic;
using System.Linq;
using Eremite.Controller;
using Eremite.Model;
using Eremite.Model.State;
using Eremite.Services.World;
using Eremite.View.Menu.Pick;
using Eremite.WorldMap;
using Eremite.WorldMap.Controllers;
using Eremite.WorldMap.UI;
using Newtonsoft.Json;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// W-05: the host's embark screen, live and read-only, on every guest. The host's game reads its open screen four times a
/// second (the field, the difficulty, the caravan, the embark goods and effects picked, the town's name) and sends what it
/// shows when that changes, and every few seconds while it is open (<c>EmbarkViewNetworkEvent</c>). A guest on the world map
/// opens the game's own screen for that field (as a click on it does: <c>OnPlayableFieldClicked</c>) and makes the same
/// picks with the screen's own handlers, so it draws them as the host's does; closes it when the host does. On a guest the
/// screen's picks are the host's: a click on one is refused with a line and the host's picks are shown again (its Embark
/// is refused already). The guest may close the screen for itself; it opens again on the host's next field.
/// </summary>
internal static class EmbarkMirror
{
    /// <summary>What the host's embark screen shows.</summary>
    public sealed class View
    {
        public bool open;
        public int x, y, z;
        public string difficulty;
        public int caravan = -1;
        public List<string> effects = new();
        public List<string> goods = new();
        public string town;
        public bool townStatic;

        public string Key() => JsonConvert.SerializeObject(this);
    }

    private const float LookEvery = 0.25f;
    private const float KeepAliveEvery = 3f;

    // The host
    private static float s_NextLook;
    private static float s_SentAt = -10f;
    private static string s_Sent = "";
    public static int Sent { get; private set; }

    // A guest
    private static View s_Host;
    private static string s_Applied = "";
    private static Vector3Int? s_ClosedHere;
    public static int Applied { get; private set; }
    public static int Refused { get; private set; }

    /// <summary>This mod making the host's picks on a guest's screen (or the screen opening): let through.</summary>
    public static bool Applying { get; private set; }

    private static bool IsGuest => Session.Instance != null && Session.Instance.IsGuest && SessionProfile.Active;

    /// <summary>The embark screen is the host's here: its controls are greyed.</summary>
    public static bool GuestScreen => IsGuest && Session.Instance.InRoom;

    public static void Reset()
    {
        s_Sent = "";
        s_Host = null;
        s_Applied = "";
        s_ClosedHere = null;
    }

    /// <summary>Each frame, from the world service.</summary>
    public static void Tick()
    {
        if (Session.Instance == null || !Session.Instance.InRoom)
        {
            return;
        }

        try
        {
            if (Session.Instance.IsHost)
            {
                HostTick();
            }
            else if (IsGuest)
            {
                GuestTick();
            }
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"[EmbarkMirror] {e}");
        }
    }

    private static EmbarkScreen Screen()
    {
        if (GameState.Current != GameState.Phase.WorldMap || WorldController.Instance?.WorldServices?.Loaded != true)
        {
            return null;
        }

        return Resources.FindObjectsOfTypeAll<EmbarkScreen>().FirstOrDefault(s => s != null && s.gameObject.scene.IsValid());
    }

    // ---- the host ----

    private static void HostTick()
    {
        float now = Time.realtimeSinceStartup;
        if (now < s_NextLook)
        {
            return;
        }

        s_NextLook = now + LookEvery;
        View view = Read(Screen());
        string key = view.Key();
        if (key == s_Sent && (!view.open || now - s_SentAt < KeepAliveEvery))
        {
            return;
        }

        if (Session.Instance.Layer.ActivePlayers.Count < 2)
        {
            s_Sent = key;
            return;
        }

        s_Sent = key;
        s_SentAt = now;
        Sent++;
        Session.Instance.World.SendEmbarkView(key);
    }

    /// <summary>What an embark screen shows now (closed when there is none).</summary>
    public static View Read(EmbarkScreen screen)
    {
        View view = new View();
        if (screen == null || !screen.shown || screen.embarking || screen.field == null)
        {
            return view;
        }

        EmbarkBonusesState bonuses = GameState.Meta.MetaStateService.EmbarkBonuses;
        Vector3Int field = screen.field.CubicPos;
        view.open = true;
        view.x = field.x;
        view.y = field.y;
        view.z = field.z;
        view.difficulty = screen.GetPickedDifficulty()?.Name;
        view.caravan = bonuses.caravans.IndexOf(screen.GetPickedCaravan());
        view.effects = bonuses.rewardsPicked.Select(p => p.name).ToList();
        view.goods = bonuses.goodsPicked.Select(p => p.name + "x" + p.amount).ToList();
        view.town = screen.namePanel.current;
        view.townStatic = screen.namePanel.isStatic;
        return view;
    }

    // ---- a guest ----

    public static void OnHostView(string json)
    {
        try
        {
            s_Host = JsonConvert.DeserializeObject<View>(json);
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"[EmbarkMirror] The host's embark screen could not be read: {e.Message}");
        }
    }

    private static void GuestTick()
    {
        if (s_Host == null)
        {
            return;
        }

        EmbarkScreen screen = Screen();
        if (screen == null)
        {
            s_Applied = ""; // shown again from scratch on the next world map
            return;
        }

        string key = s_Host.Key();
        Vector3Int field = new Vector3Int(s_Host.x, s_Host.y, s_Host.z);
        bool shownHere = screen.shown && !screen.embarking;
        if (!s_Host.open)
        {
            s_ClosedHere = null;
            // B-02: the host embarked: its screen closed as its settlement loads. This one stays until this game loads it too
            // (no glimpse of the world map between)
            if (shownHere && s_Applied.Length > 0 && Session.Instance.Settlement?.HostPhase is GameState.Phase.Loading or GameState.Phase.Game)
            {
                return;
            }

            if (shownHere && s_Applied.Length > 0)
            {
                Plugin.Log.LogInfo("[EmbarkMirror] The host closed the embark screen: closing it here.");
                With(screen.Hide);
            }

            s_Applied = key;
            return;
        }

        // Closed here by this player: not opened again until the host opens another field
        if (!shownHere && s_ClosedHere == field && s_Applied.Length > 0)
        {
            return;
        }

        if (shownHere && s_Applied == key && screen.field?.CubicPos == field)
        {
            return;
        }

        if (!shownHere || screen.field?.CubicPos != field)
        {
            IWorldServices world = WorldController.Instance.WorldServices;
            WorldField target = world.WorldMapService.GetField(field);
            if (target == null)
            {
                return;
            }

            if (shownHere)
            {
                With(screen.Hide);
            }

            Plugin.Log.LogInfo($"[EmbarkMirror] The host's embark screen for {field}: opening it here.");
            s_ClosedHere = null;
            With(() => world.WorldBlackboardService.OnPlayableFieldClicked.OnNext(target));
            if (!screen.shown)
            {
                return; // its own checks kept it shut; tried again on the next change
            }
        }

        With(() => Pick(screen, s_Host));
        Lock(screen);
        Highlight(field);
        s_Applied = key;
        Applied++;
    }

    /// <summary>
    /// The screen's own controls greyed on a guest (their clicks are refused anyway): the Embark button (its interactable
    /// state asked again, answered no by a patch), the difficulty, and the town's name and its dice.
    /// </summary>
    private static void Lock(EmbarkScreen screen)
    {
        try
        {
            screen.pickScreen?.UpdateConfirmButton();
            if (screen.GetDifficultyPicker() is DifficultyPicker picker && picker.dropdown != null)
            {
                picker.dropdown.interactable = false;
            }

            if (screen.namePanel != null)
            {
                if (screen.namePanel.inputField != null)
                {
                    screen.namePanel.inputField.interactable = false;
                }

                if (screen.namePanel.randomButton != null)
                {
                    screen.namePanel.randomButton.interactable = false;
                }
            }
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"[EmbarkMirror] Could not grey the embark screen's controls: {e.Message}");
        }
    }

    /// <summary>The host's field lit as the game lights the field under the pointer (the host's stays lit: its input is locked).</summary>
    private static void Highlight(Vector3Int field)
    {
        try
        {
            WorldFieldsHighlightController highlight = UnityEngine.Object.FindObjectOfType<WorldFieldsHighlightController>();
            highlight?.UpdateHighlight(field);
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"[EmbarkMirror] Could not light the host's field: {e.Message}");
        }
    }

    /// <summary>The guest closed the screen itself.</summary>
    public static void ClosedByPlayer(EmbarkScreen screen)
    {
        if (!Applying && IsGuest && screen.field != null)
        {
            s_ClosedHere = screen.field.CubicPos;
        }
    }

    /// <summary>The host's picks made on this screen with its own handlers, so it draws them as the host's does.</summary>
    private static void Pick(EmbarkScreen screen, View view)
    {
        // The difficulty, as the dropdown would
        if (screen.GetDifficultyPicker() is DifficultyPicker picker && view.difficulty != null && picker.GetPickedDifficulty()?.Name != view.difficulty)
        {
            List<DifficultyModel> difficulties = picker.GetDifficulties();
            DifficultyModel model = difficulties.FirstOrDefault(d => d.Name == view.difficulty);
            if (model != null)
            {
                picker.DifficultyChanged(model);
                picker.dropdown.SetValueWithoutNotify(difficulties.IndexOf(model));
            }
        }

        // The caravan, as its slot's click
        EmbarkBonusesState bonuses = GameState.Meta.MetaStateService.EmbarkBonuses;
        CaravanPickPanel caravans = screen.fieldPanel.caravans;
        if (view.caravan >= 0 && view.caravan < bonuses.caravans.Count && caravans != null)
        {
            EmbarkCaravanState state = bonuses.caravans[view.caravan];
            CaravanPickSlot slot = caravans.slots.FirstOrDefault(s => s != null && s.gameObject.activeSelf && s.GetState() == state);
            if (slot != null)
            {
                caravans.Pick(slot);
            }
        }

        // The embark effects and goods, as their slots' clicks
        BuildingsPickScreen pick = screen.pickScreen;
        foreach (ConditionPickState picked in bonuses.rewardsPicked.Where(p => !view.effects.Contains(p.name)).ToList())
        {
            pick.OnPickedRewardClicked(picked);
        }

        foreach (string name in view.effects.Where(n => bonuses.rewardsPicked.All(p => p.name != n)).ToList())
        {
            ConditionPickState offer = bonuses.effectsOptions.FirstOrDefault(p => p.name == name);
            if (offer != null)
            {
                pick.OnOfferRewardClicked(offer);
            }
        }

        foreach (GoodPickState picked in bonuses.goodsPicked.Where(p => !view.goods.Contains(p.name + "x" + p.amount)).ToList())
        {
            pick.OnPickedGoodClicked(picked);
        }

        foreach (string good in view.goods.Where(n => bonuses.goodsPicked.All(p => p.name + "x" + p.amount != n)).ToList())
        {
            GoodPickState offer = bonuses.goodsOptions.FirstOrDefault(p => p.name + "x" + p.amount == good);
            if (offer != null)
            {
                pick.OnOfferGoodClicked(offer);
            }
        }

        // The town's name
        TownNamePanel townPanel = screen.namePanel;
        if (view.town != null && (townPanel.current != view.town || townPanel.isStatic != view.townStatic))
        {
            townPanel.current = view.town;
            townPanel.isStatic = view.townStatic;
            townPanel.SetUpValue();
        }
    }

    private static void With(Action action)
    {
        bool was = Applying;
        Applying = true;
        try
        {
            action();
        }
        finally
        {
            Applying = was;
        }
    }

    /// <summary>A guest's own click on one of the screen's picks: refused, and the host's shown again.</summary>
    public static bool LetGuestPick(string words)
    {
        if (!IsGuest || Applying)
        {
            return true;
        }

        Refused++;
        GameState.Main?.SoundsManager?.PlayFailedSound();
        Session.Tell($"Only the host can {words}: you see the host's choices.");
        s_Applied = ""; // the host's picks made again on the next frame
        return false;
    }

    public static Dictionary<string, object> Report()
    {
        EmbarkScreen screen = Screen();
        View here = Read(screen);
        return new Dictionary<string, object>
        {
            ["here"] = JsonConvert.DeserializeObject(here.Key()),
            ["host"] = s_Host == null ? null : JsonConvert.DeserializeObject(s_Host.Key()),
            ["same"] = s_Host != null && here.Key() == s_Host.Key(),
            ["sent"] = Sent,
            ["applied"] = Applied,
            ["refused"] = Refused,
            ["closedHere"] = s_ClosedHere?.ToString(),
        };
    }
}
