using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ATS_Multiplayer.StateSync;
using Eremite.Characters;
using Eremite.Characters.Automatons;
using Eremite.Characters.Npcs;
using Eremite.Characters.Villagers;
using Eremite.Controller;
using Eremite.Services;
using RealtimeService;
using RealtimeService.Events;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using UnityEngine;

namespace ATS_Multiplayer.Services;

/// <summary>
/// R-08: a guest's villagers, automatons and traders are puppets of the host's. Five times a second the host sends where each one
/// is, its rotation, whether it is shown (a villager inside a building is not) and its animator's flags (working,
/// building, carrying, the gathering animations) in unreliable packets (<see cref="ActorMotionNetworkEvent"/>; a lost
/// one is replaced by the next). A guest plays them back a moment behind, between the two samples around that moment, so
/// they walk smoothly; their walking animation follows the speed they are moved at (<c>Patches/GuestActors_Patches</c>).
/// Arrivals, deaths, leaving, jobs and what they carry come with the state (<see cref="ActorsPart"/>).
/// </summary>
internal class ActorSyncService : ANetworkService
{
    public override ServiceTypes ServiceType => AtsPackets.ActorSyncService;

    private const byte Layout = 1;
    private const float SendEvery = 0.2f;

    /// <summary>Most samples in one packet: under a datagram's size (41 bytes each).</summary>
    private const int PerPacket = 28;

    public static ActorSyncService Instance { get; private set; }

    // The host
    private float m_NextSend;
    private int m_Sent;
    private readonly Dictionary<int, int[]> m_Flags = new();

    // A guest
    private sealed class Sample
    {
        public float Time;
        public Vector3 Position;
        public Quaternion Rotation;
        public bool Shown;
        public ulong Flags;
    }

    private sealed class Puppet
    {
        public readonly List<Sample> Samples = new();
        public Vector3 Velocity;
        public Vector3 LastPosition;
        public bool HasPose;
        public bool Shown = true;
        public ulong Flags;
        public bool FlagsSet;
    }

    private readonly Dictionary<int, Puppet> m_Puppets = new();
    private string m_GuestKey = "";
    private float m_Offset;
    private bool m_HasOffset;
    private float m_LastHostTime = -1f;
    private float m_Interval = SendEvery;
    private int m_Received;
    private int m_Unknown;

    protected override void Awake()
    {
        base.Awake();
        Instance = this;
    }

    protected override void StartListeningForPackets()
    {
        OnPreSendPacket<ActorMotionNetworkEvent>(_ => true);
        OnReceivedPacket<ActorMotionNetworkEvent>(OnActorMotion);
    }

    public override void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
    {
        base.OnRoomStatusChanged(Room, roomChangeType);
        m_Puppets.Clear();
        m_Flags.Clear();
        m_GuestKey = "";
        m_HasOffset = false;
    }

    public override void GetSyncPacketData(BinaryWriter writer) => writer.Write(Layout);

    public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
    {
        if (reader.ReadByte() != Layout)
        {
            LogError("The host's actors part is of another layout: the host runs another version of the mod.");
            return false;
        }

        return true;
    }

    private static IGameServices Game => GameController.Instance.GameServices;

    /// <summary>Every villager and automaton on this game's screen.</summary>
    private static IEnumerable<Actor> Actors()
    {
        foreach (Villager villager in Game.VillagersService.Villagers.Values)
        {
            yield return villager;
        }

        foreach (Automaton automaton in ((AutomatonsService)Game.AutomatonsService).Automatons.Values)
        {
            yield return automaton;
        }

        foreach (GameNpc npc in ((NpcsService)Game.NpcsService).Npcs.Values)
        {
            yield return npc;
        }
    }

    private static Actor Find(int id) => Game.VillagersService.Villagers.TryGetValue(id, out Villager villager) ? villager :
        ((AutomatonsService)Game.AutomatonsService).Automatons.TryGetValue(id, out Automaton automaton) ? automaton :
        ((NpcsService)Game.NpcsService).Npcs.TryGetValue(id, out GameNpc npc) ? npc : null;

