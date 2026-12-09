using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Eremite;
using Eremite.Buildings;
using Eremite.Controller;
using Eremite.Model;
using Eremite.Services.Monitors;
using Newtonsoft.Json.Linq;
using RealtimeService;
using RealtimeService.Events;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using UnityEngine;

namespace ATS_Multiplayer.Services;

/// <summary>
/// P-04: what the players say, and what they choose.
/// <para>Chat: a player's line goes to every other game (<see cref="ChatNetworkEvent"/>, 169) and shows in each game's chat
/// (<see cref="ChatWindow"/>) under the sender's name in their pointer's colour, on the world map and in the settlement.</para>
/// <para>Notices (P-05): what the players choose (the picks and votes, <see cref="Votes"/>), told by the host to every game
/// (<see cref="ActionNoticeNetworkEvent"/>, 168); each shows it in its chat and, in the settlement, in the game's news. The
/// setting Pick Notices turns them off but for a vote's opening and result. (Until 2026-12-08 every action a guest asked of
/// the host was told too; the user asked for the picks only.)</para>
/// </summary>
internal class ChatService : ANetworkService
{
    public override ServiceTypes ServiceType => AtsPackets.ChatService;

    private const byte Layout = 1;

    /// <summary>The longest line a player may send.</summary>
    public const int MaxLength = 200;

    public static ChatService Instance { get; private set; }

    private int m_ChatSent;
    private int m_ChatReceived;
    private int m_NoticesSent;
    private int m_NoticesReceived;
    private string m_LastNotice = "";

    protected override void Awake()
    {
        base.Awake();
        Instance = this;
    }

    protected override void StartListeningForPackets()
    {
        OnPreSendPacket<ChatNetworkEvent>(_ => true);
        OnReceivedPacket<ChatNetworkEvent>(OnChat);
        OnPreSendPacket<ActionNoticeNetworkEvent>(_ => m_RealtimeLayer.LocalPlayerIsHost);
        OnReceivedPacket<ActionNoticeNetworkEvent>(OnNotice);
    }

    public override void GetSyncPacketData(BinaryWriter writer) => writer.Write(Layout);

    public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
    {
        if (reader.ReadByte() != Layout)
        {
            LogError("The host's chat is of another layout: the host runs another version of the mod.");
            return false;
        }

        return true;
    }

    private int[] Others(int except = -1) => m_RealtimeLayer.ActivePlayers.Where(p => !p.IsLocal && p.ActorID != except).Select(p => p.ActorID).ToArray();

    // ---- chat ----

    /// <summary>Sends a line to every other player and shows it here. False when not in a session or the line is empty.</summary>
    public bool Say(string line)
    {
        line = (line ?? "").Replace('\n', ' ').Replace('\r', ' ').Trim();
        if (line.Length == 0 || !m_RealtimeLayer.HasJoinedRoom)
        {
            return false;
        }

        if (line.Length > MaxLength)
        {
            line = line.Substring(0, MaxLength);
        }

        IPlayer me = m_RealtimeLayer.GetLocalPlayer();
        ChatWindow.Add(me?.Name ?? Configs.PlayerName, me?.ActorID ?? 0, line);
        int[] others = Others();
        if (others.Length > 0)
        {
            m_RealtimeLayer.SendCustomPacket(AtsPackets.Chat, new ChatNetworkEvent(m_NetworkDispatcher.CreatePacket(), line).Serialize(), others);
        }

        m_ChatSent++;
        Session.Trace($"Said: {line}");
        return true;
    }

    private void OnChat(ChatNetworkEvent chat)
    {
        IPlayer sender = chat.Packet.OriginalSender ?? chat.Packet.Sender;
        string line = (chat.Text ?? "").Trim();
        if (line.Length == 0)
        {
            return;
        }

        m_ChatReceived++;
        ChatWindow.Add(sender?.Name ?? "Someone", sender?.ActorID ?? -1, line.Length > MaxLength ? line.Substring(0, MaxLength) : line);
    }

    // ---- action notices ----

