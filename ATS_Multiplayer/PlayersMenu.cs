using System;
using System.Collections.Generic;
using System.Linq;
using ATS_Multiplayer.Services;
using Eremite.View.Popups;
using RealtimeService.Scripts;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ATS_Multiplayer;

/// <summary>
/// U-05: the Players menu, which any player in a session opens from the world map's or the settlement's game menu
/// (<c>Patches/SessionMenus_Patches.cs</c>) or with the Players Key: every player with the host's mark, their round trip,
/// where they are and how long they have been in; on the host each guest's row has Kick (pressed twice: the second press
/// within four seconds removes them, <see cref="RosterService.Kick"/>). It also shows or hides the corner panel
/// (<see cref="PlayersPanel"/>). Made from the game's own menu popup of the scene (<c>WorldMenuPopup</c> or
/// <c>GameMenuPopup</c>): its frame, its close button and Continue button (both with the game's <c>BackableButton</c>, so Esc
/// closes it), its buttons copied for the rows'. It never pauses.
/// </summary>
internal class PlayersMenu : Popup
{
    public const string ObjectName = "MultiplayerPlayersMenu";

    private const float Width = 720f;
    private const float RowHeight = 56f;
    private const float KickWidth = 130f;
    private const float ConfirmSeconds = 4f;

    private static readonly Color Ink = new Color(0.93f, 0.89f, 0.80f, 1f);
    private static readonly Color Faint = new Color(0.78f, 0.74f, 0.64f, 1f);

    /// <summary>The menu of the scene on screen (null until first opened there, and once its scene is gone).</summary>
    public static PlayersMenu Current { get; private set; }

    private RectTransform m_Main;
    private Button m_Template;
    private Button m_Close;
    private Button m_PanelToggle;
    private Button m_Invite;
    private TMP_Text m_Address;
    private Button m_CopyAddress;
    private TMP_Text m_Title;
    private TMP_Text m_Notice;
    private TMP_FontAsset m_NameFont;
    private readonly List<Row> m_Rows = new();
    private float m_NextRefresh;

    private sealed class Row
    {
        public GameObject Root;
        public Image Dot;

        /// <summary>P-07: the player's avatar.</summary>
        public Image Avatar;
        public TMP_Text Name;
        public TMP_Text Detail;
        public Button Kick;
        public TMP_Text KickLabel;
        public int Actor;
        public float ConfirmUntil;
    }

    public bool Open => content != null && IsShown();

    // ---- opening ----

    /// <summary>Opens the menu (closes it when open). Returns why not, or null.</summary>
    public static string Toggle()
    {
        if (Current != null && Current.Open)
        {
            Current.Hide();
            return null;
        }

        return Show();
    }

    /// <summary>Opens the menu in the scene on screen. Returns why not, or null.</summary>
    public static string Show()
    {
        Session session = Session.Instance;
        if (session == null || !session.InRoom)
        {
            return "not in a session";
        }

        if (GameState.Current is not (GameState.Phase.WorldMap or GameState.Phase.Game))
        {
            return "the Players menu opens on the world map and in a settlement";
        }

        PlayersMenu menu = Ensure();
        if (menu == null)
        {
            return "the scene has no game menu to make it from";
        }

        menu.ShowNow();
        return null;
    }

    public static void CloseIfOpen()
    {
        if (Current != null && Current.Open)
        {
            Current.Hide();
        }
    }

    /// <summary>The scene's menu, made from its game menu the first time.</summary>
    private static PlayersMenu Ensure()
    {
        if (Current != null)
        {
            return Current;
        }

        Popup source = GameState.Current == GameState.Phase.Game
            ? UnityEngine.Object.FindObjectsOfType<GameMenuPopup>(true).FirstOrDefault()
            : UnityEngine.Object.FindObjectsOfType<WorldMenuPopup>(true).FirstOrDefault();
        if (source == null)
        {
            return null;
        }

        try
        {
            Current = Create(source);
        }
        catch (Exception e)
        {
            Plugin.Log.LogError($"[PlayersMenu] Could not be made from {source.name}: {e}");
            Current = null;
        }

        return Current;
    }