    // LateUpdate, not Update: ANetworkService's own private Update sends the queued packets
    private void LateUpdate()
    {
        if (!m_RealtimeLayer.HasJoinedRoom)
        {
            return;
        }

        if (m_RealtimeLayer.LocalPlayerIsHost)
        {
            SyncMeter.Measure("puppets", HostUpdate);
        }
        else
        {
            SyncMeter.Measure("puppets", GuestUpdate);
        }
    }

    // ---- the host ----

    private void HostUpdate()
    {
        string key = SettlementSyncService.SettlementKey();
        if (key == null || Time.realtimeSinceStartup < m_NextSend)
        {
            return;
        }

        int[] guests = m_RealtimeLayer.ActivePlayers.Where(p => !p.IsLocal).Select(p => p.ActorID).ToArray();
        if (guests.Length == 0)
        {
            return;
        }

        m_NextSend = Time.realtimeSinceStartup + SendEvery;
        float now = Time.realtimeSinceStartup;
        List<ActorMotion> motions = new List<ActorMotion>();
        foreach (Actor actor in Actors())
        {
            if (actor == null || actor.ActorState == null)
            {
                continue;
            }

            Transform transform = actor.transform;
            motions.Add(new ActorMotion(actor.Id, transform.position, transform.rotation, actor.clickCollider == null || actor.clickCollider.enabled, ReadFlags(actor)));
        }

        for (int i = 0; i < motions.Count; i += PerPacket)
        {
            ActorMotionNetworkEvent motion = new ActorMotionNetworkEvent(m_NetworkDispatcher.CreatePacket(), key, now, motions.Skip(i).Take(PerPacket).ToList());
            byte[] data = motion.Serialize();
            SyncMeter.Sent(data.Length * guests.Length);
            m_RealtimeLayer.SendUnreliablePacket(AtsPackets.ActorMotion, data, guests);
            m_Sent++;
        }
    }

    /// <summary>The actor's animator's flags (its bool parameters, by their order in its controller) as bits.</summary>
    private ulong ReadFlags(Actor actor)
    {
        Animator animator = actor.ActorView != null ? actor.ActorView.animator : null;
        if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null)
        {
            return 0;
        }

        int[] hashes = FlagHashes(m_Flags, actor.Id, animator);
        ulong bits = 0;
        for (int i = 0; i < hashes.Length; i++)
        {
            if (animator.GetBool(hashes[i]))
            {
                bits |= 1UL << i;
            }
        }

