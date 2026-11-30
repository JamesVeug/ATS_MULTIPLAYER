using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Eremite.Controller;
using Eremite.Model.State;
using Eremite.Services;
using RealtimeService;
using RealtimeService.Events;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using UnityEngine;

namespace ATS_Multiplayer.Services;

/// <summary>
/// Where the host is, and the start of a settlement every game loads.
/// <list type="bullet">
/// <item><b>W-04, the host's phase:</b> the host tells the guests where its game is (main menu, world map, settlement,
/// loading) each time it changes (<see cref="HostPhaseNetworkEvent"/>, Host-sequenced, in the join snapshot). A guest shows
/// it and follows the host between the world map and a settlement (<see cref="WorldSyncService"/> does the loading); while
/// the host is in the main menu a guest waits on the host's world map.</item>
/// <item><b>L-01, the hold:</b> when the host's game starts a settlement (a new one, or one loaded) with guests in the room,
/// its clock is held (the game's own time lock) until every guest who was there has loaded it and said so
/// (<see cref="SettlementReadyNetworkEvent"/>), or until the host starts anyway. A guest's own clock is held as long as the
/// host's (<see cref="SettlementHoldNetworkEvent"/>), so the two start from the same state.</item>
/// </list>
/// </summary>
internal class SettlementSyncService : ANetworkService
{
    public override ServiceTypes ServiceType => AtsPackets.SettlementSyncService;

    private const byte Layout = 1;

    /// <summary>A guest: where the host's game is (from the snapshot, then as it changes). The host: its own last told.</summary>
    public GameState.Phase HostPhase { get; private set; } = GameState.Phase.Other;

    /// <summary>The settlement the host is in (its key), or "" when it is in none.</summary>
    public string HostSettlement { get; private set; } = "";

    /// <summary>The host's clock waits for the guests (on every game).</summary>
    public bool Held { get; private set; }

    /// <summary>The host: the guests it waits for, by actor ID. A guest: their names as the host told them.</summary>
    public IReadOnlyCollection<string> WaitingFor => m_WaitingNames;

    /// <summary>TEST AID (settlement_hold): the host keeps holding once every guest is in, until it starts by hand.</summary>
    public bool KeepHolding { get; set; }

    /// <summary>How many guests reported a settlement loaded (the host), or how many reports this game sent (a guest).</summary>
    public int ReadyReports { get; private set; }

    private readonly Dictionary<int, string> m_Waiting = new();
    private List<string> m_WaitingNames = new();
    private string m_HoldKey = "";
    private string m_StartedKey = "";
    private string m_ReportedKey = "";
    private ITimeScaleService m_LockedClock;
    private GameState.Phase m_LastPhase = GameState.Phase.Other;

    protected override void StartListeningForPackets()
    {
        OnPreSendPacket<HostPhaseNetworkEvent>(_ => true);
        OnReceivedPacket<HostPhaseNetworkEvent>(OnHostPhase);
        OnPreSendPacket<SettlementHoldNetworkEvent>(_ => true);
        OnReceivedPacket<SettlementHoldNetworkEvent>(OnSettlementHold);
        OnPreSendPacket<SettlementReadyNetworkEvent>(_ => true);
        OnReceivedPacket<SettlementReadyNetworkEvent>(OnSettlementReady);
        OnPreSendPacket<SettlementEndNetworkEvent>(_ => true);
        OnReceivedPacket<SettlementEndNetworkEvent>(OnSettlementEnd);
    }

    /// <summary>E-01, E-02: the host answered its result screen.</summary>
    private void OnSettlementEnd(SettlementEndNetworkEvent end)
    {
        if (!m_RealtimeLayer.LocalPlayerIsHost)
        {
            SettlementEnd.OnHostAnswer((SettlementEnd.Choice)end.Choice, end.Key);
        }
    }

    public override void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
    {
        base.OnRoomStatusChanged(Room, roomChangeType);
        m_Waiting.Clear();
        m_WaitingNames = new List<string>();
        Held = false;
        m_HoldKey = "";
        m_ReportedKey = "";
        HostPhase = GameState.Phase.Other;
        HostSettlement = "";
        if (roomChangeType != RoomChangeType.Left && m_RealtimeLayer.LocalPlayerIsHost)
        {
            // A settlement already running when the room opens has no guests to wait for
            m_StartedKey = SettlementKey() ?? "";
            m_LastPhase = GameState.Phase.Other;
        }
    }

    /// <summary>
    /// The settlement this game is in, as a key two games compare (its map, seed and field on the world map), or null when
    /// it is in none (or it has not loaded).
    /// </summary>
    public static string SettlementKey()
    {
        IGameServices services = GameController.IsGameActive ? GameController.Instance?.GameServices : null;
        if (services == null || !services.Loaded || services.StateService?.State == null)
        {
            return null;
        }

        ConditionsState conditions = services.StateService.State.conditions;
        return $"{conditions.biomeName}/{conditions.mapName}/{conditions.seed}/{conditions.worldMapField.x},{conditions.worldMapField.y}";
    }

