using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using Eremite;
using Eremite.View;
using Eremite.View.Popups;
using RealtimeService.Scripts;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// N-03: a friend's invite or Join Game in Steam, taken wherever the player is. The Steam layer
/// (the library's <c>SteamworksNetLayer/SteamworksNet/SteamService.Friends.cs</c>, through <see cref="TransportSwitch"/>) turns each into a room's name; this decides
/// what the player sees:
/// <list type="bullet">
/// <item><b>On the main menu</b> (also when Steam started the game for it): the connection changes to Steam, the Multiplayer
/// screen opens with the friend's room filled in and joins it, as its Join does; a room with a password asks for it there,
/// as any join does.</item>
/// <item><b>On the world map, out of any session</b>: joined from there, as a join from the world map always is (accepting in
/// Steam was the player's yes).</item>
/// <item><b>In a settlement, or in a session</b> (hosting, or a guest of another room): asked first with the game's own
/// question popup. Yes: out of the session, the settlement saved and left as the game menu's Save &amp; Quit does, then the
/// join goes on from the main menu or the world map as above.</item>
/// <item>A request that failed (the room closed, another version of the mod, this Steam account's own room) is told: in the
/// Multiplayer screen's status line on the menu, elsewhere in the question popup.</item>
/// </list>
/// Invites are sent from the Players menu's <b>Invite Steam friends</b> (Steam's own dialog).
/// </summary>
internal class FriendJoins : MonoBehaviour
{
    // How long a request waits for this game to be free to join (the main menu after a Save & Quit, a leave, a start)
    private const float WaitSeconds = 240f;

    private static FriendJoinRequest s_Waiting;
    private static float s_WaitingSince;
    private static FriendJoinRequest s_Asking;
    private static int s_Requests;
    private static int s_Joins;
    private static string s_LastQuestion = "";

    // A failure that came while the game was starting or loading: told once the main menu or a scene is up
    private static string s_FailLater;
    private static readonly List<string> s_Log = new();

    private float m_Next;

    private void Update()
    {
        if (Time.realtimeSinceStartup < m_Next)
        {
            return;
        }

        m_Next = Time.realtimeSinceStartup + 0.25f;
        try
        {
            FriendJoinRequest request = TransportSwitch.Instance?.TakeJoinRequest();
            if (request != null)
            {
                s_Requests++;
                Take(request);
            }

            if (s_Waiting != null)
            {
                TryJoin();
            }

            if (s_FailLater != null && GameState.Current is GameState.Phase.Menu or GameState.Phase.WorldMap or GameState.Phase.Game
                && (GameState.Current != GameState.Phase.Menu || MenuDoor.CardShown))
            {
                string text = s_FailLater;
                s_FailLater = null;
                Fail(text);
            }
        }
        catch (Exception e)
        {
            Plugin.Log.LogError("[FriendJoins] " + e);
        }
    }

    private static string From(FriendJoinRequest request) => string.IsNullOrEmpty(request.FriendName) ? "A friend" : request.FriendName;

    private static string FromInTitle(FriendJoinRequest request) => string.IsNullOrEmpty(request.FriendName) ? "a friend" : request.FriendName;

    private static void Event(string text)
    {
        Plugin.Log.LogInfo("[FriendJoins] " + text);
        s_Log.Add($"{Time.realtimeSinceStartup:0.0}s {text}");
        if (s_Log.Count > 20)
        {
            s_Log.RemoveAt(0);
        }
    }

    private static void Take(FriendJoinRequest request)
    {
        Session session = Session.Instance;
        GameState.Phase phase = GameState.Current;
        Event($"a request to join ({request.Source}) from '{request.FriendName}': " + (request.Error ?? $"room '{request.RoomName}'") + $" (this game: {phase}, {(session.IsHost ? "hosting" : session.IsGuest ? "a guest" : "in no session")})");
        if (request.Error != null)
        {
            Fail($"Could not join {(string.IsNullOrEmpty(request.FriendName) ? "your friend" : request.FriendName)}'s session. {request.Error}");
            return;
        }

        if (session.InRoom && session.RoomName == request.RoomName)
        {
            Event("already in that room");
            return;
        }

        bool free = !session.InRoom && phase is GameState.Phase.Starting or GameState.Phase.Loading or GameState.Phase.Menu or GameState.Phase.WorldMap;
        if (free)
        {
            Wait(request);
            return;
        }

        Ask(request).Forget();
    }

    private static void Wait(FriendJoinRequest request)
    {
        s_Asking = null;
        s_Waiting = request;
        s_WaitingSince = Time.realtimeSinceStartup;
    }

