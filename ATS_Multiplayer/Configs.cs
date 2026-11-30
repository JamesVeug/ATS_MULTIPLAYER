using System;
using BepInEx.Configuration;
using UnityEngine.InputSystem;

namespace ATS_Multiplayer;

/// <summary>The mod's settings (BepInEx\config\ATS.Multiplayer.cfg).</summary>
internal static class Configs
{
    private static ConfigEntry<string> s_PlayerName;
    private static ConfigEntry<string> s_PlayerId;
    private static ConfigEntry<int> s_Port;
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

    public static int Port
    {
        get => s_Port.Value;
        set => s_Port.Value = value;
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
        s_PlayerName = config.Bind("Multiplayer", "Player Name", "Player", "Your name in a session.");
        s_PlayerId = config.Bind("Multiplayer", "Player Id", "", "This install's player ID. Made on the first start; leave it as it is.");
        s_Port = config.Bind("Direct", "Port", 7777, new ConfigDescription("The port a session hosted here listens on (UDP).", new AcceptableValueRange<int>(1024, 65535)));
        s_JoinAddress = config.Bind("Direct", "Join Address", "127.0.0.1:7777", "The host's address the session window joins: its address on the network, with the port.");
        s_GuestsControlSpeed = config.Bind("Multiplayer", "Guests May Pause", false, "When you host: the other players may pause the settlement and change its speed too.");
        s_Picks = config.Bind("Multiplayer", "Picks", PicksVote, new ConfigDescription(
            "When you host: who chooses the cornerstones, blueprints, newcomers and orders. A majority vote of every player (your vote breaks a tie), you alone, or anyone (the first to choose).",
            new AcceptableValueList<string>(PicksVote, PicksHost, PicksAnyone)));
        s_WindowKey = config.Bind("Multiplayer", "Window Key", Key.F8, "Opens and closes the session window (None: only the strip at the top right does).");
        s_TraceLogging = config.Bind("Debug", "Trace Logging", false, "Log every packet and every refused save.");

        if (string.IsNullOrWhiteSpace(s_PlayerId.Value))
        {
            s_PlayerId.Value = Guid.NewGuid().ToString("N");
        }
    }
}
