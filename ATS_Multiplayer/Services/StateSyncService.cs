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
        public int Checks;
        public int CheckSlice;
    }

    /// <summary>
    /// R-14: milliseconds of a frame the host's looks may take before the rest wait for the next frame (at least one look
    /// a frame, the most overdue first), so parts due together are spread over frames instead of one frame doing them all.
    /// </summary>
    private const double FrameBudgetMs = 3.0;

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
        public int ChecksPassed;
        public int ChecksSkipped;
        public int Repairs;
        public float LastRepair = -1f;
        public double CheckMs;
    }

    /// <summary>R-13: seconds of real time between two checks, each of the next part in turn.</summary>
    private const float CheckInterval = 0.5f;

    private float m_NextCheck;
    private int m_CheckIndex;
    private int m_Deferred;

    // Q-01: the host's settlement has ended and every part was sent at once, the result last
    private bool m_EndFlushed;
    private int m_EndFlushes;
    private int m_ActionFlushes;
    private int m_Repairs;
    private string m_LastRepair = "";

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
        OnPreSendPacket<StateCheckNetworkEvent>(_ => true);
        OnReceivedPacket<StateCheckNetworkEvent>(OnStateCheck);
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
        SyncMeter.Frame();
        if (!m_RealtimeLayer.HasJoinedRoom)
        {
            return;
        }

        if (m_RealtimeLayer.LocalPlayerIsHost)
        {
            SyncMeter.Measure("state", HostUpdate);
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
        m_EndFlushed = false;
        int index = 0;
        foreach (StatePart part in StateParts.All)
        {
            // R-14: their first looks a frame or two apart, so parts of the same interval do not fall due together
            m_Host[part.Name] = new HostPart { NextLook = Time.unscaledTime + 0.03f * index++ };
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

        // Q-01: the settlement won or lost. A guest's result screen reads its state once, as the result reaches it
        // (ObjectivesPart's hook), so everything the result counts (the last order, the stats) must be there first: every
        // part is looked at in this frame, over the budget, the result's own part last, all on the one reliable channel
        bool flush = !m_EndFlushed && (state.gameObjectives.hasWon || state.gameObjectives.hasLost);
        if (flush)
        {
            m_EndFlushed = true;
            m_EndFlushes++;
            foreach (HostPart part in m_Host.Values)
            {
                part.NextLook = 0f;
            }

            Log("The settlement has ended: sending every part now, the result last.");
        }

        System.Diagnostics.Stopwatch frame = System.Diagnostics.Stopwatch.StartNew();
        // The most overdue first; the rest of the due parts wait for the next frame once the budget is spent
        IEnumerable<StatePart> due = StateParts.All.Where(p => now >= m_Host[p.Name].NextLook).OrderBy(p => m_Host[p.Name].NextLook);
        if (flush)
        {
            due = StateParts.All.OrderBy(p => p.Name == nameof(SettlementState.gameObjectives) ? 1 : 0);
        }

        foreach (StatePart part in due.ToList())
        {
            HostPart host = m_Host[part.Name];
            if (!flush && frame.Elapsed.TotalMilliseconds > FrameBudgetMs)
            {
                m_Deferred++;
                break;
            }

            host.NextLook = Mathf.Max(host.NextLook + part.Interval, now + part.Interval * 0.5f);
            SendPart(part, host, key, guests, state, now, flush);
        }

        if (now >= m_NextCheck)
        {
            m_NextCheck = now + CheckInterval;
            SendCheck(key, guests);
        }
    }

    /// <summary>
    /// One part looked at on the host and what changed sent (the whole part when it is owed one). <paramref name="readAll"/>:
    /// a large part read whole rather than a slice (<see cref="StatePart.ChangeAll"/>).
    /// </summary>
    private void SendPart(StatePart part, HostPart host, string key, int[] guests, SettlementState state, float now, bool readAll)
    {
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
                change = readAll ? part.ChangeAll(state) : part.Change(state);
                host.LastMs = watch.Elapsed.TotalMilliseconds;
                host.MaxMs = Math.Max(host.MaxMs, host.LastMs);
                if (change == null)
                {
                    return;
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
            return;
        }

        host.Version++;
        byte[] data = new StatePartNetworkEvent(m_NetworkDispatcher.CreatePacket(), key, part.Name, baseVersion, host.Version, change).Serialize();
        host.Bytes += data.Length;
        host.LastBytes = data.Length;
        SyncMeter.Sent(data.Length * guests.Length);
        m_RealtimeLayer.SendCustomPacket(AtsPackets.StatePart, data, guests);
    }

    /// <summary>
    /// The host, right after doing a guest's action (<see cref="ActionSyncService"/>): every part read whole (no slice) and
    /// what changed sent at once, before the answer goes, on the same reliable channel. So a guest has the action's outcome
    /// when the answer reaches it (its open panel is shown again then: <see cref="GuestPanels"/>), instead of up to a second
    /// or two later as the parts' own looks come round (the user, 2026-12-08: workers and recipes were slow to show).
    /// </summary>
    public void HostFlushNow()
    {
        if (!m_RealtimeLayer.HasJoinedRoom || !m_RealtimeLayer.LocalPlayerIsHost)
        {
            return;
        }

        string key = SettlementSyncService.SettlementKey();
        if (key == null || key != m_HostKey)
        {
            return;
        }

        int[] guests = m_RealtimeLayer.ActivePlayers.Where(p => !p.IsLocal).Select(p => p.ActorID).ToArray();
        if (guests.Length == 0)
        {
            return;
        }

        SyncMeter.Measure("state", () =>
        {
            SettlementState state = State();
            float now = Time.unscaledTime;
            foreach (StatePart part in StateParts.All)
            {
                SendPart(part, m_Host[part.Name], key, guests, state, now, true);
            }
        });
        m_ActionFlushes++;
    }

    /// <summary>
    /// R-13: the hash of the next part in turn as last sent, at its version: a guest at that version that holds anything
    /// else asks for the part whole. Sent after the part's own change of this frame, on the same reliable channel, so a
    /// guest has the version it names unless a change was lost or refused.
    /// </summary>
    private void SendCheck(string key, int[] guests)
    {
        for (int tries = 0; tries < StateParts.All.Length; tries++)
        {
            StatePart part = StateParts.All[m_CheckIndex++ % StateParts.All.Length];
            HostPart host = m_Host[part.Name];
            if (host.Version <= 0 || host.SendWhole)
            {
                continue;
            }

            string hash;
            int slice = host.CheckSlice++ % part.CheckSlices;
            try
            {
                hash = part.SentHash(slice);
            }
            catch (Exception e)
            {
                LogError($"Could not hash state part {part.Name}: {e}");
                continue;
            }

            if (hash == null)
            {
                continue;
            }

            host.Checks++;
            byte[] data = new StateCheckNetworkEvent(m_NetworkDispatcher.CreatePacket(), key, part.Name, host.Version, slice, hash).Serialize();
            SyncMeter.Sent(data.Length * guests.Length);
            m_RealtimeLayer.SendCustomPacket(AtsPackets.StateCheck, data, guests);
            return;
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

        SyncMeter.Received(changed.Size);
        // The host's state written, and what the hooks do with it: this mod's own code, never a guest's action (C-01)
        using (GuestActions.Allowed())
        {
            SyncMeter.Measure("state", () => WriteStatePart(changed));
        }
    }

    private void WriteStatePart(StatePartNetworkEvent changed)
    {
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

    /// <summary>
    /// R-13, a guest: the host's hash of a part at a version. At that version, this game's own part is hashed the same way;
    /// when it differs, the part is asked for whole and written in place over this game's (never a reload), and counted.
    /// </summary>
    private void OnStateCheck(StateCheckNetworkEvent check)
    {
        if (!m_RealtimeLayer.LocalPlayerIsHost)
        {
            SyncMeter.Measure("checks", () => Check(check));
        }
    }

    private void Check(StateCheckNetworkEvent check)
    {
        if (check.SettlementKey != m_GuestKey || !ShowsHostSettlement(check.SettlementKey))
        {
            return;
        }

        StatePart part = StateParts.Find(check.Part);
        if (part == null || !m_Guest.TryGetValue(part.Name, out GuestPart guest))
        {
            return;
        }

        // A building this guest's player is moving is lifted on its own game until the move is asked (C-03): not a difference to repair
        if (guest.Version != check.Version || (part.Name == "buildings" && Eremite.Controller.GameController.Instance?.GameServices?.ModeService?.BuildingMovingMode.Value == true))
        {
            guest.ChecksSkipped++;
            return;
        }

        string hash;
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            hash = part.GuestHash(State(), check.Slice);
        }
        catch (Exception e)
        {
            LogError($"Could not hash state part {part.Name}: {e}");
            return;
        }
        finally
        {
            guest.CheckMs = watch.Elapsed.TotalMilliseconds;
        }

        if (hash == check.Hash)
        {
            guest.ChecksPassed++;
            return;
        }

        guest.Repairs++;
        guest.LastRepair = Time.unscaledTime;
        m_Repairs++;
        m_LastRepair = $"{part.Name} at version {check.Version} (slice {check.Slice})";
        Plugin.Log.LogInfo($"State part {part.Name} differs from the host's at version {check.Version}: asking for it whole.");
        if (Time.unscaledTime - guest.LastRequest > 1f)
        {
            Request(new List<string> { part.Name });
        }
    }

    /// <summary>
    /// TEST AID (R-13), a guest: a part of this game's settlement changed by hand, as a fault would change it, for the
    /// checks to find and put right.
    /// </summary>
    public string TestDamage(string partName)
    {
        if (m_RealtimeLayer.LocalPlayerIsHost || m_GuestKey.Length == 0)
        {
            throw new InvalidOperationException("only a guest in the host's settlement");
        }

        SettlementState state = State();
        switch (partName)
        {
            case "gameObjectives":
                state.gameObjectives.reputation += 0.5f;
                return $"reputation now {state.gameObjectives.reputation}";
            case "goods":
                string good = state.goods.goods.goods.Keys.FirstOrDefault() ?? throw new InvalidOperationException("the main storage holds nothing");
                state.goods.goods.goods[good] += 7;
                return $"{good} now {state.goods.goods.goods[good]}";
            case "hostility":
                state.hostility.points += 10;
                return $"hostility points now {state.hostility.points}";
            case "effects":
                string perk = state.effects.perks.Keys.FirstOrDefault() ?? throw new InvalidOperationException("no perks");
                state.effects.perks.Remove(perk);
                return $"perk {perk} removed";
            case "buildings":
                Eremite.Buildings.BuildingState building = GuestObjects.BuildingStates(state).Values.FirstOrDefault(b => b.finished) ?? throw new InvalidOperationException("no building");
                building.isSleeping = !building.isSleeping;
                return $"building {building.id} asleep now {building.isSleeping}";
            default:
                throw new ArgumentException("give {part}: gameObjectives, goods, hostility, effects or buildings");
        }
    }

    public Dictionary<string, object> Report(bool detail)
    {
        Dictionary<string, object> report = new Dictionary<string, object>
        {
            ["settlement"] = m_RealtimeLayer.HasJoinedRoom && m_RealtimeLayer.LocalPlayerIsHost ? m_HostKey : m_GuestKey,
            ["dropped"] = m_Dropped,
            ["requestsReceived"] = m_RequestsReceived,
            ["looksDeferred"] = m_Deferred,
            ["endFlushes"] = m_EndFlushes,
            ["actionFlushes"] = m_ActionFlushes,
            ["host"] = m_Host.ToDictionary(p => p.Key, p => (object)new Dictionary<string, object>
            {
                ["version"] = p.Value.Version,
                ["changes"] = p.Value.Changes,
                ["wholes"] = p.Value.Wholes,
                ["bytes"] = p.Value.Bytes,
                ["lastBytes"] = p.Value.LastBytes,
                ["lastMs"] = Math.Round(p.Value.LastMs, 2),
                ["maxMs"] = Math.Round(p.Value.MaxMs, 2),
                ["checks"] = p.Value.Checks,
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
                ["checksPassed"] = p.Value.ChecksPassed,
                ["checksSkipped"] = p.Value.ChecksSkipped,
                ["repairs"] = p.Value.Repairs,
                ["lastRepairSecondsAgo"] = p.Value.LastRepair < 0 ? null : Math.Round(Time.unscaledTime - p.Value.LastRepair, 1),
                ["checkMs"] = Math.Round(p.Value.CheckMs, 2),
            }),
            ["repairs"] = m_Repairs,
            ["lastRepair"] = m_LastRepair,
            ["news"] = Session.Instance.News?.Report(),
            ["meter"] = SyncMeter.Report(),
            ["looksSeeded"] = SameLooks.Seeded,
            ["actions"] = GuestActions.Report(),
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

/// <summary>R-13: the host's hash of one part as it sent it at a version (host to guests). Not sequenced.</summary>
internal readonly struct StateCheckNetworkEvent : INetworkEvent
{
    public PacketCodes PacketCode => AtsPackets.StateCheck;

    public readonly Packet Packet;
    public readonly string SettlementKey;
    public readonly string Part;
    public readonly int Version;
    public readonly int Slice;
    public readonly string Hash;

    public StateCheckNetworkEvent(Packet packet, BinaryReader reader)
    {
        Packet = packet;
        SettlementKey = reader.ReadString();
        Part = reader.ReadString();
        Version = reader.ReadInt32();
        Slice = reader.ReadInt32();
        Hash = reader.ReadString();
    }

    public StateCheckNetworkEvent(Packet packet, string settlementKey, string part, int version, int slice, string hash)
    {
        Packet = packet;
        SettlementKey = settlementKey ?? "";
        Part = part ?? "";
        Version = version;
        Slice = slice;
        Hash = hash ?? "";
    }

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(SettlementKey);
            writer.Write(Part);
            writer.Write(Version);
            writer.Write(Slice);
            writer.Write(Hash);
        }

        return stream.ToArray();
    }
}
