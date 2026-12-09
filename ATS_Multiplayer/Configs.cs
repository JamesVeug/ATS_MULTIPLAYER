using System;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine.InputSystem;

namespace ATS_Multiplayer;

/// <summary>The mod's settings (BepInEx\config\ATS.Multiplayer.cfg).</summary>
internal static class Configs
{
    private static ConfigEntry<string> s_PlayerName;
    private static ConfigEntry<string> s_PlayerId;
    private static ConfigEntry<string> s_Port;
    private static ConfigEntry<string> s_JoinAddress;
    private static ConfigEntry<Key> s_WindowKey;
    private static ConfigEntry<Key> s_ChatKey;
    private static ConfigEntry<string> s_Avatar;
    private static ConfigEntry<bool> s_ListSession;
    private static ConfigEntry<bool> s_ActionNotices;
    private static ConfigEntry<bool> s_SettlementPointers;
    private static ConfigEntry<bool> s_TraceLogging;
    private static ConfigEntry<bool> s_GuestsControlSpeed;
    private static ConfigEntry<string> s_Picks;
    private static ConfigEntry<string> s_Connection;
    private static ConfigEntry<string> s_RoomName;
    private static ConfigEntry<string> s_JoinRoom;
    private static ConfigEntry<string> s_RoomPassword;

    private static ConfigEntry<string> s_PhotonRegion;
    private static ConfigEntry<string> s_PhotonAppId;

    /// <summary>N-01, N-04, N-06: the Connection setting's choices.</summary>
    public const string ConnectionSteam = "Steam";
    public const string ConnectionPhoton = "Photon";
    public const string ConnectionAddress = "Address";

    /// <summary>
    /// N-04, N-06: the connection the player wants. Steam (the players' default) is used whenever Steam runs in this game, Photon
    /// whenever it has an app id; otherwise the host's address (<see cref="TransportSwitch"/>). Takes effect at once out of a
    /// session.
    /// </summary>
    public static Transport WantedTransport => s_Connection.Value == ConnectionAddress ? Transport.Address
        : s_Connection.Value == ConnectionPhoton ? Transport.Photon
        : Transport.Steam;

    /// <summary>The setting's value for a transport.</summary>
    public static string ConnectionName(Transport transport) => transport switch
    {
        Transport.Steam => ConnectionSteam,
        Transport.Photon => ConnectionPhoton,
        _ => ConnectionAddress,
    };

    /// <summary>
    /// N-06: the Photon Realtime app this mod's sessions run in (the user's, made for Against the Storm, 2026-12-09). Every
    /// player of a session must use the same: the setting Photon App Id overrides it.
    /// </summary>
    private const string DefaultPhotonAppId = "5dacbab4-9185-43ff-bb1c-d7bfe26d7dcc";

    /// <summary>N-06: the Photon app's id: the setting's, or the one built in.</summary>
    public static string PhotonAppId => string.IsNullOrWhiteSpace(s_PhotonAppId.Value) ? DefaultPhotonAppId : s_PhotonAppId.Value.Trim();

    /// <summary>N-06: Photon's regions as the setting's dropdown shows them, and their codes (rooms are per region).</summary>
    public static readonly (string Name, string Code)[] PhotonRegions =
    {
        ("Asia", "asia"), ("Australia", "au"), ("Canada, East", "cae"), ("Europe", "eu"), ("Hong Kong", "hk"), ("India", "in"),
        ("Japan", "jp"), ("Russia", "ru"), ("Russia, East", "rue"), ("South Africa", "za"), ("South America", "sa"),
        ("South Korea", "kr"), ("Turkey", "tr"), ("United Arab Emirates", "uae"), ("USA, East", "us"), ("USA, West", "usw"),
        ("USA, South Central", "ussc"),
    };

    private const string DefaultPhotonRegion = "USA, East";

    /// <summary>N-06: the Photon Region setting: its name, and Photon's code for it.</summary>
    public static string PhotonRegion
    {
        get => PhotonRegions.Any(r => r.Name == s_PhotonRegion.Value) ? s_PhotonRegion.Value : DefaultPhotonRegion;
        set => s_PhotonRegion.Value = value;
    }

    public static string PhotonRegionCode => PhotonRegions.First(r => r.Name == PhotonRegion).Code;

    /// <summary>The Picks setting's choices, as the Mods tab's dropdown shows them (the user, 2026-12-01).</summary>
    public const string PicksVote = "Majority vote (host breaks ties)";
    public const string PicksHost = "Only the host";
    public const string PicksAnyone = "Anyone";

    /// <summary>P-07: the player's avatar (a key of <see cref="Avatars"/>; empty: the default).</summary>
    public static string Avatar
    {
        get => (s_Avatar.Value ?? "").Trim();
        set => s_Avatar.Value = value ?? "";
    }

