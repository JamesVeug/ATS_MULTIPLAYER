using System;
using System.Collections.Generic;
using System.Linq;
using ATS_Multiplayer.Services;
using RealtimeService.Scripts;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace ATS_Multiplayer;

/// <summary>
/// U-04: the session on screen, in a session on the world map and in the settlement: the players (each one's colour, the
/// host's mark, the round trip to the host), where the host is when that is news, the host's settlement waiting for its
/// guests (and its Start without waiting), the open votes (and the host's Close the votes), and the session's latest notice.
/// Made of the game's own parts: its tooltip frame, its fonts and its default button, on the scene's main canvas under the
/// game's popups. The Players menu (U-05, <see cref="PlayersMenu"/>, the Players Key) hides and shows it. Hosting, leaving and closing are in the game's own menus
/// (<c>Patches/SessionMenus_Patches.cs</c>) and the main menu's Multiplayer screen.
/// </summary>
internal class PlayersPanel : MonoBehaviour
{
    private const float Width = 330f;
    private const float Pad = 16f;
    private const float RowHeight = 26f;
    private const float NoticeSeconds = 12f;
    private const float FoldWidth = 24f;
    private const float TopOffset = 78f;

    private static readonly Color Ink = new Color(0.93f, 0.89f, 0.80f, 1f);
    private static readonly Color Faint = new Color(0.80f, 0.76f, 0.66f, 1f);

    public static PlayersPanel Instance { get; private set; }

    /// <summary>Shown when in a session (the Players Key switches it).</summary>
    public bool Visible { get; set; } = true;

    /// <summary>B-02: folded to its title (a click on the title), for the whole game: it no longer covers the orders.</summary>
    public static bool Folded { get; set; }

    private Canvas m_Canvas;
    private GameObject m_Root;
    private TMP_Text m_Title;
    private TMP_Text m_Fold;
    private RectTransform m_Header;
    private TMP_Text m_Lines;
    private TMP_Text m_Notice;
    private Button m_Start;
    private Button m_CloseVotes;
    private readonly List<(Image dot, TMP_Text name, TMP_Text ping)> m_Rows = new();
    // P-07: each row's avatar, beside m_Rows
    private readonly List<Image> m_Avatars = new();
    private float m_NextRefresh;
    private Dictionary<int, string> m_Known = new();
    private string m_KnownRoom;