        return bits;
    }

    private static int[] FlagHashes(Dictionary<int, int[]> cache, int id, Animator animator)
    {
        if (!cache.TryGetValue(id, out int[] hashes))
        {
            hashes = animator.parameters.Where(p => p.type == AnimatorControllerParameterType.Bool).Take(64).Select(p => p.nameHash).ToArray();
            cache[id] = hashes;
        }

        return hashes;
    }

    // ---- a guest ----

    private readonly Dictionary<int, int[]> m_GuestFlags = new();

    private void OnActorMotion(ActorMotionNetworkEvent motion)
    {
        if (m_RealtimeLayer.LocalPlayerIsHost || !StateSyncService.ShowsHostSettlement(motion.SettlementKey))
        {
            return;
        }

        if (motion.SettlementKey != m_GuestKey)
        {
            m_GuestKey = motion.SettlementKey;
            m_Puppets.Clear();
            m_GuestFlags.Clear();
            m_HasOffset = false;
            m_LastHostTime = -1f;
        }

        m_Received++;
        SyncMeter.Received(ActorMotionNetworkEvent.SizeOf(motion));
        // The host's clock against this game's: the smallest gap seen is the one with the least delay in it
        float offset = Time.realtimeSinceStartup - motion.HostTime;
        m_Offset = !m_HasOffset || offset < m_Offset ? offset : Mathf.Lerp(m_Offset, offset, 0.01f);
        m_HasOffset = true;
        if (motion.HostTime > m_LastHostTime)
        {
            if (m_LastHostTime > 0f)
            {
                m_Interval = Mathf.Lerp(m_Interval, Mathf.Clamp(motion.HostTime - m_LastHostTime, 0.05f, 3f), 0.2f);
            }

            m_LastHostTime = motion.HostTime;
        }

        foreach (ActorMotion actor in motion.Actors)
        {
            if (!m_Puppets.TryGetValue(actor.Id, out Puppet puppet))
            {
                puppet = new Puppet();
                m_Puppets[actor.Id] = puppet;
            }

            if (puppet.Samples.Count > 0 && puppet.Samples[puppet.Samples.Count - 1].Time >= motion.HostTime)
            {
                continue; // late, or the same moment again
            }

            puppet.Samples.Add(new Sample { Time = motion.HostTime, Position = actor.Position, Rotation = actor.Rotation, Shown = actor.Shown, Flags = actor.Flags });
            if (puppet.Samples.Count > 12)
            {
                puppet.Samples.RemoveAt(0);
            }
        }
    }

    /// <summary>How far behind the host a guest plays its villagers: one and a half times the gap between two samples.</summary>
    public float Delay => Mathf.Clamp(m_Interval * 1.5f + 0.05f, 0.1f, 4f);

    private void GuestUpdate()
    {
        string key = SettlementSyncService.SettlementKey();
        if (key == null || key != m_GuestKey || !m_HasOffset || !GuestSimulation.Off)
        {
            return;
        }

        float playAt = Time.realtimeSinceStartup - m_Offset - Delay;
        float dt = Mathf.Max(Time.unscaledDeltaTime, 0.0001f);
        foreach (KeyValuePair<int, Puppet> pair in m_Puppets)
        {
            Puppet puppet = pair.Value;
            if (puppet.Samples.Count == 0)
            {
                continue;
            }

            Actor actor = Find(pair.Key);
            if (actor == null)
            {
                m_Unknown++;
                continue;
            }

            Sample a = puppet.Samples[0];
            Sample b = a;
            for (int i = 1; i < puppet.Samples.Count; i++)
            {
                if (puppet.Samples[i].Time <= playAt)
                {
                    a = puppet.Samples[i];
                    b = a;
                }
                else
                {
                    b = puppet.Samples[i];
                    break;
                }
            }

            float t = b.Time > a.Time ? Mathf.Clamp01((playAt - a.Time) / (b.Time - a.Time)) : 1f;
            Vector3 position = Vector3.Lerp(a.Position, b.Position, t);
            Quaternion rotation = Quaternion.Slerp(a.Rotation, b.Rotation, t);
            Transform transform = actor.transform;
            Vector3 velocity = puppet.HasPose ? (position - puppet.LastPosition) / dt : Vector3.zero;
            // A jump (a villager put somewhere else) is no walk
            puppet.Velocity = velocity.magnitude > 20f ? Vector3.zero : Vector3.Lerp(puppet.Velocity, velocity, 0.5f);
            transform.SetPositionAndRotation(position, rotation);
            puppet.LastPosition = position;

            Sample shownBy = t >= 0.5f ? b : a;
            if (!puppet.HasPose || shownBy.Shown != puppet.Shown)
            {
                puppet.Shown = shownBy.Shown;
                Show(actor, puppet.Shown);
            }

            puppet.HasPose = true;
            if (!puppet.FlagsSet || shownBy.Flags != puppet.Flags)
            {
                WriteFlags(actor, shownBy.Flags, puppet.FlagsSet ? puppet.Flags : ~shownBy.Flags);
                puppet.Flags = shownBy.Flags;
                puppet.FlagsSet = true;
            }
        }
    }

    /// <summary>
    /// The game's show or hide (its model parts and the click collider), or, for an actor whose view has no such parts
    /// (an automaton cart), its renderers and collider.
    /// </summary>
    public static void Show(Actor actor, bool shown)
    {
        ActorView view = actor.ActorView;
        if (view != null && view.uiParent != null && view.modelParents != null && view.modelParents.All(p => p != null))
        {
            if (shown)
            {
                actor.Show();
            }
            else
            {
                actor.Hide();
            }

            return;
        }

        foreach (Renderer renderer in actor.GetComponentsInChildren<Renderer>(true))
        {
            renderer.enabled = shown;
        }

        if (actor.clickCollider != null)
        {
            actor.clickCollider.enabled = shown;
        }
    }

    private void WriteFlags(Actor actor, ulong flags, ulong before)
    {
        Animator animator = actor.ActorView != null ? actor.ActorView.animator : null;
        if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null)
        {
            return;
        }

        int[] hashes = FlagHashes(m_GuestFlags, actor.Id, animator);
        ulong changed = flags ^ before;
        for (int i = 0; i < hashes.Length; i++)
        {
            if ((changed & (1UL << i)) != 0)
            {
                animator.SetBool(hashes[i], (flags & (1UL << i)) != 0);
            }
        }
    }

    /// <summary>The speed a guest moves this actor at, for its walking animation (zero for an actor not puppeted).</summary>
    public Vector3 VelocityOf(int id) => m_Puppets.TryGetValue(id, out Puppet puppet) ? puppet.Velocity : Vector3.zero;

    public Dictionary<string, object> Report() => new()
    {
        ["sent"] = m_Sent,
        ["received"] = m_Received,
        ["puppets"] = m_Puppets.Count,
        ["puppetsWithoutActor"] = m_Unknown,
        ["interval"] = Math.Round(m_Interval, 3),
        ["delay"] = Math.Round(Delay, 3),
        ["shown"] = m_Puppets.Count(p => p.Value.Shown),
    };
}

