using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Cysharp.Threading.Tasks;
using Eremite.Services;
using Newtonsoft.Json;
using RealtimeService;
using RealtimeService.Events;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using UnityEngine;

namespace ATS_Multiplayer.Services;

/// <summary>
/// The host's profile for every guest: its progress (the game's MetaSave.save) and its world map (WorldSave.save), written
/// from the host's memory as the game writes them to disk. A guest gets them in its join snapshot and again whenever the
/// host's change (<see cref="WorldChangedNetworkEvent"/>), puts them into the session profile's folder and has the game
/// load them: the profile change, then the world map (<see cref="SessionProfile"/>).
/// </summary>
internal class WorldSyncService : ANetworkService
{
    public const string MetaFile = "MetaSave.save";
    public const string WorldFile = "WorldSave.save";

    private const byte Layout = 1;

    // The host's saves come in bursts (progress, then the world): one message for a burst
    private const float ChangeQuietSeconds = 1.5f;

    public override ServiceTypes ServiceType => AtsPackets.WorldSyncService;

    /// <summary>A guest: the host's world is on screen (the world map has loaded from the host's latest files).</summary>
    public bool WorldLoaded { get; private set; }

    /// <summary>A guest: the host's files are being loaded.</summary>
    public bool Loading { get; private set; }

    /// <summary>A guest: why the last load of the host's world failed, or null.</summary>
    public string LoadError { get; private set; }

    /// <summary>A guest: where the host's game was when it wrote the files in use.</summary>
    public GameState.Phase HostPhase { get; private set; } = GameState.Phase.Other;

    /// <summary>How many times this game sent its world (the host) or loaded the host's (a guest), and when it last did.</summary>
    public int WorldsSent { get; private set; }
    public int WorldsLoaded { get; private set; }

    private Dictionary<string, byte[]> m_Pending;
    private GameState.Phase m_PendingHostPhase;
    private float m_ChangedAt = -1f;
    private int m_RoomGeneration;

    protected override void StartListeningForPackets()
    {
        OnPreSendPacket<WorldChangedNetworkEvent>(_ => true);
        OnReceivedPacket<WorldChangedNetworkEvent>(OnWorldChanged);
    }

    public override void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
    {
        base.OnRoomStatusChanged(Room, roomChangeType);
        m_RoomGeneration++;
        m_ChangedAt = -1f;
        m_Pending = null;
        if (roomChangeType != RoomChangeType.Left)
        {
            WorldLoaded = false;
            LoadError = null;
        }
    }

    // ---- the host ----

    /// <summary>The host's profile as the files a guest loads: [layout][host phase][count][(name, length, bytes)...].</summary>
    public override void GetSyncPacketData(BinaryWriter writer)
    {
        WriteWorld(writer);
    }

    private static void WriteWorld(BinaryWriter writer)
    {
        IMetaServices meta = GameState.Meta ?? throw new InvalidOperationException("this game's profile has not loaded");
        byte[] progress = Serialize(meta.MetaStateService.State);
        byte[] world = Serialize(meta.WorldStateService.WorldState);
        writer.Write(Layout);
        writer.Write((byte)GameState.Current);
        writer.Write(2);
        WriteFile(writer, MetaFile, progress);
        WriteFile(writer, WorldFile, world);
    }

    private static void WriteFile(BinaryWriter writer, string name, byte[] bytes)
    {
        writer.Write(name);
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }

    /// <summary>As the game's JsonIO writes a save file, into memory.</summary>
    internal static byte[] Serialize(object state)
    {
        using MemoryStream stream = new MemoryStream();
        using (StreamWriter text = new StreamWriter(stream, new UTF8Encoding(false), 4096, leaveOpen: true))
        {
            JsonSerializer serializer = new JsonSerializer { ReferenceLoopHandling = ReferenceLoopHandling.Ignore };
            serializer.Serialize(text, state);
        }

        return stream.ToArray();
    }

    /// <summary>The host's game wrote one of its profile's saves: its world or progress changed.</summary>
    public void HostSaved(string fileName)
    {
        if (!m_RealtimeLayer.HasJoinedRoom || !m_RealtimeLayer.LocalPlayerIsHost)
        {
            return;
        }

        if (fileName != MetaFile && fileName != WorldFile)
        {
            return;
        }

        m_ChangedAt = Time.realtimeSinceStartup;
    }