    /// <summary>A copy of the menu popup under an inactive holder (none of its game scripts wakes), its own parts taken out.</summary>
    private static PlayersMenu Create(Popup source)
    {
        Transform parent = source.transform.parent;
        GameObject holder = new GameObject("MultiplayerPlayersHolder");
        holder.SetActive(false);
        holder.transform.SetParent(parent, false);
        try
        {
            GameObject clone = Instantiate(source.gameObject, holder.transform, false);
            clone.name = ObjectName;
            Popup copied = (Popup)clone.GetComponent(source.GetType());
            PlayersMenu menu = clone.AddComponent<PlayersMenu>();
            menu.CopyPopupSettings(copied);
            DestroyImmediate(copied);
            menu.Build();

            clone.transform.SetParent(parent, false);
            clone.transform.SetSiblingIndex(source.transform.GetSiblingIndex() + 1);
            return menu;
        }
        finally
        {
            Destroy(holder);
        }
    }

    private void CopyPopupSettings(Popup source)
    {
        autoPause = false; // never pauses: not the host's, not a guest's
        blendClickable = source.blendClickable;
        blendButton = source.blendButton;
        content = source.content;
        requestSpace = source.requestSpace;
        requestLowerRightSpace = source.requestLowerRightSpace;
        noAnimation = source.noAnimation;
        posAnimDelay = source.posAnimDelay;
        posAnimDuration = source.posAnimDuration;
        posAnimEase = source.posAnimEase;
        blend = source.blend;
        blendAnimEase = source.blendAnimEase;
        blendAnimSpeed = source.blendAnimSpeed;
    }

    private void Build()
    {
        // The menu's own popups inside it (the world map's Options) go whole
        foreach (Popup inner in GetComponentsInChildren<Popup>(true).Where(p => p != this).ToList())
        {
            DestroyImmediate(inner.gameObject);
        }

        m_Main = (RectTransform)(content.Find("Main") ?? content.GetComponentsInChildren<VerticalLayoutGroup>(true).First().transform);
        m_Main.sizeDelta = new Vector2(Width, m_Main.sizeDelta.y);

        // The frame's close button
        Button hide = m_Main.GetComponentsInChildren<Button>(true).FirstOrDefault(b => b.name == "HideButton");
        if (hide != null)
        {
            hide.onClick = new Button.ButtonClickedEvent();
            hide.onClick.AddListener(Hide);
        }

        // The menu's buttons: Continue (with its BackableButton) is kept as this menu's Close and as the rows' template;
        // every other one goes (their scripts never woke)
        List<Transform> children = m_Main.Cast<Transform>().ToList();
        Transform keep = children.FirstOrDefault(c => c.name == "Close" && c.GetComponent<Button>() != null)
            ?? children.First(c => c.GetComponent<Button>() != null);
        foreach (Transform child in children)
        {
            bool frame = child.name.StartsWith("Background") || child.GetComponent<LayoutElement>() is { ignoreLayout: true };
            if (child != keep && !frame)
            {
                DestroyImmediate(child.gameObject);
            }
        }

        m_Close = keep.GetComponent<Button>();
        m_Close.name = "Close";
        m_Close.onClick = new Button.ButtonClickedEvent();
        m_Close.onClick.AddListener(Hide);
        SetLabel(m_Close, "Close");

        // A template for the other buttons: no BackableButton (Esc must not kick anyone)
        m_Template = Instantiate(m_Close, transform, false);
        m_Template.name = "Template";
        RemoveComponents(m_Template.gameObject, "BackableButton");
        m_Template.gameObject.SetActive(false);

        TMP_Text label = m_Close.GetComponentInChildren<TMP_Text>(true);
        m_NameFont = Resources.FindObjectsOfTypeAll<TMP_FontAsset>().FirstOrDefault(f => f.name.Contains("Iowan")) ?? label.font;

        m_Title = Text("Title", m_NameFont, 26f, Ink, 44f);
        m_Title.alignment = TextAlignmentOptions.Center;
        m_Title.text = "Players";
        m_Title.transform.SetSiblingIndex(m_Close.transform.GetSiblingIndex());

        // The host: where the others join (its address, or its room on Steam or Photon), here rather than on the corner list
        m_Address = Text("Address", label.font, 18f, Ink, 0f);
        m_Address.alignment = TextAlignmentOptions.Center;
        m_CopyAddress = MakeButton("CopyAddress", "Copy the address", () =>
        {
            GUIUtility.systemCopyBuffer = Session.Instance?.RoomName ?? "";
            Session.Tell("Copied: paste it to the other players.");
            Refresh();
        });
        m_CopyAddress.gameObject.AddComponent<LayoutElement>().preferredHeight = 46f;
        m_CopyAddress.transform.SetParent(m_Main, false);

        m_Notice = Text("Notice", label.font, 17f, Faint, 0f);
        m_Notice.alignment = TextAlignmentOptions.Center;

        m_PanelToggle = MakeButton("PanelToggle", "", () =>
        {
            PlayersPanel.Instance.Visible = !PlayersPanel.Instance.Visible;
            Refresh();
        });
        m_PanelToggle.gameObject.AddComponent<LayoutElement>().preferredHeight = 46f;
        m_PanelToggle.transform.SetParent(m_Main, false);

        // N-03: on Steam, Steam's own invite dialog for the room (any player in it may invite)
        m_Invite = MakeButton("InviteFriends", "Invite Steam friends", OnInvite);
        m_Invite.gameObject.AddComponent<LayoutElement>().preferredHeight = 46f;
        m_Invite.transform.SetParent(m_Main, false);

        m_Close.transform.SetAsLastSibling();
    }

