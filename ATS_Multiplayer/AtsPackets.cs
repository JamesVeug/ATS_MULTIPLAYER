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

    /// <summary>The service that carries the host's profile (progress and world map) to a guest.</summary>
    public const ANetworkService.ServiceTypes WorldSyncService = (ANetworkService.ServiceTypes)100;

    /// <summary>Where the host is, and the start of a settlement every game loads.</summary>
    public const ANetworkService.ServiceTypes SettlementSyncService = (ANetworkService.ServiceTypes)101;
}
