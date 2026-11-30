using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ATS_Multiplayer.StateSync;
using Eremite.Controller;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RealtimeService;
using RealtimeService.Events;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using UnityEngine;
using SettlementState = Eremite.Model.State.GameState;

namespace ATS_Multiplayer.Services;

/// <summary>
/// R-04, the state's transport: the host's settlement, part by part (<see cref="StateParts"/>), written into each
/// guest's state as it changes. The host looks at each part every half second or so and, when it changed, sends what
/// changed since the version it sent before (<see cref="StatePartNetworkEvent"/>; the whole part the first time, and
/// whenever a guest asks for it). A guest writes a change into the same state objects its services and views hold
/// (<see cref="StateJson"/>), then runs the part's hook so the views that wait for an event redraw
/// (<see cref="ViewEvents"/>). A change whose base is not the version a guest holds is not written: the guest asks for
/// the whole part (<see cref="StateRequestNetworkEvent"/>), so it never shows a part half put together and never needs a
/// loading screen to be put right.
/// </summary>
internal class StateSyncService : ANetworkService
{
    public override ServiceTypes ServiceType => AtsPackets.StateSyncService;

    private const byte Layout = 1;

    /// <summary>A payload larger than this is deflated.</summary>
    private const int DeflateFrom = 512;

    private sealed class HostPart
    {
        public int Version;
        public float NextLook;
        public bool SendWhole = true;
        public int Changes;
        public int Wholes;
        public long Bytes;
        public int LastBytes;
        public double LastMs;
        public double MaxMs;
    }

    private sealed class GuestPart
    {
        public int Version = -1;
        public int Applied;
        public int Wholes;
        public int OutOfStep;
        public int Failed;
        public int HookFailed;
        public long Bytes;
        public string LastError = "";
        public float LastRequest = -100f;
    }

    private readonly Dictionary<string, HostPart> m_Host = new();
    private readonly Dictionary<string, GuestPart> m_Guest = new();
    private string m_HostKey = "";
    private string m_GuestKey = "";
    private float m_GuestSince;
    private int m_Dropped;
    private int m_RequestsReceived;

    protected override void StartListeningForPackets()
    {
        OnPreSendPacket<StatePartNetworkEvent>(_ => true);
        OnReceivedPacket<StatePartNetworkEvent>(OnStatePart);
        OnPreSendPacket<StateRequestNetworkEvent>(_ => true);
        OnReceivedPacket<StateRequestNetworkEvent>(OnStateRequest);
        // A guest that has loaded the host's settlement gets every part whole (SettlementSyncService sends the report)
        OnReceivedPacket<SettlementReadyNetworkEvent>(OnSettlementReady);
    }

    public override void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
    {
        base.OnRoomStatusChanged(Room, roomChangeType);
        ResetHost("");
        ResetGuest("");
    }

    public override void GetSyncPacketData(BinaryWriter writer) => writer.Write(Layout);

    public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
    {
        if (reader.ReadByte() != Layout)
        {
            LogError("The host's state part is of another layout: the host runs another version of the mod.");
            return false;
        }

        return true;
    }

    private static SettlementState State() => GameController.Instance.GameServices.StateService.State;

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

    private void ResetHost(string key)
    {
        m_HostKey = key;
        m_Host.Clear();
        foreach (StatePart part in StateParts.All)
        {
            m_Host[part.Name] = new HostPart();
            part.Reset();
        }
    }

