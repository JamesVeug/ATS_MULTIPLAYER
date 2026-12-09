using System;
using System.Collections.Generic;
using ATS_Multiplayer.Services;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using RealtimeService;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// Multiplayer for Against the Storm. One settlement every player acts on is the goal; the world map is shown to every
/// player and controlled by the host. See ATS_Multiplayer/CLAUDE.md and docs/BACKLOG.md.
/// </summary>
[BepInPlugin(PLUGIN_GUID, PLUGIN_NAME, PLUGIN_VERSION)]
[BepInDependency("API", BepInDependency.DependencyFlags.HardDependency)]
public class Plugin : BaseUnityPlugin
{
    public const string PLUGIN_GUID = "ATS.Multiplayer";
    public const string PLUGIN_NAME = "Multiplayer";
    public const string PLUGIN_VERSION = PluginInfo.PLUGIN_VERSION;

    public static ManualLogSource Log { get; private set; }

    private void Awake()
    {
        Log = Logger;
        Configs.Bind(Config);
        Words.Register();

        // What a session that ended with the game (a crash, a kill) left behind: the host's files are of no use now
        SessionProfile.DeleteFiles();
        Harmony harmony = Harmony.CreateAndPatchAll(typeof(Plugin).Assembly, PLUGIN_GUID);
        // C-01: every game method a click in a settlement calls to change it, stopped on a guest
        GuestActions.Patch(harmony);

        // The dispatcher reads the list of event types as it is created
        NetworkEventDispatcher.RegisterNetworkEvents(typeof(Plugin).Assembly);
        FrequentPackets.Verbose = () => Configs.TraceLogging;
        FrequentPackets.Add(AtsPackets.StatePart);
        FrequentPackets.Add(AtsPackets.HostClock);
        FrequentPackets.Add(AtsPackets.ActorMotion);
        FrequentPackets.Add(AtsPackets.StateCheck);
        FrequentPackets.Add(AtsPackets.Pointer);
        FrequentPackets.Add(AtsPackets.Activity);
        RealtimeManager manager = CreateRealtimeManager();

        gameObject.AddComponent<Session>().Init(manager);
        gameObject.AddComponent<PlayersPanel>();
        gameObject.AddComponent<ChatWindow>();
        gameObject.AddComponent<MenuDoor>();
        gameObject.AddComponent<FriendJoins>();
        Log.LogInfo($"Multiplayer {PLUGIN_VERSION} loaded: {Configs.WindowKey} shows and hides the players in a session.");
    }

    private void Update()
    {
        GameState.Watch();
    }

