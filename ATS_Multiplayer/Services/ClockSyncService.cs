using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ATS_Multiplayer.StateSync;
using Eremite.Controller;
using Eremite.Model;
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
/// R-03, one clock: the host's game time, speed and pause on every game. The host sends its clock as it changes and twice
/// a second (<see cref="HostClockNetworkEvent"/>); a guest's game runs its own clock at the host's speed (its game clock
/// is let through R-02's gate) and is pulled to the host's time: at once when paused or far apart, smoothly otherwise. The
/// season, quarter and year come with the state (<see cref="CalendarPart"/>). Only the host pauses and changes the speed:
/// a guest's keys and buttons are refused with a line, or sent to the host (<see cref="ClockRequestNetworkEvent"/>) when
/// the host's setting lets guests do it; nothing else of a guest's game pauses it (<c>Patches/Clock_Patches</c>).
/// </summary>
internal class ClockSyncService : ANetworkService
{
    public override ServiceTypes ServiceType => AtsPackets.ClockSyncService;

    private const byte Layout = 1;
    private const float SendEvery = 0.5f;

    /// <summary>Further apart than this (seconds of game time), a guest's clock jumps to the host's.</summary>
    private const float JumpBeyond = 1.5f;

    public static ClockSyncService Instance { get; private set; }

    // The host
    private float m_NextSend;
    private float m_SentScale = -1f;
    private float m_SentLastPause = -1f;
    private bool m_SentGuestsMay;
    private string m_SentKey = "";
    private int m_Sent;
    private int m_RequestsDone;
    private int m_RequestsRefused;

    // A guest
    private string m_ClockKey = "";
    private bool m_HasHostClock;
    private float m_Correction;
    private float m_LastOffset;
    private int m_Received;
    private int m_Jumps;
    private int m_Asked;
    private int m_Refused;
    private int m_Blocked;
    private float m_LastRefusalNews = -100f;

    /// <summary>A guest: the host lets guests pause and change the speed (its setting, sent with its clock).</summary>
    public bool HostLetsGuests { get; private set; }

    /// <summary>The host's clock as last sent or received: time, speed.</summary>
    public float HostTime { get; private set; }
    public float HostScale { get; private set; } = -1f;

    protected override void Awake()
    {
        base.Awake();
        Instance = this;
    }

    protected override void StartListeningForPackets()
    {
        OnPreSendPacket<HostClockNetworkEvent>(_ => true);
        OnReceivedPacket<HostClockNetworkEvent>(OnHostClock);
        OnPreSendPacket<ClockRequestNetworkEvent>(_ => true);
        OnReceivedPacket<ClockRequestNetworkEvent>(OnClockRequest);
    }

    public override void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
    {
        base.OnRoomStatusChanged(Room, roomChangeType);
        m_SentKey = "";
        m_ClockKey = "";
        m_HasHostClock = false;
        HostLetsGuests = false;
        HostScale = -1f;
    }

    public override void GetSyncPacketData(BinaryWriter writer) => writer.Write(Layout);

    public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
    {
        if (reader.ReadByte() != Layout)
        {
            LogError("The host's clock part is of another layout: the host runs another version of the mod.");
            return false;
        }

        return true;
    }

    private static TimeScaleService TimeScale() =>
        GameController.IsGameActive && GameController.Instance?.GameServices is { Loaded: true } services ? services.TimeScaleService as TimeScaleService : null;

    private static EngineState Engine() => GameController.Instance.GameServices.StateService.State.engine;

