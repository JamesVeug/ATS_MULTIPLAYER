using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Eremite;
using Eremite.Buildings;
using Eremite.Controller;
using Eremite.MapObjects;
using Eremite.Services;
using Eremite.Services.Monitors;
using RealtimeService;
using RealtimeService.Events;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using UnityEngine;

namespace ATS_Multiplayer.Services;

/// <summary>
/// R-12, what happened: the host's news on every guest. The game posts news from its simulation (a villager left or
/// died, the hearth went out, an autopause, an effect's outcome), which a guest's game no longer runs; so the host sends
/// each item it posts (<see cref="NewsNetworkEvent"/>) and a guest posts it as the game does, its sound included. A
/// guest's own news is dropped while it shows the host's settlement, but for this mod's own lines
/// (<see cref="PublishOwn"/>). The alerts are not sent: their monitors only read the state, which is the host's, so they
/// run on a guest as views (<see cref="GuestSimulation"/>).
/// </summary>
internal class NewsSyncService : ANetworkService
{
    public override ServiceTypes ServiceType => AtsPackets.NewsSyncService;

    private const byte Layout = 1;

    public static NewsSyncService Instance { get; private set; }

    /// <summary>The next news this game posts is let through on a guest (the host's, or this mod's own line).</summary>
    private static bool s_Allowed;

    private int m_Sent;
    private int m_Received;
    private int m_Shown;
    private int m_DroppedHere;
    private int m_DroppedOther;
    private string m_Last = "";

    protected override void Awake()
    {
        base.Awake();
        Instance = this;
    }

    protected override void StartListeningForPackets()
    {
        OnPreSendPacket<NewsNetworkEvent>(_ => true);
        OnReceivedPacket<NewsNetworkEvent>(OnNews);
    }

    public override void GetSyncPacketData(BinaryWriter writer) => writer.Write(Layout);

    public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
    {
        if (reader.ReadByte() != Layout)
        {
            LogError("The host's news are of another layout: the host runs another version of the mod.");
            return false;
        }

        return true;
    }

    /// <summary>This mod's own line in the game's news, on any game (a guest's own news is otherwise dropped).</summary>
    /// <summary>
    /// P-04: a line this game shows in its own news only: on the host it is not sent on to the guests as the host's news
    /// are (each game is told on its own).
    /// </summary>
    public static void PublishLocal(string line, AlertSeverity severity = AlertSeverity.Info)
    {
        s_LocalOnly = true;
        try
        {
            PublishOwn(line, severity);
        }
        finally
        {
            s_LocalOnly = false;
        }
    }

    private static bool s_LocalOnly;

    public static void PublishOwn(string line, AlertSeverity severity = AlertSeverity.Info)
    {
        INewsService news = GameController.Instance?.GameServices?.NewsService;
        if (news == null)
        {
            return;
        }

        s_Allowed = true;
        try
        {
            news.PublishNews(line, null, severity);
        }
        finally
        {
            s_Allowed = false;
        }
    }

    /// <summary>
    /// <see cref="NewsService.PublishNews(string, string, AlertSeverity, Sprite, IBroadcaster)"/>, before it posts: false
    /// drops it (a guest's own news in the host's settlement).
    /// </summary>
    public static bool BeforePublish()
    {
        if (s_Allowed || !GuestSimulation.Off)
        {
            return true;
        }

        if (Instance != null)
        {
            Instance.m_DroppedHere++;
        }

        return false;
    }

    /// <summary>After the host's game posted news: sent to the guests in its settlement.</summary>
    public static void AfterPublish(string content, string description, AlertSeverity severity, Sprite icon, IBroadcaster broadcaster)
    {
        NewsSyncService service = Instance;
        if (s_LocalOnly || service == null || !service.m_RealtimeLayer.HasJoinedRoom || !service.m_RealtimeLayer.LocalPlayerIsHost)
        {
            return;
        }

        string key = SettlementSyncService.SettlementKey();
        int[] guests = service.m_RealtimeLayer.ActivePlayers.Where(p => !p.IsLocal).Select(p => p.ActorID).ToArray();
        if (key == null || guests.Length == 0)
        {
            return;
        }

        (string kind, int id, Vector2Int field) = Broadcaster(broadcaster);
        NewsNetworkEvent news = new NewsNetworkEvent(service.m_NetworkDispatcher.CreatePacket(), key, content ?? "", description, (int)severity, icon != null ? icon.name : "", kind, id, field);
        service.m_RealtimeLayer.SendCustomPacket(AtsPackets.News, news.Serialize(), guests);
        service.m_Sent++;
        service.m_Last = content ?? "";
    }

