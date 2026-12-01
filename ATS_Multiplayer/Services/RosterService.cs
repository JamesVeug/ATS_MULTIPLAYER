using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RealtimeService;
using RealtimeService.Events;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using UnityEngine;

namespace ATS_Multiplayer.Services;

/// <summary>
/// U-05: what the Players menu shows of each player, and the host's removal of one.
/// <para>Where each player is (main menu, world map, settlement, loading) and how long they have been in the session: every
/// game tells the others its own (<see cref="PlayerStateNetworkEvent"/>, 166) as it changes, when someone joins, and every
/// ten seconds; the time as seconds in, so no two clocks need agree.</para>
/// <para>The host's removal is the shared network code's <see cref="KickPlayerNetworkEvent"/>, sent by the host to every
/// guest: the removed guest's game leaves the room and goes home to its own profile with the reason (<see cref="Session.Removed"/>);
/// the others are told. A guest's game leaves by itself, as the Tales of the Shire mod's does: neither transport can force
/// a game out, and a game that stays is logged on the host after ten seconds.</para>
/// </summary>
internal class RosterService : ANetworkService
{
    public override ServiceTypes ServiceType => AtsPackets.RosterService;

    private const byte Layout = 1;
    private const float KeepAliveEvery = 10f;
    private const float LeaveWaitSeconds = 10f;

    public sealed class Entry
    {
        public GameState.Phase Phase = GameState.Phase.Other;
        public float JoinedAt = -1f;
        public float HeardAt;

        /// <summary>P-07: the avatar the player told (a key of <see cref="Avatars"/>).</summary>
        public string Avatar;
    }

    private sealed class Removal
    {
        public string Name;
        public float SentAt;
        public bool Warned;
    }

    private readonly Dictionary<int, Entry> m_Entries = new();
    private readonly Dictionary<int, Removal> m_Pending = new();
    // Actors removed lately, so the panel says "removed" rather than "left" for them
    private readonly Dictionary<int, float> m_RemovedAt = new();
    private float m_InSince = -1f;
    private GameState.Phase m_LastSent = GameState.Phase.Other;
    private string m_AvatarSent;
    private float m_NextKeepAlive;
    private int m_PlayerCount;
    private bool m_SendNow;

    public int StatesSent { get; private set; }
    public int StatesReceived { get; private set; }
    public int RemovalsSent { get; private set; }
    public string LastRemoval { get; private set; } = "";
    public int RemovedFromSessions { get; private set; }

    protected override void StartListeningForPackets()
    {
        OnPreSendPacket<PlayerStateNetworkEvent>(_ => true);
        OnReceivedPacket<PlayerStateNetworkEvent>(OnPlayerState);
        // Sent by the host itself to its guests (SendCustomPacket): the pre-send callback only keeps a Broadcast from being dropped
        OnPreSendPacket<KickPlayerNetworkEvent>(_ => m_RealtimeLayer.LocalPlayerIsHost);
        OnReceivedPacket<KickPlayerNetworkEvent>(OnKick);
    }

    public override void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
    {
        base.OnRoomStatusChanged(Room, roomChangeType);
        m_Entries.Clear();
        m_Pending.Clear();
        m_PlayerCount = 0;
        m_InSince = roomChangeType == RoomChangeType.Left ? -1f : Time.realtimeSinceStartup;
        m_SendNow = roomChangeType != RoomChangeType.Left;
    }

    public override void GetSyncPacketData(BinaryWriter writer) => writer.Write(Layout);

    public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
    {
        if (reader.ReadByte() != Layout)
        {
            LogError("The host's players part is of another layout: the host runs another version of the mod.");
            return false;
        }

        return true;
    }

    // ---- where each player is ----

    /// <summary>This game's phase as the menu says it: a phase between two scenes is loading.</summary>
    private static GameState.Phase LocalPhase()
    {
        GameState.Phase phase = GameState.Current;
        return phase is GameState.Phase.Menu or GameState.Phase.WorldMap or GameState.Phase.Game ? phase : GameState.Phase.Loading;
    }