    private static ITimeScaleService Clock()
    {
        IGameServices services = GameController.IsGameActive ? GameController.Instance?.GameServices : null;
        return services != null && services.Loaded ? services.TimeScaleService : null;
    }

    // ---- the snapshot ----

    public override void GetSyncPacketData(BinaryWriter writer)
    {
        writer.Write(Layout);
        writer.Write((byte)GameState.Current);
        writer.Write(SettlementKey() ?? "");
        writer.Write(Held);
        writer.Write(m_WaitingNames.Count);
        foreach (string name in m_WaitingNames)
        {
            writer.Write(name);
        }
    }

    public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
    {
        if (reader.ReadByte() != Layout)
        {
            LogError("The host's settlement part is of another layout: the host runs another version of the mod.");
            return false;
        }

        HostPhase = GameState.Parse(reader.ReadByte());
        HostSettlement = reader.ReadString();
        Held = reader.ReadBoolean();
        int count = reader.ReadInt32();
        List<string> names = new List<string>();
        for (int i = 0; i < count && i < 64; i++)
        {
            names.Add(reader.ReadString());
        }

        m_WaitingNames = names;
        m_HoldKey = Held ? HostSettlement : "";
        Log($"The host is {Describe(HostPhase)}" + (HostSettlement.Length > 0 ? $" ({HostSettlement})" : "") + (Held ? ", its clock held" : "") + ".");
        return true;
    }

    // ---- the host ----

    // LateUpdate, not Update: ANetworkService's own private Update sends the queued packets, and Unity calls only the
    // most derived class's method of a name
    private void LateUpdate()
    {
        if (!m_RealtimeLayer.HasJoinedRoom)
        {
            ReleaseClock();
            return;
        }

        if (m_RealtimeLayer.LocalPlayerIsHost)
        {
            HostUpdate();
        }
        else
        {
            GuestUpdate();
        }
    }

    private void HostUpdate()
    {
        // The hold starts as the settlement's services are up, before its first frames run on
        string key = SettlementKey();
        if (key != null && key != m_StartedKey)
        {
            m_StartedKey = key;
            StartHold(key);
        }
        else if (key == null)
        {
            // Out of the settlement (or between two): the next one loaded, even the same again, is waited for
            m_StartedKey = "";
            if (Held)
            {
                EndHold("the host left the settlement");
            }
        }

        if (Held)
        {
            // A guest who left the room is not waited for
            HashSet<int> inRoom = new HashSet<int>(m_RealtimeLayer.ActivePlayers.Select(p => p.ActorID));
            foreach (int gone in m_Waiting.Keys.Where(id => !inRoom.Contains(id)).ToList())
            {
                Log($"{m_Waiting[gone]} left the room: no longer waited for.");
                m_Waiting.Remove(gone);
                TellHold();
            }

            if (m_Waiting.Count == 0 && !KeepHolding)
            {
                EndHold("every guest has loaded the settlement");
            }

            HoldClock(Held);
        }

        // W-04: where the host is, once it has settled
        GameState.Phase phase = GameState.Current;
        if (phase is GameState.Phase.Menu or GameState.Phase.WorldMap or GameState.Phase.Game or GameState.Phase.Loading && phase != m_LastPhase)
        {
            m_LastPhase = phase;
            HostPhase = phase;
            HostSettlement = phase == GameState.Phase.Game ? key ?? "" : HostSettlement;
            if (phase is GameState.Phase.Menu or GameState.Phase.WorldMap)
            {
                HostSettlement = "";
            }

            Log($"The host is {Describe(phase)}: telling the guests.");
            HostPhaseNetworkEvent.Broadcast((byte)phase, HostSettlement);
        }
    }

    private void StartHold(string key)
    {
        List<IPlayer> guests = m_RealtimeLayer.ActivePlayers.Where(p => !p.IsLocal && !p.IsHost).ToList();
        if (guests.Count == 0)
        {
            return;
        }

        m_Waiting.Clear();
        foreach (IPlayer guest in guests)
        {
            m_Waiting[guest.ActorID] = guest.Name;
        }

        m_HoldKey = key;
        Held = true;
        HoldClock(true);
        Log($"Started settlement {key}: the clock waits for {string.Join(", ", m_Waiting.Values)} to load it.");
        TellHold();
    }