    private void LateUpdate()
    {
        if (m_ChangedAt < 0f || Time.realtimeSinceStartup - m_ChangedAt < ChangeQuietSeconds)
        {
            return;
        }

        if (!m_RealtimeLayer.HasJoinedRoom || !m_RealtimeLayer.LocalPlayerIsHost)
        {
            m_ChangedAt = -1f;
            return;
        }

        // Not while this game loads a scene: the services are between two states
        if (!GameState.MetaReady || GameState.Current == GameState.Phase.Loading)
        {
            return;
        }

        m_ChangedAt = -1f;
        if (m_RealtimeLayer.ActivePlayers.Count < 2)
        {
            return; // nobody to tell; a joiner gets the world in its snapshot
        }

        try
        {
            byte[] raw;
            using (MemoryStream stream = new MemoryStream())
            {
                using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
                {
                    WriteWorld(writer);
                }

                raw = stream.ToArray();
            }

            byte[] packed = SnapshotTransfer.Compress(raw);
            WorldsSent++;
            Log($"The world changed: sending it to the guests ({raw.Length:N0} bytes, {packed.Length:N0} deflated).");
            WorldChangedNetworkEvent.Broadcast(raw.Length, packed);
        }
        catch (Exception e)
        {
            LogError($"Could not send the changed world: {e}");
        }
    }

    // ---- a guest ----

    public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
    {
        if (!TryRead(reader, out Dictionary<string, byte[]> files, out GameState.Phase hostPhase, out string problem))
        {
            LogError($"The host's world could not be read: {problem}");
            return false;
        }

        Take(files, hostPhase);
        return true;
    }

    private void OnWorldChanged(WorldChangedNetworkEvent changed)
    {
        if (m_RealtimeLayer.LocalPlayerIsHost)
        {
            return; // this game's own message
        }

        try
        {
            byte[] raw = SnapshotTransfer.Decompress(changed.Packed, changed.RawLength);
            using BinaryReader reader = new BinaryReader(new MemoryStream(raw), Encoding.UTF8);
            if (!TryRead(reader, out Dictionary<string, byte[]> files, out GameState.Phase hostPhase, out string problem))
            {
                LogError($"The host's changed world could not be read: {problem}");
                return;
            }

            Log($"The host's world changed ({raw.Length:N0} bytes): loading it.");
            Take(files, hostPhase);
        }
        catch (Exception e)
        {
            LogError($"The host's changed world could not be read: {e}");
        }
    }

    private static bool TryRead(BinaryReader reader, out Dictionary<string, byte[]> files, out GameState.Phase hostPhase, out string problem)
    {
        files = new Dictionary<string, byte[]>();
        hostPhase = GameState.Phase.Other;
        byte layout = reader.ReadByte();
        if (layout != Layout)
        {
            problem = $"layout {layout}, this version reads {Layout}: the host runs another version of the mod";
            return false;
        }

        hostPhase = GameState.Parse(reader.ReadByte());
        int count = reader.ReadInt32();
        if (count < 1 || count > 16)
        {
            problem = $"{count} files";
            return false;
        }

        for (int i = 0; i < count; i++)
        {
            string name = reader.ReadString();
            int length = reader.ReadInt32();
            if (length < 0 || length > SnapshotTransfer.MaxSnapshotBytes)
            {
                problem = $"{name}: {length} bytes";
                return false;
            }

            files[name] = reader.ReadBytes(length);
            if (files[name].Length != length)
            {
                problem = $"{name}: cut short";
                return false;
            }
        }

        if (!files.ContainsKey(MetaFile) || !files.ContainsKey(WorldFile))
        {
            problem = "the progress or the world map is missing";
            return false;
        }

        problem = null;
        return true;
    }

    /// <summary>The latest files from the host: loaded now, or once the load that is running has ended.</summary>
    private void Take(Dictionary<string, byte[]> files, GameState.Phase hostPhase)
    {
        m_Pending = files;
        m_PendingHostPhase = hostPhase;
        WorldLoaded = false;
        LoadError = null;
        if (!Loading)
        {
            LoadPending(m_RoomGeneration).Forget();
        }
    }

    /// <summary>Reads the host's files in the session's folder again: undoes what this game changed in memory.</summary>
    public void Reload()
    {
        if (Loading || !SessionProfile.Active)
        {
            return;
        }

        m_Pending = null;
        WorldLoaded = false;
        LoadError = null;
        LoadPending(m_RoomGeneration).Forget();
    }

