using System;
using System.IO;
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
    private static ConfigEntry<bool> s_TraceLogging;
    private static ConfigEntry<bool> s_GuestsControlSpeed;
    private static ConfigEntry<string> s_Picks;

    /// <summary>The Picks setting's choices, as the Mods tab's dropdown shows them (the user, 2026-12-01).</summary>
    public const string PicksVote = "Majority vote (host breaks ties)";
    public const string PicksHost = "Only the host";
    public const string PicksAnyone = "Anyone";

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
        s_JoinAddress = config.Bind("Multiplayer", "Host Address", "127.0.0.1:7777", "The address of the host you join: their computer's address on the network, with the port (like 192.168.1.20:7777). The Multiplayer screen starts with it.");
        s_Port = config.Bind("Multiplayer", "Port When Hosting", "7777", "When you host: the port the others join on (a number from 1024 to 65535; open it on your router to play over the internet).");
        s_GuestsControlSpeed = config.Bind("Multiplayer", "Guests May Pause", false, "When you host: the other players may pause the settlement and change its speed too.");
        s_Picks = config.Bind("Multiplayer", "Picks", PicksVote, new ConfigDescription(
            "When you host: who chooses the cornerstones, blueprints, newcomers and orders. A majority vote of every player (your vote breaks a tie), you alone, or anyone (the first to choose).",
            new AcceptableValueList<string>(PicksVote, PicksHost, PicksAnyone)));
        s_WindowKey = config.Bind("Multiplayer", "Players Key", Key.F8, "Shows and hides the list of players in a session.");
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
