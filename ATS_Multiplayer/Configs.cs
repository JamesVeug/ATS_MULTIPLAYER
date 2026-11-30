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
        s_WindowKey = config.Bind("Multiplayer", "Window Key", Key.F8, "Opens and closes the session window (None: only the strip at the top right does).");
        s_TraceLogging = config.Bind("Debug", "Trace Logging", false, "Log every packet and every refused save.");

        if (string.IsNullOrWhiteSpace(s_PlayerId.Value))
        {
            s_PlayerId.Value = Guid.NewGuid().ToString("N");
        }
    }
}