    private void Awake() => Instance = this;

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && Configs.WindowKey != Key.None && keyboard[Configs.WindowKey].wasPressedThisFrame && !Typing())
        {
            // U-05: the key opens and closes the Players menu (which shows and hides this panel)
            PlayersMenu.Toggle();
            m_NextRefresh = 0f;
        }

        if (Time.realtimeSinceStartup >= m_NextRefresh)
        {
            m_NextRefresh = Time.realtimeSinceStartup + 0.25f;
            try
            {
                Refresh();
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"[PlayersPanel] {e.GetType().Name}: {e.Message}");
                m_NextRefresh = Time.realtimeSinceStartup + 5f;
            }
        }
    }

    /// <summary>A text field has the keyboard (the chat of another mod, the town's name): its keys are text.</summary>
    private static bool Typing()
    {
        GameObject selected = UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;
        return selected != null && selected.GetComponent<TMP_InputField>() is { isFocused: true };
    }

    // ---- what it shows ----

    private void Refresh()
    {
        Session session = Session.Instance;
        GameState.Phase phase = GameState.Current;
        bool show = session != null && session.InRoom && Visible && phase is GameState.Phase.WorldMap or GameState.Phase.Game;
        Announce(session);
        if (!show)
        {
            if (m_Root != null)
            {
                m_Root.SetActive(false); // a destroyed scene's panel is null here too (Unity's own check, not ?.)
            }

            return;
        }

        if (!EnsureBuilt())
        {
            return;
        }

        m_Root.SetActive(true);
        Position(phase);
        float y = Pad;
        // The host's address is in the Players menu and the Multiplayer screen, not on screen while playing
        List<IPlayer> players = session.Players();
        m_Fold.text = Folded ? m_Glyphs.open : m_Glyphs.close;
        if (Folded)
        {
            // One line, no taller than the population bar beside it: the first species' card opens just under the bar
            float strip = FoldedHeight(phase);
            m_Title.text = !session.IsHost ? $"Multiplayer ({players.Count})"
                : session.ByRoomName ? $"Hosting {session.RoomName} ({players.Count})"
                : $"Hosting ({players.Count})";
            m_Title.enableWordWrapping = false;
            m_Title.overflowMode = TextOverflowModes.Ellipsis;
            m_Title.fontSize = FoldedFontSize;
            float lineHeight = FoldedFontSize + 6f;
            Place(m_Title, Pad, (strip - lineHeight) / 2f, Width - 2f * Pad - FoldWidth, lineHeight);
            Place(m_Fold, Width - Pad - FoldWidth, (strip - lineHeight) / 2f, FoldWidth, lineHeight);
            m_Header.sizeDelta = new Vector2(Width, strip);
            y = strip;
        }
        else
        {
            m_Title.text = !session.IsHost ? "Multiplayer" : session.ByRoomName ? $"Multiplayer: you host room {session.RoomName}" : "Multiplayer: you host";
            m_Title.enableWordWrapping = true;
            m_Title.overflowMode = TextOverflowModes.Overflow;
            m_Title.fontSize = TitleFontSize;
            float titleHeight = Mathf.Max(26f, m_Title.GetPreferredValues(m_Title.text, Width - 2f * Pad - FoldWidth, 0f).y + 2f);
            Place(m_Title, Pad, Pad, Width - 2f * Pad - FoldWidth, titleHeight);
            Place(m_Fold, Width - Pad - FoldWidth, Pad + 1f, FoldWidth, 26f);
            m_Header.sizeDelta = new Vector2(Width, titleHeight + Pad);
            y += titleHeight + 2f;
        }

        if (Folded)
        {
            // Only what waits on the host stays: its settlement held for the guests
            foreach ((Image dot, TMP_Text name, TMP_Text ping) row in m_Rows)
            {
                row.dot.transform.parent.gameObject.SetActive(false);
            }

            Text(m_Lines, "", y);
            Text(m_Notice, "", y);
            Place(m_CloseVotes, false, y);
            // The hold's Start is the one thing under the line (the host's settlement waiting for its guests)
            bool held = session.IsHost && session.Settlement.Held;
            y = Place(m_Start, held, y);
            ((RectTransform)m_Root.transform).sizeDelta = new Vector2(Width, held ? y + Pad : y);
            return;
        }

        // The players
        while (m_Rows.Count < players.Count)
        {
            m_Rows.Add(MakeRow());
        }

        for (int i = 0; i < m_Rows.Count; i++)
        {
            bool used = i < players.Count;
            m_Rows[i].dot.transform.parent.gameObject.SetActive(used);
            if (!used)
            {
                continue;
            }

            IPlayer player = players[i];
            ((RectTransform)m_Rows[i].dot.transform.parent).anchoredPosition = new Vector2(Pad, -y);
            m_Rows[i].dot.color = PointerSyncService.ColorOf(player.ActorID);
            Sprite avatar = Avatars.SpriteOf(player);
            m_Avatars[i].sprite = avatar;
            m_Avatars[i].enabled = avatar != null;
            m_Rows[i].name.text = player.Name + (player.IsHost ? "  (host)" : "") + (player.IsLocal ? "  (you)" : "");
            m_Rows[i].ping.text = player.IsHost ? "" : Ping(player);
            y += RowHeight;
        }

        // Where the host is, the hold, the votes
        List<string> lines = new List<string>();
        if (StripLine(session) is { } news)
        {
            lines.Add(news);
        }

        List<string> votes = phase == GameState.Phase.Game ? Votes.Lines() : new List<string>();
        lines.AddRange(votes);
        y = Text(m_Lines, string.Join("\n", lines), y + 4f);

        bool canStart = session.IsHost && session.Settlement.Held;
        y = Place(m_Start, canStart, y);
        y = Place(m_CloseVotes, session.IsHost && votes.Count > 0, y);

        bool fresh = session.Notice.Length > 0 && Time.realtimeSinceStartup - session.NoticeAt < NoticeSeconds;
        y = Text(m_Notice, fresh ? session.Notice : "", y + 2f);

        ((RectTransform)m_Root.transform).sizeDelta = new Vector2(Width, y + Pad - 4f);
    }

    private static string Ping(IPlayer player) => Session.PingText(player) ?? "";

    /// <summary>Lays a text out under the last part: the new bottom.</summary>
    private static float Text(TMP_Text text, string value, float y)
    {
        text.text = value;
        text.gameObject.SetActive(value.Length > 0);
        if (value.Length == 0)
        {
            return y;
        }

        RectTransform rect = (RectTransform)text.transform;
        rect.anchoredPosition = new Vector2(Pad, -y);
        float height = Mathf.Max(20f, text.GetPreferredValues(value, Width - 2f * Pad, 0f).y + 2f);
        rect.sizeDelta = new Vector2(Width - 2f * Pad, height);
        return y + height + 4f;
    }

    private static float Place(Button button, bool shown, float y)
    {
        button.gameObject.SetActive(shown);
        if (!shown)
        {
            return y;
        }

        ((RectTransform)button.transform).anchoredPosition = new Vector2(Pad, -(y + 4f));
        return y + 46f;
    }

    /// <summary>Players coming and going, said as the session's notices are.</summary>
    private void Announce(Session session)
    {
        if (session == null || !session.InRoom)
        {
            m_Known.Clear();
            m_KnownRoom = null;
            return;
        }

        Dictionary<int, string> now = session.Players().ToDictionary(p => p.ActorID, p => p.Name);
        if (m_KnownRoom == session.RoomName)
        {
            foreach (IPlayer player in session.Players().Where(p => !m_Known.ContainsKey(p.ActorID) && !p.IsLocal))
            {
                Session.Tell($"{player.Name} joined the session.");
            }

            foreach (KeyValuePair<int, string> gone in m_Known.Where(k => !now.ContainsKey(k.Key)))
            {
                // U-05: a removed player was told as removed already
                if (!session.Roster.RemovedLately(gone.Key))
                {
                    Session.Tell($"{gone.Value} left the session.");
                }
            }
        }

        m_Known = now;
        m_KnownRoom = session.RoomName;
    }

    private RectTransform m_Stats;
    private readonly Vector3[] m_Corners = new Vector3[4];

    /// <summary>
    /// B-03 (the user, 2026-12-09): in a settlement, at the top left just right of the population, builders and housing bar
    /// (the game's <c>RacesStatsHUD</c>), its top level with the bar's, clear of the orders on the right. On the
    /// world map, at the top right under its buttons (B-02).
    /// </summary>
    private void Position(GameState.Phase phase)
    {
        RectTransform rect = (RectTransform)m_Root.transform;
        if (phase == GameState.Phase.Game && m_Stats == null)
        {
            m_Stats = FindObjectOfType<Eremite.View.HUD.RacesStatsHUD>()?.transform as RectTransform;
        }

        if (phase == GameState.Phase.Game && m_Stats != null && m_Stats.gameObject.activeInHierarchy)
        {
            // The bar's top right corner in the canvas's space, measured from the canvas's top left corner
            RectTransform canvas = (RectTransform)m_Canvas.transform;
            m_Stats.GetWorldCorners(m_Corners);
            Vector2 topRight = canvas.InverseTransformPoint(m_Corners[2]);
            Rect area = canvas.rect;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(topRight.x - area.xMin + BesideGap, Mathf.Min(0f, topRight.y - area.yMax));
            return;
        }

        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 1f);
        rect.anchoredPosition = new Vector2(-14f, -TopOffset);
    }

    private const float BesideGap = 10f;
    private const float TitleFontSize = 19f;
    private const float FoldedFontSize = 17f;
    private const float FoldedMinHeight = 28f;
    private const float FoldedMaxHeight = 40f;

    /// <summary>
    /// The folded strip's height: in a settlement the population bar's beside it (in the canvas's units), so the strip ends where
    /// the bar ends and the species' cards under the bar stay clear; elsewhere one line's.
    /// </summary>
    private float FoldedHeight(GameState.Phase phase)
    {
        if (phase == GameState.Phase.Game && m_Stats != null && m_Stats.gameObject.activeInHierarchy && m_Canvas != null)
        {
            RectTransform canvas = (RectTransform)m_Canvas.transform;
            m_Stats.GetWorldCorners(m_Corners);
            float height = canvas.InverseTransformPoint(m_Corners[1]).y - canvas.InverseTransformPoint(m_Corners[0]).y;
            return Mathf.Clamp(height, FoldedMinHeight, FoldedMaxHeight);
        }

        return FoldedMinHeight + 4f;
    }

    // ---- made of the game's parts ----

    private bool EnsureBuilt()
    {
        Canvas canvas = GameState.Main?.AppServices?.BlackboardService?.MainCanvas.Value;
        if (canvas == null)
        {
            return false;
        }

        if (m_Root != null && m_Canvas == canvas)
        {
            return true;
        }

        if (m_Root != null)
        {
            Destroy(m_Root);
        }

        m_Rows.Clear();
        m_Avatars.Clear();
        m_Canvas = canvas;
        Build(canvas);
        return true;
    }

    private static T Find<T>(string name) where T : UnityEngine.Object =>
        Resources.FindObjectsOfTypeAll<T>().FirstOrDefault(o => o.name == name) ?? Resources.FindObjectsOfTypeAll<T>().FirstOrDefault(o => o.name.Contains(name));

    private TMP_FontAsset m_TextFont;
    private TMP_FontAsset m_LabelFont;
    private Sprite m_Button;
    private (string open, string close) m_Glyphs = ("+", "-");

    private void Build(Canvas canvas)
    {
        m_TextFont = Find<TMP_FontAsset>("Iowan") ?? TMP_Settings.defaultFontAsset;
        m_LabelFont = Find<TMP_FontAsset>("Roboto-Condensed") ?? m_TextFont;
        m_Button = Find<Sprite>("Button_Default");

        // Under the game's popups: just after its HUD's first parts, at the top right under the top bar
        m_Root = new GameObject("MultiplayerPlayers", typeof(RectTransform));
        m_Root.layer = canvas.gameObject.layer;
        m_Root.transform.SetParent(canvas.transform, false);
        m_Root.transform.SetSiblingIndex(Math.Min(canvas.transform.childCount - 1, 8));
        RectTransform rect = (RectTransform)m_Root.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 1f);
        // B-02: high enough to leave the orders under it free once folded
        rect.anchoredPosition = new Vector2(-14f, -TopOffset);
        rect.sizeDelta = new Vector2(Width, 120f);
        Image frame = m_Root.AddComponent<Image>();
        frame.sprite = Find<Sprite>("Popup_Tooltips BG");
        frame.type = Image.Type.Sliced;
        frame.color = frame.sprite != null ? Color.white : new Color(0.08f, 0.1f, 0.09f, 0.92f);

        // B-02: the title is the fold's button (the whole strip at the top)
        GameObject header = Child("Header", m_Root.transform);
        m_Header = (RectTransform)header.transform;
        m_Header.sizeDelta = new Vector2(Width, 26f + Pad);
        Image hit = header.AddComponent<Image>();
        hit.color = new Color(0f, 0f, 0f, 0f);
        header.AddComponent<Button>().onClick.AddListener(() =>
        {
            Folded = !Folded;
            m_NextRefresh = 0f;
        });
        m_Title = Label("Title", m_TextFont, TitleFontSize, Ink);
        Place(m_Title, Pad, Pad, Width - 2f * Pad - FoldWidth, 26f);
        m_Fold = Label("Fold", m_TextFont, 17f, Faint);
        m_Fold.alignment = TextAlignmentOptions.TopRight;
        Place(m_Fold, Width - Pad - FoldWidth, Pad + 1f, FoldWidth, 26f);
        m_Glyphs = m_TextFont != null && m_TextFont.HasCharacters("▼▲") ? ("▼", "▲") : ("+", "-");
        m_Lines = Label("Lines", m_LabelFont, 16f, Faint);
        m_Notice = Label("Notice", m_TextFont, 16f, Ink);
        m_Start = MakeButton("Start", "Start without waiting", () => Session.Instance.Settlement.StartNow());
        m_CloseVotes = MakeButton("CloseVotes", "Close the votes now", () => Votes.CloseAll());
        m_Root.SetActive(false);
    }

    private GameObject Child(string name, Transform parent)
    {
        GameObject child = new GameObject(name, typeof(RectTransform));
        child.layer = m_Root.layer;
        child.transform.SetParent(parent, false);
        RectTransform rect = (RectTransform)child.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        return child;
    }

    private static void Place(Component part, float x, float y, float width, float height)
    {
        RectTransform rect = (RectTransform)part.transform;
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
    }

    private TMP_Text Label(string name, TMP_FontAsset font, float size, Color color, Transform parent = null)
    {
        TextMeshProUGUI text = Child(name, parent ?? m_Root.transform).AddComponent<TextMeshProUGUI>();
        text.font = font;
        text.fontSize = size;
        text.color = color;
        text.alignment = TextAlignmentOptions.TopLeft;
        text.enableWordWrapping = true;
        text.richText = false;
        text.raycastTarget = false;
        return text;
    }

    private (Image, TMP_Text, TMP_Text) MakeRow()
    {
        GameObject row = Child("Player", m_Root.transform);
        ((RectTransform)row.transform).sizeDelta = new Vector2(Width - 2f * Pad, RowHeight);
        // P-07: the player's avatar, their colour as a dot on its corner
        Image avatar = Child("Avatar", row.transform).AddComponent<Image>();
        Place(avatar, 0f, 0f, 24f, 24f);
        avatar.preserveAspect = true;
        avatar.raycastTarget = false;
        m_Avatars.Add(avatar);
        Image dot = Child("Dot", row.transform).AddComponent<Image>();
        Place(dot, 17f, 15f, 10f, 10f);
        dot.raycastTarget = false;
        TMP_Text name = Label("Name", m_TextFont, 17f, Ink, row.transform);
        name.enableWordWrapping = false;
        name.overflowMode = TextOverflowModes.Ellipsis;
        Place(name, 32f, 2f, Width - 2f * Pad - 100f, RowHeight);
        TMP_Text ping = Label("Ping", m_LabelFont, 15f, Faint, row.transform);
        ping.alignment = TextAlignmentOptions.TopRight;
        Place(ping, Width - 2f * Pad - 70f, 4f, 70f, RowHeight);
        return (dot, name, ping);
    }

    private Button MakeButton(string name, string words, Action onClick)
    {
        GameObject box = Child(name, m_Root.transform);
        ((RectTransform)box.transform).sizeDelta = new Vector2(Width - 2f * Pad, 40f);
        Image image = box.AddComponent<Image>();
        image.sprite = m_Button;
        image.type = Image.Type.Sliced;
        image.color = m_Button != null ? Color.white : new Color(0.22f, 0.30f, 0.26f, 1f);
        Button button = box.AddComponent<Button>();
        button.onClick.AddListener(() => onClick());
        TMP_Text label = Label("Text", m_LabelFont, 18f, Ink, box.transform);
        label.alignment = TextAlignmentOptions.Center;
        RectTransform rect = (RectTransform)label.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        label.text = words;
        return button;
    }

    // ---- words ----

    /// <summary>Where the session stands, in one sentence (the main menu's Multiplayer screen shows it too).</summary>
    public static string StatusLine(Session session)
    {
        if (session.Busy)
        {
            return session.Sync.Phase switch
            {
                SessionSyncService.JoinPhase.WaitingForSnapshot => "Getting the host's world…",
                SessionSyncService.JoinPhase.LoadingWorld => "Loading the host's world map…",
                _ => "Connecting…",
            };
        }

        SettlementSyncService settlement = session.Settlement;
        if (session.IsHost)
        {
            if (settlement.Held)
            {
                return $"Your settlement waits for {Names(settlement.WaitingFor)} to load it. Start without waiting if you like.";
            }

            return GameState.Current == GameState.Phase.Game
                ? "You host this session: the others are in your settlement."
                : "You host this session: the others see your world map.";
        }

        if (session.IsGuest)
        {
            if (session.World.Loading)
            {
                return session.World.HostSettlement.Length > 0 ? "Loading the host's settlement…" : "Loading the host's world map…";
            }

            return settlement.HostPhase switch
            {
                GameState.Phase.Menu => "The host is in the main menu: you wait here on their world map.",
                GameState.Phase.Loading => "The host is loading.",
                GameState.Phase.Game when GameState.Current == GameState.Phase.Game => settlement.Held
                    ? $"This is the host's settlement. It waits for {Names(settlement.WaitingFor)} to load it."
                    : "This is the host's settlement.",
                GameState.Phase.Game => "The host is in a settlement.",
                _ => "You are a guest: this is the host's world map, and only the host can act on it.",
            };
        }

        return "Not in a session.";
    }

    /// <summary>Where the host is when that is news (null: nothing to say).</summary>
    private static string StripLine(Session session)
    {
        SettlementSyncService settlement = session.Settlement;
        if (session.IsHost)
        {
            return settlement.Held ? $"Your settlement waits for {Names(settlement.WaitingFor)} to load it." : null;
        }

        if (session.World.Loading)
        {
            return "Loading the host's world…";
        }

        return settlement.HostPhase switch
        {
            GameState.Phase.Menu => "The host is in the main menu: you wait here on their world map.",
            GameState.Phase.Loading => "The host is loading.",
            GameState.Phase.Game when GameState.Current != GameState.Phase.Game => "The host is in a settlement.",
            GameState.Phase.Game when settlement.Held => $"The settlement waits for {Names(settlement.WaitingFor)} to load it.",
            _ => null,
        };
    }

    private static string Names(IEnumerable<string> names)
    {
        List<string> list = names.ToList();
        return list.Count == 0 ? "the others" : list.Count == 1 ? list[0] : string.Join(", ", list.Take(list.Count - 1)) + " and " + list[list.Count - 1];
    }

    public Dictionary<string, object> Report() => new()
    {
        ["visible"] = Visible,
        ["folded"] = Folded,
        ["shown"] = m_Root != null && m_Root.activeInHierarchy,
        ["title"] = m_Title?.text,
        ["players"] = m_Rows.Select((r, i) => (r, i)).Where(x => x.r.dot.transform.parent.gameObject.activeSelf)
            .Select(x => x.r.name.text + (x.r.ping.text.Length > 0 ? " | " + x.r.ping.text : "") + (m_Avatars[x.i].enabled ? " | avatar " + m_Avatars[x.i].sprite?.name : "")).ToList(),
        ["lines"] = m_Lines != null && m_Lines.gameObject.activeSelf ? m_Lines.text : "",
        ["startButton"] = m_Start != null && m_Start.gameObject.activeSelf,
        ["closeVotesButton"] = m_CloseVotes != null && m_CloseVotes.gameObject.activeSelf,
        ["notice"] = m_Notice != null && m_Notice.gameObject.activeSelf ? m_Notice.text : "",
        ["frame"] = m_Root != null ? m_Root.GetComponent<Image>().sprite?.name : null,
    };
}