    /// <summary>What the news points at, by what both games know it as: a building by id, a spring by field; nothing else.</summary>
    private static (string kind, int id, Vector2Int field) Broadcaster(IBroadcaster broadcaster) => broadcaster switch
    {
        Building building => ("building", building.Id, default),
        Spring spring => ("spring", 0, spring.Field),
        _ => ("", 0, default),
    };

    private static IBroadcaster FindBroadcaster(NewsNetworkEvent news)
    {
        IGameServices services = GameController.Instance.GameServices;
        switch (news.Kind)
        {
            case "building":
                return services.BuildingsService.Buildings.TryGetValue(news.Id, out Building building) ? building : null;
            case "spring":
                return services.SpringsService is SpringsService springs && springs.Springs.TryGetValue(news.Field, out Spring spring) ? spring : null;
            default:
                return null;
        }
    }

    private void OnNews(NewsNetworkEvent news)
    {
        if (m_RealtimeLayer.LocalPlayerIsHost)
        {
            return;
        }

        m_Received++;
        if (!StateSyncService.ShowsHostSettlement(news.SettlementKey))
        {
            m_DroppedOther++;
            return;
        }

        s_Allowed = true;
        try
        {
            GameController.Instance.GameServices.NewsService.PublishNews(news.Content, string.IsNullOrEmpty(news.Description) ? null : news.Description,
                (AlertSeverity)news.Severity, FindSprite(news.Icon), FindBroadcaster(news));
            m_Shown++;
            m_Last = news.Content;
        }
        catch (Exception e)
        {
            LogError($"Could not show the host's news \"{news.Content}\": {e}");
        }
        finally
        {
            s_Allowed = false;
        }
    }

    // ---- the icon, by its name ----

    private static readonly Dictionary<string, Sprite> s_Sprites = new();
    private static float s_SpritesRead = -100f;

    private static Sprite FindSprite(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        if (!s_Sprites.TryGetValue(name, out Sprite sprite) && Time.unscaledTime - s_SpritesRead > 10f)
        {
            // Every loaded sprite, read once and again only for a name not seen (the game's icons are loaded with its settings)
            s_SpritesRead = Time.unscaledTime;
            foreach (Sprite loaded in Resources.FindObjectsOfTypeAll<Sprite>())
            {
                if (loaded != null && !s_Sprites.ContainsKey(loaded.name))
                {
                    s_Sprites[loaded.name] = loaded;
                }
            }

            s_Sprites.TryGetValue(name, out sprite);
        }

        return sprite;
    }

    public Dictionary<string, object> Report() => new()
    {
        ["sent"] = m_Sent,
        ["received"] = m_Received,
        ["shown"] = m_Shown,
        ["droppedOwn"] = m_DroppedHere,
        ["droppedOtherSettlement"] = m_DroppedOther,
        ["last"] = m_Last,
    };
}

/// <summary>R-12: one item of the host's news (host to guests). Not sequenced: news is shown as it comes.</summary>
internal readonly struct NewsNetworkEvent : INetworkEvent
{
    public PacketCodes PacketCode => AtsPackets.News;

    public readonly Packet Packet;
    public readonly string SettlementKey;
    public readonly string Content;
    public readonly string Description;
    public readonly int Severity;
    public readonly string Icon;
    public readonly string Kind;
    public readonly int Id;
    public readonly Vector2Int Field;

    public NewsNetworkEvent(Packet packet, BinaryReader reader)
    {
        Packet = packet;
        SettlementKey = reader.ReadString();
        Content = reader.ReadString();
        Description = reader.ReadString();
        Severity = reader.ReadInt32();
        Icon = reader.ReadString();
        Kind = reader.ReadString();
        Id = reader.ReadInt32();
        Field = new Vector2Int(reader.ReadInt32(), reader.ReadInt32());
    }

    public NewsNetworkEvent(Packet packet, string settlementKey, string content, string description, int severity, string icon, string kind, int id, Vector2Int field)
    {
        Packet = packet;
        SettlementKey = settlementKey ?? "";
        Content = content ?? "";
        Description = description ?? "";
        Severity = severity;
        Icon = icon ?? "";
        Kind = kind ?? "";
        Id = id;
        Field = field;
    }

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(SettlementKey);
            writer.Write(Content);
            writer.Write(Description);
            writer.Write(Severity);
            writer.Write(Icon);
            writer.Write(Kind);
            writer.Write(Id);
            writer.Write(Field.x);
            writer.Write(Field.y);
        }

        return stream.ToArray();
    }
}