    private static void RemoveComponents(GameObject target, string typeName)
    {
        foreach (Component component in target.GetComponentsInChildren<Component>(true).Where(c => c != null && c.GetType().Name == typeName).ToList())
        {
            DestroyImmediate(component);
        }
    }

    private static void SetLabel(Button button, string words)
    {
        TMP_Text text = button.GetComponentInChildren<TMP_Text>(true);
        RemoveComponents(button.gameObject, "LocalizationText");
        text.text = words;
    }

    private TMP_Text Text(string name, TMP_FontAsset font, float size, Color color, float height)
    {
        GameObject box = new GameObject(name, typeof(RectTransform));
        box.layer = m_Main.gameObject.layer;
        box.transform.SetParent(m_Main, false);
        TextMeshProUGUI text = box.AddComponent<TextMeshProUGUI>();
        text.font = font;
        text.fontSize = size;
        text.color = color;
        text.enableWordWrapping = true;
        text.richText = false;
        text.raycastTarget = false;
        if (height > 0f)
        {
            box.AddComponent<LayoutElement>().preferredHeight = height;
        }

        return text;
    }

    private Button MakeButton(string name, string words, Action onClick)
    {
        Button button = Instantiate(m_Template, m_Template.transform.parent, false);
        button.name = name;
        button.gameObject.SetActive(true);
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener(() => onClick());
        SetLabel(button, words);
        return button;
    }

    private Row MakeRow()
    {
        Row row = new Row();
        row.Root = new GameObject("Player", typeof(RectTransform));
        row.Root.layer = m_Main.gameObject.layer;
        row.Root.transform.SetParent(m_Main, false);
        LayoutElement layout = row.Root.AddComponent<LayoutElement>();
        layout.preferredHeight = RowHeight;
        layout.minHeight = RowHeight;

        // P-07: the player's avatar, their colour as a dot on its corner
        row.Avatar = Child<Image>(row.Root.transform, "Avatar", new Vector2(6f, -4f), new Vector2(48f, 48f));
        row.Avatar.preserveAspect = true;
        row.Avatar.raycastTarget = false;
        row.Dot = Child<Image>(row.Root.transform, "Dot", new Vector2(40f, -38f), new Vector2(14f, 14f));
        row.Dot.raycastTarget = false;
        row.Name = TextIn(row.Root.transform, "Name", m_NameFont, 21f, Ink, new Vector2(64f, -4f), new Vector2(Width - KickWidth - 106f, 28f));
        row.Detail = TextIn(row.Root.transform, "Detail", m_Close.GetComponentInChildren<TMP_Text>(true).font, 16f, Faint, new Vector2(64f, -31f), new Vector2(Width - KickWidth - 106f, 22f));

        row.Kick = MakeButton("Kick", "Kick", () => OnKick(row));
        row.Kick.transform.SetParent(row.Root.transform, false);
        RectTransform kick = (RectTransform)row.Kick.transform;
        kick.anchorMin = kick.anchorMax = new Vector2(1f, 0.5f);
        kick.pivot = new Vector2(1f, 0.5f);
        kick.anchoredPosition = new Vector2(-6f, 0f);
        kick.sizeDelta = new Vector2(KickWidth, 42f);
        row.KickLabel = row.Kick.GetComponentInChildren<TMP_Text>(true);
        return row;
    }

