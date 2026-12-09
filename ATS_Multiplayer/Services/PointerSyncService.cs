using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Eremite;
using Eremite.Controller;
using Eremite.Services;
using Eremite.Services.World;
using RealtimeService;
using RealtimeService.Events;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ATS_Multiplayer.Services;

/// <summary>
/// P-01, P-02: every player's pointer, with their name, on every other game's world map and in the same settlement. Each
/// game sends where its mouse points on the ground five times a second (the world map's plane, z = 0, or the settlement's,
/// y = 0, as the game's own input services work it out), unreliable, to every other player; the others draw a marker there
/// on the game's world canvas (where its own indicators are), moving smoothly between two samples. Off the same scene (the
/// world map against a settlement, two settlements, the Smoldering City), or not heard from for two seconds: hidden.
/// P-03: in a settlement each game also sends what its player is doing (<see cref="ActivityState"/>: the object selected, the
/// harvest circle, the plan being placed, the remove tool's target), on a change and once a second, and the others draw it in
/// the player's colour (<see cref="ActivityView"/>) with the name over it.
/// </summary>
internal class PointerSyncService : ANetworkService
{
    public override ServiceTypes ServiceType => AtsPackets.PointerSyncService;

    private const byte Layout = 1;
    private const float SendEvery = 0.2f;
    /// <summary>While this player's harvest circle or plan follows the pointer (P-03).</summary>
    private const float SendFollowingEvery = 0.1f;
    private const float KeepAliveEvery = 1f;
    private const float StaleAfter = 2f;

    /// <summary>Where a pointer is: nowhere to show (a menu, loading, the Smoldering City), the world map, a settlement.</summary>
    public enum Where : byte
    {
        Hidden = 0,
        WorldMap = 1,
        Settlement = 2,
    }

    private sealed class Remote
    {
        public string Name;
        public Where Where;
        public string Key = "";
        public Vector3 Target;
        public Vector3 Shown;
        public float HeardAt;
        public Color Color;
        public GameObject Marker;
        public TMP_Text Label;

        /// <summary>P-07: the player's avatar on the name plate, and its key as last drawn.</summary>
        public Image Avatar;
        public string AvatarKey;

        // P-03
        public ActivityState Activity;
        public string ActivityKey = "";
        public float ActivityAt = -100f;
        public ActivityView View;
        public GameObject ActivityLabel;
        public TMP_Text ActivityText;
        public RectTransform ActivityPlate;
    }

    private readonly Dictionary<int, Remote> m_Remotes = new();
    private float m_NextSend;
    private float m_LastSentAt = -10f;
    private Where m_LastWhere;
    private Vector3 m_LastSent;
    private bool m_InCapital;
    private IWorldServices m_WatchedWorld;
    private Canvas m_Canvas;
    private Transform m_Holder;
    private Sprite m_Dot;
    private Sprite m_Plate;
    private TMP_FontAsset m_NameFont;
    private int m_Sent;
    private int m_Received;

    // P-03: what this game last sent of its player's activity, and when
    private ActivityState m_LastActivity = new ActivityState();
    private float m_LastActivityAt = -10f;
    private int m_ActivitySent;
    private int m_ActivityReceived;

    private static readonly Color[] Colors =
    {
        new Color(0.95f, 0.75f, 0.25f), new Color(0.40f, 0.80f, 0.95f), new Color(0.95f, 0.45f, 0.45f),
        new Color(0.55f, 0.90f, 0.45f), new Color(0.85f, 0.55f, 0.95f), new Color(0.95f, 0.95f, 0.95f),
    };

    /// <summary>A player's colour: their pointer's, and their dot in the player list.</summary>
    public static Color ColorOf(int actorId) => Colors[Math.Abs(actorId) % Colors.Length];

    protected override void StartListeningForPackets()
    {
        OnPreSendPacket<PointerNetworkEvent>(_ => true);
        OnReceivedPacket<PointerNetworkEvent>(OnPointer);
        OnPreSendPacket<ActivityNetworkEvent>(_ => true);
        OnReceivedPacket<ActivityNetworkEvent>(OnActivity);
    }

