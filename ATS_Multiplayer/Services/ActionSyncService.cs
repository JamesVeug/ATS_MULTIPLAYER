using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RealtimeService;
using RealtimeService.Events;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using UnityEngine;

namespace ATS_Multiplayer.Services;

/// <summary>
/// C-01, the request round: a guest's action in the host's settlement is a request to the host (<see cref="ActionRequestNetworkEvent"/>:
/// its kind and what it acts on, by what both games know: ids, fields, model names). The host checks it and does it with
/// the game's own code, as that player would on the host's game, or refuses it with the game's reason; it answers the
/// asker (<see cref="ActionAnswerNetworkEvent"/>). What the action changed reaches every game as state (R-04 on); a
/// guest's game never changes the settlement itself (<see cref="GuestActions"/> stops it). While it waits the guest's
/// session strip says what was asked; a refusal is said in its news with the failed sound.
/// </summary>
internal class ActionSyncService : ANetworkService
{
    public override ServiceTypes ServiceType => AtsPackets.ActionSyncService;

    private const byte Layout = 1;

    /// <summary>Seconds a guest waits for the host's answer before saying it did not come.</summary>
    private const float AnswerTimeout = 10f;

    public static ActionSyncService Instance { get; private set; }

    /// <summary>The host's handlers by kind: what the request acts on in, null when done or the game's reason it was not.</summary>
    private static readonly Dictionary<string, Func<JObject, string>> s_Handlers = new();

    public static void Handle(string kind, Func<JObject, string> handler) => s_Handlers[kind] = handler;

    /// <summary>A handler that needs to know who asked (V-01: a player's vote).</summary>
    public static void Handle(string kind, Func<JObject, IPlayer, string> handler) => s_HandlersFrom[kind] = handler;

    private static readonly Dictionary<string, Func<JObject, IPlayer, string>> s_HandlersFrom = new();

    /// <summary>A guest: the host's answer to request id, done or not and why (also raised when no answer came in time).</summary>
    public static event Action<int, bool, string> Answered;

    private sealed class Pending
    {
        public string Kind;
        public string Label;
        public float Since;
    }

    private readonly Dictionary<int, Pending> m_Pending = new();
    private int m_NextId = 1;

    // Counts for the report
    private int m_Asked;
    private int m_Done;
    private int m_Refused;
    private int m_TimedOut;
    private int m_HostDone;
    private int m_HostRefused;
    private string m_LastAnswer = "";
    private readonly Dictionary<string, int> m_ByKind = new();

    protected override void Awake()
    {
        base.Awake();
        Instance = this;
    }

    protected override void StartListeningForPackets()
    {
        OnPreSendPacket<ActionRequestNetworkEvent>(_ => true);
        OnReceivedPacket<ActionRequestNetworkEvent>(OnRequest);
        OnPreSendPacket<ActionAnswerNetworkEvent>(_ => true);
        OnReceivedPacket<ActionAnswerNetworkEvent>(OnAnswer);
    }

    public override void GetSyncPacketData(BinaryWriter writer) => writer.Write(Layout);

    public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
    {
        if (reader.ReadByte() != Layout)
        {
            LogError("The host's actions are of another layout: the host runs another version of the mod.");
            return false;
        }

        return true;
    }

    // ---- a guest ----

    /// <summary>A guest: asks the host to do <paramref name="kind"/> (in words, <paramref name="label"/>). The request's id; 0 when there is no host to ask.</summary>
    public int Ask(string kind, JObject args, string label)
    {
        IPlayer host = m_RealtimeLayer.HasJoinedRoom ? m_RealtimeLayer.GetHostPlayer() : null;
        string key = SettlementSyncService.SettlementKey();
        if (host == null || key == null || m_RealtimeLayer.LocalPlayerIsHost)
        {
            return 0;
        }

        int id = m_NextId++;
        m_Pending[id] = new Pending { Kind = kind, Label = label, Since = Time.unscaledTime };
        m_Asked++;
        m_ByKind[kind] = (m_ByKind.TryGetValue(kind, out int n) ? n : 0) + 1;
        Session.Trace($"Asking the host: {label} ({kind} {args.ToString(Formatting.None)}).");
        Session.Tell($"Waiting for the host: {label}…");
        m_RealtimeLayer.SendCustomPacket(AtsPackets.ActionRequest, new ActionRequestNetworkEvent(m_NetworkDispatcher.CreatePacket(), key, id, kind, args.ToString(Formatting.None), label).Serialize(), host.ActorID);
        return id;
    }