    private static T Child<T>(Transform parent, string name, Vector2 position, Vector2 size) where T : Component
    {
        GameObject child = new GameObject(name, typeof(RectTransform));
        child.layer = parent.gameObject.layer;
        child.transform.SetParent(parent, false);
        RectTransform rect = (RectTransform)child.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return child.AddComponent<T>();
    }

    private static TMP_Text TextIn(Transform parent, string name, TMP_FontAsset font, float size, Color color, Vector2 position, Vector2 box)
    {
        TextMeshProUGUI text = Child<TextMeshProUGUI>(parent, name, position, box);
        text.font = font;
        text.fontSize = size;
        text.color = color;
        text.alignment = TextAlignmentOptions.TopLeft;
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.richText = false;
        text.raycastTarget = false;
        return text;
    }

    // ---- showing ----

    public override GameObject GetMainParent() => content.gameObject;

    private void ShowNow()
    {
        foreach (Row row in m_Rows)
        {
            row.ConfirmUntil = 0f;
        }

        Refresh();
        AnimateShow();
    }

    private void Update()
    {
        if (Current == null)
        {
            Current = this;
        }

        if (!Open)
        {
            return;
        }

        Session session = Session.Instance;
        if (session == null || !session.InRoom)
        {
            Hide();
            return;
        }

        if (Time.realtimeSinceStartup >= m_NextRefresh)
        {
            Refresh();
        }
    }

    private void OnDestroy()
    {
        if (Current == this)
        {
            Current = null;
        }
    }

    private void Refresh()
    {
        m_NextRefresh = Time.realtimeSinceStartup + 0.25f;
        Session session = Session.Instance;
        if (session == null || m_Main == null)
        {
            return;
        }

        List<IPlayer> players = session.Players();
        m_Title.text = players.Count == 1 ? "Players: you alone so far" : $"Players: {players.Count} in the session";
        while (m_Rows.Count < players.Count)
        {
            m_Rows.Add(MakeRow());
        }

        int sibling = m_Title.transform.GetSiblingIndex() + 1;
        bool hosting = session.IsHost && !string.IsNullOrEmpty(session.RoomName);
        m_Address.gameObject.SetActive(hosting);
        m_CopyAddress.gameObject.SetActive(hosting);
        if (hosting)
        {
            m_Address.text = session.ByRoomName ? $"Your room on {session.TransportName}: {session.RoomName}" : $"Others join at {session.RoomName}";
            SetLabel(m_CopyAddress, session.ByRoomName ? "Copy the room's name" : "Copy the address");
            m_Address.transform.SetSiblingIndex(sibling++);
            m_CopyAddress.transform.SetSiblingIndex(sibling++);
        }

        float now = Time.realtimeSinceStartup;
        for (int i = 0; i < m_Rows.Count; i++)
        {
            Row row = m_Rows[i];
            bool used = i < players.Count;
            row.Root.SetActive(used);
            if (!used)
            {
                continue;
            }

            IPlayer player = players[i];
            row.Root.transform.SetSiblingIndex(sibling++);
            if (row.Actor != player.ActorID)
            {
                row.Actor = player.ActorID;
                row.ConfirmUntil = 0f;
            }

            row.Dot.color = PointerSyncService.ColorOf(player.ActorID);
            Sprite avatar = Avatars.SpriteOf(player);
            row.Avatar.sprite = avatar;
            row.Avatar.enabled = avatar != null;
            row.Name.text = player.Name + (player.IsHost ? "  (host)" : "") + (player.IsLocal ? "  (you)" : "");
            row.Detail.text = Detail(session, player, now);
            bool kickable = session.IsHost && !player.IsLocal;
            row.Kick.gameObject.SetActive(kickable);
            row.KickLabel.text = now < row.ConfirmUntil ? "Sure? Kick" : "Kick";
        }

        SetLabel(m_PanelToggle, PlayersPanel.Instance != null && PlayersPanel.Instance.Visible ? "Hide the corner list" : "Show the corner list");
        bool fresh = session.Notice.Length > 0 && now - session.NoticeAt < 20f;
        m_Notice.text = fresh ? session.Notice : "";
        m_Notice.gameObject.SetActive(fresh);
        bool invite = TransportSwitch.Instance != null && TransportSwitch.Instance.CanInviteFriends;
        m_Invite.gameObject.SetActive(invite);
        if (invite)
        {
            m_Invite.transform.SetSiblingIndex(sibling++);
        }

        m_PanelToggle.transform.SetSiblingIndex(sibling++);
        m_Notice.transform.SetSiblingIndex(sibling);
        m_Close.transform.SetAsLastSibling();
    }