    private void HostUpdate()
    {
        string key = SettlementSyncService.SettlementKey();
        if (key == null)
        {
            if (m_HostKey.Length > 0)
            {
                ResetHost("");
            }

            return;
        }

        if (key != m_HostKey)
        {
            ResetHost(key);
        }

        int[] guests = m_RealtimeLayer.ActivePlayers.Where(p => !p.IsLocal).Select(p => p.ActorID).ToArray();
        if (guests.Length == 0)
        {
            return;
        }

        SettlementState state = State();
        float now = Time.unscaledTime;
        foreach (StatePart part in StateParts.All)
        {
            HostPart host = m_Host[part.Name];
            if (now < host.NextLook)
            {
                continue;
            }

            host.NextLook = now + part.Interval;
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            JToken change;
            int baseVersion;
            try
            {
                if (host.SendWhole || host.Version == 0)
                {
                    change = part.Whole(state);
                    baseVersion = -1;
                    host.SendWhole = false;
                    host.Wholes++;
                }
                else
                {
                    change = part.Change(state);
                    host.LastMs = watch.Elapsed.TotalMilliseconds;
                    host.MaxMs = Math.Max(host.MaxMs, host.LastMs);
                    if (change == null)
                    {
                        continue;
                    }

                    baseVersion = host.Version;
                    host.Changes++;
                }
            }
            catch (Exception e)
            {
                LogError($"Could not read state part {part.Name}: {e}");
                host.NextLook = now + 10f;
                host.SendWhole = true;
                continue;
            }

            host.Version++;
            byte[] data = new StatePartNetworkEvent(m_NetworkDispatcher.CreatePacket(), key, part.Name, baseVersion, host.Version, change).Serialize();
            host.Bytes += data.Length;
            host.LastBytes = data.Length;
            m_RealtimeLayer.SendCustomPacket(AtsPackets.StatePart, data, guests);
        }
    }

    private void SendWholeNext(IEnumerable<string> parts)
    {
        foreach (string name in parts)
        {
            if (m_Host.TryGetValue(name, out HostPart host))
            {
                host.SendWhole = true;
                host.NextLook = 0f;
            }
        }
    }

    private void OnStateRequest(StateRequestNetworkEvent request)
    {
        if (!m_RealtimeLayer.LocalPlayerIsHost || request.SettlementKey != m_HostKey)
        {
            return;
        }

        m_RequestsReceived++;
        IPlayer guest = request.Packet.OriginalSender ?? request.Packet.Sender;
        Session.Trace($"{guest?.Name} asked for state part(s) {request.Parts} whole.");
        SendWholeNext(request.Parts.Length == 0 ? StateParts.All.Select(p => p.Name) : request.Parts.Split(','));
    }

    private void OnSettlementReady(SettlementReadyNetworkEvent ready)
    {
        if (m_RealtimeLayer.LocalPlayerIsHost && ready.Key == m_HostKey)
        {
            SendWholeNext(StateParts.All.Select(p => p.Name));
        }
    }

    // ---- a guest ----

    private void ResetGuest(string key)
    {
        m_GuestKey = key;
        m_GuestSince = Time.unscaledTime;
        m_Guest.Clear();
        foreach (StatePart part in StateParts.All)
        {
            m_Guest[part.Name] = new GuestPart();
        }
    }

    /// <summary>This game shows the host's settlement <paramref name="key"/>: its state is the host's to write.</summary>
    public static bool ShowsHostSettlement(string key)
    {
        string here = SettlementSyncService.SettlementKey();
        return here != null && here == key && GuestSimulation.Off && Session.Instance.Settlement.HostSettlement == key;
    }

    private void GuestUpdate()
    {
        string key = SettlementSyncService.SettlementKey();
        if (key == null || !ShowsHostSettlement(key))
        {
            if (m_GuestKey.Length > 0)
            {
                ResetGuest("");
            }

            return;
        }

        if (key != m_GuestKey)
        {
            ResetGuest(key);
        }

        // A part not had whole a few seconds in (its whole lost, or sent before this game had loaded) is asked for
        if (Time.unscaledTime - m_GuestSince > 3f)
        {
            List<string> missing = m_Guest.Where(p => p.Value.Version < 0 && Time.unscaledTime - p.Value.LastRequest > 5f).Select(p => p.Key).ToList();
            if (missing.Count > 0)
            {
                Request(missing);
            }
        }
    }

