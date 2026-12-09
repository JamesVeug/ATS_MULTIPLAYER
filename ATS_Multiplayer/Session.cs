using System;
using System.Collections.Generic;
using ATS_Multiplayer.Services;
using Cysharp.Threading.Tasks;
using RealtimeService;
using RealtimeService.Scripts;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// A session as the player sees it: host one, join one, leave. The room, its players and the packets are the shared
/// framework's (<see cref="RealtimeManager"/>); this adds the rules of this game: a session is hosted from the menu or the
/// world map, joined from there too, and a guest's game is on the session's profile (<see cref="SessionProfile"/>) exactly
/// while it is in a room as a guest.
/// </summary>
internal class Session : MonoBehaviour
{
    public static Session Instance { get; private set; }

    private RealtimeConnectionController m_Connection;
    private IRealtimeLayer m_Layer;
    private SessionSyncService m_Sync;
    private WorldSyncService m_World;

    // Since when this game has been on the session's profile with no room and nothing under way
    private float m_StrandedSince = -1f;
    private bool m_ReturningHome;
    private bool m_ReturnFailed;
    private float m_NextTransportCheck;

    // U-03: the name the others have, and a changed one waiting for the typing to stop
    private string m_NameSent;
    private string m_NamePending;
    private float m_NamePendingSince;
    private const float NameSettleSeconds = 0.8f;

    /// <summary>A host or join started here is still running.</summary>
    public bool Busy { get; private set; }

    /// <summary>The last thing the player was told, and when (Time.realtimeSinceStartup).</summary>
    public string Notice { get; private set; } = "";
    public float NoticeAt { get; private set; } = -100f;

    public IRealtimeLayer Layer => m_Layer;
    public SessionSyncService Sync => m_Sync;
    public WorldSyncService World => m_World;
    public SettlementSyncService Settlement { get; private set; }
    public StateSyncService State { get; private set; }
    public ClockSyncService Clock { get; private set; }
    public ActorSyncService Actors { get; private set; }
    public NewsSyncService News { get; private set; }
    public ActionSyncService Actions { get; private set; }
    public PointerSyncService Pointers { get; private set; }
    public RosterService Roster { get; private set; }
    public RealtimeConnectionController Connection => m_Connection;

    public bool InRoom => m_Layer != null && m_Layer.HasJoinedRoom;
    public bool IsHost => InRoom && m_Layer.LocalPlayerIsHost;
    public bool IsGuest => InRoom && !m_Layer.LocalPlayerIsHost;
    public string RoomName => InRoom ? m_Layer.CurrentRoom?.Name : null;

    /// <summary>N-04: the connection in use is Steam.</summary>
    public bool UsingSteam => TransportSwitch.UsingSteam;

    /// <summary>N-06: the connection in use is Photon.</summary>
    public bool UsingPhoton => TransportSwitch.UsingPhoton;

    /// <summary>N-04, N-06: the connection in use finds a room by its name (Steam, Photon), not by the host's address.</summary>
    public bool ByRoomName => TransportSwitch.ByRoomName;

    /// <summary>The connection in use, by name as players read it ("Steam", "Photon").</summary>
    public string TransportName => TransportSwitch.InUse == Transport.Photon ? "Photon" : "Steam";

    /// <summary>
    /// N-04, N-06: the connection the setting would use now: Steam whenever it runs, Photon whenever it has an app id, else the
    /// host's address.
    /// </summary>
    public static Transport TransportWanted()
    {
        Transport wanted = Configs.WantedTransport;
        return wanted == Transport.Steam && !TransportSwitch.SteamRunning ? Transport.Address
            : wanted == Transport.Photon && !TransportSwitch.PhotonAvailable ? Transport.Address
            : wanted;
    }

    /// <summary>
    /// N-04: the connection the setting asks for (<see cref="TransportWanted"/>), made the one in use when nothing is under way:
    /// no room, no host or join running, no recovery, not on or changing to the session's profile. False when it cannot change
    /// now.
    /// </summary>
    public async UniTask<bool> SelectTransport()
    {
        Transport wanted = TransportWanted();
        if (wanted == TransportSwitch.InUse)
        {
            return true;
        }

        if (InRoom || Busy || m_Connection.IsRecovering || SessionProfile.Active || SessionProfile.Changing || m_World.Loading)
        {
            return false;
        }

        return await TransportSwitch.Instance.Select(wanted);
    }