    public override void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
    {
        base.OnRoomStatusChanged(Room, roomChangeType);
        Clear();
    }

    public override void GetSyncPacketData(BinaryWriter writer) => writer.Write(Layout);

    public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
    {
        if (reader.ReadByte() != Layout)
        {
            LogError("The host's pointers part is of another layout: the host runs another version of the mod.");
            return false;
        }

        return true;
    }

    private void Clear()
    {
        foreach (Remote remote in m_Remotes.Values)
        {
            Forget(remote);
        }

        m_Remotes.Clear();
    }

    // ---- this game's pointer ----

    /// <summary>
    /// TEST AID (test_pointer): this game's pointer at a ground position instead of the mouse's, shown even unfocused (two
    /// copies on one machine: only one has the focus, and the harness moves no mouse). Null: the mouse again.
    /// </summary>
    public Vector3? TestPosition { get; set; }

    /// <summary>Where this game's pointer is now, and the settlement's key.</summary>
    private (Where where, Vector3 position, string key) Local() => Place(focusedOnly: true);

    /// <summary>
    /// Where this game is and its pointer: the pointer only while the window has the focus when <paramref name="focusedOnly"/>
    /// (an unfocused game's mouse is elsewhere); the others' pointers are drawn wherever this game is, focused or not.
    /// </summary>
    private (Where where, Vector3 position, string key) Place(bool focusedOnly)
    {
        bool focused = !focusedOnly || Application.isFocused || TestPosition.HasValue;
        if (GameState.Current == GameState.Phase.WorldMap)
        {
            IWorldServices world = WorldController.Instance?.WorldServices;
            if (world == null || !world.Loaded)
            {
                return (Where.Hidden, default, "");
            }

            WatchCapital(world);
            return m_InCapital || !focused ? (Where.Hidden, default, "")
                : (Where.WorldMap, TestPosition ?? world.WorldInputService.PointerPosition.Value, "");
        }

        if (GameState.Current == GameState.Phase.Game && SettlementSyncService.SettlementKey() is { } key)
        {
            IGameServices game = GameController.Instance.GameServices;
            return !focused ? (Where.Hidden, default, "")
                : (Where.Settlement, TestPosition ?? game.GameInputService.PointerPositionUnclamped.Value, key);
        }

        return (Where.Hidden, default, "");
    }

    /// <summary>The Smoldering City is a view of the world map's scene: a pointer there is in no place the others see.</summary>
    private void WatchCapital(IWorldServices world)
    {
        if (m_WatchedWorld == world)
        {
            return;
        }

        // The subjects go with the world map's services, and these subscriptions with them
        m_WatchedWorld = world;
        m_InCapital = false;
        UniRx.ObservableExtensions.Subscribe(world.WorldBlackboardService.OnCapitalEnabled, _ => m_InCapital = true);
        UniRx.ObservableExtensions.Subscribe(world.WorldBlackboardService.OnWorldEnabled, _ => m_InCapital = false);
    }

    private void LateUpdate()
    {
        if (!m_RealtimeLayer.HasJoinedRoom)
        {
            if (m_Remotes.Count > 0)
            {
                Clear();
            }

            return;
        }

        SyncMeter.Measure("pointers", () =>
        {
            Send();
            Draw();
        });
    }

    private void Send()
    {
        float now = Time.realtimeSinceStartup;
        if (now < m_NextSend)
        {
            return;
        }

        m_NextSend = now + (m_LastActivity.Follows ? SendFollowingEvery : SendEvery);
        int[] others = m_RealtimeLayer.ActivePlayers.Where(p => !p.IsLocal).Select(p => p.ActorID).ToArray();
        if (others.Length == 0)
        {
            return;
        }

        (Where where, Vector3 position, string key) = Local();
        SendActivity(others, now);
        bool moved = where != m_LastWhere || (position - m_LastSent).sqrMagnitude > 0.0004f;
        if (!moved && now - m_LastSentAt < KeepAliveEvery)
        {
            return;
        }

        m_LastWhere = where;
        m_LastSent = position;
        m_LastSentAt = now;
        byte[] data = new PointerNetworkEvent(m_NetworkDispatcher.CreatePacket(), (byte)where, key, position).Serialize();
        SyncMeter.Sent(data.Length * others.Length);
        m_RealtimeLayer.SendUnreliablePacket(AtsPackets.Pointer, data, others);
        m_Sent++;
    }