    /// <summary>What this game knows of a player: where they are and since when they have been in (null: not heard yet).</summary>
    public Entry Of(IPlayer player)
    {
        if (player == null)
        {
            return null;
        }

        if (player.IsLocal)
        {
            return new Entry { Phase = LocalPhase(), JoinedAt = m_InSince, HeardAt = Time.realtimeSinceStartup };
        }

        return m_Entries.TryGetValue(player.ActorID, out Entry entry) ? entry : null;
    }

    /// <summary>Whether this player was removed by the host in the last minute (the panel's notice says so instead of "left").</summary>
    public bool RemovedLately(int actorID) => m_RemovedAt.TryGetValue(actorID, out float at) && Time.realtimeSinceStartup - at < 60f;

    private void LateUpdate()
    {
        if (!m_RealtimeLayer.HasJoinedRoom)
        {
            return;
        }

        float now = Time.realtimeSinceStartup;
        int count = m_RealtimeLayer.ActivePlayers.Count;
        GameState.Phase phase = LocalPhase();
        string avatar = Avatars.Local(m_RealtimeLayer.LocalPlayerActorID) ?? "";
        bool send = m_SendNow || phase != m_LastSent || count > m_PlayerCount || now >= m_NextKeepAlive || avatar != m_AvatarSent;
        m_PlayerCount = count;
        if (send && IsSynced)
        {
            SendState(phase, now);
        }

        WatchRemovals(now);
    }

    private void SendState(GameState.Phase phase, float now)
    {
        m_SendNow = false;
        m_LastSent = phase;
        m_AvatarSent = Avatars.Local(m_RealtimeLayer.LocalPlayerActorID) ?? "";
        m_NextKeepAlive = now + KeepAliveEvery;
        int[] others = m_RealtimeLayer.ActivePlayers.Where(p => !p.IsLocal).Select(p => p.ActorID).ToArray();
        if (others.Length == 0)
        {
            return;
        }

        float secondsIn = m_InSince < 0f ? 0f : now - m_InSince;
        byte[] data = new PlayerStateNetworkEvent(m_NetworkDispatcher.CreatePacket(), (byte)phase, secondsIn, m_AvatarSent).Serialize();
        m_RealtimeLayer.SendCustomPacket(AtsPackets.PlayerState, data, others);
        StatesSent++;
    }

    private void OnPlayerState(PlayerStateNetworkEvent state)
    {
        IPlayer sender = state.Packet.OriginalSender ?? state.Packet.Sender;
        if (sender == null || sender.IsLocal)
        {
            return;
        }

        StatesReceived++;
        float now = Time.realtimeSinceStartup;
        if (!m_Entries.TryGetValue(sender.ActorID, out Entry entry))
        {
            entry = new Entry();
            m_Entries[sender.ActorID] = entry;
        }

        entry.Phase = Enum.IsDefined(typeof(GameState.Phase), (int)state.Phase) ? (GameState.Phase)state.Phase : GameState.Phase.Other;
        entry.JoinedAt = now - Mathf.Max(0f, state.SecondsIn);
        entry.HeardAt = now;
        entry.Avatar = state.Avatar;
    }

    // ---- the host's removal of a player ----

    /// <summary>The host: takes a guest out of the session. Returns why not, or null.</summary>
    public string Kick(int actorID)
    {
        if (!m_RealtimeLayer.HasJoinedRoom || !m_RealtimeLayer.LocalPlayerIsHost)
        {
            return "only the host can remove a player";
        }

        IPlayer target = m_RealtimeLayer.ActivePlayers.FirstOrDefault(p => p.ActorID == actorID);
        if (target == null)
        {
            return "that player is not in the session";
        }

        if (target.IsLocal)
        {
            return "the host cannot remove itself: close the session instead";
        }

        int[] guests = m_RealtimeLayer.ActivePlayers.Where(p => !p.IsLocal).Select(p => p.ActorID).ToArray();
        byte[] data = new KickPlayerNetworkEvent(m_NetworkDispatcher.CreatePacket(), actorID).Serialize();
        m_RealtimeLayer.SendCustomPacket(PacketCodes.KickPlayer, data, guests);
        m_Pending[actorID] = new Removal { Name = target.Name, SentAt = Time.realtimeSinceStartup };
        m_RemovedAt[actorID] = Time.realtimeSinceStartup;
        RemovalsSent++;
        LastRemoval = $"{target.Name} ({actorID})";
        Session.Tell($"You removed {target.Name} from the session.");
        return null;
    }