    /// <summary>The host starts without waiting any longer (its window's button, or the harness).</summary>
    public void StartNow()
    {
        if (!m_RealtimeLayer.HasJoinedRoom || !m_RealtimeLayer.LocalPlayerIsHost || !Held)
        {
            return;
        }

        KeepHolding = false;
        EndHold("the host started without waiting" + (m_Waiting.Count > 0 ? $" for {string.Join(", ", m_Waiting.Values)}" : ""));
    }

    private void EndHold(string why)
    {
        m_Waiting.Clear();
        Held = false;
        HoldClock(false);
        Log($"The settlement's clock runs: {why}.");
        TellHold();
    }

    private void TellHold()
    {
        m_WaitingNames = m_Waiting.Values.OrderBy(n => n).ToList();
        SettlementHoldNetworkEvent.Broadcast(Held ? m_HoldKey : "", string.Join("\n", m_WaitingNames));
    }

    private void OnSettlementReady(SettlementReadyNetworkEvent ready)
    {
        if (!m_RealtimeLayer.LocalPlayerIsHost)
        {
            return;
        }

        IPlayer guest = ready.Packet.OriginalSender ?? ready.Packet.Sender;
        if (guest == null)
        {
            return;
        }

        ReadyReports++;
        if (!Held || ready.Key != m_HoldKey)
        {
            Log($"{guest.Name} has loaded settlement {ready.Key} (not waited for).");
            return;
        }

        if (m_Waiting.Remove(guest.ActorID))
        {
            Log($"{guest.Name} has loaded the settlement." + (m_Waiting.Count > 0 ? $" Still waiting for {string.Join(", ", m_Waiting.Values)}." : ""));
            TellHold();
        }
    }

    // ---- a guest ----

    private void OnHostPhase(HostPhaseNetworkEvent changed)
    {
        if (m_RealtimeLayer.LocalPlayerIsHost)
        {
            return;
        }

        GameState.Phase before = HostPhase;
        HostPhase = GameState.Parse(changed.Phase);
        HostSettlement = changed.SettlementKey;
        Log($"The host is {Describe(HostPhase)}.");
        if (before == HostPhase)
        {
            return;
        }

        switch (HostPhase)
        {
            case GameState.Phase.Menu:
                Session.Tell("The host is in the main menu: you wait here on their world map.");
                break;
            case GameState.Phase.WorldMap when before is GameState.Phase.Menu or GameState.Phase.Game:
                Session.Tell("The host is back on the world map.");
                break;
            case GameState.Phase.Game:
                Session.Tell("The host is in a settlement.");
                break;
        }
    }

    private void OnSettlementHold(SettlementHoldNetworkEvent hold)
    {
        if (m_RealtimeLayer.LocalPlayerIsHost)
        {
            return;
        }

        Held = hold.Held;
        m_HoldKey = hold.Key;
        m_WaitingNames = hold.Waiting.Length > 0 ? hold.Waiting.Split('\n').ToList() : new List<string>();
        Log(Held ? $"The host's clock waits for {string.Join(", ", m_WaitingNames)}." : "The host's clock runs.");
    }

    private void GuestUpdate()
    {
        string key = SettlementKey();
        if (key == null)
        {
            m_ReportedKey = ""; // the same settlement loaded again is reported again
        }

        bool inHostsSettlement = key != null && key == HostSettlement && GameState.Current == GameState.Phase.Game;

        // Tell the host once this game shows its settlement
        if (inHostsSettlement && key != m_ReportedKey && Session.Instance.Sync.Phase == SessionSyncService.JoinPhase.Synced)
        {
            m_ReportedKey = key;
            IPlayer host = m_RealtimeLayer.GetHostPlayer();
            if (host != null)
            {
                ReadyReports++;
                Log($"Loaded the host's settlement {key}: telling the host.");
                m_RealtimeLayer.SendCustomPacket(AtsPackets.SettlementReady, new SettlementReadyNetworkEvent(m_NetworkDispatcher.CreatePacket(), key).Serialize(), host.ActorID);
            }
        }

        // This game's clock waits as long as the host's, from the first frame its settlement's services are up
        HoldClock(key != null && Held && m_HoldKey == key);
    }

    // ---- the clock ----

    private void HoldClock(bool hold)
    {
        ITimeScaleService clock = Clock();
        if (m_LockedClock != null && m_LockedClock != clock)
        {
            m_LockedClock = null; // that settlement is gone, its lock with it
        }

        if (hold && clock != null && m_LockedClock == null)
        {
            clock.Lock(this, null);
            m_LockedClock = clock;
            Log("Holding this game's clock.");
        }
        else if (!hold && m_LockedClock != null)
        {
            m_LockedClock.Release(this);
            m_LockedClock = null;
            Log("Released this game's clock.");
        }
    }

    private void ReleaseClock()
    {
        if (m_LockedClock != null)
        {
            HoldClock(false);
        }
    }