    public static string PlayerName
    {
        get => string.IsNullOrWhiteSpace(s_PlayerName.Value) ? "Player" : s_PlayerName.Value.Trim();
        set => s_PlayerName.Value = value ?? "";
    }

    /// <summary>This install's player ID: who a player is to the host, whatever name they use.</summary>
    public static string PlayerId
    {
        get => s_PlayerId.Value;
        set => s_PlayerId.Value = value;
    }

    /// <summary>The port to host on, or 0 when the setting is not a port (the Mods tab's field takes any text).</summary>
    public static int Port
    {
        get => int.TryParse(s_Port.Value?.Trim(), out int port) && port is >= 1024 and <= 65535 ? port : 0;
        set => s_Port.Value = value.ToString();
    }

    public static string JoinAddress
    {
        get => s_JoinAddress.Value ?? "";
        set => s_JoinAddress.Value = value ?? "";
    }

    public static Key WindowKey => s_WindowKey.Value;

    /// <summary>P-04: the key that opens the chat's text field in a session.</summary>
    public static Key ChatKey => s_ChatKey.Value;

    /// <summary>N-05: the session this game hosts is in the open sessions' list (Steam: everyone's; the address: the local network's).</summary>
    public static bool ListSession
    {
        get => s_ListSession.Value;
        set => s_ListSession.Value = value;
    }

    /// <summary>P-05: show what the players choose (the host's notices of picks and votes).</summary>
    public static bool ActionNotices => s_ActionNotices.Value;

    /// <summary>B-02: the other players' pointers drawn in a settlement too (on the world map they always are).</summary>
    public static bool SettlementPointers
    {
        get => s_SettlementPointers.Value;
        set => s_SettlementPointers.Value = value;
    }

    /// <summary>V-01, the host's: who chooses the cornerstones, blueprints, newcomers and orders in a session.</summary>
    /// <summary>The Picks setting by its choice's words, or by vote, host or anyone.</summary>
    public static void SetPicks(string value)
    {
        string lower = value.Trim().ToLowerInvariant();
        s_Picks.Value = lower.StartsWith("vote") || lower.StartsWith("majority") ? PicksVote
            : lower.StartsWith("host") || lower.StartsWith("only") ? PicksHost
            : lower.StartsWith("any") ? PicksAnyone
            : throw new ArgumentException("picks: vote, host or anyone");
    }

    public static PickMode Picks => s_Picks.Value switch
    {
        PicksHost => PickMode.HostOnly,
        PicksAnyone => PickMode.Anyone,
        _ => PickMode.Vote,
    };

    public static bool TraceLogging => s_TraceLogging.Value;

    /// <summary>N-02: the name of the room this game hosts on Steam (empty: a random one).</summary>
    public static string RoomName
    {
        get => (s_RoomName.Value ?? "").Trim();
        set => s_RoomName.Value = value ?? "";
    }

    /// <summary>N-02: the name of the host's room this game joins on Steam (the Multiplayer screen's Join field there).</summary>
    public static string JoinRoom
    {
        get => (s_JoinRoom.Value ?? "").Trim();
        set => s_JoinRoom.Value = value ?? "";
    }

    /// <summary>N-02: the session's password: the one the host asks for, the one a guest gives (empty: none).</summary>
    public static string RoomPassword
    {
        get => s_RoomPassword.Value ?? "";
        set => s_RoomPassword.Value = value ?? "";
    }

    /// <summary>The Connection setting: <see cref="ConnectionSteam"/> or <see cref="ConnectionAddress"/>.</summary>
    public static string Connection
    {
        get => s_Connection.Value;
        set => s_Connection.Value = value;
    }

    /// <summary>R-03, the host's: guests may pause the settlement and change its speed (their keys and buttons ask the host).</summary>
    public static bool GuestsControlSpeed
    {
        get => s_GuestsControlSpeed.Value;
        set => s_GuestsControlSpeed.Value = value;
    }

