using System;
using System.Collections.Generic;
using System.Linq;
using ATS_Multiplayer.Services;
using Cysharp.Threading.Tasks;
using RealtimeService.Scripts;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace ATS_Multiplayer;

/// <summary>
/// The session window: host, join by address, leave, and who is in the session. A plain placeholder until the mod has a
/// screen made of the game's own parts (docs/BACKLOG.md, U-01), built in code from Unity's UI components so the game's
/// input reaches it (the game runs on the new Input System alone, where OnGUI gets no clicks or keys).
///
/// A strip at the top right ("Multiplayer", or who is in the session) opens and closes it, as the Window Key (F8) does.
/// With the window closed, the latest notice shows under the strip for a while.
/// </summary>
internal class SessionWindow : MonoBehaviour
{
    private const float Width = 470f;
    private const float Row = 38f;
    private const float Pad = 12f;
    private const float NoticeSeconds = 12f;

    private static readonly Color Dark = new Color(0.05f, 0.06f, 0.08f, 1f);
    private static readonly Color ButtonColor = new Color(0.22f, 0.30f, 0.26f, 1f);
    private static readonly Color FieldColor = new Color(0.14f, 0.16f, 0.19f, 1f);
    private static readonly Color TextColor = new Color(0.93f, 0.91f, 0.84f, 1f);

    private TMP_FontAsset m_Font;
    private GameObject m_Root;
    private GameObject m_Strip;
    private GameObject m_Toast;
    private GameObject m_Panel;
    private GameObject m_Lobby;
    private GameObject m_Room;
    private TMP_Text m_StripLabel;
    private TMP_Text m_ToastLabel;
    private TMP_Text m_Status;
    private TMP_Text m_WhyNot;
    private TMP_Text m_RoomLabel;
    private TMP_Text m_Notice;
    private TMP_Text m_LeaveLabel;
    private TMP_InputField m_Name;
    private TMP_InputField m_Port;
    private TMP_InputField m_Address;
    private Button m_HostButton;
    private Button m_JoinButton;
    private Button m_StartButton;
    private GameObject m_Votes;
    private TMP_Text m_VotesLabel;
    private Button m_CloseVotes;
    private bool m_Open;
    private float m_NextRefresh;
    private float m_NextBuildTry;

    public bool Open
    {
        get => m_Open;
        set
        {
            if (value && !m_Open && m_Root != null)
            {
                FillFields();
            }

            m_Open = value;
            Refresh();
        }
    }

    /// <summary>Whether the window's parts exist yet (they are made once the game has loaded a font).</summary>
    public bool Built => m_Root != null;

    private void Update()
    {
        if (m_Root == null)
        {
            if (Time.realtimeSinceStartup >= m_NextBuildTry)
            {
                m_NextBuildTry = Time.realtimeSinceStartup + 1f;
                TryBuild();
            }

            return;
        }

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && Configs.WindowKey != Key.None && keyboard[Configs.WindowKey].wasPressedThisFrame && !Typing())
        {
            Open = !m_Open;
        }

