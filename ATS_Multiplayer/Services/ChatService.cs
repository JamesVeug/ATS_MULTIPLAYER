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
/// P-04: what the players say and what they do.
/// <para>Chat: a player's line goes to every other game (<see cref="ChatNetworkEvent"/>, 169) and shows in each game's chat
/// (<see cref="ChatWindow"/>) under the sender's name in their pointer's colour, on the world map and in the settlement.</para>
/// <para>Action notices: once the host has done a guest's action (C-01 on), the host's game tells every game but the asker's
/// what was done, in words ("Guest placed a building: Woodcutters' Camp", <see cref="ActionNoticeNetworkEvent"/>, 168); each
/// shows it in its chat and, in the settlement, in the game's news. The same words from one player within a few seconds
/// are one notice with a count (a drag that marks trees). A player turns notices off with the setting Action Notices.</para>
/// </summary>
internal class ChatService : ANetworkService
{
    public override ServiceTypes ServiceType => AtsPackets.ChatService;

    private const byte Layout = 1;

    /// <summary>The longest line a player may send.</summary>
    public const int MaxLength = 200;

    /// <summary>Seconds within which the same notice of the same player is counted, not told again.</summary>
    private const float MergeSeconds = 4f;

    public static ChatService Instance { get; private set; }

    private int m_ChatSent;
    private int m_ChatReceived;
    private int m_NoticesSent;
    private int m_NoticesReceived;
    private int m_NoticesMerged;
    private string m_LastNotice = "";
    private (string text, float at, int count) m_LastHostNotice;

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

    public override void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
    {
        base.OnRoomStatusChanged(Room, roomChangeType);
        m_LastHostNotice = default;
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
    /// The host, after doing a guest's action: what was done, in words, told on this game and every other but the asker's.
    /// <paramref name="label"/> is the action as the guest's game says it ("place a building").
    /// </summary>
    public void HostNotice(IPlayer asker, string kind, JObject args, string label)
    {
        if (!m_RealtimeLayer.LocalPlayerIsHost || asker == null || string.IsNullOrEmpty(label) || kind is "vote" or "pick")
        {
            return;
        }

        string text = $"{asker.Name} {NoticeWords.Past(label)}";
        string what = NoticeWords.ObjectOf(args);
        if (what != null)
        {
            text += $": {what}";
        }

        float now = Time.realtimeSinceStartup;
        int count = 1;
        if (m_LastHostNotice.text == text && now - m_LastHostNotice.at < MergeSeconds)
        {
            count = m_LastHostNotice.count + 1;
            m_NoticesMerged++;
        }

        m_LastHostNotice = (text, now, count);
        string shown = count > 1 ? $"{text} (x{count})" : text;
        Send(shown, asker.ActorID, asker.ActorID, count > 1, false);
    }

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
        ["noticesMerged"] = m_NoticesMerged,
        ["lastNotice"] = m_LastNotice,
        ["actionNotices"] = Configs.ActionNotices,
        ["window"] = ChatWindow.Report(),
    };
}

/// <summary>P-04: an action's words in the past tense, and what it was done to, for a notice.</summary>
internal static class NoticeWords
{
    private static readonly Dictionary<string, string> Irregular = new()
    {
        ["put"] = "put", ["set"] = "set", ["lay"] = "laid", ["take"] = "took", ["buy"] = "bought", ["send"] = "sent", ["feed"] = "fed",
        ["pay"] = "paid", ["wake"] = "woke", ["choose"] = "chose", ["give"] = "gave", ["make"] = "made", ["build"] = "built",
        ["stop"] = "stopped", ["drop"] = "dropped", ["plan"] = "planned", ["cancel"] = "cancelled", ["free"] = "freed",
        ["see"] = "saw", ["run"] = "ran", ["sell"] = "sold", ["get"] = "got", ["keep"] = "kept", ["let"] = "let",
    };

    /// <summary>"place a building" as "placed a building": the first word put in the past.</summary>
    public static string Past(string words)
    {
        int space = words.IndexOf(' ');
        string verb = space < 0 ? words : words.Substring(0, space);
        string rest = space < 0 ? "" : words.Substring(space);
        string past = Irregular.TryGetValue(verb, out string known) ? known
            : verb.EndsWith("e") ? verb + "d"
            : verb.EndsWith("y") && verb.Length > 2 && "aeiou".IndexOf(verb[verb.Length - 2]) < 0 ? verb.Substring(0, verb.Length - 1) + "ied"
            : verb + "ed";
        return past + rest;
    }

    /// <summary>What an action was done to, by its building's id or model's name (null: nothing to name).</summary>
    public static string ObjectOf(JObject args)
    {
        try
        {
            if (args.Value<int?>("id") is { } id && GameController.Instance?.GameServices?.BuildingsService?.Buildings.TryGetValue(id, out Building building) == true)
            {
                return building.BuildingModel.displayName.Text;
            }

            if (args.Value<string>("model") is { } model && MB.Settings.GetBuilding(model) is { } buildingModel)
            {
                return buildingModel.displayName.Text;
            }
        }
        catch (Exception)
        {
            // A model's name that is not a building's: nothing to name
        }

        return null;
    }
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