    /// <summary>The settlement this game shows (its key), focused or not, or null: activity does not hide with the window's focus.</summary>
    private static string SettlementHere() => GameState.Current == GameState.Phase.Game ? SettlementSyncService.SettlementKey() : null;

    /// <summary>P-03: what this player is doing, to the others: on a change, and once a second while anything shows.</summary>
    private void SendActivity(int[] others, float now)
    {
        string key = SettlementHere();
        ActivityState activity = key != null ? ActivityState.Local() : new ActivityState();
        bool changed = !activity.SameAs(m_LastActivity);
        if (!changed && (!activity.Any || now - m_LastActivityAt < KeepAliveEvery))
        {
            return;
        }

        m_LastActivity = activity;
        m_LastActivityAt = now;
        byte[] data = new ActivityNetworkEvent(m_NetworkDispatcher.CreatePacket(), key, activity).Serialize();
        SyncMeter.Sent(data.Length * others.Length);
        m_RealtimeLayer.SendUnreliablePacket(AtsPackets.Activity, data, others);
        m_ActivitySent++;
    }

    private void OnActivity(ActivityNetworkEvent activity)
    {
        IPlayer sender = activity.Packet.OriginalSender ?? activity.Packet.Sender;
        if (sender == null || sender.IsLocal)
        {
            return;
        }

        m_ActivityReceived++;
        if (!m_Remotes.TryGetValue(sender.ActorID, out Remote remote))
        {
            remote = new Remote { Color = ColorOf(sender.ActorID) };
            m_Remotes[sender.ActorID] = remote;
        }

        remote.Name = sender.Name;
        remote.Activity = activity.State;
        remote.ActivityKey = activity.Key;
        remote.ActivityAt = Time.realtimeSinceStartup;
    }

    private void Forget(Remote remote)
    {
        if (remote.Marker != null)
        {
            Destroy(remote.Marker);
        }

        if (remote.ActivityLabel != null)
        {
            Destroy(remote.ActivityLabel);
        }

        remote.View?.Destroy();
        remote.View = null;
    }

    private void OnPointer(PointerNetworkEvent pointer)
    {
        IPlayer sender = pointer.Packet.OriginalSender ?? pointer.Packet.Sender;
        if (sender == null || sender.IsLocal)
        {
            return;
        }

        m_Received++;
        if (!m_Remotes.TryGetValue(sender.ActorID, out Remote remote))
        {
            remote = new Remote { Color = ColorOf(sender.ActorID), Shown = pointer.Position };
            m_Remotes[sender.ActorID] = remote;
        }

        Where before = remote.Where;
        remote.Name = sender.Name;
        remote.Where = (Where)pointer.Where;
        remote.Key = pointer.Key;
        remote.Target = pointer.Position;
        remote.HeardAt = Time.realtimeSinceStartup;
        if (before != remote.Where)
        {
            remote.Shown = remote.Target; // a new place: no glide across the map
        }
    }

    // ---- the others' pointers ----