        if (Time.realtimeSinceStartup >= m_NextRefresh)
        {
            Refresh();
        }
    }

    /// <summary>A text field of the window has the keyboard: its keys are text, not the window's key.</summary>
    private bool Typing() => (m_Name != null && m_Name.isFocused) || (m_Port != null && m_Port.isFocused) || (m_Address != null && m_Address.isFocused);

    // ---- building ----

    private void TryBuild()
    {
        // Not while the game starts: its menu loads more than once then (mods that change texts reload it) with the
        // profile loading meanwhile, and those loads race each other. Nothing slow is done until the menu or the world
        // map stands still, and by then the game's fonts are loaded too.
        if (!(GameState.Current is GameState.Phase.Menu or GameState.Phase.WorldMap))
        {
            return;
        }

        // Any font the game has loaded: its main UI font when it can be told apart
        TMP_FontAsset[] fonts = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
        if (fonts.Length == 0)
        {
            return;
        }

        m_Font = TMP_Settings.defaultFontAsset != null ? TMP_Settings.defaultFontAsset : fonts[0];
        try
        {
            Build();
            Plugin.Log.LogInfo($"The session window is ready (font {m_Font.name}).");
        }
        catch (Exception e)
        {
            Plugin.Log.LogError($"The session window could not be made: {e}");
            if (m_Root != null)
            {
                Destroy(m_Root);
                m_Root = null;
            }

            m_NextBuildTry = float.MaxValue;
        }
    }

    private void Build()
    {
        // Made inactive: an input field reads its parts as it is enabled
        m_Root = new GameObject("MultiplayerUI");
        m_Root.SetActive(false);
        m_Root.transform.SetParent(transform, false);
        Canvas canvas = m_Root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;
        CanvasScaler scaler = m_Root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 1f;
        m_Root.AddComponent<GraphicRaycaster>();

        // The strip
        m_Strip = Box("Strip", m_Root.transform, 12f, 114f, 330f, 34f, ButtonColor);
        TopRight(m_Strip);
        Button strip = m_Strip.AddComponent<Button>();
        strip.onClick.AddListener(() => Open = !m_Open);
        m_StripLabel = Label("Label", m_Strip.transform, "Multiplayer", 17f, 10f, 0f, 310f, 34f);
        m_StripLabel.overflowMode = TextOverflowModes.Ellipsis;

        // The notice under the strip while the window is closed
        m_Toast = Box("Toast", m_Root.transform, 12f, 154f, 620f, 34f, Dark);
        TopRight(m_Toast);
        m_Toast.GetComponent<Image>().raycastTarget = false;
        m_ToastLabel = Label("Label", m_Toast.transform, "", 16f, 10f, 0f, 600f, 34f);
        m_ToastLabel.overflowMode = TextOverflowModes.Ellipsis;

        // V-01: the open votes, beside the window (every player's choice; the host closes them early)
        m_Votes = Box("Votes", m_Root.transform, 12f + Width + 16f, 114f, 600f, 120f, Dark);
        TopRight(m_Votes);
        m_VotesLabel = Label("Lines", m_Votes.transform, "", 16f, Pad, 6f, 600f - 2f * Pad, 70f);
        m_VotesLabel.enableWordWrapping = true;
        m_VotesLabel.alignment = TextAlignmentOptions.TopLeft;
        m_CloseVotes = MakeButton("Close", m_Votes.transform, "Close the votes now", Pad, 80f, 600f - 2f * Pad, 32f, () => Votes.CloseAll());
        m_Votes.SetActive(false);

        // The window
        m_Panel = Box("Window", m_Root.transform, 12f, 154f, Width, 400f, Dark);
        TopRight(m_Panel);
        float inner = Width - 2f * Pad;
        Label("Title", m_Panel.transform, $"Multiplayer {Plugin.PLUGIN_VERSION}", 20f, Pad, 8f, inner, 30f);
        m_Status = Label("Status", m_Panel.transform, "", 16f, Pad, 42f, inner, 46f);
        m_Status.enableWordWrapping = true;
        m_Status.alignment = TextAlignmentOptions.TopLeft;

        // Not in a session: name, port, host; address, join
        m_Lobby = Group("Lobby", m_Panel.transform, 92f, 5f * Row + 50f);
        Label("NameLabel", m_Lobby.transform, "Your name", 16f, Pad, 0f, 150f, Row);
        m_Name = Field("Name", m_Lobby.transform, Pad + 150f, 2f, inner - 150f, Row - 6f, 24);
        Label("PortLabel", m_Lobby.transform, "Port to host on", 16f, Pad, Row, 150f, Row);
        m_Port = Field("Port", m_Lobby.transform, Pad + 150f, Row + 2f, inner - 150f, Row - 6f, 5);
        m_Port.contentType = TMP_InputField.ContentType.IntegerNumber;
        m_HostButton = MakeButton("Host", m_Lobby.transform, "Host a session", Pad, 2f * Row + 2f, inner, Row - 6f, () =>
        {
            Remember();
            Session.Instance.Host().Forget();
        });
        Label("AddressLabel", m_Lobby.transform, "Host's address", 16f, Pad, 3f * Row + 8f, 150f, Row);
        m_Address = Field("Address", m_Lobby.transform, Pad + 150f, 3f * Row + 10f, inner - 150f, Row - 6f, 64);
        m_JoinButton = MakeButton("Join", m_Lobby.transform, "Join the session", Pad, 4f * Row + 10f, inner, Row - 6f, () =>
        {
            Remember();
            Session.Instance.Join(m_Address.text).Forget();
        });
        m_WhyNot = Label("WhyNot", m_Lobby.transform, "", 15f, Pad, 5f * Row + 8f, inner, 42f);
        m_WhyNot.enableWordWrapping = true;
        m_WhyNot.alignment = TextAlignmentOptions.TopLeft;

        // In a session: the room, the players, leave
        m_Room = Group("Room", m_Panel.transform, 92f, 200f + Row);
        m_RoomLabel = Label("Players", m_Room.transform, "", 16f, Pad, 0f, inner, 150f);
        m_RoomLabel.enableWordWrapping = true;
        m_RoomLabel.alignment = TextAlignmentOptions.TopLeft;
        Button leave = MakeButton("Leave", m_Room.transform, "Leave the session", Pad, 156f, inner, Row - 6f, () => Session.Instance.Leave().Forget());
        m_LeaveLabel = leave.GetComponentInChildren<TMP_Text>();

        // L-01: the host's settlement waits for the guests to load it; the host may start without them
        m_StartButton = MakeButton("Start", m_Room.transform, "Start without waiting", Pad, 156f + Row, inner, Row - 6f, () => Session.Instance.Settlement.StartNow());

        m_Notice = Label("Notice", m_Panel.transform, "", 15f, Pad, 0f, inner, 60f);
        m_Notice.enableWordWrapping = true;
        m_Notice.alignment = TextAlignmentOptions.TopLeft;

        FillFields();
        m_Root.SetActive(true);
        Refresh();
    }

    private static RectTransform Place(GameObject target, Transform parent, float x, float y, float width, float height)
    {
        RectTransform rect = target.GetComponent<RectTransform>();
        if (rect == null)
        {
            rect = target.AddComponent<RectTransform>();
        }

        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
        return rect;
    }

    /// <summary>Hangs a part from the screen's top right corner instead of the top left: the side the game's menus leave free.</summary>
    private static void TopRight(GameObject target)
    {
        RectTransform rect = (RectTransform)target.transform;
        Vector2 position = rect.anchoredPosition;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 1f);
        rect.anchoredPosition = new Vector2(-position.x, position.y);
    }

    private static GameObject Box(string name, Transform parent, float x, float y, float width, float height, Color color)
    {
        GameObject box = new GameObject(name, typeof(RectTransform));
        Place(box, parent, x, y, width, height);
        box.AddComponent<Image>().color = color;
        return box;
    }

    private static GameObject Group(string name, Transform parent, float y, float height)
    {
        GameObject group = new GameObject(name, typeof(RectTransform));
        Place(group, parent, 0f, y, Width, height);
        return group;
    }

    private TMP_Text Label(string name, Transform parent, string text, float size, float x, float y, float width, float height)
    {
        GameObject label = new GameObject(name, typeof(RectTransform));
        Place(label, parent, x, y, width, height);
        TextMeshProUGUI tmp = label.AddComponent<TextMeshProUGUI>();
        tmp.font = m_Font;
        tmp.fontSize = size;
        tmp.color = TextColor;
        tmp.alignment = TextAlignmentOptions.MidlineLeft;
        tmp.enableWordWrapping = false;
        tmp.richText = false;
        tmp.raycastTarget = false;
        tmp.text = text;
        return tmp;
    }

    private Button MakeButton(string name, Transform parent, string text, float x, float y, float width, float height, Action onClick)
    {
        GameObject box = Box(name, parent, x, y, width, height, ButtonColor);
        Button button = box.AddComponent<Button>();
        button.onClick.AddListener(() => onClick());
        TMP_Text label = Label("Label", box.transform, text, 17f, 0f, 0f, width, height);
        label.alignment = TextAlignmentOptions.Center;
        return button;
    }

    private TMP_InputField Field(string name, Transform parent, float x, float y, float width, float height, int limit)
    {
        GameObject box = Box(name, parent, x, y, width, height, FieldColor);
        GameObject area = new GameObject("Text Area", typeof(RectTransform));
        Place(area, box.transform, 8f, 0f, width - 16f, height);
        area.AddComponent<RectMask2D>();
        TMP_Text text = Label("Text", area.transform, "", 17f, 0f, 0f, width - 16f, height);
        TMP_InputField field = box.AddComponent<TMP_InputField>();
        field.textViewport = area.GetComponent<RectTransform>();
        field.textComponent = text;
        field.fontAsset = m_Font;
        field.pointSize = 17f;
        field.characterLimit = limit;
        field.lineType = TMP_InputField.LineType.SingleLine;
        field.richText = false;
        field.customCaretColor = true;
        field.caretColor = TextColor;
        field.selectionColor = new Color(0.35f, 0.45f, 0.6f, 0.6f);
        return field;
    }

    // ---- contents ----

    private void FillFields()
    {
        m_Name.text = Configs.PlayerName;
        m_Port.text = Configs.Port.ToString();
        m_Address.text = Configs.JoinAddress;
    }

    private void Remember()
    {
        Configs.PlayerName = m_Name.text;
        Configs.JoinAddress = m_Address.text;
        if (int.TryParse(m_Port.text, out int port) && port >= 1024 && port <= 65535)
        {
            Configs.Port = port;
        }
        else
        {
            m_Port.text = Configs.Port.ToString();
        }
    }

    private void Refresh()
    {
        m_NextRefresh = Time.realtimeSinceStartup + 0.2f;
        Session session = Session.Instance;
        if (m_Root == null || session == null)
        {
            return;
        }

        GameState.Phase phase = GameState.Current;
        bool inRoom = session.InRoom;
        bool settled = phase is GameState.Phase.Menu or GameState.Phase.WorldMap;

        // Nothing over the loading screen; in a settlement only the window itself, by its key (and the strip in a session);
        // in the main menu the Multiplayer card is the way in (the window still opens by its key)
        bool menuCard = phase == GameState.Phase.Menu && MenuDoor.CardShown;
        m_Strip.SetActive((settled && !menuCard) || (inRoom && phase == GameState.Phase.Game));
        m_Panel.SetActive(m_Open && phase != GameState.Phase.Loading && phase != GameState.Phase.Starting);

        List<IPlayer> players = session.Players();
        m_StripLabel.text = !inRoom ? $"Multiplayer ({Configs.WindowKey})"
            : StripLine(session) is { } line ? "Multiplayer: " + line
            : "Multiplayer: " + string.Join(", ", players.Select(p => p.Name + (p.IsHost ? " (host)" : "")));

        // V-01: the open votes in a settlement, on every game: under the strip (the notice under them), or beside the open window
        List<string> votes = inRoom && phase == GameState.Phase.Game ? Votes.Lines() : new List<string>();
        m_Votes.SetActive(votes.Count > 0);
        float votesBottom = 154f;
        if (votes.Count > 0)
        {
            string how = session.IsHost ? "Choose in the pick's window; close the votes to decide now." : "Choose in the pick's window to vote or change your vote.";
            m_VotesLabel.text = string.Join(Environment.NewLine, votes) + Environment.NewLine + how;
            float height = Mathf.Max(70f, m_VotesLabel.preferredHeight + 8f);
            float boxHeight = height + 16f + (session.IsHost ? 40f : 0f);
            ((RectTransform)m_VotesLabel.transform).sizeDelta = new Vector2(600f - 2f * Pad, height);
            m_CloseVotes.gameObject.SetActive(session.IsHost);
            ((RectTransform)m_CloseVotes.transform).anchoredPosition = new Vector2(Pad, -(height + 10f));
            RectTransform box = (RectTransform)m_Votes.transform;
            box.sizeDelta = new Vector2(600f, boxHeight);
            box.anchoredPosition = m_Open ? new Vector2(-(12f + Width + 16f), -154f) : new Vector2(-12f, -154f);
            if (!m_Open)
            {
                votesBottom = 154f + boxHeight + 8f;
            }
        }

        ((RectTransform)m_Toast.transform).anchoredPosition = new Vector2(-12f, -votesBottom);
        bool fresh = session.Notice.Length > 0 && Time.realtimeSinceStartup - session.NoticeAt < NoticeSeconds;
        m_Toast.SetActive(!m_Open && fresh && m_Strip.activeSelf);
        m_ToastLabel.text = session.Notice;
        if (!m_Panel.activeSelf)
        {
            return;
        }

        m_Status.text = StatusLine(session);
        m_Lobby.SetActive(!inRoom);
        m_Room.SetActive(inRoom);
        float bottom;
        if (inRoom)
        {
            m_RoomLabel.text = (session.IsHost ? "Your address for the others: " : "Session: ") + session.RoomName + "\n" +
                               string.Join("\n", players.Select(p => "   " + p.Name + (p.IsHost ? "  (host)" : "") + (p.IsLocal ? "  (you)" : "")));
            m_LeaveLabel.text = session.IsHost ? "Close the session" : "Leave the session";
            bool canStart = session.IsHost && session.Settlement.Held;
            m_StartButton.gameObject.SetActive(canStart);
            bottom = 92f + 200f + (canStart ? Row : 0f);
        }
        else
        {
            string whyNot = session.WhyNot(hosting: true);
            m_HostButton.interactable = whyNot == null;
            m_JoinButton.interactable = whyNot == null;
            m_WhyNot.text = whyNot != null ? "Not now: " + whyNot + "." : "";
            bottom = 92f + 5f * Row + (whyNot != null ? 54f : 10f);
        }

        m_Notice.text = session.Notice;
        ((RectTransform)m_Notice.transform).anchoredPosition = new Vector2(Pad, -bottom);
        ((RectTransform)m_Panel.transform).sizeDelta = new Vector2(Width, bottom + (session.Notice.Length > 0 ? 64f : 8f));
    }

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
                    : "This is the host's settlement; only the host acts on it for now.",
                GameState.Phase.Game => "The host is in a settlement.",
                _ => "You are a guest: this is the host's world map, and only the host can act on it.",
            };
        }

        return "Not in a session.";
    }

    /// <summary>W-04, L-01: the strip says where the host is when that is news (null: the players' names).</summary>
    private static string StripLine(Session session)
    {
        SettlementSyncService settlement = session.Settlement;
        if (session.IsHost)
        {
            return settlement.Held ? $"waiting for {Names(settlement.WaitingFor)}" : null;
        }

        if (session.World.Loading)
        {
            return "loading the host's world";
        }

        return settlement.HostPhase switch
        {
            GameState.Phase.Menu => "host in the main menu",
            GameState.Phase.Loading => "host loading",
            GameState.Phase.Game when settlement.Held => $"waiting for {Names(settlement.WaitingFor)}",
            _ => null,
        };
    }

    private static string Names(IEnumerable<string> names)
    {
        List<string> list = names.ToList();
        return list.Count == 0 ? "the others" : list.Count == 1 ? list[0] : string.Join(", ", list.Take(list.Count - 1)) + " and " + list[list.Count - 1];
    }
}
