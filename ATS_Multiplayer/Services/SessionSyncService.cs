using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Cysharp.Threading.Tasks;
using RealtimeService;
using RealtimeService.Events;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using UnityEngine;

namespace ATS_Multiplayer.Services;

/// <summary>
/// The join handshake, by the shared framework's rule (the Tales of the Shire mod's SyncPacketService is the same steps):
/// <list type="number">
/// <item>A guest parks every incoming packet from the moment it joins the room.</item>
/// <item>It asks the host for the snapshot, with its mod and game versions: the host refuses another build.</item>
/// <item>The host takes every service's part in one call (each with its sequence table), packs them into one block and
/// sends it in pieces (<see cref="SnapshotTransfer"/>).</item>
/// <item>Once every piece is in and the block checks out, the guest applies each part, the world last: it starts loading
/// the host's world.</item>
/// <item>Once the world map is up, the parked packets are replayed in arrival order; those the snapshot already holds are
/// skipped by sequence ID (<see cref="ANetworkService.FinishSync"/>).</item>
/// </list>
/// </summary>
internal class SessionSyncService : ANetworkService
{
    public enum JoinPhase
    {
        /// <summary>Not in a room.</summary>
        None,
        /// <summary>Hosting: synced from the start.</summary>
        Host,
        /// <summary>In the room, waiting to know the host and for this game to be able to take a world.</summary>
        Joined,
        /// <summary>Asked the host for the snapshot.</summary>
        WaitingForSnapshot,
        /// <summary>Every service has its snapshot; the host's world is loading.</summary>
        LoadingWorld,
        /// <summary>The parked packets have been replayed; packets are handled as they arrive.</summary>
        Synced,
        /// <summary>The handshake failed and this game left the room.</summary>
        Failed,
    }

    public override ServiceTypes ServiceType => ServiceTypes.SyncPacketService;

    private const float ReadyWaitSeconds = 60f;
    private const float WorldLoadWaitSeconds = 300f;
    private const float LateChunkSeconds = 15f;

    public JoinPhase Phase { get; private set; } = JoinPhase.None;

    /// <summary>Why the last join failed, until the next join.</summary>
    public string FailReason { get; private set; }

    /// <summary>The host's build, from its snapshot (a guest).</summary>
    public BuildIdentity HostIdentity { get; private set; }

    // Why the host's snapshot says this game cannot play with it (set as the snapshot's part is applied)
    private string m_HostMismatch;

    public SnapshotTransfer.Receiver Transfer { get; private set; }

    public int JoinsRefused { get; private set; }
    public int SnapshotsSent { get; private set; }

    private float m_JoinedAt = -1f;
    private float m_RequestedAt = -1f;
    private float m_LastChunkAt = -1f;
    private int m_NextTransferID;

    // Bumped on every join and leave, so a step of an earlier join that finishes late does nothing
    private int m_RoomGeneration;

    protected override void StartListeningForPackets()
    {
        OnPreSendPacket<RequestSyncNetworkEvent>(_ => true);
        OnReceivedPacket<RequestSyncNetworkEvent>(OnRequestSync);
        OnPreSendPacket<SnapshotChunkNetworkEvent>(_ => true);
        OnReceivedPacket<SnapshotChunkNetworkEvent>(OnSnapshotChunk);
        OnPreSendPacket<JoinRefusedNetworkEvent>(_ => true);
        OnReceivedPacket<JoinRefusedNetworkEvent>(OnJoinRefused);
    }

    public override void GetSyncPacketData(BinaryWriter writer)
    {
        BuildIdentity.Local().Write(writer);
    }

    /// <summary>
    /// The host's build: this game checks it too (W-06), and takes the host's DLCs for the session. Applied before the
    /// world, whose load the DLCs must already answer.
    /// </summary>
    public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
    {
        BuildIdentity.TryRead(reader, out BuildIdentity host);
        HostIdentity = host;
        m_HostMismatch = BuildIdentity.Mismatch(host, BuildIdentity.Local());
        if (m_HostMismatch != null)
        {
            return false;
        }

        DlcCover.Begin(host.DLCs);
        return true;
    }

    public override void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
    {
        base.OnRoomStatusChanged(Room, roomChangeType);
        if (roomChangeType == RoomChangeType.Left)
        {
            m_RoomGeneration++;

            // A failed join leaves the room: Failed (and why) stays readable until the next join
            if (Phase != JoinPhase.Failed)
            {
                Phase = JoinPhase.None;
            }
        }
        else if (roomChangeType == RoomChangeType.Joined)
        {
            m_RoomGeneration++;
            m_JoinedAt = Time.realtimeSinceStartup;
            m_RequestedAt = m_LastChunkAt = -1f;
            FailReason = null;
            Transfer = null;
            if (m_RealtimeLayer.LocalPlayerIsHost)
            {
                Phase = JoinPhase.Host;
            }
            else
            {
                Phase = JoinPhase.Joined;
                RequestSnapshotWhenReady(m_RoomGeneration).Forget();
            }
        }
    }