    private void Request(List<string> parts)
    {
        IPlayer host = m_RealtimeLayer.GetHostPlayer();
        if (host == null)
        {
            return;
        }

        foreach (string name in parts)
        {
            m_Guest[name].LastRequest = Time.unscaledTime;
        }

        Session.Trace($"Asking the host for state part(s) {string.Join(",", parts)} whole.");
        m_RealtimeLayer.SendCustomPacket(AtsPackets.StateRequest, new StateRequestNetworkEvent(m_NetworkDispatcher.CreatePacket(), m_GuestKey, string.Join(",", parts)).Serialize(), host.ActorID);
    }

    private void OnStatePart(StatePartNetworkEvent changed)
    {
        if (m_RealtimeLayer.LocalPlayerIsHost)
        {
            return;
        }

        StatePart part = StateParts.Find(changed.Part);
        if (part == null || changed.SettlementKey != m_GuestKey || !ShowsHostSettlement(changed.SettlementKey))
        {
            m_Dropped++;
            return;
        }

        GuestPart guest = m_Guest[part.Name];
        guest.Bytes += changed.Size;
        bool whole = changed.BaseVersion < 0;
        if (!whole && changed.BaseVersion != guest.Version)
        {
            // Not the version this game holds (a whole it never had, or one lost): asks for the whole part
            guest.OutOfStep++;
            if (Time.unscaledTime - guest.LastRequest > 2f)
            {
                guest.Version = -1;
                Request(new List<string> { part.Name });
            }

            return;
        }

        SettlementState state = State();
        object before;
        try
        {
            JToken change = JToken.Parse(changed.Json);
            before = part.Before(state);
            part.Apply(state, whole ? StateJson.Whole(change) : change);
            guest.Version = changed.Version;
            if (whole)
            {
                guest.Wholes++;
            }
            else
            {
                guest.Applied++;
            }
        }
        catch (Exception e)
        {
            guest.Failed++;
            guest.Version = -1;
            guest.LastError = e.Message;
            LogError($"Could not write the host's state part {part.Name} (version {changed.Version}): {e}");
            if (Time.unscaledTime - guest.LastRequest > 2f)
            {
                Request(new List<string> { part.Name });
            }

            return;
        }

        // The state is written: what the screen makes of it is the hook's, and a hook that fails leaves the state as it is
        try
        {
            part.After(state, before);
        }
        catch (Exception e)
        {
            guest.HookFailed++;
            guest.LastError = "hook: " + e.Message;
            LogError($"The hook of state part {part.Name} failed (version {changed.Version}): {e}");
        }
    }

    public Dictionary<string, object> Report(bool detail)
    {
        Dictionary<string, object> report = new Dictionary<string, object>
        {
            ["settlement"] = m_RealtimeLayer.HasJoinedRoom && m_RealtimeLayer.LocalPlayerIsHost ? m_HostKey : m_GuestKey,
            ["dropped"] = m_Dropped,
            ["requestsReceived"] = m_RequestsReceived,
            ["host"] = m_Host.ToDictionary(p => p.Key, p => (object)new Dictionary<string, object>
            {
                ["version"] = p.Value.Version,
                ["changes"] = p.Value.Changes,
                ["wholes"] = p.Value.Wholes,
                ["bytes"] = p.Value.Bytes,
                ["lastBytes"] = p.Value.LastBytes,
                ["lastMs"] = Math.Round(p.Value.LastMs, 2),
                ["maxMs"] = Math.Round(p.Value.MaxMs, 2),
            }),
            ["guest"] = m_Guest.ToDictionary(p => p.Key, p => (object)new Dictionary<string, object>
            {
                ["version"] = p.Value.Version,
                ["applied"] = p.Value.Applied,
                ["wholes"] = p.Value.Wholes,
                ["outOfStep"] = p.Value.OutOfStep,
                ["failed"] = p.Value.Failed,
                ["hookFailed"] = p.Value.HookFailed,
                ["bytes"] = p.Value.Bytes,
                ["lastError"] = p.Value.LastError,
            }),
            ["objects"] = GuestObjects.Report(),
            ["mapMembersMs"] = (StateParts.Find("world") as MapPart)?.MemberMs,
            ["puppets"] = Session.Instance.Actors.Report(),
        };
        if (detail)
        {
            report["viewEvents"] = ViewEvents.Report();
        }

        return report;
    }