    private void OnInvite()
    {
        Session.Tell(TransportSwitch.Instance.OpenInviteDialog()
            ? "Steam's invite window is open: pick the friends to invite. They can also use Join Game on you in Steam's friends list."
            : "Steam's overlay is off for this game, so its invite window cannot open: your friends can use Join Game on you in Steam's friends list.");
        Refresh();
    }

    /// <summary>Where a player is, how long they have been in, their round trip.</summary>
    private static string Detail(Session session, IPlayer player, float now)
    {
        RosterService.Entry entry = session.Roster.Of(player);
        List<string> parts = new List<string>();
        parts.Add(entry == null ? "joining" : Where(entry.Phase));
        if (entry != null && entry.JoinedAt >= 0f)
        {
            parts.Add("in for " + Duration(now - entry.JoinedAt));
        }

        if (!player.IsHost && Session.PingText(player) is { } ping)
        {
            parts.Add(ping);
        }

        return string.Join("  ·  ", parts);
    }

    public static string Where(GameState.Phase phase) => phase switch
    {
        GameState.Phase.Menu => "main menu",
        GameState.Phase.WorldMap => "world map",
        GameState.Phase.Game => "settlement",
        GameState.Phase.Loading => "loading",
        _ => "starting",
    };

    public static string Duration(float seconds)
    {
        int s = Mathf.Max(0, Mathf.FloorToInt(seconds));
        return s < 60 ? $"{s} s" : s < 3600 ? $"{s / 60} min" : $"{s / 3600} h {s % 3600 / 60} min";
    }

    private void OnKick(Row row)
    {
        float now = Time.realtimeSinceStartup;
        if (now >= row.ConfirmUntil)
        {
            row.ConfirmUntil = now + ConfirmSeconds;
            Refresh();
            return;
        }

        row.ConfirmUntil = 0f;
        string why = Session.Instance.Roster.Kick(row.Actor);
        if (why != null)
        {
            Session.Tell($"Could not kick: {why}.");
        }

        Refresh();
    }

    /// <summary>For the control tools: what the menu shows.</summary>
    public static Dictionary<string, object> Report()
    {
        PlayersMenu menu = Current;
        if (menu == null || !menu.Open)
        {
            return new Dictionary<string, object> { ["open"] = false };
        }

        return new Dictionary<string, object>
        {
            ["open"] = true,
            ["title"] = menu.m_Title.text,
            ["rows"] = menu.m_Rows.Where(r => r.Root.activeSelf).Select(r => new Dictionary<string, object>
            {
                ["actor"] = r.Actor,
                ["name"] = r.Name.text,
                ["detail"] = r.Detail.text,
                ["kick"] = r.Kick.gameObject.activeSelf ? r.KickLabel.text : null,
            }).ToList(),
            ["panelToggle"] = menu.m_PanelToggle.GetComponentInChildren<TMP_Text>(true).text,
            ["inviteFriends"] = menu.m_Invite.gameObject.activeSelf,
            ["notice"] = menu.m_Notice.gameObject.activeSelf ? menu.m_Notice.text : "",
            ["width"] = menu.m_Main.rect.width,
            ["height"] = menu.m_Main.rect.height,
        };
    }

    /// <summary>For the control tools: presses Invite Steam friends as a click does; null, or why it cannot.</summary>
    public static string PressInvite()
    {
        if (Current == null || !Current.Open || !Current.m_Invite.gameObject.activeSelf)
        {
            return "no Invite Steam friends in the open menu (only in a session on Steam)";
        }

        Current.m_Invite.onClick.Invoke();
        return null;
    }

    /// <summary>For the control tools: presses a row's Kick as a click does (twice kicks).</summary>
    public static string PressKick(int actor)
    {
        Row row = Current != null && Current.Open ? Current.m_Rows.FirstOrDefault(r => r.Root.activeSelf && r.Actor == actor) : null;
        if (row == null || !row.Kick.gameObject.activeSelf)
        {
            return "no Kick for that player in the open menu";
        }

        row.Kick.onClick.Invoke();
        return null;
    }
}