    // ---- a guest ----

    private async UniTaskVoid RequestSnapshotWhenReady(int generation)
    {
        float deadline = Time.realtimeSinceStartup + ReadyWaitSeconds;
        while (m_RealtimeLayer.GetHostPlayer() == null || !ReadyForAWorld())
        {
            if (Time.realtimeSinceStartup > deadline)
            {
                break;
            }

            await UniTask.Yield();
            if (generation != m_RoomGeneration)
            {
                return;
            }
        }

        IPlayer host = m_RealtimeLayer.GetHostPlayer();
        if (host == null)
        {
            Fail($"the room named no host within {ReadyWaitSeconds} s");
            return;
        }

        if (!ReadyForAWorld())
        {
            Fail($"this game was not in the menu or on the world map within {ReadyWaitSeconds} s ({GameState.Current})");
            return;
        }

        Phase = JoinPhase.WaitingForSnapshot;
        m_RequestedAt = Time.realtimeSinceStartup;
        Log($"Asking the host ({host.Name}) for the snapshot, {m_RequestedAt - m_JoinedAt:0.000} s after joining the room. Incoming packets stay parked until the world has loaded.");
        byte[] request;
        using (MemoryStream stream = new MemoryStream())
        {
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                BuildIdentity.Local().Write(writer);
                // N-02: the proof of this game's password for the room (never the password itself)
                RoomPassword.WriteProof(writer, m_RealtimeLayer.CurrentRoom?.Name);
            }

            request = stream.ToArray();
        }