    public static string Describe(GameState.Phase phase) => phase switch
    {
        GameState.Phase.Menu => "in the main menu",
        GameState.Phase.WorldMap => "on the world map",
        GameState.Phase.Game => "in a settlement",
        GameState.Phase.Loading => "loading",
        _ => "starting",
    };

    public Dictionary<string, object> Report() => new()
    {
        ["hostPhase"] = HostPhase.ToString(),
        ["hostSettlement"] = HostSettlement,
        ["settlement"] = SettlementKey(),
        ["held"] = Held,
        ["waitingFor"] = m_WaitingNames.ToList(),
        ["keepHolding"] = KeepHolding,
        ["clockHeldHere"] = m_LockedClock != null,
        ["readyReports"] = ReadyReports,
        ["end"] = SettlementEnd.Report(),
    };
}

/// <summary>W-04: where the host's game is now. Host-sequenced.</summary>
internal readonly struct HostPhaseNetworkEvent : INetworkEvent
{
    public PacketCodes PacketCode => AtsPackets.HostPhase;

    public readonly Packet Packet;
    public readonly byte Phase;
    public readonly string SettlementKey;

    public HostPhaseNetworkEvent(Packet packet, BinaryReader reader)
    {
        Packet = packet;
        Phase = reader.ReadByte();
        SettlementKey = reader.ReadString();
    }

    public HostPhaseNetworkEvent(Packet packet, byte phase, string settlementKey)
    {
        Packet = packet;
        Phase = phase;
        SettlementKey = settlementKey ?? "";
    }

    public static void Broadcast(byte phase, string settlementKey) => BroadcastNetworkEvent.Broadcast(typeof(HostPhaseNetworkEvent), phase, settlementKey ?? "");

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Phase);
            writer.Write(SettlementKey ?? "");
        }

        return stream.ToArray();
    }
}

/// <summary>
/// L-01: whether the host's clock waits for guests to load its settlement (the settlement's key; "" once it runs), and for
/// whom. Host-sequenced.
/// </summary>
internal readonly struct SettlementHoldNetworkEvent : INetworkEvent
{
    public PacketCodes PacketCode => AtsPackets.SettlementHold;

    public readonly Packet Packet;
    public readonly string Key;
    public readonly bool Held;
    public readonly string Waiting;

    public SettlementHoldNetworkEvent(Packet packet, BinaryReader reader)
    {
        Packet = packet;
        Key = reader.ReadString();
        Held = Key.Length > 0;
        Waiting = reader.ReadString();
    }

    public SettlementHoldNetworkEvent(Packet packet, string heldKey, string waiting)
    {
        Packet = packet;
        Key = heldKey ?? "";
        Held = Key.Length > 0;
        Waiting = waiting ?? "";
    }

    public static void Broadcast(string heldKey, string waiting) => BroadcastNetworkEvent.Broadcast(typeof(SettlementHoldNetworkEvent), heldKey ?? "", waiting ?? "");

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Key ?? "");
            writer.Write(Waiting ?? "");
        }

        return stream.ToArray();
    }
}

/// <summary>
/// E-01, E-02: the host's answer to its settlement's result screen (<see cref="SettlementEnd.Choice"/>), for the settlement
/// of that key. Host-sequenced: a guest whose snapshot came after it has the answer's outcome in its state already.
/// </summary>
internal readonly struct SettlementEndNetworkEvent : INetworkEvent
{
    public PacketCodes PacketCode => AtsPackets.SettlementEnd;

    public readonly Packet Packet;
    public readonly byte Choice;
    public readonly string Key;

    public SettlementEndNetworkEvent(Packet packet, BinaryReader reader)
    {
        Packet = packet;
        Choice = reader.ReadByte();
        Key = reader.ReadString();
    }

    public SettlementEndNetworkEvent(Packet packet, byte choice, string key)
    {
        Packet = packet;
        Choice = choice;
        Key = key ?? "";
    }

    public static void Broadcast(byte choice, string key) => BroadcastNetworkEvent.Broadcast(typeof(SettlementEndNetworkEvent), choice, key ?? "");

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Choice);
            writer.Write(Key ?? "");
        }

        return stream.ToArray();
    }
}

/// <summary>L-01: a guest has the host's settlement on screen (to the host only).</summary>
internal readonly struct SettlementReadyNetworkEvent : INetworkEvent
{
    public PacketCodes PacketCode => AtsPackets.SettlementReady;

    public readonly Packet Packet;
    public readonly string Key;

    public SettlementReadyNetworkEvent(Packet packet, BinaryReader reader)
    {
        Packet = packet;
        Key = reader.ReadString();
    }

    public SettlementReadyNetworkEvent(Packet packet, string key)
    {
        Packet = packet;
        Key = key ?? "";
    }

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Key ?? "");
        }

        return stream.ToArray();
    }
}