    // LateUpdate, not Update: ANetworkService's own private Update sends the queued packets
    private void LateUpdate()
    {
        if (!m_RealtimeLayer.HasJoinedRoom)
        {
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

    // ---- the host ----

    private void HostUpdate()
    {
        string key = SettlementSyncService.SettlementKey();
        TimeScaleService clock = TimeScale();
        int[] guests = m_RealtimeLayer.ActivePlayers.Where(p => !p.IsLocal).Select(p => p.ActorID).ToArray();
        if (key == null || clock == null || guests.Length == 0)
        {
            m_SentKey = "";
            return;
        }

        float scale = clock.Scale.Value;
        bool changed = key != m_SentKey || scale != m_SentScale || clock.lastPauseScale != m_SentLastPause || Configs.GuestsControlSpeed != m_SentGuestsMay;
        if (!changed && Time.unscaledTime < m_NextSend)
        {
            return;
        }

        m_NextSend = Time.unscaledTime + SendEvery;
        m_SentKey = key;
        m_SentScale = scale;
        m_SentLastPause = clock.lastPauseScale;
        m_SentGuestsMay = Configs.GuestsControlSpeed;
        EngineState engine = Engine();
        HostTime = engine.time;
        HostScale = scale;
        m_Sent++;
        HostClockNetworkEvent clockEvent = new HostClockNetworkEvent(m_NetworkDispatcher.CreatePacket(), key, engine.time, scale, clock.lastPauseScale, engine.timeScale, engine.lastId, Configs.GuestsControlSpeed);
        m_RealtimeLayer.SendCustomPacket(AtsPackets.HostClock, clockEvent.Serialize(), guests);
    }

    private void OnClockRequest(ClockRequestNetworkEvent request)
    {
        if (!m_RealtimeLayer.LocalPlayerIsHost)
        {
            return;
        }

        IPlayer guest = request.Packet.OriginalSender ?? request.Packet.Sender;
        TimeScaleService clock = TimeScale();
        if (clock == null || request.SettlementKey != SettlementSyncService.SettlementKey())
        {
            return;
        }

        if (!Configs.GuestsControlSpeed)
        {
            m_RequestsRefused++;
            Log($"{guest?.Name} asked for speed {request.Scale}: refused (guests may not pause or change the speed).");
            return;
        }

        m_RequestsDone++;
        Log($"{guest?.Name} asked for speed {request.Scale}.");
        // The host's game rules as for its own keys: a lock (a hold, the result screen) or an effect that blocks pausing refuses it
        clock.Change(request.Scale, userBased: false);
        m_NextSend = 0f;
    }

    // ---- a guest ----

    private void GuestUpdate()
    {
        string key = SettlementSyncService.SettlementKey();
        TimeScaleService clock = TimeScale();
        if (key == null || clock == null || !StateSyncService.ShowsHostSettlement(key))
        {
            m_ClockKey = "";
            m_HasHostClock = false;
            return;
        }

        if (key != m_ClockKey)
        {
            // A settlement just loaded: its clock stands until the host's comes (the save's own speed would run it)
            m_ClockKey = key;
            m_HasHostClock = false;
            m_Correction = 0f;
            SetScale(clock, 0f);
        }

        if (m_Correction != 0f)
        {
            float step = m_Correction * Mathf.Clamp01(Time.unscaledDeltaTime * 4f);
            Engine().time += step;
            m_Correction -= step;
            if (Mathf.Abs(m_Correction) < 0.0005f)
            {
                m_Correction = 0f;
            }
        }
    }

    private void OnHostClock(HostClockNetworkEvent hostClock)
    {
        if (m_RealtimeLayer.LocalPlayerIsHost)
        {
            return;
        }

        m_Received++;
        HostLetsGuests = hostClock.GuestsMay;
        HostTime = hostClock.Time;
        HostScale = hostClock.Scale;
        TimeScaleService clock = TimeScale();
        if (clock == null || hostClock.SettlementKey != m_ClockKey || !StateSyncService.ShowsHostSettlement(hostClock.SettlementKey))
        {
            return;
        }

        EngineState engine = Engine();
        engine.timeScale = hostClock.SavedScale;
        engine.lastId = hostClock.LastId;
        clock.lastPauseScale = hostClock.LastPauseScale;
        SetScale(clock, hostClock.Scale);

        float offset = hostClock.Time - engine.time;
        m_LastOffset = offset;
        if (!m_HasHostClock || hostClock.Scale == 0f || Mathf.Abs(offset) > JumpBeyond)
        {
            engine.time = hostClock.Time;
            m_Correction = 0f;
            if (Mathf.Abs(offset) > 0.001f)
            {
                m_Jumps++;
            }
        }
        else
        {
            m_Correction = offset;
        }

        m_HasHostClock = true;
    }

    /// <summary>The guest's clock at the host's speed: written as the game's own change writes it, its view listeners told.</summary>
    private static void SetScale(TimeScaleService clock, float scale)
    {
        if (clock.Scale.Value == scale)
        {
            return;
        }

        clock.SetScale(scale);
        ViewEvents.Raise(clock.OnTimeChanged, false);
    }

    /// <summary>
    /// Whether a change of speed may go ahead on this game (<c>TimeScaleService.Change</c>). On a guest showing the host's
    /// settlement no change of its own does: a player's key or button is sent to the host or refused with a line; the
    /// game's own pauses (autopause, a popup's, a lock's) do nothing.
    /// </summary>
    public static bool AllowChange(float scale, bool userBased)
    {
        if (!GuestSimulation.Off)
        {
            return true;
        }

        ClockSyncService service = Instance;
        if (service == null)
        {
            return false;
        }

        if (!userBased)
        {
            service.m_Blocked++;
            return false;
        }

        service.GuestAsked(scale);
        return false;
    }

    private void GuestAsked(float scale)
    {
        IPlayer host = m_RealtimeLayer.HasJoinedRoom ? m_RealtimeLayer.GetHostPlayer() : null;
        if (HostLetsGuests && host != null && m_ClockKey.Length > 0)
        {
            m_Asked++;
            Session.Trace($"Asking the host for speed {scale}.");
            m_RealtimeLayer.SendCustomPacket(AtsPackets.ClockRequest, new ClockRequestNetworkEvent(m_NetworkDispatcher.CreatePacket(), m_ClockKey, scale).Serialize(), host.ActorID);
            return;
        }

        m_Refused++;
        IGameServices services = GameController.Instance?.GameServices;
        GameState.Main?.SoundsManager?.PlayFailedSound();
        if (Time.unscaledTime - m_LastRefusalNews > 3f)
        {
            m_LastRefusalNews = Time.unscaledTime;
            const string line = "Only the host pauses and changes the speed.";
            services?.NewsService?.PublishNews(line);
            Session.Tell(line);
        }
    }

    public Dictionary<string, object> Report()
    {
        TimeScaleService clock = TimeScale();
        bool inSettlement = clock != null;
        return new Dictionary<string, object>
        {
            ["settlement"] = SettlementSyncService.SettlementKey(),
            ["time"] = inSettlement ? Math.Round(Engine().time, 3) : (object)null,
            ["scale"] = clock?.Scale.Value,
            ["paused"] = clock?.IsPaused(),
            ["locked"] = clock?.IsLocked(),
            ["lastPauseScale"] = clock?.lastPauseScale,
            ["timeScaleUnity"] = Time.timeScale,
            ["hostTime"] = Math.Round(HostTime, 3),
            ["hostScale"] = HostScale,
            ["guestsMay"] = m_RealtimeLayer.HasJoinedRoom && m_RealtimeLayer.LocalPlayerIsHost ? Configs.GuestsControlSpeed : HostLetsGuests,
            ["calendar"] = inSettlement ? Calendar() : null,
            ["host"] = new Dictionary<string, object> { ["sent"] = m_Sent, ["requestsDone"] = m_RequestsDone, ["requestsRefused"] = m_RequestsRefused },
            ["guest"] = new Dictionary<string, object>
            {
                ["received"] = m_Received,
                ["hasHostClock"] = m_HasHostClock,
                ["jumps"] = m_Jumps,
                ["lastOffset"] = Math.Round(m_LastOffset, 3),
                ["correctionLeft"] = Math.Round(m_Correction, 3),
                ["asked"] = m_Asked,
                ["refused"] = m_Refused,
                ["ownChangesBlocked"] = m_Blocked,
            },
            ["pausesSkipped"] = Patches.Clock_Patches.Skipped.ToDictionary(p => p.Key, p => (object)p.Value),
        };
    }

    private static Dictionary<string, object> Calendar()
    {
        GameplayState gameplay = GameController.Instance.GameServices.StateService.State.gameplay;
        CalendarService calendar = GameController.Instance.GameServices.CalendarService as CalendarService;
        return new Dictionary<string, object>
        {
            ["year"] = gameplay.year,
            ["season"] = gameplay.season.ToString(),
            ["quarter"] = gameplay.quarter.ToString(),
            ["lastSeasonChange"] = Math.Round(gameplay.lastSeasonChange, 3),
            ["progress"] = calendar != null ? Math.Round(calendar.GetCurrentSeasonProgress(), 4) : (object)null,
        };
    }

    /// <summary>TEST AID: what a player's key would do on this game: pause, unpause or a speed ({scale}).</summary>
    public static object TestKey(string key, float scale)
    {
        TimeScaleService clock = TimeScale() ?? throw new InvalidOperationException("this game is in no settlement");
        switch (key)
        {
            case "pause":
                clock.Pause(userBased: true);
                break;
            case "unpause":
                clock.Unpause(userBased: true);
                break;
            case "speed":
                clock.Change(scale, userBased: true);
                break;
            case "switch":
                clock.SwitchPause();
                break;
            default:
                throw new ArgumentException("key: pause, unpause, switch or speed (with scale)");
        }

        return clock.Scale.Value;
    }
}

/// <summary>R-03: the host's clock. Host to guests, twice a second and as it changes; not sequenced (a newer one replaces it).</summary>
internal readonly struct HostClockNetworkEvent : INetworkEvent
{
    public PacketCodes PacketCode => AtsPackets.HostClock;

    public readonly Packet Packet;
    public readonly string SettlementKey;
    public readonly float Time;
    public readonly float Scale;
    public readonly float LastPauseScale;
    public readonly float SavedScale;
    public readonly int LastId;
    public readonly bool GuestsMay;

    public HostClockNetworkEvent(Packet packet, BinaryReader reader)
    {
        Packet = packet;
        SettlementKey = reader.ReadString();
        Time = reader.ReadSingle();
        Scale = reader.ReadSingle();
        LastPauseScale = reader.ReadSingle();
        SavedScale = reader.ReadSingle();
        LastId = reader.ReadInt32();
        GuestsMay = reader.ReadBoolean();
    }

    public HostClockNetworkEvent(Packet packet, string settlementKey, float time, float scale, float lastPauseScale, float savedScale, int lastId, bool guestsMay)
    {
        Packet = packet;
        SettlementKey = settlementKey ?? "";
        Time = time;
        Scale = scale;
        LastPauseScale = lastPauseScale;
        SavedScale = savedScale;
        LastId = lastId;
        GuestsMay = guestsMay;
    }

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(SettlementKey ?? "");
            writer.Write(Time);
            writer.Write(Scale);
            writer.Write(LastPauseScale);
            writer.Write(SavedScale);
            writer.Write(LastId);
            writer.Write(GuestsMay);
        }

        return stream.ToArray();
    }
}

/// <summary>R-03: a guest's pause or speed, asked of the host (when the host's setting lets guests).</summary>
internal readonly struct ClockRequestNetworkEvent : INetworkEvent
{
    public PacketCodes PacketCode => AtsPackets.ClockRequest;

    public readonly Packet Packet;
    public readonly string SettlementKey;
    public readonly float Scale;

    public ClockRequestNetworkEvent(Packet packet, BinaryReader reader)
    {
        Packet = packet;
        SettlementKey = reader.ReadString();
        Scale = reader.ReadSingle();
    }

    public ClockRequestNetworkEvent(Packet packet, string settlementKey, float scale)
    {
        Packet = packet;
        SettlementKey = settlementKey ?? "";
        Scale = scale;
    }

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(SettlementKey ?? "");
            writer.Write(Scale);
        }

        return stream.ToArray();
    }
}
