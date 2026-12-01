using RealtimeService;
using RealtimeService.Scenes;

namespace ATS_Multiplayer;

/// <summary>
/// This mod's packet codes and service types. The shared enums (<see cref="PacketCodes"/>, <see cref="ANetworkService.ServiceTypes"/>)
/// name the Tales of the Shire mod's from 60 up; this game's start at 150 and 100, as values of the same enums, until the
/// shared code has a place for each game's own (docs/BACKLOG.md, S-01; the enums are in the UnityRealtimeNetworkService submodule). The join handshake's codes are the shared ones.
/// </summary>
internal static class AtsPackets
{
    /// <summary>The host's world changed (its saves were written): every guest reads the host's world again.</summary>
    public const PacketCodes WorldChanged = (PacketCodes)150;

    /// <summary>W-04: where the host's game is (menu, world map, settlement, loading), as it changes.</summary>
    public const PacketCodes HostPhase = (PacketCodes)151;

    /// <summary>L-01: the host's clock waits for the guests to load its new settlement (or no longer waits).</summary>
    public const PacketCodes SettlementHold = (PacketCodes)152;

    /// <summary>L-01: a guest has loaded the host's settlement (to the host).</summary>
    public const PacketCodes SettlementReady = (PacketCodes)153;

    /// <summary>R-04: one part of the host's settlement, whole or what changed (to the guests).</summary>
    public const PacketCodes StatePart = (PacketCodes)154;

    /// <summary>R-04: a guest asks for parts of the host's settlement whole (to the host).</summary>
    public const PacketCodes StateRequest = (PacketCodes)155;

    /// <summary>R-03: the host's clock: time, speed, pause (to the guests).</summary>
    public const PacketCodes HostClock = (PacketCodes)156;

    /// <summary>R-03: a guest's pause or speed asked of the host, when the host lets guests (to the host).</summary>
    public const PacketCodes ClockRequest = (PacketCodes)157;

    /// <summary>R-08: where the host's villagers are and what they show (unreliable, to the guests).</summary>
    public const PacketCodes ActorMotion = (PacketCodes)158;

    /// <summary>R-12: one item of the host's news (to the guests).</summary>
    public const PacketCodes News = (PacketCodes)159;

    /// <summary>R-13: the host's hash of one part of its settlement at a version, for a guest to check its own against (to the guests).</summary>
    public const PacketCodes StateCheck = (PacketCodes)160;

    /// <summary>C-01: a guest asks the host to do an action in its settlement (to the host).</summary>
    public const PacketCodes ActionRequest = (PacketCodes)161;

    /// <summary>C-01: the host's answer to a guest's request: done, or why not (to the asker).</summary>
    public const PacketCodes ActionAnswer = (PacketCodes)162;

    /// <summary>E-01, E-02: the host's answer to its settlement's result screen: keep playing or back to the world map (to the guests).</summary>
    public const PacketCodes SettlementEnd = (PacketCodes)163;

    /// <summary>P-01, P-02: where a player's pointer is (unreliable, to every other player).</summary>
    public const PacketCodes Pointer = (PacketCodes)164;

    /// <summary>W-05: the host's embark screen as it is now: closed, or the field and its picks (to the guests).</summary>
    public const PacketCodes EmbarkView = (PacketCodes)165;

    /// <summary>U-05: where a player's game is and how long it has been in the session (to every other player).</summary>
    public const PacketCodes PlayerState = (PacketCodes)166;

    /// <summary>P-03: what a player is doing in a settlement: selected, harvest circle, plan, remove target (unreliable, to every other player).</summary>
    public const PacketCodes Activity = (PacketCodes)167;

    /// <summary>P-04: what a guest did, as the host did it for them (the host to the other games).</summary>
    public const PacketCodes ActionNotice = (PacketCodes)168;

    /// <summary>P-04: a player's line of chat (to every other player).</summary>
    public const PacketCodes Chat = (PacketCodes)169;

    /// <summary>The service that carries the host's profile (progress and world map) to a guest.</summary>
    public const ANetworkService.ServiceTypes WorldSyncService = (ANetworkService.ServiceTypes)100;

    /// <summary>Where the host is, and the start of a settlement every game loads.</summary>
    public const ANetworkService.ServiceTypes SettlementSyncService = (ANetworkService.ServiceTypes)101;

    /// <summary>R-04: the host's settlement state, part by part, written into the guests' state.</summary>
    public const ANetworkService.ServiceTypes StateSyncService = (ANetworkService.ServiceTypes)102;

    /// <summary>R-03: the host's clock on every game.</summary>
    public const ANetworkService.ServiceTypes ClockSyncService = (ANetworkService.ServiceTypes)103;

    /// <summary>R-08: the host's villagers as puppets on every guest.</summary>
    public const ANetworkService.ServiceTypes ActorSyncService = (ANetworkService.ServiceTypes)104;

    /// <summary>R-12: the host's news on every guest.</summary>
    public const ANetworkService.ServiceTypes NewsSyncService = (ANetworkService.ServiceTypes)105;

    /// <summary>C-01: guests' actions as requests the host does or refuses.</summary>
    public const ANetworkService.ServiceTypes ActionSyncService = (ANetworkService.ServiceTypes)106;

    /// <summary>P-01, P-02: every player's pointer on the others' screens.</summary>
    public const ANetworkService.ServiceTypes PointerSyncService = (ANetworkService.ServiceTypes)107;

    /// <summary>U-05: where each player is, and the host's removal of a player.</summary>
    public const ANetworkService.ServiceTypes RosterService = (ANetworkService.ServiceTypes)108;

    /// <summary>P-04: the chat, and the notices of what the guests do.</summary>
    public const ANetworkService.ServiceTypes ChatService = (ANetworkService.ServiceTypes)109;
}