    private void Draw()
    {
        HashSet<int> inRoom = new HashSet<int>(m_RealtimeLayer.ActivePlayers.Select(p => p.ActorID));
        foreach (int gone in m_Remotes.Keys.Where(id => !inRoom.Contains(id)).ToList())
        {
            Forget(m_Remotes[gone]);
            m_Remotes.Remove(gone);
        }

        (Where here, _, string key) = Place(focusedOnly: false);
        Camera camera = GameState.Main?.AppServices?.BlackboardService?.MainCamera.Value;
        Canvas canvas = PointerCanvas();
        float now = Time.realtimeSinceStartup;
        foreach (KeyValuePair<int, Remote> pair in m_Remotes)
        {
            Remote remote = pair.Value;
            DrawActivity(remote, now, camera, canvas);
            bool show = here != Where.Hidden && (here != Where.Settlement || Configs.SettlementPointers) && remote.Where == here && remote.Key == key && now - remote.HeardAt < StaleAfter && camera != null && canvas != null;
            if (!show)
            {
                if (remote.Marker != null)
                {
                    remote.Marker.SetActive(false);
                }

                continue;
            }

            remote.Shown = Vector3.Lerp(remote.Shown, remote.Target, 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime));
            Vector3 screen = camera.WorldToScreenPoint(remote.Shown);
            if (screen.z <= 0f || screen.x < 0f || screen.y < 0f || screen.x > Screen.width || screen.y > Screen.height)
            {
                if (remote.Marker != null)
                {
                    remote.Marker.SetActive(false);
                }

                continue;
            }

            EnsureMarker(remote, canvas);
            remote.Marker.SetActive(true);
            remote.Label.text = remote.Name;
            // P-07: the player's avatar as they told it
            string avatar = Avatars.KeyOfActor(pair.Key);
            if (remote.Avatar != null && avatar != remote.AvatarKey)
            {
                remote.AvatarKey = avatar;
                remote.Avatar.sprite = Avatars.SpriteOf(avatar);
                remote.Avatar.enabled = remote.Avatar.sprite != null;
            }

            remote.Marker.transform.position = camera.WorldToCanvasPos(canvas, remote.Shown);
        }
    }

    /// <summary>P-03: another player's activity in this settlement, with their name over it; hidden elsewhere or when stale.</summary>
    private void DrawActivity(Remote remote, float now, Camera camera, Canvas canvas)
    {
        string here = SettlementHere();
        bool show = here != null && remote.Activity != null && remote.Activity.Any && remote.ActivityKey == here && now - remote.ActivityAt < StaleAfter;
        if (!show)
        {
            remote.View?.Hide();
            if (remote.ActivityLabel != null)
            {
                remote.ActivityLabel.SetActive(false);
            }

            return;
        }

        remote.View ??= new ActivityView(remote.Color);
        remote.View.Show(remote.Activity);
        Vector3? at = remote.View.LabelAt;
        Vector3 screen = at.HasValue && camera != null ? camera.WorldToScreenPoint(at.Value) : default;
        if (!at.HasValue || canvas == null || m_Holder == null || screen.z <= 0f || screen.x < 0f || screen.y < 0f || screen.x > Screen.width || screen.y > Screen.height)
        {
            if (remote.ActivityLabel != null)
            {
                remote.ActivityLabel.SetActive(false);
            }

            return;
        }

        if (remote.ActivityLabel == null)
        {
            remote.ActivityLabel = Plate(m_Holder, "Activity " + remote.Name, remote.Color, out remote.ActivityText, out remote.ActivityPlate);
        }

        string words = remote.View.LabelWhat.Length > 0 ? $"{remote.Name}: {remote.View.LabelWhat}" : remote.Name;
        if (remote.ActivityText.text != words)
        {
            remote.ActivityText.text = words;
            remote.ActivityPlate.sizeDelta = new Vector2(remote.ActivityText.GetPreferredValues(words, 600f, 40f).x + 26f, 34f);
        }

        remote.ActivityLabel.SetActive(true);
        remote.ActivityLabel.transform.position = camera.WorldToCanvasPos(canvas, at.Value);
    }

    /// <summary>A name on the game's tooltip frame, with a dot in the player's colour before it (the pointers' look).</summary>
    private GameObject Plate(Transform parent, string objectName, Color color, out TMP_Text label, out RectTransform plateRect)
    {
        m_Dot ??= MakeDot();
        m_Plate ??= Resources.FindObjectsOfTypeAll<Sprite>().FirstOrDefault(s => s.name == "Popup_Tooltips BG");
        m_NameFont ??= Resources.FindObjectsOfTypeAll<TMP_FontAsset>().FirstOrDefault(f => f.name.Contains("Iowan")) ?? TMP_Settings.defaultFontAsset;

        GameObject root = new GameObject(objectName, typeof(RectTransform));
        root.layer = parent.gameObject.layer;
        root.transform.SetParent(parent, false);
        ((RectTransform)root.transform).sizeDelta = new Vector2(14f, 14f);
        Image dot = root.AddComponent<Image>();
        dot.sprite = m_Dot;
        dot.color = color;
        dot.raycastTarget = false;

        GameObject plate = new GameObject("Name", typeof(RectTransform));
        plate.layer = root.layer;
        plate.transform.SetParent(root.transform, false);
        plateRect = (RectTransform)plate.transform;
        plateRect.anchorMin = plateRect.anchorMax = new Vector2(0.5f, 0.5f);
        plateRect.pivot = new Vector2(0f, 0.5f);
        plateRect.anchoredPosition = new Vector2(11f, 0f);
        Image frame = plate.AddComponent<Image>();
        frame.sprite = m_Plate;
        frame.type = Image.Type.Sliced;
        frame.color = m_Plate != null ? Color.white : new Color(0.08f, 0.1f, 0.09f, 0.85f);
        frame.raycastTarget = false;

        GameObject text = new GameObject("Text", typeof(RectTransform));
        text.layer = root.layer;
        text.transform.SetParent(plate.transform, false);
        RectTransform textRect = (RectTransform)text.transform;
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(12f, 2f);
        textRect.offsetMax = new Vector2(-12f, -2f);
        TextMeshProUGUI words = text.AddComponent<TextMeshProUGUI>();
        words.font = m_NameFont;
        words.fontSize = 20f;
        words.color = new Color(0.95f, 0.91f, 0.82f, 1f);
        words.alignment = TextAlignmentOptions.Midline;
        words.enableWordWrapping = false;
        words.raycastTarget = false;
        words.text = "";
        label = words;
        return root;
    }

    /// <summary>The game's world canvas (its indicators' own), or this mod's when the scene has none.</summary>
    private Canvas PointerCanvas()
    {
        Canvas world = GameState.Main?.AppServices?.BlackboardService?.WorldCanvas.Value;
        if (world != null)
        {
            if (m_Canvas != world || m_Holder == null)
            {
                if (m_Holder != null)
                {
                    Destroy(m_Holder.gameObject); // the last scene's
                }

                m_Canvas = null;
                m_Holder = null;
            }

            if (m_Canvas == null)
            {
                // A layer of the world canvas beside the game's own indicators: under its panels and popups, on the
                // canvas's layer (its camera draws that layer only)
                GameObject holder = new GameObject("MultiplayerPointers", typeof(RectTransform));
                holder.layer = world.gameObject.layer;
                holder.transform.SetParent(world.transform, false);
                Transform indicators = world.transform.Find("Indicators");
                holder.transform.SetSiblingIndex(indicators != null ? indicators.GetSiblingIndex() + 1 : 0);
                RectTransform rect = (RectTransform)holder.transform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                m_Canvas = world;
                m_Holder = holder.transform;
                holder.AddComponent<CanvasGroup>().blocksRaycasts = false;
                foreach (Remote remote in m_Remotes.Values)
                {
                    remote.Marker = null; // went with the last scene's canvas
                    remote.ActivityLabel = null;
                }
            }

            return world;
        }

        return null;
    }

    private void EnsureMarker(Remote remote, Canvas canvas)
    {
        if (remote.Marker != null)
        {
            return;
        }

        m_Dot ??= MakeDot();
        m_Plate ??= Resources.FindObjectsOfTypeAll<Sprite>().FirstOrDefault(s => s.name == "Popup_Tooltips BG");
        m_NameFont ??= Resources.FindObjectsOfTypeAll<TMP_FontAsset>().FirstOrDefault(f => f.name.Contains("Iowan")) ?? TMP_Settings.defaultFontAsset;

        GameObject marker = new GameObject("Pointer " + remote.Name, typeof(RectTransform));
        marker.layer = m_Holder.gameObject.layer;
        marker.transform.SetParent(m_Holder, false);
        RectTransform rect = (RectTransform)marker.transform;
        rect.sizeDelta = new Vector2(20f, 20f);
        Image dot = marker.AddComponent<Image>();
        dot.sprite = m_Dot;
        dot.color = remote.Color;
        dot.raycastTarget = false;

        // The name on the game's tooltip frame, as the world map's own names sit on a plate
        GameObject plate = new GameObject("Name", typeof(RectTransform));
        plate.layer = marker.layer;
        plate.transform.SetParent(marker.transform, false);
        RectTransform plateRect = (RectTransform)plate.transform;
        plateRect.anchorMin = plateRect.anchorMax = new Vector2(0.5f, 0.5f);
        plateRect.pivot = new Vector2(0f, 0.5f);
        plateRect.anchoredPosition = new Vector2(14f, 0f);
        Image frame = plate.AddComponent<Image>();
        frame.sprite = m_Plate;
        frame.type = Image.Type.Sliced;
        frame.color = m_Plate != null ? Color.white : new Color(0.08f, 0.1f, 0.09f, 0.85f);
        frame.raycastTarget = false;

        GameObject text = new GameObject("Text", typeof(RectTransform));
        text.layer = marker.layer;
        text.transform.SetParent(plate.transform, false);
        RectTransform textRect = (RectTransform)text.transform;
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(44f, 2f);
        textRect.offsetMax = new Vector2(-12f, -2f);
        // P-07: the player's avatar at the plate's left
        Image avatar = new GameObject("Avatar", typeof(RectTransform)).AddComponent<Image>();
        avatar.gameObject.layer = marker.layer;
        avatar.transform.SetParent(plate.transform, false);
        RectTransform avatarRect = avatar.rectTransform;
        avatarRect.anchorMin = avatarRect.anchorMax = new Vector2(0f, 0.5f);
        avatarRect.pivot = new Vector2(0f, 0.5f);
        avatarRect.anchoredPosition = new Vector2(8f, 0f);
        avatarRect.sizeDelta = new Vector2(30f, 30f);
        avatar.preserveAspect = true;
        avatar.raycastTarget = false;
        avatar.enabled = false; // until the player's avatar is known
        remote.Avatar = avatar;
        remote.AvatarKey = null; // a marker made again (each scene has its own canvas) takes the picture again
        TextMeshProUGUI label = text.AddComponent<TextMeshProUGUI>();
        label.font = m_NameFont;
        label.fontSize = 22f;
        label.color = new Color(0.95f, 0.91f, 0.82f, 1f);
        label.alignment = TextAlignmentOptions.Midline;
        label.enableWordWrapping = false;
        label.raycastTarget = false;
        label.text = remote.Name;
        plateRect.sizeDelta = new Vector2(label.GetPreferredValues(remote.Name ?? "", 400f, 40f).x + 58f, 38f);
        remote.Label = label;
        remote.Marker = marker;
    }

    /// <summary>A round dot with a dark rim, drawn once.</summary>
    private static Sprite MakeDot()
    {
        const int size = 32;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
        float radius = size / 2f - 1f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float distance = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size / 2f, size / 2f));
                float alpha = Mathf.Clamp01(radius - distance + 0.5f);
                float shade = distance > radius - 3f ? 0.15f : 1f;
                texture.SetPixel(x, y, new Color(shade, shade, shade, alpha));
            }
        }

        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }

    public Dictionary<string, object> Report()
    {
        (Where where, Vector3 position, string key) = Local();
        return new Dictionary<string, object>
        {
            ["here"] = where.ToString(),
            ["position"] = new[] { Math.Round(position.x, 2), Math.Round(position.y, 2), Math.Round(position.z, 2) },
            ["sent"] = m_Sent,
            ["received"] = m_Received,
            ["activity"] = ActivityState.Local().Report(),
            ["activitySent"] = m_ActivitySent,
            ["activityReceived"] = m_ActivityReceived,
            ["others"] = m_Remotes.Select(r => new Dictionary<string, object>
            {
                ["name"] = r.Value.Name,
                ["where"] = r.Value.Where.ToString(),
                ["position"] = new[] { Math.Round(r.Value.Target.x, 2), Math.Round(r.Value.Target.y, 2), Math.Round(r.Value.Target.z, 2) },
                ["secondsAgo"] = Math.Round(Time.realtimeSinceStartup - r.Value.HeardAt, 1),
                ["shown"] = r.Value.Marker != null && r.Value.Marker.activeInHierarchy,
                ["screen"] = r.Value.Marker != null && r.Value.Marker.activeInHierarchy ? ScreenOf(r.Value.Shown) : null,
                ["activity"] = r.Value.Activity?.Report(),
                ["activitySecondsAgo"] = r.Value.Activity != null ? Math.Round(Time.realtimeSinceStartup - r.Value.ActivityAt, 1) : null,
                ["activityShown"] = r.Value.View != null && r.Value.View.Shown,
                ["activityLabel"] = r.Value.ActivityLabel != null && r.Value.ActivityLabel.activeInHierarchy ? r.Value.ActivityText.text : null,
                ["activityLabelScreen"] = r.Value.ActivityLabel != null && r.Value.ActivityLabel.activeInHierarchy && r.Value.View?.LabelAt is { } labelAt ? ScreenOf(labelAt) : null,
                ["harvestShownAt"] = r.Value.View?.HarvestShownAt is { } h ? new[] { Math.Round(h.x, 2), Math.Round(h.z, 2) } : null,
                ["harvestRing"] = r.Value.View != null && r.Value.View.RingShown,
            }).ToList(),
        };
    }

    private static object ScreenOf(Vector3 world)
    {
        Camera camera = GameState.Main?.AppServices?.BlackboardService?.MainCamera.Value;
        if (camera == null)
        {
            return null;
        }

        Vector3 screen = camera.WorldToScreenPoint(world);
        return new[] { Math.Round(screen.x), Math.Round(screen.y) };
    }
}