    public static void Bind(ConfigFile config)
    {
        // U-03: the API's Mods tab shows each entry by its key, in the order bound here, with its description as the
        // tooltip; a value range shows as a slider and a list as a dropdown. So: keys a player reads as labels, in the order
        // a player needs them (joining, then hosting, then the host's rules), and no range on the port.
        s_PlayerName = config.Bind("Multiplayer", "Your Name", "Player", "Your name in a session: the others see it beside your pointer and in the player list.");
        s_Avatar = config.Bind("Multiplayer", "Avatar", "", "Your picture in a session, beside your name: picked in the Multiplayer screen (a species or a trader). Empty: a species picture is chosen for you.");
        // N-04: Steam for players (rooms by name, invites and Join Game), the address for local networks and tests. The
        // Multiplayer screen changes it too; when Steam is not running (a copy from another store) the address is used.
        // N-06: Photon, rooms by name through Exit Games' servers, for any copy of the game (no Steam needed, no port opened)
        s_Connection = config.Bind("Multiplayer", "Connection", ConnectionSteam, new ConfigDescription(
            "How the players reach each other. Steam: by the room's name, and Steam friends (invite them, or they use Join Game in Steam's friends list). Photon: by the room's name, through Photon's servers in the Photon Region (any copy of the game, no Steam needed). Address: by the host's address on the network (a local network, or a port open on the host's router). The Multiplayer screen changes it too. When Steam is not running, Steam's choice uses the address.",
            new AcceptableValueList<string>(ConnectionSteam, ConnectionPhoton, ConnectionAddress)));
        s_JoinAddress = config.Bind("Multiplayer", "Host Address", "127.0.0.1:7777", "The address of the host you join: their computer's address on the network, with the port (like 192.168.1.20:7777). The Multiplayer screen starts with it.");
        s_Port = config.Bind("Multiplayer", "Port When Hosting", "7777", "When you host: the port the others join on (a number from 1024 to 65535; open it on your router to play over the internet).");
        s_RoomName = config.Bind("Multiplayer", "Room Name", "", "On Steam or Photon, when you host: your room's name, which the others type to join (empty: a random one, shown when you host).");
        s_JoinRoom = config.Bind("Multiplayer", "Room To Join", "", "On Steam or Photon: the name of the host's room you join. The Multiplayer screen starts with it.");
        s_PhotonRegion = config.Bind("Multiplayer", "Photon Region", DefaultPhotonRegion, new ConfigDescription(
            "On Photon: the region whose server the session runs through. Rooms are per region, so everyone who plays together must pick the same one; one close to all of you gives the best round trip. Changes when you are in no session.",
            new AcceptableValueList<string>(PhotonRegions.Select(r => r.Name).ToArray())));
        s_RoomPassword = config.Bind("Multiplayer", "Room Password", "", "The session's password. When you host: the others must give it to join (empty: anyone with the address or the room's name may join). When you join: the one you give. It is never sent, only a proof of it.");
        s_ListSession = config.Bind("Multiplayer", "List My Session", true, "When you host: your session is in the Multiplayer screen's list of open sessions (on Steam for every player of the mod, on the address for your local network), with your name and whether it has a password. Off: the others join by the room's name or your address only.");
        s_GuestsControlSpeed = config.Bind("Multiplayer", "Guests May Pause", false, "When you host: the other players may pause the settlement and change its speed too.");
        s_Picks = config.Bind("Multiplayer", "Picks", PicksVote, new ConfigDescription(
            "When you host: who chooses the cornerstones, blueprints, newcomers and orders. A majority vote of every player (your vote breaks a tie), you alone, or anyone (the first to choose).",
            new AcceptableValueList<string>(PicksVote, PicksHost, PicksAnyone)));
        s_WindowKey = config.Bind("Multiplayer", "Players Key", Key.F8, "Opens the Players menu in a session: every player, where they are, and (when you host) Kick.");
        s_ChatKey = config.Bind("Multiplayer", "Chat Key", Key.Enter, "Opens the chat in a session: type a line for the other players, Enter sends it, Esc closes.");
        // The user, 2026-12-08: what the players choose only (it was every action: "Action Notices")
        s_SettlementPointers = config.Bind("Multiplayer", "Pointers In Settlements", false, "In a settlement: show the other players' pointers with their names. Their plans, harvest circles and selections show either way, and on the world map their pointers always do.");
        s_ActionNotices = config.Bind("Multiplayer", "Pick Notices", true, "In a session: say in the chat and the news what the players choose: cornerstones, blueprints, newcomers and orders (a vote's opening and result are always said).");
        s_PhotonAppId = config.Bind("Multiplayer", "Photon App Id", "", "On Photon, advanced: your own Photon Realtime app's id (from Photon's dashboard). Empty: the one built into the mod, which every player shares. Everyone in a session must use the same. Changes when you are in no session.");
        s_TraceLogging = config.Bind("Debug", "Trace Logging", false, "For a bug report: log every message between the games.");

        // Who a player is to the host, whatever name they use: kept in a file of its own, out of the Mods tab (nothing to set)
        ConfigFile identity = new ConfigFile(Path.Combine(Paths.ConfigPath, "ATS.Multiplayer.Identity.cfg"), true);
        s_PlayerId = identity.Bind("Identity", "Player Id", "", "This install's player ID. Made on the first start; leave it as it is.");
        if (string.IsNullOrWhiteSpace(s_PlayerId.Value))
        {
            s_PlayerId.Value = Guid.NewGuid().ToString("N");
        }
    }
}