        m_RealtimeLayer.SendCustomPacket(PacketCodes.RequestSyncServices, request, host.ActorID);
    }

    /// <summary>
    /// A guest's game can take the host's world from the menu or the world map, with no profile change running; or, back
    /// after a drop (E-03), from the host's settlement it still shows on the session profile.
    /// </summary>
    private static bool ReadyForAWorld() =>
        (GameState.Current is GameState.Phase.Menu or GameState.Phase.WorldMap || GameState.Current == GameState.Phase.Game && SessionProfile.Active) &&
        !SessionProfile.Changing;

    private void OnJoinRefused(JoinRefusedNetworkEvent refused)
    {
        if (Phase != JoinPhase.WaitingForSnapshot && Phase != JoinPhase.Joined)
        {
            LogWarning($"The host refused a join this game is not making ({Phase}): {refused.Reason}");
            return;
        }

        Fail("the host refused the join: " + refused.Reason);
    }

    /// <summary>A piece of the host's snapshot. Nothing is applied until the last piece is in and the whole checks out.</summary>
    private void OnSnapshotChunk(SnapshotChunkNetworkEvent chunk)
    {
        if (Phase != JoinPhase.WaitingForSnapshot)
        {
            LogWarning($"Ignoring piece {chunk.Index + 1} of {chunk.Count} of snapshot transfer {chunk.TransferID}: not waiting for a snapshot ({Phase}).");
            return;
        }

        float now = Time.realtimeSinceStartup;
        Transfer ??= new SnapshotTransfer.Receiver();
        bool first = !Transfer.Started;
        string problem = Transfer.Accept(chunk);
        if (problem != null)
        {
            Fail($"the host's snapshot did not arrive whole: {problem}");
            return;
        }

        m_LastChunkAt = now;
        if (first)
        {
            Log($"The host's snapshot is coming as transfer {Transfer.TransferID}: {Transfer.Count} piece(s), {Transfer.PackedLength:N0} bytes" +
                (Transfer.Compressed ? $" deflated from {Transfer.RawLength:N0}" : " (not compressed)") + ".");
            WatchForLateChunks(m_RoomGeneration).Forget();
        }

        if (!Transfer.Complete)
        {
            return;
        }

        List<byte[]> parts;
        try
        {
            parts = SnapshotTransfer.Unpack(Transfer.Assemble());
        }
        catch (Exception e)
        {
            Fail($"the host's snapshot is damaged: {e.Message}");
            return;
        }

        Log($"Received the whole snapshot {now - m_RequestedAt:0.000} s after asking: {Transfer.Count} piece(s), {Transfer.RawLength:N0} bytes unpacked, {parts.Count} service(s).");
        ApplySnapshot(chunk.Packet, parts);
    }

    private async UniTaskVoid WatchForLateChunks(int generation)
    {
        while (generation == m_RoomGeneration && Phase == JoinPhase.WaitingForSnapshot && Transfer != null && !Transfer.Complete)
        {
            if (Time.realtimeSinceStartup - m_LastChunkAt > LateChunkSeconds)
            {
                Fail($"piece {Transfer.Received + 1} of {Transfer.Count} of the host's snapshot did not come within {LateChunkSeconds} s");
                return;
            }

            await UniTask.Yield();
        }
    }

    /// <summary>
    /// Applies every service's part of a whole, checked snapshot. A part without a service, or a service without a part,
    /// fails the join before anything is applied. The world goes last, so nothing has started loading if another part
    /// cannot be applied.
    /// </summary>
    private void ApplySnapshot(Packet packet, List<byte[]> parts)
    {
        List<(ANetworkService service, ServiceSyncNetworkEvent part)> applies = new List<(ANetworkService, ServiceSyncNetworkEvent)>();
        foreach (byte[] bytes in parts)
        {
            ServiceSyncNetworkEvent part;
            using (BinaryReader reader = new BinaryReader(new MemoryStream(bytes)))
            {
                part = new ServiceSyncNetworkEvent(packet, reader);
            }

            ANetworkService service = m_NetworkDispatcher.Services.FirstOrDefault(s => s.ServiceType == part.ServiceType);
            if (service == null)
            {
                Fail($"the host's snapshot has a part for service {(byte)part.ServiceType}, which this game does not have: the host runs another version of the mod");
                return;
            }

            if (applies.Any(a => a.service == service))
            {
                Fail($"the host's snapshot has two parts for {service.GetType().Name}");
                return;
            }

            applies.Add((service, part));
        }

        ANetworkService missing = m_NetworkDispatcher.Services.FirstOrDefault(s => applies.All(a => a.service != s));
        if (missing != null)
        {
            Fail($"the host's snapshot has no part for {missing.GetType().Name}: the host runs another version of the mod");
            return;
        }

        // Stable: the others keep the host's order
        applies = applies.OrderBy(a => a.service is WorldSyncService ? 1 : 0).ToList();
        foreach ((ANetworkService service, ServiceSyncNetworkEvent part) in applies)
        {
            if (!service.SyncUsingPacket(part))
            {
                Fail(service == this && m_HostMismatch != null
                    ? "this game cannot play with the host: " + m_HostMismatch
                    : $"the host's snapshot for {service.GetType().Name} could not be applied");
                return;
            }
        }

        Phase = JoinPhase.LoadingWorld;
        Log($"Every service has the host's snapshot (the host runs {HostIdentity}). Waiting for the world map to load.");
        FinishWhenWorldLoaded(m_RoomGeneration).Forget();
    }

    private async UniTaskVoid FinishWhenWorldLoaded(int generation)
    {
        WorldSyncService world = GetComponent<WorldSyncService>();
        bool loaded = await world.WaitForWorldLoaded(WorldLoadWaitSeconds);
        if (generation != m_RoomGeneration)
        {
            return;
        }

        if (!loaded)
        {
            Fail(world.LoadError != null ? $"the host's world did not load: {world.LoadError}" : $"the host's world did not load within {WorldLoadWaitSeconds} s");
            return;
        }

        (int replayed, int alreadyApplied) = FinishSync(m_NetworkDispatcher.Services);
        Phase = JoinPhase.Synced;
        Log($"Synced with the host, {Time.realtimeSinceStartup - m_JoinedAt:0.000} s after joining. Replayed {replayed} parked packet(s); skipped {alreadyApplied} the snapshot already had.");
    }

    private void Fail(string why)
    {
        Phase = JoinPhase.Failed;
        FailReason = why;
        LogError($"The join failed: {why}. Leaving the room.");
        if (m_RealtimeLayer.HasJoinedRoom)
        {
            m_ConnectionController.LeaveRoom().Forget();
        }
    }

    // ---- the host ----

    private void OnRequestSync(RequestSyncNetworkEvent request)
    {
        if (!request.Packet.Receiver.IsHost)
        {
            return; // only the host answers
        }

        IPlayer joiner = request.Packet.OriginalSender ?? request.Packet.Sender;
        BuildIdentity theirs = null;
        byte[] proof = Array.Empty<byte>();
        if (request.Data != null && request.Data.Length > 0)
        {
            using BinaryReader reader = new BinaryReader(new MemoryStream(request.Data), Encoding.UTF8);
            if (BuildIdentity.TryRead(reader, out theirs))
            {
                proof = RoomPassword.ReadProof(reader);
            }
        }

        // N-02: the password first, so a guest without it learns nothing of this game (not even its build)
        RoomPassword.Outcome password = RoomPassword.Check(m_RealtimeLayer.CurrentRoom?.Name, proof);
        if (password is RoomPassword.Outcome.Missing or RoomPassword.Outcome.Wrong)
        {
            Refuse(request.Packet, joiner, RoomPassword.Reason(password),
                password == RoomPassword.Outcome.Missing ? JoinRefusal.PasswordMissing : JoinRefusal.PasswordWrong);
            return;
        }

        // W-06: the same mod, game and other mods; the DLCs are the host's for everyone (DlcCover)
        BuildIdentity ours = BuildIdentity.Local();
        string mismatch = BuildIdentity.Mismatch(ours, theirs);
        if (mismatch != null)
        {
            Refuse(request.Packet, joiner, mismatch);
            return;
        }

        Log($"{joiner.Name} asked for the snapshot ({theirs}){(password == RoomPassword.Outcome.Matches ? ", with the session's password" : "")}.");
        if ((ours.DLCs & ~theirs.DLCs) != 0)
        {
            Log($"{joiner.Name}'s game lacks {DlcCover.Describe(ours.DLCs & ~theirs.DLCs)}: it shows this game's DLCs for the session.");
        }
        SendSnapshotTo(request.Packet, joiner, m_RoomGeneration).Forget();
    }

    private void Refuse(Packet packet, IPlayer joiner, string reason, JoinRefusal kind = JoinRefusal.Build)
    {
        JoinsRefused++;
        LogWarning($"Refusing {joiner.Name}'s join: {reason}.");
        m_RealtimeLayer.SendCustomPacket(PacketCodes.JoinRefused, new JoinRefusedNetworkEvent(packet, reason, kind).Serialize(), joiner.ActorID);
    }

    private async UniTaskVoid SendSnapshotTo(Packet request, IPlayer player, int generation)
    {
        // The host's profile must be loaded to be described (the host may be between two scenes)
        if (!await SessionProfile.WaitFor(() => GameState.MetaReady && GameState.Current != GameState.Phase.Loading, 60f))
        {
            if (StillSendingTo(player, generation))
            {
                Refuse(request, player, "the host's game is still loading; try again in a moment");
            }

            return;
        }

        if (!StillSendingTo(player, generation))
        {
            return;
        }

        // Every service in the one call: nothing can be handled between two of them
        List<byte[]> parts = new List<byte[]>();
        try
        {
            foreach (ANetworkService service in m_NetworkDispatcher.Services)
            {
                byte[] part = service.CreateSyncPacket();
                Log($"Snapshot of {service.GetType().Name}: {part.Length:N0} bytes, {service.DescribeSequenceTable()}.");
                parts.Add(part);
            }
        }
        catch (Exception e)
        {
            LogError($"The snapshot for {player.Name} could not be taken: {e}");
            Refuse(request, player, "the host's game could not describe its world");
            return;
        }

        SnapshotTransfer.Outgoing outgoing;
        try
        {
            outgoing = new SnapshotTransfer.Outgoing(SnapshotTransfer.Pack(parts));
        }
        catch (Exception e)
        {
            LogError($"The snapshot for {player.Name} could not be packed: {e}");
            Refuse(request, player, "the host's game could not pack its world");
            return;
        }

        int transferID = ++m_NextTransferID;
        int count = outgoing.Pieces.Count;
        Log($"Sending the snapshot to {player.Name} as transfer {transferID}: {parts.Count} services, {outgoing.RawLength:N0} bytes" +
            (outgoing.Compressed ? $", deflated to {outgoing.PackedLength:N0}" : "") + $"; {count} piece(s), one a frame.");
        Packet header = m_NetworkDispatcher.CreatePacket();
        for (int i = 0; i < count; i++)
        {
            if (i > 0)
            {
                await UniTask.Yield();
                if (!StillSendingTo(player, generation))
                {
                    return;
                }
            }

            m_RealtimeLayer.SendCustomPacket(PacketCodes.SnapshotChunk, outgoing.Chunk(header, transferID, i).Serialize(), player.ActorID);
        }

        SnapshotsSent++;
        Log($"Sent the snapshot to {player.Name} (transfer {transferID}, {count} piece(s)).");
    }

    /// <summary>This game still hosts the room the request came in, and the player who asked is still in it.</summary>
    private bool StillSendingTo(IPlayer player, int generation)
    {
        return generation == m_RoomGeneration && m_RealtimeLayer.LocalPlayerIsHost && m_RealtimeLayer.GetPlayerByActorID(player.ActorID) != null;
    }
}
