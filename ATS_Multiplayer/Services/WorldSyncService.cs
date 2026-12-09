using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    public const string SettlementFile = "Save.save";

    // 2: the settlement's key, and Save.save while the host is in a settlement (L-01)
    private const byte Layout = 2;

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

    /// <summary>A guest: the host's settlement in the files in use ("" for the world map).</summary>
    public string HostSettlement { get; private set; } = "";

    /// <summary>How many times a guest loaded the host's settlement.</summary>
    public int SettlementsLoaded { get; private set; }

    /// <summary>A guest's game is loading the host's settlement now (the main menu refuses no settlement then).</summary>
    public static bool LoadingHostSettlement { get; private set; }

    /// <summary>How many times this game sent its world (the host) or loaded the host's (a guest), and when it last did.</summary>
    public int WorldsSent { get; private set; }
    public int WorldsLoaded { get; private set; }

    private Dictionary<string, byte[]> m_Pending;
    private GameState.Phase m_PendingHostPhase;
    private string m_PendingSettlement = "";

    // The host: what it last sent the guests (a settlement's key, or "" for the world map)
    private string m_SentSettlement = "";
    private float m_ChangedAt = -1f;
    private int m_RoomGeneration;

    protected override void StartListeningForPackets()
    {
        OnPreSendPacket<WorldChangedNetworkEvent>(_ => true);
        OnReceivedPacket<WorldChangedNetworkEvent>(OnWorldChanged);
        OnPreSendPacket<EmbarkViewNetworkEvent>(_ => true);
        OnReceivedPacket<EmbarkViewNetworkEvent>(view =>
        {
            if (!m_RealtimeLayer.LocalPlayerIsHost)
            {
                EmbarkMirror.OnHostView(view.Json);
            }
        });
    }

    public override void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
    {
        base.OnRoomStatusChanged(Room, roomChangeType);
        m_RoomGeneration++;
        m_ChangedAt = -1f;
        m_Pending = null;
        m_SentSettlement = SettlementSyncService.SettlementKey() ?? "";
        EmbarkMirror.Reset();
        if (roomChangeType != RoomChangeType.Left)
        {
            WorldLoaded = false;
            LoadError = null;
        }
    }

    // ---- the host ----

    /// <summary>
    /// The host's profile as the files a guest loads: [layout][host phase][settlement key][count][(name, length, bytes)...].
    /// In a settlement also the settlement's state, as the game would write Save.save now (L-01).
    /// </summary>
    public override void GetSyncPacketData(BinaryWriter writer)
    {
        WriteWorld(writer);
    }

    private static string WriteWorld(BinaryWriter writer)
    {
        IMetaServices meta = GameState.Meta ?? throw new InvalidOperationException("this game's profile has not loaded");
        List<(string, byte[])> files = new List<(string, byte[])>
        {
            (MetaFile, Serialize(meta.MetaStateService.State)),
            (WorldFile, Serialize(meta.WorldStateService.WorldState)),
        };

        string settlement = SettlementSyncService.SettlementKey() ?? "";
        if (settlement.Length > 0)
        {
            files.Add((SettlementFile, Serialize(Eremite.Controller.GameController.Instance.GameServices.StateService.State)));
        }

        writer.Write(Layout);
        writer.Write((byte)GameState.Current);
        writer.Write(settlement);
        writer.Write(files.Count);
        foreach ((string name, byte[] bytes) in files)
        {
            WriteFile(writer, name, bytes);
        }

        return settlement;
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

    /// <summary>W-05: the host's embark screen as it is now, to every guest (unsequenced: sent straight to them).</summary>
    public void SendEmbarkView(string json)
    {
        int[] guests = m_RealtimeLayer.ActivePlayers.Where(p => !p.IsLocal).Select(p => p.ActorID).ToArray();
        if (guests.Length > 0)
        {
            m_RealtimeLayer.SendCustomPacket(AtsPackets.EmbarkView, new EmbarkViewNetworkEvent(m_NetworkDispatcher.CreatePacket(), json).Serialize(), guests);
        }
    }

    /// <summary>
    /// W-02: the host did something on the world map that changes its progress or world in memory, without the game saving
    /// it now (an upgrade bought, a modifier reward picked...): the guests are sent the world once it has been quiet a while
    /// (<paramref name="settleSeconds"/> more for what finishes later, such as a world event's decision).
    /// </summary>
    public void HostChanged(string what, float settleSeconds = 0f)
    {
        if (!m_RealtimeLayer.HasJoinedRoom || !m_RealtimeLayer.LocalPlayerIsHost || SettlementSyncService.SettlementKey() != null)
        {
            return;
        }

        Log($"The host's world changed ({what}): sending it once it is quiet.");
        m_ChangedAt = Time.realtimeSinceStartup + settleSeconds;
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

        // In a settlement the guests have already been sent, its saves are not sent again: its changes will reach them
        // otherwise (BACKLOG section 3), and its world and progress go when the host leaves it
        if (SettlementSyncService.SettlementKey() is { } settlement && settlement == m_SentSettlement)
        {
            return;
        }

        m_ChangedAt = Time.realtimeSinceStartup;
    }

    private void LateUpdate()
    {
        // W-05: the host's embark screen, sent; or shown on a guest
        EmbarkMirror.Tick();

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

        // L-01, W-04: the host entered a settlement, or left one: the guests follow
        bool moved = GameState.Current is GameState.Phase.Game or GameState.Phase.Menu or GameState.Phase.WorldMap &&
                     (SettlementSyncService.SettlementKey() ?? "") != m_SentSettlement;
        if (!moved && (m_ChangedAt < 0f || Time.realtimeSinceStartup - m_ChangedAt < ChangeQuietSeconds))
        {
            return;
        }

        m_ChangedAt = -1f;
        if (m_RealtimeLayer.ActivePlayers.Count < 2)
        {
            m_SentSettlement = SettlementSyncService.SettlementKey() ?? "";
            return; // nobody to tell; a joiner gets the world in its snapshot
        }

        try
        {
            byte[] raw;
            using (MemoryStream stream = new MemoryStream())
            {
                using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
                {
                    m_SentSettlement = WriteWorld(writer);
                }

                raw = stream.ToArray();
            }

            byte[] packed = SnapshotTransfer.Compress(raw);
            WorldsSent++;
            string what = !moved ? "The world changed: sending it" : m_SentSettlement.Length > 0 ? $"In settlement {m_SentSettlement}: sending it" : "Out of the settlement: sending the world map";
            Log($"{what} to the guests ({raw.Length:N0} bytes, {packed.Length:N0} deflated).");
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
        if (!TryRead(reader, out Dictionary<string, byte[]> files, out GameState.Phase hostPhase, out string settlement, out string problem))
        {
            LogError($"The host's world could not be read: {problem}");
            return false;
        }

        Take(files, hostPhase, settlement);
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
            if (!TryRead(reader, out Dictionary<string, byte[]> files, out GameState.Phase hostPhase, out string settlement, out string problem))
            {
                LogError($"The host's changed world could not be read: {problem}");
                return;
            }

            Log($"The host's world changed ({raw.Length:N0} bytes" + (settlement.Length > 0 ? $", in settlement {settlement}" : "") + ").");
            Take(files, hostPhase, settlement);
        }
        catch (Exception e)
        {
            LogError($"The host's changed world could not be read: {e}");
        }
    }

    private static bool TryRead(BinaryReader reader, out Dictionary<string, byte[]> files, out GameState.Phase hostPhase, out string settlement, out string problem)
    {
        files = new Dictionary<string, byte[]>();
        hostPhase = GameState.Phase.Other;
        settlement = "";
        byte layout = reader.ReadByte();
        if (layout != Layout)
        {
            problem = $"layout {layout}, this version reads {Layout}: the host runs another version of the mod";
            return false;
        }

        hostPhase = GameState.Parse(reader.ReadByte());
        settlement = reader.ReadString();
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

        if (settlement.Length > 0 != files.ContainsKey(SettlementFile))
        {
            problem = settlement.Length > 0 ? "the settlement's state is missing" : "a settlement's state without its key";
            return false;
        }

        problem = null;
        return true;
    }

    /// <summary>The latest files from the host: loaded now, or once the load that is running has ended.</summary>
    private void Take(Dictionary<string, byte[]> files, GameState.Phase hostPhase, string settlement)
    {
        // Already showing that settlement: nothing to load (its changes come otherwise: after a drop, E-03, every part whole
        // once this game reports it loaded)
        if (settlement.Length > 0 && settlement == SettlementSyncService.SettlementKey() && !Loading)
        {
            Log($"Already in the host's settlement {settlement}: nothing to load.");
            HostPhase = hostPhase;
            HostSettlement = settlement;
            WorldLoaded = true;
            return;
        }

        // W-02: on the world map with the host there too, the host's change written in place, with no reload (the host in a
        // settlement: its files load below, from the world map when this game is on it, B-02)
        if (!Loading && m_Pending == null && settlement.Length == 0 && WorldInPlace.TryApply(files, hostPhase, settlement))
        {
            SessionProfile.WriteFiles(files); // a later reload (a refused action, a rejoin) reads the newest
            HostPhase = hostPhase;
            HostSettlement = settlement;
            WorldLoaded = true;
            return;
        }

        m_Pending = files;
        m_PendingHostPhase = hostPhase;
        m_PendingSettlement = settlement;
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
                string settlement = files != null ? m_PendingSettlement : HostSettlement;
                m_Pending = null;
                if (!await SessionProfile.WaitFor(() => GameState.Current is GameState.Phase.Menu or GameState.Phase.WorldMap or GameState.Phase.Game && !SessionProfile.Changing, 90f))
                {
                    LoadError = $"this game is neither in the menu, on the world map nor in a settlement ({GameState.Current})";
                    break;
                }

                if (generation != m_RoomGeneration)
                {
                    return;
                }

                // B-02: the host embarked from the world map this game shows: its files written into this game's state in
                // place, and its settlement loaded from here as the game's embark loads one
                bool direct = files != null && settlement.Length > 0 && GameState.Current == GameState.Phase.WorldMap
                              && WorldInPlace.TryWriteForSettlement(files);
                if (direct)
                {
                    SessionProfile.WriteFiles(files);
                    HostPhase = m_PendingHostPhase;
                    HostSettlement = settlement;
                    Log($"Wrote the host's files to {SessionProfile.Folder}: {Describe(files)}; its settlement loads from the world map.");
                }
                else
                {
                    // The game changes profile from the main menu only: out of a settlement or off the world map first (their
                    // views read the profile's services every frame, which the change destroys)
                    if (GameState.Current is GameState.Phase.Game or GameState.Phase.WorldMap)
                    {
                        Log(GameState.Current == GameState.Phase.Game ? "Leaving this settlement for the main menu: the host is elsewhere." : "Going to the main menu to read the host's new files.");
                        await GameState.Main.LoadMenu();
                        if (!await SessionProfile.WaitFor(() => GameState.Current == GameState.Phase.Menu, 120f))
                        {
                            LoadError = $"the main menu did not load ({GameState.Current})";
                            break;
                        }
                    }

                    if (files != null)
                    {
                        SessionProfile.WriteFiles(files);
                        HostPhase = m_PendingHostPhase;
                        HostSettlement = settlement;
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
                }

                if (settlement.Length > 0)
                {
                    // L-01: the host's settlement, by the game's own path for a saved one (its menu's Continue)
                    Log($"Loading the host's settlement {settlement}.");
                    GameState.Meta.GameSaveService.RequestLoading();
                    UniTask load;
                    LoadingHostSettlement = true;
                    try
                    {
                        load = GameState.Main.LoadGame();
                    }
                    finally
                    {
                        LoadingHostSettlement = false;
                    }

                    await load;
                    if (!await SessionProfile.WaitFor(() => GameState.Current == GameState.Phase.Game && SettlementSyncService.SettlementKey() == settlement, 300f))
                    {
                        LoadError = $"the host's settlement did not load ({GameState.Current}, {SettlementSyncService.SettlementKey() ?? "no settlement"})";
                        break;
                    }

                    SettlementsLoaded++;
                }
                else
                {
                    await GameState.Main.LoadWorldMap();
                    if (!await SessionProfile.WaitFor(() => GameState.Current == GameState.Phase.WorldMap, 180f))
                    {
                        LoadError = $"the world map did not load ({GameState.Current})";
                        break;
                    }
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

/// <summary>W-05: what the host's embark screen shows (<see cref="EmbarkMirror.View"/> as JSON). The latest only: not sequenced.</summary>
internal readonly struct EmbarkViewNetworkEvent : INetworkEvent
{
    public PacketCodes PacketCode => AtsPackets.EmbarkView;

    public readonly Packet Packet;
    public readonly string Json;

    public EmbarkViewNetworkEvent(Packet packet, BinaryReader reader)
    {
        Packet = packet;
        Json = reader.ReadString();
    }

    public EmbarkViewNetworkEvent(Packet packet, string json)
    {
        Packet = packet;
        Json = json ?? "";
    }

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Json ?? "");
        }

        return stream.ToArray();
    }
}