    public void Init(RealtimeManager manager)
    {
        Instance = this;
        m_Connection = manager.GetComponent<RealtimeConnectionController>();
        m_Layer = manager.Layer;
        m_Sync = manager.GetComponent<SessionSyncService>();
        m_World = manager.GetComponent<WorldSyncService>();
        Settlement = manager.GetComponent<SettlementSyncService>();
        State = manager.GetComponent<StateSyncService>();
        Clock = manager.GetComponent<ClockSyncService>();
        Actors = manager.GetComponent<ActorSyncService>();
        News = manager.GetComponent<NewsSyncService>();
        Actions = manager.GetComponent<ActionSyncService>();
        Pointers = manager.GetComponent<PointerSyncService>();
        Roster = manager.GetComponent<RosterService>();
        m_Connection.RoomEndedByHost += _ =>
        {
            Tell("The host ended the session.");
            m_ShowWhyAtHome = true;
        };
        m_Connection.RecoveryStarted += (inRoom, hosted) =>
        {
            if (inRoom && !hosted)
            {
                Tell("Lost the connection to the host: getting back in…");
            }
        };
        m_Connection.RecoveryEnded += (outcome, inRoom, hosted) =>
        {
            if (!inRoom || hosted)
            {
                return;
            }

            switch (outcome)
            {
                case RealtimeConnectionController.RecoveryOutcome.Rejoined:
                    Tell("Back in the host's session.");
                    break;
                case RealtimeConnectionController.RecoveryOutcome.RoomGone:
                    Tell("Lost the connection to the host, and their session has ended.");
                    m_ShowWhyAtHome = true;
                    break;
                case RealtimeConnectionController.RecoveryOutcome.GaveUp:
                    Tell("Lost the connection to the host, and could not get back in.");
                    m_ShowWhyAtHome = true;
                    break;
            }
        };
    }

    // E-03: the session ended under this guest (not by its own Leave): the Multiplayer screen opens at home with why
    private bool m_ShowWhyAtHome;

    public static void Tell(string message)
    {
        Plugin.Log.LogInfo("[Session] " + message);
        if (Instance != null)
        {
            Instance.Notice = message;
            Instance.NoticeAt = Time.realtimeSinceStartup;
        }
    }

    public static void Trace(string message)
    {
        if (Configs.TraceLogging)
        {
            Plugin.Log.LogInfo("[Trace] " + message);
        }
    }

    /// <summary>A guest's game tried what only the host does, after changing its own copy: told, and the host's world read again.</summary>
    public static void GuestTriedHostAction(string message)
    {
        Tell(message);
        Instance?.m_World.Reload();
    }

    private IRealtimePlayerProperties LocalProperties()
    {
        return new PlayerProperties
        {
            Name = Configs.PlayerName,
            UserID = Configs.PlayerId,
            TextColor = Color.white,
        };
    }

    /// <summary>The settings into the transports (the port, the player's details): before a host, a join and the open sessions' list.</summary>
    internal void ApplyConfig()
    {
        RealtimeConfig config = RealtimeManager.Instance.RealtimeConfig;
        config.Port = Configs.Port;
        // N-06: Photon's app and region, read by its layer as it connects (TransportSwitch.FollowPhotonSettings)
        config.AppId = Configs.PhotonAppId;
        config.FixedRegion = Configs.PhotonRegionCode;
        RealtimeManager.Instance.SetRealtimeConfig(config);
        m_Connection.SetPlayerDetails(LocalProperties());
    }

    /// <summary>Why a session cannot be hosted or joined now, or null.</summary>
    public string WhyNot(bool hosting)
    {
        if (Busy)
        {
            return "a host or join is already running";
        }

        if (InRoom)
        {
            return "this game is in a session already: leave it first";
        }

        if (SessionProfile.Active || SessionProfile.Changing)
        {
            return "this game is still leaving the last session";
        }

        if (hosting && TransportWanted() == Transport.Address && Configs.Port == 0)
        {
            return "the setting Port When Hosting is not a number from 1024 to 65535";
        }

        GameState.Phase phase = GameState.Current;
        if (phase is GameState.Phase.Menu or GameState.Phase.WorldMap)
        {
            return null;
        }

        return phase == GameState.Phase.Game
            ? (hosting ? "a session is hosted from the main menu or the world map: Save & Quit, host, then continue the settlement" : "leave your settlement first: a session is joined from the main menu or the world map")
            : $"the game is not ready ({phase})";
    }