/// <summary>One actor's sample: where it is, its rotation, whether it is shown, its animator's flags.</summary>
internal readonly struct ActorMotion
{
    public readonly int Id;
    public readonly Vector3 Position;
    public readonly Quaternion Rotation;
    public readonly bool Shown;
    public readonly ulong Flags;

    public ActorMotion(int id, Vector3 position, Quaternion rotation, bool shown, ulong flags)
    {
        Id = id;
        Position = position;
        Rotation = rotation;
        Shown = shown;
        Flags = flags;
    }
}

/// <summary>R-08: where the host's villagers are and what they show, at one moment of its clock. Unreliable, host to guests.</summary>
internal readonly struct ActorMotionNetworkEvent : INetworkEvent
{
    public PacketCodes PacketCode => AtsPackets.ActorMotion;

    public readonly Packet Packet;
    public readonly string SettlementKey;
    public readonly float HostTime;
    public readonly List<ActorMotion> Actors;

    public ActorMotionNetworkEvent(Packet packet, BinaryReader reader)
    {
        Packet = packet;
        SettlementKey = reader.ReadString();
        HostTime = reader.ReadSingle();
        int count = reader.ReadUInt16();
        Actors = new List<ActorMotion>(count);
        for (int i = 0; i < count; i++)
        {
            int id = reader.ReadInt32();
            Vector3 position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            Quaternion rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            bool shown = reader.ReadBoolean();
            ulong flags = reader.ReadUInt64();
            Actors.Add(new ActorMotion(id, position, rotation, shown, flags));
        }
    }

    public ActorMotionNetworkEvent(Packet packet, string settlementKey, float hostTime, List<ActorMotion> actors)
    {
        Packet = packet;
        SettlementKey = settlementKey ?? "";
        HostTime = hostTime;
        Actors = actors;
    }

    /// <summary>Its size on the wire, as <see cref="Serialize"/> writes it (41 bytes an actor).</summary>
    public static int SizeOf(ActorMotionNetworkEvent motion) => 1 + Encoding.UTF8.GetByteCount(motion.SettlementKey ?? "") + 4 + 2 + 41 * (motion.Actors?.Count ?? 0);

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(SettlementKey ?? "");
            writer.Write(HostTime);
            writer.Write((ushort)Actors.Count);
            foreach (ActorMotion actor in Actors)
            {
                writer.Write(actor.Id);
                writer.Write(actor.Position.x);
                writer.Write(actor.Position.y);
                writer.Write(actor.Position.z);
                writer.Write(actor.Rotation.x);
                writer.Write(actor.Rotation.y);
                writer.Write(actor.Rotation.z);
                writer.Write(actor.Rotation.w);
                writer.Write(actor.Shown);
                writer.Write(actor.Flags);
            }
        }

        return stream.ToArray();
    }
}