    /// <summary>In a settlement or a session: the game's question popup first.</summary>
    private static async UniTaskVoid Ask(FriendJoinRequest request)
    {
        Session session = Session.Instance;
        bool inSettlement = GameState.Current == GameState.Phase.Game;
        bool tutorial = inSettlement && !session.InRoom && MB.TutorialService != null && MB.TutorialService.IsActive();
        string from = From(request);
        string leaving = session.IsGuest ? "Leave this session and join them?"
            : session.IsHost ? (inSettlement ? "Close your session and join them? Your guests go home, and your settlement is saved." : "Close your session and join them? Your guests go home.")
            : tutorial ? "Leave the tutorial and join them? The tutorial's settlement is not saved."
            : "Save this settlement and join them?";
        string text = $"{from} invited you to their session on Steam.\n{leaving}";

        DecisionPopup popup = MB.BlackboardService?.DecisionPopup.Value;
        if (popup == null)
        {
            // No question popup in this scene: told, and nothing is left
            Event("no question popup to ask with: told instead");
            Session.Tell($"{from} invited you to their session on Steam: leave your settlement and accept again to join.");
            return;
        }

        s_Asking = request;
        s_LastQuestion = text;
        bool yes = await popup.Show($"Join {FromInTitle(request)}?", text);
        if (s_Asking != request)
        {
            return; // a newer request took its place
        }

        s_Asking = null;
        Event(yes ? $"the player goes to join '{request.RoomName}'" : "the player said not now");
        if (!yes)
        {
            return;
        }

        Wait(request);
        await LeaveForJoin();
    }

    /// <summary>Out of the session, and out of a settlement of the player's own by the game's Save &amp; Quit.</summary>
    private static async UniTask LeaveForJoin()
    {
        Session session = Session.Instance;
        bool guest = session.IsGuest;
        if (session.InRoom)
        {
            await session.Leave(); // a guest then goes home by itself (Session.Update), by way of the main menu
        }

        if (!guest && GameState.Current == GameState.Phase.Game)
        {
            // The game menu's Save & Quit, by its own handler (its button's listener is added only once the menu has shown)
            QuitGameButton quit = Resources.FindObjectsOfTypeAll<QuitGameButton>().FirstOrDefault(q => q.gameObject.scene.IsValid());
            if (quit != null)
            {
                Event("the settlement is saved and left as the game menu's Save & Quit does");
                quit.OnClick();
            }
            else
            {
                Event("no Save & Quit button in this scene");
                s_Waiting = null;
                Session.Tell("Could not leave the settlement to join: use Save & Quit, then accept the invitation again.");
            }
        }
    }

    private static void TryJoin()
    {
        Session session = Session.Instance;
        if (Time.realtimeSinceStartup - s_WaitingSince > WaitSeconds)
        {
            Event($"gave up waiting to join '{s_Waiting.RoomName}': this game was not free in time");
            Session.Tell($"Could not join {From(s_Waiting)}'s session: this game was busy. Accept the invitation again.");
            s_Waiting = null;
            return;
        }

        GameState.Phase phase = GameState.Current;
        if (phase is not (GameState.Phase.Menu or GameState.Phase.WorldMap) || session.InRoom || session.Busy || session.Connection.IsRecovering
            || SessionProfile.Active || SessionProfile.Changing || session.World.Loading)
        {
            return; // not yet: a load, a leave or the way home still to come
        }

        if (phase == GameState.Phase.Menu && (!MenuDoor.CardShown || MenuDoor.Instance.Popup == null))
        {
            return; // the menu still settling (the game loads it more than once at its start)
        }

        if (!TransportSwitch.SteamRunning)
        {
            Fail("Could not join your friend's session: Steam is not running in this game.");
            s_Waiting = null;
            return;
        }

        // The friend's room is on Steam: the connection changes to it (the setting with it, as the screen's button does)
        if (!session.UsingSteam)
        {
            Configs.Connection = Configs.ConnectionSteam;
            session.SelectTransport().Forget();
            return; // joined on the next tick, on Steam
        }

        FriendJoinRequest request = s_Waiting;
        s_Waiting = null;
        s_Joins++;
        Configs.JoinRoom = request.RoomName;
        if (phase == GameState.Phase.Menu)
        {
            Event($"joining '{request.RoomName}' from the main menu's Multiplayer screen");
            MenuDoor.Instance.Popup.ShowAndJoin(request.RoomName);
        }
        else
        {
            Event($"joining '{request.RoomName}' from the world map");
            Session.Tell($"Joining {From(request)}'s session…");
            MultiplayerPopup.JoinFromScreen(request.RoomName).Forget();
        }
    }

    private static void Fail(string text)
    {
        if (GameState.Current is not (GameState.Phase.Menu or GameState.Phase.WorldMap or GameState.Phase.Game))
        {
            // Starting (Steam started the game for a friend's room) or loading: nowhere to show it yet
            s_FailLater = text;
            Plugin.Log.LogInfo("[FriendJoins] told once the game is up: " + text);
            return;
        }

        Session.Tell(text);
        if (GameState.Current == GameState.Phase.Menu && MenuDoor.Instance != null && MenuDoor.Instance.Popup != null)
        {
            // The screen's status line shows the session's notice
            if (!MenuDoor.Instance.Popup.Open)
            {
                MenuDoor.Instance.Popup.Show();
            }

            return;
        }

        DecisionPopup popup = MB.BlackboardService?.DecisionPopup.Value;
        if (popup != null)
        {
            s_LastQuestion = text;
            popup.Show("Multiplayer", text).Forget();
        }
    }

    public static Dictionary<string, object> Report() => new()
    {
        ["waiting"] = s_Waiting?.RoomName,
        ["waitingFor"] = s_Waiting != null ? Time.realtimeSinceStartup - s_WaitingSince : 0f,
        ["asking"] = s_Asking?.RoomName,
        ["lastQuestion"] = s_LastQuestion,
        ["requests"] = s_Requests,
        ["joins"] = s_Joins,
        ["events"] = s_Log.ToList(),
    };
}