    private static void RaiseAnswered(int id, bool done, string reason)
    {
        try
        {
            Answered?.Invoke(id, done, reason);
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"After the host's answer to request {id}: {e}");
        }
    }

    private void OnAnswer(ActionAnswerNetworkEvent answer)
    {
        if (m_RealtimeLayer.LocalPlayerIsHost)
        {
            return;
        }

        if (answer.Id == 0)
        {
            // Another player's action, done by the host: its outcome has come with the state, and this game's open panel
            // may show the same object
            GuestPanels.RedrawSoon();
            return;
        }

        if (!m_Pending.TryGetValue(answer.Id, out Pending pending))
        {
            return;
        }

        m_Pending.Remove(answer.Id);
        RaiseAnswered(answer.Id, answer.Done, answer.Reason);
        if (answer.Done)
        {
            m_Done++;
            m_LastAnswer = $"done: {pending.Label}";
            Session.Tell($"The host did it: {pending.Label}.");
            return;
        }

        m_Refused++;
        m_LastAnswer = $"refused: {pending.Label}: {answer.Reason}";
        GuestActions.SayRefused($"{Capital(pending.Label)}: {answer.Reason}");
    }

    /// <summary>A guest: the frame's merged requests sent (C-07, <see cref="GuestBatch"/>).</summary>
    private void LateUpdate() => GuestBatch.Flush();

    private void Update()
    {
        GuestGhosts.Update();
        GuestPanels.Update();
        PickPopups.Update();
        Votes.Update();
        VoteMarks.Update();
        if (m_Pending.Count == 0)
        {
            return;
        }

        foreach (KeyValuePair<int, Pending> late in m_Pending.Where(p => Time.unscaledTime - p.Value.Since > AnswerTimeout).ToList())
        {
            m_Pending.Remove(late.Key);
            m_TimedOut++;
            m_LastAnswer = $"no answer: {late.Value.Label}";
            RaiseAnswered(late.Key, false, "no answer");
            GuestActions.SayRefused($"The host did not answer: {late.Value.Label}.");
        }
    }

    // ---- the host ----

    private void OnRequest(ActionRequestNetworkEvent request)
    {
        if (!m_RealtimeLayer.LocalPlayerIsHost)
        {
            return;
        }

        IPlayer asker = request.Packet.OriginalSender ?? request.Packet.Sender;
        string reason;
        if (request.SettlementKey != SettlementSyncService.SettlementKey())
        {
            reason = "the host is no longer in that settlement";
        }
        else if (!s_Handlers.TryGetValue(request.Kind, out Func<JObject, string> handler) && !s_HandlersFrom.ContainsKey(request.Kind))
        {
            reason = "this game's host does not know that action";
        }
        else
        {
            try
            {
                reason = handler != null ? handler(JObject.Parse(request.Args)) : s_HandlersFrom[request.Kind](JObject.Parse(request.Args), asker);
            }
            catch (Exception e)
            {
                LogError($"The action {request.Kind} {request.Args} asked by {asker?.Name} failed: {e}");
                reason = "it failed on the host's game";
            }
        }

        if (reason == null)
        {
            m_HostDone++;
            // P-04's notice of every action is gone (the user, 2026-12-08: only the picks, which come seldom, are told: Votes)
        }
        else
        {
            m_HostRefused++;
        }

        m_LastAnswer = $"{asker?.Name} {request.Kind}: {reason ?? "done"}";
        Session.Trace($"{asker?.Name} asked {request.Kind} {request.Args}: {reason ?? "done"}.");
        if (reason == null)
        {
            // What the action changed goes to every guest now, ahead of the answer on the same channel (not at the parts'
            // next looks); then each game's open panel is shown again for its object: the asker's on the answer, the other
            // guests' on a done-by-another answer (id 0), the host's here
            Session.Instance?.State?.HostFlushNow();
            int[] others = m_RealtimeLayer.ActivePlayers.Where(p => !p.IsLocal && p.ActorID != asker?.ActorID).Select(p => p.ActorID).ToArray();
            if (others.Length > 0)
            {
                m_RealtimeLayer.SendCustomPacket(AtsPackets.ActionAnswer, new ActionAnswerNetworkEvent(m_NetworkDispatcher.CreatePacket(), 0, true, "").Serialize(), others);
            }

            GuestPanels.RedrawSoon();
        }

        if (asker != null)
        {
            m_RealtimeLayer.SendCustomPacket(AtsPackets.ActionAnswer, new ActionAnswerNetworkEvent(m_NetworkDispatcher.CreatePacket(), request.Id, reason == null, reason ?? "").Serialize(), asker.ActorID);
        }
    }

    private static string Capital(string text) => string.IsNullOrEmpty(text) ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);

    public Dictionary<string, object> Report() => new()
    {
        ["asked"] = m_Asked,
        ["done"] = m_Done,
        ["refusedByHost"] = m_Refused,
        ["noAnswer"] = m_TimedOut,
        ["waiting"] = m_Pending.Values.Select(p => p.Label).ToList(),
        ["askedByKind"] = m_ByKind.ToDictionary(p => p.Key, p => (object)p.Value),
        ["hostDid"] = m_HostDone,
        ["hostRefused"] = m_HostRefused,
        ["last"] = m_LastAnswer,
        ["handlers"] = s_Handlers.Keys.Concat(s_HandlersFrom.Keys).OrderBy(k => k).ToList(),
    };
}