    /// <summary>Hosts a session: this game's profile and world map are what every guest sees.</summary>
    public async UniTask<Result> Host()
    {
        string why = WhyNot(hosting: true);
        if (why != null)
        {
            return Result.Failure(-1, why);
        }

        await SelectTransport();
        Busy = true;
        try
        {
            ApplyConfig();
            await TransportSwitch.Instance.FollowPhotonSettings();
            SessionList.ListHostedRoom(); // N-05: in the open sessions' list, or not
            // N-02: on Steam and Photon the room has the host's name for it (or a random one); on the address it is the address
            Result result = await m_Connection.CreateRoom(ByRoomName && Configs.RoomName.Length > 0 ? Configs.RoomName : null, allowRetrying: false);
            Tell(result.Successful
                ? ByRoomName ? $"Hosting room {RoomName} on {TransportName}. Others join with that name." : "Hosting a session. Your address is in the Players menu and the Multiplayer screen."
                : $"Could not host: {result.Message}");
            return result;
        }
        catch (Exception e)
        {
            Plugin.Log.LogError($"Hosting failed: {e}");
            return Result.Failure(-1, e.Message);
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>Joins the session at a host's address, and waits until the host's world map is on screen.</summary>
    public async UniTask<Result> Join(string address)
    {
        string why = WhyNot(hosting: false);
        if (why != null)
        {
            return Result.Failure(-1, why);
        }

        if (string.IsNullOrWhiteSpace(address))
        {
            return Result.Failure(-1, TransportWanted() != Transport.Address ? "give the name of the host's room" : "give the host's address, like 192.168.1.20:7777");
        }

        await SelectTransport();
        Busy = true;
        m_ShowWhyAtHome = false;
        try
        {
            ApplyConfig();
            await TransportSwitch.Instance.FollowPhotonSettings();
            m_Connection.SetRoomToAutoJoin(address.Trim());
            Tell($"Joining {address.Trim()}…");
            Result joined = await m_Connection.JoinRoom(allowRetrying: false);
            if (!joined.Successful)
            {
                Tell($"Could not join: {joined.Message}");
                return joined;
            }

            // The handshake: the host's snapshot, then its world map loads here
            float deadline = Time.realtimeSinceStartup + 400f;
            while (m_Sync.Phase != SessionSyncService.JoinPhase.Synced && m_Sync.Phase != SessionSyncService.JoinPhase.Failed)
            {
                if (!InRoom && m_Sync.Phase == SessionSyncService.JoinPhase.None)
                {
                    Tell("Could not join: the session ended.");
                    return Result.Failure(-1, "the session ended during the join");
                }

                if (Time.realtimeSinceStartup > deadline)
                {
                    Tell("Could not join: the host's world took too long.");
                    await Leave();
                    return Result.Failure(-1, "the join took too long");
                }

                await UniTask.Yield();
            }

            if (m_Sync.Phase == SessionSyncService.JoinPhase.Failed)
            {
                Tell($"Could not join: {m_Sync.FailReason.TrimEnd('.')}.");
                return Result.Failure(-1, m_Sync.FailReason);
            }

            IPlayer host = m_Layer.GetHostPlayer();
            Tell(m_World.HostSettlement.Length > 0
                ? $"Joined {host?.Name}'s session: this is their settlement."
                : $"Joined {host?.Name}'s session: this is their world map.");
            return Result.Success;
        }
        catch (Exception e)
        {
            Plugin.Log.LogError($"Joining failed: {e}");
            return Result.Failure(-1, e.Message);
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>Leaves the session. A guest's game goes back to its own profile (<see cref="Update"/> sees to it).</summary>
    public async UniTask<Result> Leave()
    {
        if (!InRoom)
        {
            return Result.Failure(-1, "this game is in no session");
        }

        bool hosted = IsHost;
        Result result = await m_Connection.LeaveRoom();
        if (result.Successful)
        {
            Tell(hosted ? "The session is closed." : "Left the session.");
        }

        return result;
    }

    /// <summary>
    /// U-05: the host removed this guest. Out of the room as a leave (not a drop: no recovery), then home to the player's own
    /// profile (<see cref="Update"/>), where the Multiplayer screen says why.
    /// </summary>
    public void Removed() => LeaveRemoved().Forget();

    private async UniTaskVoid LeaveRemoved()
    {
        Tell("The host removed you from the session.");
        m_ShowWhyAtHome = true;
        PlayersMenu.CloseIfOpen();
        Result result = await m_Connection.LeaveRoom();
        if (!result.Successful)
        {
            Plugin.Log.LogError($"[Session] Could not leave the session after being removed: {result.Message}");
        }
    }

    private void Update()
    {
        if (m_Layer == null)
        {
            return;
        }

        WatchName();

        // N-04: the connection follows the setting whenever nothing is under way (Steam starts a moment after the mods load)
        if (Time.realtimeSinceStartup >= m_NextTransportCheck)
        {
            m_NextTransportCheck = Time.realtimeSinceStartup + 0.5f;
            SelectTransport().Forget();
        }

        // The session's profile belongs to being a guest in a room. Out of the room with nothing under way (the host
        // left, a join failed after the profile changed, a recovery gave up): back to the player's own profile.
        bool stranded = SessionProfile.Active && !InRoom && !Busy && !m_Connection.IsRecovering && !SessionProfile.Changing && !m_ReturningHome && !m_World.Loading;

        // A join that failed after the host's snapshot but before the profile changed: the player's own DLCs again
        if (!InRoom && !SessionProfile.Active && !SessionProfile.Changing && !m_World.Loading && !m_Connection.IsRecovering)
        {
            DlcCover.End();
        }
        if (InRoom)
        {
            m_ReturnFailed = false;
        }

        if (!stranded || m_ReturnFailed)
        {
            m_StrandedSince = -1f;
            return;
        }

        if (m_StrandedSince < 0f)
        {
            m_StrandedSince = Time.realtimeSinceStartup;
            return;
        }

        // L-03: from the host's settlement too (a guest that left while in it), by way of the main menu
        if (Time.realtimeSinceStartup - m_StrandedSince > 1f && GameState.Current is GameState.Phase.Menu or GameState.Phase.WorldMap or GameState.Phase.Game)
        {
            ReturnHome().Forget();
        }
    }

    /// <summary>
    /// U-03: a name changed in the settings (the Mods tab sets it at every key) reaches the others once the typing stops:
    /// the relay's player details (every game's player list, pointers and chat), and the host's listing.
    /// </summary>
    private void WatchName()
    {
        string name = Configs.PlayerName;
        if (!InRoom || m_NameSent == null)
        {
            m_NameSent = name; // ApplyConfig gives it with the host or join
            m_NamePending = null;
            return;
        }

        if (name == m_NameSent)
        {
            m_NamePending = null;
            return;
        }

        float now = Time.realtimeSinceStartup;
        if (name != m_NamePending)
        {
            m_NamePending = name;
            m_NamePendingSince = now;
            return;
        }

        if (now - m_NamePendingSince < NameSettleSeconds)
        {
            return;
        }

        m_NameSent = name;
        m_NamePending = null;
        m_Connection.SetPlayerDetails(new PlayerProperties { Name = name });
        if (IsHost)
        {
            SessionList.ListHostedRoom();
        }

        Plugin.Log.LogInfo($"[Session] This player's name is now {name}: told to the others.");
    }

    private async UniTaskVoid ReturnHome()
    {
        m_ReturningHome = true;
        try
        {
            Plugin.Log.LogInfo("[Session] No longer in a session: going back to this player's own profile.");
            if (GameState.Current is GameState.Phase.Game or GameState.Phase.WorldMap)
            {
                // Out of the host's settlement or off its world map first: the game changes profile from the main menu only
                // (the world map's views read the profile every frame, which the change destroys); nothing is saved: a
                // guest's game writes no save on the session profile
                await GameState.Main.LoadMenu();
                await SessionProfile.WaitFor(() => GameState.Current == GameState.Phase.Menu, 120f);
            }

            bool home = await SessionProfile.Exit();
            if (home)
            {
                Tell((Notice.Length > 0 && Time.realtimeSinceStartup - NoticeAt < 60f ? Notice + " " : "") + "You are back on your own profile.");
                if (m_ShowWhyAtHome)
                {
                    // E-03: told on the main menu, in the Multiplayer screen's status line (MenuDoor opens it)
                    MultiplayerPopup.ReopenUntil = Time.realtimeSinceStartup + 120f;
                }
            }
            else
            {
                m_ReturnFailed = true;
                Tell("Could not go back to your own profile. Restart the game: nothing of yours was changed.");
            }
        }
        finally
        {
            m_ShowWhyAtHome = false;
            m_ReturningHome = false;
            m_StrandedSince = -1f;
        }
    }

    /// <summary>
    /// A guest's round trip to the host as its game measured and told it ("&lt;1 ms" on a local network, where the transport
    /// reads whole milliseconds); null until one has been told.
    /// </summary>
    public static string PingText(IPlayer player)
    {
        if (player?.Properties == null || !player.Properties.TryGetProperty(PlayerPropertyTypes.Ping, out long ping) || ping < 0)
        {
            return null;
        }

        return ping == 0 ? "<1 ms" : $"{ping} ms";
    }

    /// <summary>The players in the room, the host first.</summary>
    public List<IPlayer> Players()
    {
        List<IPlayer> players = new List<IPlayer>();
        if (InRoom)
        {
            players.AddRange(m_Layer.ActivePlayers);
            players.Sort((a, b) => a.IsHost != b.IsHost ? (a.IsHost ? -1 : 1) : a.ActorID.CompareTo(b.ActorID));
        }

        return players;
    }
}