    private async UniTaskVoid LoadPending(int generation)
    {
        Loading = true;
        try
        {
            do
            {
                Dictionary<string, byte[]> files = m_Pending;
                m_Pending = null;
                if (!await SessionProfile.WaitFor(() => GameState.Current is GameState.Phase.Menu or GameState.Phase.WorldMap && !SessionProfile.Changing, 90f))
                {
                    LoadError = $"this game is neither in the menu nor on the world map ({GameState.Current})";
                    break;
                }

                if (generation != m_RoomGeneration)
                {
                    return;
                }

                if (files != null)
                {
                    SessionProfile.WriteFiles(files);
                    HostPhase = m_PendingHostPhase;
                    Log($"Wrote the host's files to {SessionProfile.Folder}: {Describe(files)}.");
                }

                if (!await SessionProfile.Enter())
                {
                    LoadError = "the game could not change to the session's profile";
                    break;
                }

                if (generation != m_RoomGeneration)
                {
                    return; // left meanwhile: Session takes this game back to its own profile
                }

                await GameState.Main.LoadWorldMap();
                if (!await SessionProfile.WaitFor(() => GameState.Current == GameState.Phase.WorldMap, 180f))
                {
                    LoadError = $"the world map did not load ({GameState.Current})";
                    break;
                }

                WorldsLoaded++;
            }
            while (m_Pending != null && generation == m_RoomGeneration);

            if (LoadError != null)
            {
                LogError($"Loading the host's world failed: {LoadError}.");
            }
            else if (generation == m_RoomGeneration)
            {
                WorldLoaded = true;
                Log("The host's world map is loaded.");
            }
        }
        catch (Exception e)
        {
            LoadError = e.Message;
            LogError($"Loading the host's world failed: {e}");
        }
        finally
        {
            Loading = false;
        }
    }

    /// <summary>Waits until the host's world is on screen. False when the load failed, the room was left, or time ran out.</summary>
    public async UniTask<bool> WaitForWorldLoaded(float seconds)
    {
        int generation = m_RoomGeneration;
        float deadline = Time.realtimeSinceStartup + seconds;
        while (!WorldLoaded)
        {
            if (LoadError != null || generation != m_RoomGeneration || Time.realtimeSinceStartup > deadline)
            {
                return false;
            }

            await UniTask.Yield();
        }

        return true;
    }

    private static string Describe(Dictionary<string, byte[]> files)
    {
        StringBuilder text = new StringBuilder();
        foreach (KeyValuePair<string, byte[]> file in files)
        {
            if (text.Length > 0)
            {
                text.Append(", ");
            }

            text.Append(file.Key).Append(' ').Append(file.Value.Length.ToString("N0")).Append(" bytes");
        }

        return text.ToString();
    }

    // ---- comparing two games ----

    /// <summary>
    /// What this game's world map holds, with a hash of the world's state as the game would save it: the same on two games
    /// that show the same world.
    /// </summary>
    public static Dictionary<string, object> Fingerprint()
    {
        IMetaServices meta = GameState.Meta;
        if (meta == null || meta.WorldStateService == null || meta.WorldStateService.WorldState == null)
        {
            return null;
        }

        Eremite.WorldMap.WorldState world = meta.WorldStateService.WorldState;
        string hash;
        using (SHA256 sha = SHA256.Create())
        {
            hash = BitConverter.ToString(sha.ComputeHash(Serialize(world))).Replace("-", "").Substring(0, 16).ToLowerInvariant();
        }

        return new Dictionary<string, object>
        {
            ["seed"] = world.seed,
            ["year"] = world.cycle.year,
            ["yearsInCycle"] = world.cycle.yearsInCycle,
            ["fields"] = world.fields.Count,
            ["towns"] = world.cities.Count,
            ["modifiers"] = world.modifiers.Count,
            ["events"] = world.worldEvents.Count,
            ["seals"] = world.seals.Count,
            ["level"] = meta.MetaStateService.Level.level,
            ["hash"] = hash,
        };
    }
}

/// <summary>
/// The host's world or progress changed: its files again, deflated, from the host to every guest. Host-sequenced, so a
/// joiner whose snapshot was taken after the change skips it, and one taken before applies it once its own load is done.
/// </summary>
internal readonly struct WorldChangedNetworkEvent : INetworkEvent
{
    public PacketCodes PacketCode => AtsPackets.WorldChanged;

    public readonly Packet Packet;
    public readonly int RawLength;
    public readonly byte[] Packed;

    public WorldChangedNetworkEvent(Packet packet, BinaryReader reader)
    {
        Packet = packet;
        RawLength = reader.ReadInt32();
        int length = reader.ReadInt32();
        Packed = reader.ReadBytes(length);
    }

    public WorldChangedNetworkEvent(Packet packet, int rawLength, byte[] packed)
    {
        Packet = packet;
        RawLength = rawLength;
        Packed = packed;
    }

    public static void Broadcast(int rawLength, byte[] packed)
    {
        BroadcastNetworkEvent.Broadcast(typeof(WorldChangedNetworkEvent), rawLength, packed);
    }

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(RawLength);
            writer.Write(Packed.Length);
            writer.Write(Packed);
        }

        return stream.ToArray();
    }
}