/// <summary>C-01: a guest asks the host to do an action (guest to host). Not sequenced: answered by id.</summary>
internal readonly struct ActionRequestNetworkEvent : INetworkEvent
{
    public PacketCodes PacketCode => AtsPackets.ActionRequest;

    public readonly Packet Packet;
    public readonly string SettlementKey;
    public readonly int Id;
    public readonly string Kind;
    public readonly string Args;

    /// <summary>P-04: the action in the guest's words ("place a building"), for the host's notice to the others.</summary>
    public readonly string Label;

    public ActionRequestNetworkEvent(Packet packet, BinaryReader reader)
    {
        Packet = packet;
        SettlementKey = reader.ReadString();
        Id = reader.ReadInt32();
        Kind = reader.ReadString();
        Args = reader.ReadString();
        Label = reader.ReadString();
    }

    public ActionRequestNetworkEvent(Packet packet, string settlementKey, int id, string kind, string args, string label)
    {
        Packet = packet;
        SettlementKey = settlementKey ?? "";
        Id = id;
        Kind = kind ?? "";
        Args = args ?? "{}";
        Label = label ?? "";
    }

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(SettlementKey);
            writer.Write(Id);
            writer.Write(Kind);
            writer.Write(Args);
            writer.Write(Label);
        }

        return stream.ToArray();
    }
}

/// <summary>C-01: the host's answer to a guest's request: done, or the reason it was not (host to the asker).</summary>
internal readonly struct ActionAnswerNetworkEvent : INetworkEvent
{
    public PacketCodes PacketCode => AtsPackets.ActionAnswer;

    public readonly Packet Packet;
    public readonly int Id;
    public readonly bool Done;
    public readonly string Reason;

    public ActionAnswerNetworkEvent(Packet packet, BinaryReader reader)
    {
        Packet = packet;
        Id = reader.ReadInt32();
        Done = reader.ReadBoolean();
        Reason = reader.ReadString();
    }

    public ActionAnswerNetworkEvent(Packet packet, int id, bool done, string reason)
    {
        Packet = packet;
        Id = id;
        Done = done;
        Reason = reason ?? "";
    }

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Id);
            writer.Write(Done);
            writer.Write(Reason);
        }

        return stream.ToArray();
    }
}