    /// <summary>TEST AID: the host sends every part whole at its next look (or this guest asks for them).</summary>
    public void TestSendWhole()
    {
        if (m_RealtimeLayer.LocalPlayerIsHost)
        {
            SendWholeNext(StateParts.All.Select(p => p.Name));
        }
        else if (m_GuestKey.Length > 0)
        {
            Request(StateParts.All.Select(p => p.Name).ToList());
        }
    }

    internal static byte[] Pack(string json, out bool deflated, out int rawLength)
    {
        byte[] raw = Encoding.UTF8.GetBytes(json);
        rawLength = raw.Length;
        deflated = raw.Length > DeflateFrom;
        return deflated ? SnapshotTransfer.Compress(raw) : raw;
    }
}

/// <summary>
/// R-04: one part of the host's settlement, whole (<see cref="BaseVersion"/> -1) or what changed since the version
/// <see cref="BaseVersion"/>; the guest then holds <see cref="Version"/>. Host to guests, not sequenced: a guest checks
/// the versions itself.
/// </summary>
internal readonly struct StatePartNetworkEvent : INetworkEvent
{
    public PacketCodes PacketCode => AtsPackets.StatePart;

    public readonly Packet Packet;
    public readonly string SettlementKey;
    public readonly string Part;
    public readonly int BaseVersion;
    public readonly int Version;
    public readonly string Json;
    public readonly int Size;

    public StatePartNetworkEvent(Packet packet, BinaryReader reader)
    {
        Packet = packet;
        SettlementKey = reader.ReadString();
        Part = reader.ReadString();
        BaseVersion = reader.ReadInt32();
        Version = reader.ReadInt32();
        bool deflated = reader.ReadBoolean();
        int rawLength = reader.ReadInt32();
        int length = reader.ReadInt32();
        byte[] payload = reader.ReadBytes(length);
        Json = Encoding.UTF8.GetString(deflated ? SnapshotTransfer.Decompress(payload, rawLength) : payload);
        Size = length;
    }

    public StatePartNetworkEvent(Packet packet, string settlementKey, string part, int baseVersion, int version, JToken change)
    {
        Packet = packet;
        SettlementKey = settlementKey ?? "";
        Part = part;
        BaseVersion = baseVersion;
        Version = version;
        Json = change.ToString(Formatting.None);
        Size = 0;
    }

    public byte[] Serialize()
    {
        byte[] payload = StateSyncService.Pack(Json, out bool deflated, out int rawLength);
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(SettlementKey ?? "");
            writer.Write(Part ?? "");
            writer.Write(BaseVersion);
            writer.Write(Version);
            writer.Write(deflated);
            writer.Write(rawLength);
            writer.Write(payload.Length);
            writer.Write(payload);
        }

        return stream.ToArray();
    }
}

/// <summary>R-04: a guest asks the host for parts of its settlement whole (their names, comma-separated; "" for every part).</summary>
internal readonly struct StateRequestNetworkEvent : INetworkEvent
{
    public PacketCodes PacketCode => AtsPackets.StateRequest;

    public readonly Packet Packet;
    public readonly string SettlementKey;
    public readonly string Parts;

    public StateRequestNetworkEvent(Packet packet, BinaryReader reader)
    {
        Packet = packet;
        SettlementKey = reader.ReadString();
        Parts = reader.ReadString();
    }

    public StateRequestNetworkEvent(Packet packet, string settlementKey, string parts)
    {
        Packet = packet;
        SettlementKey = settlementKey ?? "";
        Parts = parts ?? "";
    }

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(SettlementKey ?? "");
            writer.Write(Parts ?? "");
        }

        return stream.ToArray();
    }
}