/// <summary>P-01, P-02: where a player's pointer is (unreliable, to every other player).</summary>
internal readonly struct PointerNetworkEvent : INetworkEvent
{
    public PacketCodes PacketCode => AtsPackets.Pointer;

    public readonly Packet Packet;
    public readonly byte Where;
    public readonly string Key;
    public readonly Vector3 Position;

    public PointerNetworkEvent(Packet packet, BinaryReader reader)
    {
        Packet = packet;
        Where = reader.ReadByte();
        Key = reader.ReadString();
        Position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
    }

    public PointerNetworkEvent(Packet packet, byte where, string key, Vector3 position)
    {
        Packet = packet;
        Where = where;
        Key = key ?? "";
        Position = position;
    }

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Where);
            writer.Write(Key ?? "");
            writer.Write(Position.x);
            writer.Write(Position.y);
            writer.Write(Position.z);
        }

        return stream.ToArray();
    }
}

/// <summary>P-03: what a player is doing in a settlement (unreliable, to every other player): <see cref="ActivityState"/>.</summary>
internal readonly struct ActivityNetworkEvent : INetworkEvent
{
    public PacketCodes PacketCode => AtsPackets.Activity;

    public readonly Packet Packet;
    public readonly string Key;
    public readonly ActivityState State;

    public ActivityNetworkEvent(Packet packet, BinaryReader reader)
    {
        Packet = packet;
        Key = reader.ReadString();
        State = ActivityState.Read(reader);
    }

    public ActivityNetworkEvent(Packet packet, string key, ActivityState state)
    {
        Packet = packet;
        Key = key ?? "";
        State = state;
    }

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Key ?? "");
            State.Write(writer);
        }

        return stream.ToArray();
    }
}