    /// <summary>
    /// P-05, the host: a notice of its own making (a vote opened, cast or decided, a pick), shown here and on every game but
    /// <paramref name="exceptActor"/>'s (-1: every game). <paramref name="always"/>: shown even with Action Notices off
    /// (what the whole session decides).
    /// </summary>
    public void HostTell(string text, int fromActor, int exceptActor, bool always)
    {
        if (!m_RealtimeLayer.HasJoinedRoom || !m_RealtimeLayer.LocalPlayerIsHost || string.IsNullOrEmpty(text))
        {
            return;
        }

        Send(text, fromActor, exceptActor, false, always);
    }

    private void Send(string text, int fromActor, int exceptActor, bool again, bool always)
    {
        if (exceptActor != m_RealtimeLayer.LocalPlayerActorID)
        {
            Show(text, fromActor, again, always);
        }

        int[] others = Others(exceptActor);
        if (others.Length > 0)
        {
            m_RealtimeLayer.SendCustomPacket(AtsPackets.ActionNotice, new ActionNoticeNetworkEvent(m_NetworkDispatcher.CreatePacket(), fromActor, text, again, always).Serialize(), others);
        }

        m_NoticesSent++;
    }

    private void OnNotice(ActionNoticeNetworkEvent notice)
    {
        if (m_RealtimeLayer.LocalPlayerIsHost)
        {
            return;
        }

        m_NoticesReceived++;
        Show(notice.Text, notice.Actor, notice.Again, notice.Always);
    }

    /// <summary>A notice shown here: the chat, and the settlement's news (a count again replaces the line in the chat).</summary>
    private void Show(string text, int actor, bool again, bool always)
    {
        m_LastNotice = text;
        if (!always && !Configs.ActionNotices)
        {
            return;
        }

        ChatWindow.AddNotice(actor, text, again);
        if (!again && GameState.Current == GameState.Phase.Game && GameController.Instance?.GameServices?.NewsService != null)
        {
            NewsSyncService.PublishLocal(text, AlertSeverity.Info);
        }
    }

    public Dictionary<string, object> Report() => new()
    {
        ["chatSent"] = m_ChatSent,
        ["chatReceived"] = m_ChatReceived,
        ["noticesSent"] = m_NoticesSent,
        ["noticesReceived"] = m_NoticesReceived,
        ["lastNotice"] = m_LastNotice,
        ["pickNotices"] = Configs.ActionNotices,
        ["window"] = ChatWindow.Report(),
    };
}

/// <summary>P-04: a player's line of chat (to every other player).</summary>
internal readonly struct ChatNetworkEvent : INetworkEvent
{
    public PacketCodes PacketCode => AtsPackets.Chat;

    public readonly Packet Packet;
    public readonly string Text;

    public ChatNetworkEvent(Packet packet, BinaryReader reader)
    {
        Packet = packet;
        Text = reader.ReadString();
    }

    public ChatNetworkEvent(Packet packet, string text)
    {
        Packet = packet;
        Text = text ?? "";
    }

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Text);
        }

        return stream.ToArray();
    }
}

/// <summary>P-04: what a guest did, as the host did it for them (the host to every other game but the guest's).</summary>
internal readonly struct ActionNoticeNetworkEvent : INetworkEvent
{
    public PacketCodes PacketCode => AtsPackets.ActionNotice;

    public readonly Packet Packet;
    public readonly int Actor;
    public readonly string Text;

    /// <summary>The same notice again, counted: it replaces the last line rather than adding one.</summary>
    public readonly bool Again;

    /// <summary>Shown even with Action Notices off: what the whole session decides (a vote's opening and result).</summary>
    public readonly bool Always;

    public ActionNoticeNetworkEvent(Packet packet, BinaryReader reader)
    {
        Packet = packet;
        Actor = reader.ReadInt32();
        Text = reader.ReadString();
        Again = reader.ReadBoolean();
        Always = reader.ReadBoolean();
    }

    public ActionNoticeNetworkEvent(Packet packet, int actor, string text, bool again, bool always)
    {
        Packet = packet;
        Actor = actor;
        Text = text ?? "";
        Again = again;
        Always = always;
    }

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Actor);
            writer.Write(Text);
            writer.Write(Again);
            writer.Write(Always);
        }

        return stream.ToArray();
    }
}