    /// <summary>
    /// The network library's framework, built in code. Components find each other in their
    /// Awake, which runs on AddComponent: the order here matters (a component after everything its Awake looks up).
    /// </summary>
    private RealtimeManager CreateRealtimeManager()
    {
        GameObject root = new GameObject("RealtimeManager");
        root.transform.SetParent(transform);

        // The transport: one child holding the IRealtimeLayer everything else looks up, passing every call to the connection
        // chosen now (N-04, the Connection setting and the Multiplayer screen): Photon (N-06: a room on Photon's servers by its name), Steam (N-01: a lobby found by the room's name,
        // Steam's relay between the games) or the host's address (the Direct transport: the host listens on Port When
        // Hosting and the others connect to its address)
        TransportSwitch.Create(root.transform);

        root.AddComponent<RealtimeConnectionController>();
        root.AddComponent<PlayerManager>();
        root.AddComponent<RoomManager>();
        root.AddComponent<NetworkObjectCollection>();
        RealtimeManager manager = root.AddComponent<RealtimeManager>();

        RealtimeConfig config = ScriptableObject.CreateInstance<RealtimeConfig>();
        config.MaxPlayers = 8;
        config.Port = Configs.Port;
        config.AppId = Configs.PhotonAppId; // N-06: Photon reads its app and region as it connects (Session.ApplyConfig)
        config.FixedRegion = Configs.PhotonRegionCode;
        manager.SetRealtimeConfig(config);

        NetworkEventDispatcher dispatcher = root.AddComponent<NetworkEventDispatcher>();
        PacketDatabase packets = ScriptableObject.CreateInstance<PacketDatabase>();
        packets.Packets = new PacketDatabase.PacketTypeData[]
        {
            // The join handshake (SessionSyncService), sent by the service itself
            new(PacketCodes.RequestSyncServices, Authority.Everyone, SequencedType.None),
            new(PacketCodes.SnapshotChunk, Authority.OnlyHost, SequencedType.None),
            new(PacketCodes.JoinRefused, Authority.OnlyHost, SequencedType.None),
            // The host's world again after a change (WorldSyncService): a joiner replays or skips it by sequence ID
            new(AtsPackets.WorldChanged, Authority.OnlyHost, SequencedType.Host),
            // Where the host is (W-04) and a settlement's start (L-01): SettlementSyncService
            new(AtsPackets.HostPhase, Authority.OnlyHost, SequencedType.Host),
            new(AtsPackets.SettlementHold, Authority.OnlyHost, SequencedType.Host),
            new(AtsPackets.SettlementReady, Authority.Everyone, SequencedType.None),
            // The host's answer to its result screen (E-01, E-02)
            new(AtsPackets.SettlementEnd, Authority.OnlyHost, SequencedType.Host),
            // The settlement's state (R-04) and clock (R-03): each checks its own versions, so none is sequenced
            new(AtsPackets.StatePart, Authority.OnlyHost, SequencedType.None),
            new(AtsPackets.StateRequest, Authority.Everyone, SequencedType.None),
            new(AtsPackets.HostClock, Authority.OnlyHost, SequencedType.None),
            new(AtsPackets.ClockRequest, Authority.Everyone, SequencedType.None),
            new(AtsPackets.ActorMotion, Authority.OnlyHost, SequencedType.None),
            // What happened (R-12) and the guests' checks of their state (R-13)
            new(AtsPackets.News, Authority.OnlyHost, SequencedType.None),
            new(AtsPackets.StateCheck, Authority.OnlyHost, SequencedType.None),
            // A guest's actions, asked of the host (C-01)
            new(AtsPackets.ActionRequest, Authority.Everyone, SequencedType.None),
            new(AtsPackets.ActionAnswer, Authority.OnlyHost, SequencedType.None),
            // Beside each other: pointers (P-01, P-02) and the host's embark screen (W-05), each the latest only
            new(AtsPackets.Pointer, Authority.Everyone, SequencedType.None),
            new(AtsPackets.Activity, Authority.Everyone, SequencedType.None),
            new(AtsPackets.EmbarkView, Authority.OnlyHost, SequencedType.None),
            // The players menu (U-05): where each player is, and the host's removal of one (the shared code's message)
            new(AtsPackets.PlayerState, Authority.Everyone, SequencedType.None),
            new(PacketCodes.KickPlayer, Authority.OnlyHost, SequencedType.None),
            // The chat and the notices of what the guests do (P-04)
            new(AtsPackets.Chat, Authority.Everyone, SequencedType.None),
            new(AtsPackets.ActionNotice, Authority.OnlyHost, SequencedType.None),
        };
        dispatcher.PacketDatabase = packets;

        root.AddComponent<SessionSyncService>();
        root.AddComponent<WorldSyncService>();
        root.AddComponent<SettlementSyncService>();
        root.AddComponent<StateSyncService>();
        root.AddComponent<ClockSyncService>();
        root.AddComponent<ActorSyncService>();
        root.AddComponent<NewsSyncService>();
        root.AddComponent<ActionSyncService>();
        root.AddComponent<PointerSyncService>();
        root.AddComponent<RosterService>();
        root.AddComponent<ChatService>();
        return manager;
    }

    /// <summary>
    /// Found by name by ATS_Control (the test harness's plugin), which calls it with its tool registrar. Only BCL types
    /// cross, so this mod needs no reference to it and nothing calls this without it.
    /// </summary>
    private void RegisterControlTools(Action<IDictionary<string, object>> addTool) => ControlTools.Register(addTool);
}