    private void OnKick(KickPlayerNetworkEvent kick)
    {
        IPlayer sender = kick.Packet.OriginalSender ?? kick.Packet.Sender;
        if (sender == null || !sender.IsHost || sender.IsLocal)
        {
            return;
        }

        IPlayer local = m_RealtimeLayer.GetLocalPlayer();
        if (local != null && kick.KickedActorNumber == local.ActorID)
        {
            RemovedFromSessions++;
            LogWarning("The host has removed this player from the session: leaving it.");
            Session.Instance?.Removed();
            return;
        }

        m_RemovedAt[kick.KickedActorNumber] = Time.realtimeSinceStartup;
        IPlayer removed = m_RealtimeLayer.GetPlayerByActorID(kick.KickedActorNumber);
        Session.Tell($"The host removed {removed?.Name ?? "a player"} from the session.");
    }

    // The host: a removed guest whose game has not left after a while is logged (its game may run another build)
    private void WatchRemovals(float now)
    {
        if (m_Pending.Count == 0)
        {
            return;
        }

        foreach (KeyValuePair<int, Removal> pending in m_Pending.ToList())
        {
            if (m_RealtimeLayer.ActivePlayers.All(p => p.ActorID != pending.Key))
            {
                Log($"{pending.Value.Name} left the session after being removed ({now - pending.Value.SentAt:0.0} s).");
                m_Pending.Remove(pending.Key);
            }
            else if (!pending.Value.Warned && now - pending.Value.SentAt > LeaveWaitSeconds)
            {
                pending.Value.Warned = true;
                LogWarning($"{pending.Value.Name} was removed {LeaveWaitSeconds:0} s ago and is still in the session: their game did not leave.");
                Session.Tell($"{pending.Value.Name}'s game did not leave the session.");
            }
        }
    }

    public Dictionary<string, object> Report() => new()
    {
        ["statesSent"] = StatesSent,
        ["statesReceived"] = StatesReceived,
        ["removalsSent"] = RemovalsSent,
        ["lastRemoval"] = LastRemoval,
        ["removedFromSessions"] = RemovedFromSessions,
        ["pendingRemovals"] = m_Pending.Values.Select(p => p.Name).ToList(),
    };
}

/// <summary>U-05: where a player's game is and how long it has been in the session (to every other player).</summary>
internal readonly struct PlayerStateNetworkEvent : INetworkEvent
{
    public PacketCodes PacketCode => AtsPackets.PlayerState;

    public readonly Packet Packet;
    public readonly byte Phase;
    public readonly float SecondsIn;

    /// <summary>P-07: the player's avatar (a key of <see cref="Avatars"/>).</summary>
    public readonly string Avatar;

    public PlayerStateNetworkEvent(Packet packet, BinaryReader reader)
    {
        Packet = packet;
        Phase = reader.ReadByte();
        SecondsIn = reader.ReadSingle();
        Avatar = reader.ReadString();
    }

    public PlayerStateNetworkEvent(Packet packet, byte phase, float secondsIn, string avatar)
    {
        Packet = packet;
        Phase = phase;
        SecondsIn = secondsIn;
        Avatar = avatar ?? "";
    }

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Phase);
            writer.Write(SecondsIn);
            writer.Write(Avatar);
        }

        return stream.ToArray();
    }
}
