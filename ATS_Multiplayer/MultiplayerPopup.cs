using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using Eremite.Sound;
using Eremite.View;
using Eremite.View.Popups;
using Eremite.Voting;
using RealtimeService.Scripts;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ATS_Multiplayer;

/// <summary>
/// The Multiplayer screen of the main menu (docs/BACKLOG.md, U-01): how the players connect (N-04: Steam or the host's
/// address, changed here at once), the player's name, Host, Join with the host's address or Steam room, and a password. Made from the game's own parts: a copy of the menu's Profiles popup (its frame, header, close button and
/// blend, so it opens, animates and closes as the game's popups do, Esc included through the close button's
/// <c>BackableButton</c>), its rows copies of a profile slot (caption, text field, button).
/// </summary>
internal class MultiplayerPopup : Popup
{
    public const string ObjectName = "MultiplayerPopup";

    internal const float RowHeight = 80f;
    internal const float RowGap = 10f;

    private TMP_Text m_ConnectionCaption;
    private TMP_Text m_ConnectionLine;
    private Button m_Connection;
    private LocalizationText m_ConnectionLabel;
    private TMP_Text m_NameCaption;
    private TMP_Text m_HostCaption;
    private TMP_Text m_JoinCaption;
    private TMP_Text m_HostLine;
    private TMP_Text m_Status;
    private TMP_InputField m_Name;
    private TMP_InputField m_Address;
    private TMP_InputField m_RoomName;
    private TMP_InputField m_Password;
    private TMP_Text m_PasswordCaption;
    private Image m_Avatar;
    private Button m_AvatarButton;
    private GameObject m_Picker;
    private readonly List<(string key, Outline mark, Button button)> m_PickerChoices = new();
    private Sprite m_RowBackground;
    private TMP_Text m_SessionsCaption;
    private TMP_Text m_SessionsLine;
    private Button m_Find;
    private Button m_Host;
    private Button m_Join;
    private LocalizationText m_HostLabel;
    private float m_NextRefresh;

    // The connection the fields were last filled for: the Join field holds the address or a room's name (Steam, Photon)
    private bool m_FieldsByName;

    public bool Open => content != null && IsShown();

    /// <summary>
    /// Makes the screen in the menu's canvas from its Profiles popup. Built under an inactive holder, so none of the
    /// copied game scripts wakes before it is taken out.
    /// </summary>
    public static MultiplayerPopup Create(Transform canvas, ProfilesPopup profiles)
    {
        GameObject holder = new GameObject("MultiplayerHolder");
        holder.SetActive(false);
        holder.transform.SetParent(canvas, false);
        try
        {
            GameObject clone = Instantiate(profiles.gameObject, holder.transform, false);
            clone.name = ObjectName;
            ProfilesPopup source = clone.GetComponent<ProfilesPopup>();
            MultiplayerPopup popup = clone.AddComponent<MultiplayerPopup>();
            CopyPopupSettings(popup, source);
            DestroyImmediate(source);
            popup.BuildContent();

            clone.transform.SetParent(canvas, false);
            clone.transform.SetSiblingIndex(profiles.transform.GetSiblingIndex() + 1);
            return popup;
        }
        finally
        {
            Destroy(holder);
        }
    }

    internal static void CopyPopupSettings(Popup popup, Popup source)
    {
        popup.autoPause = source.autoPause;
        popup.blendClickable = source.blendClickable;
        popup.blendButton = source.blendButton;
        popup.content = source.content;
        popup.requestSpace = source.requestSpace;
        popup.requestLowerRightSpace = source.requestLowerRightSpace;
        popup.noAnimation = source.noAnimation;
        popup.posAnimDelay = source.posAnimDelay;
        popup.posAnimDuration = source.posAnimDuration;
        popup.posAnimEase = source.posAnimEase;
        popup.blend = source.blend;
        popup.blendAnimEase = source.blendAnimEase;
        popup.blendAnimSpeed = source.blendAnimSpeed;
    }

    private void BuildContent()
    {
        content.sizeDelta = new Vector2(1000f, 910f);

        // The header and the close button (with the game's BackableButton: Esc presses it)
        LocalizationText header = content.Find("HeaderText").GetComponent<LocalizationText>();
        header.key = Words.Header;
        Button close = content.Find("Background_04/HideButton").GetComponent<Button>();
        close.onClick = new Button.ButtonClickedEvent();
        close.onClick.AddListener(Hide);

        // The inner frame, moved up into the room the profile tabs took
        RectTransform frame = (RectTransform)content.Find("Frame");
        frame.offsetMin = new Vector2(65f, 70f);
        frame.offsetMax = new Vector2(-65f, -175f);

        GameObject rows = new GameObject("Rows", typeof(RectTransform));
        RectTransform rowsRect = (RectTransform)rows.transform;
        rowsRect.SetParent(content, false);
        rowsRect.anchorMin = Vector2.zero;
        rowsRect.anchorMax = Vector2.one;
        rowsRect.offsetMin = new Vector2(90f, 90f);
        rowsRect.offsetMax = new Vector2(-90f, -195f);

        Transform slot = content.Find("Main/Slots/ProfileSlot");

        // How the players connect (N-04): a line saying which, and a button for the other
        Transform row = Row(slot, rowsRect, 0);
        m_ConnectionCaption = Caption(row);
        m_ConnectionLine = Line(row);
        Destroy(row.Find("Name").gameObject);
        m_Connection = RowButton(row, Words.UseAddressButton, OnConnection, out m_ConnectionLabel);

        // Your name, and your avatar (P-07): the picture beside the field, its button opening the picker
        row = Row(slot, rowsRect, 1);
        m_NameCaption = Caption(row);
        m_NameCaption.rectTransform.sizeDelta = new Vector2(800f, 26f);
        m_Name = Field(row, 24);
        m_Name.onEndEdit.AddListener(text => Configs.PlayerName = text);
        m_Name.GetComponent<RectTransform>().sizeDelta = new Vector2(480f, 32f);
        m_RowBackground = row.GetComponent<Image>()?.sprite;
        m_Avatar = new GameObject("Avatar", typeof(RectTransform)).AddComponent<Image>();
        m_Avatar.gameObject.layer = row.gameObject.layer;
        m_Avatar.transform.SetParent(row, false);
        RectTransform avatarRect = m_Avatar.rectTransform;
        avatarRect.anchorMin = avatarRect.anchorMax = new Vector2(0f, 1f);
        avatarRect.pivot = new Vector2(0f, 0.5f);
        avatarRect.anchoredPosition = new Vector2(520f, -44f);
        avatarRect.sizeDelta = new Vector2(56f, 56f);
        m_Avatar.preserveAspect = true;
        m_Avatar.raycastTarget = false;
        m_AvatarButton = RowButton(row, Words.AvatarButton, TogglePicker, out _);

        // Host: on Steam and Photon the room's name (N-02, N-06); on the address, the port others join on (a line); each shown by the connection
        row = Row(slot, rowsRect, 2);
        m_HostCaption = Caption(row);
        m_HostLine = Line(row);
        m_RoomName = Field(row, 32);
        m_RoomName.onEndEdit.AddListener(text => Configs.RoomName = text);

        m_Host = RowButton(row, Words.HostButton, OnHost, out m_HostLabel);

        // Join: the host's address, or on Steam and Photon its room's name
        row = Row(slot, rowsRect, 3);
        m_JoinCaption = Caption(row);
        m_Address = Field(row, 64);
        m_Address.onEndEdit.AddListener(text => SetJoinField(text));
        m_Join = RowButton(row, Words.JoinButton, OnJoin, out _);

        // The session's password (N-02): asked of the others when hosting, given when joining
        row = Row(slot, rowsRect, 4);
        m_PasswordCaption = Caption(row);
        m_PasswordCaption.rectTransform.sizeDelta = new Vector2(800f, 26f);
        m_Password = Field(row, 64);
        m_Password.contentType = TMP_InputField.ContentType.Password;
        m_Password.ForceLabelUpdate();
        m_Password.onEndEdit.AddListener(text => Configs.RoomPassword = text);
        Destroy(row.Find("Pick").gameObject);

        // N-05: the open sessions others host and list, in a screen of their own
        row = Row(slot, rowsRect, 5);
        m_SessionsCaption = Caption(row);
        m_SessionsLine = Line(row);
        Destroy(row.Find("Name").gameObject);
        m_Find = RowButton(row, Words.FindButton, OnFind, out _);

        // What is going on, or why the buttons are greyed
        m_Status = Instantiate(slot.Find("Date").GetComponent<TMP_Text>(), rowsRect, false);
        m_Status.name = "Status";
        RectTransform status = m_Status.rectTransform;
        status.anchorMin = new Vector2(0f, 1f);
        status.anchorMax = new Vector2(1f, 1f);
        status.pivot = new Vector2(0.5f, 1f);
        status.anchoredPosition = new Vector2(0f, -(6f * (RowHeight + RowGap) + 4f));
        status.sizeDelta = new Vector2(-20f, 76f);
        m_Status.enableWordWrapping = true;
        m_Status.alignment = TextAlignmentOptions.TopLeft;
        m_Status.text = "";

        // The profile popup's own parts go; nothing of them ever woke
        foreach (string part in new[] { "TabsButtons", "Main", "Ironman" })
        {
            Transform child = content.Find(part);
            if (child != null)
            {
                DestroyImmediate(child.gameObject);
            }
        }
    }

    /// <summary>A copy of a profile slot as a row: its background, the date line as the caption, the name field, the Pick button.</summary>
    internal static Transform Row(Transform slot, RectTransform parent, int index)
    {
        GameObject row = Instantiate(slot.gameObject, parent, false);
        row.name = "Row" + index;
        // A slot is a button (its click makes a new profile) with a sound: a row is neither
        DestroyImmediate(row.GetComponent<ProfileSlot>());
        DestroyImmediate(row.GetComponent<ButtonSound>());
        DestroyImmediate(row.GetComponent<Button>());
        foreach (string part in new[] { "Icon", "Remove", "Clear", "EmptyText" })
        {
            Transform child = row.transform.Find(part);
            if (child != null)
            {
                DestroyImmediate(child.gameObject);
            }
        }

        RectTransform rect = (RectTransform)row.transform;
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.sizeDelta = new Vector2(0f, RowHeight);
        rect.anchoredPosition = new Vector2(0f, -index * (RowHeight + RowGap));
        return row.transform;
    }

    internal static TMP_Text Caption(Transform row)
    {
        TMP_Text caption = row.Find("Date").GetComponent<TMP_Text>();
        caption.name = "Caption";
        RectTransform rect = caption.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(24f, -8f);
        rect.sizeDelta = new Vector2(520f, 26f);
        return caption;
    }

    /// <summary>A line of text where a row's field would be.</summary>
    internal static TMP_Text Line(Transform row)
    {
        TMP_Text template = row.Find("Name/Text Area/Text").GetComponent<TMP_Text>();
        TMP_Text line = Instantiate(template, row, false);
        line.name = "Line";
        RectTransform rect = line.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.anchoredPosition = new Vector2(24f, -52f);
        rect.sizeDelta = new Vector2(560f, 30f);
        line.fontSize = 17f;
        line.enableWordWrapping = false;
        line.overflowMode = TextOverflowModes.Ellipsis;
        line.text = "";
        return line;
    }

    private static TMP_InputField Field(Transform row, int limit)
    {
        TMP_InputField field = row.Find("Name").GetComponent<TMP_InputField>();
        field.name = "Field";
        field.onEndEdit = new TMP_InputField.SubmitEvent();
        field.characterLimit = limit;
        field.lineType = TMP_InputField.LineType.SingleLine;
        RectTransform rect = (RectTransform)field.transform;
        rect.anchoredPosition = new Vector2(24f, -52f);
        rect.sizeDelta = new Vector2(560f, 32f);
        return field;
    }

    internal static Button RowButton(Transform row, string key, Action onClick, out LocalizationText label)
    {
        Button button = row.Find("Pick").GetComponent<Button>();
        button.name = "Button";
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener(() => onClick());
        RectTransform rect = (RectTransform)button.transform;
        rect.anchoredPosition = new Vector2(-110f, 0f);
        label = button.GetComponentInChildren<LocalizationText>();
        label.key = key;
        return button;
    }

    // ---- showing ----

    /// <summary>What shows and hides: the content, as the Profiles popup's (the object itself stays active, so its Update runs).</summary>
    public override GameObject GetMainParent() => content.gameObject;

    /// <summary>What the Join field holds: the host's address, or on Steam and Photon its room's name.</summary>
    private static string JoinField(bool byName) => byName ? Configs.JoinRoom : Configs.JoinAddress;

    /// <summary>
    /// N-04, N-06: the connection the screen's button changes to: the next of Steam, Photon and the address that can be used here
    /// (Steam when it runs, Photon when it has an app id), or the one in use when there is no other.
    /// </summary>
    private static Transport NextTransport(Transport now)
    {
        Transport[] order = { Transport.Steam, Transport.Photon, Transport.Address };
        int at = Array.IndexOf(order, now);
        for (int i = 1; i < order.Length; i++)
        {
            Transport next = order[(at + i) % order.Length];
            if (next == Transport.Address || next == Transport.Steam && TransportSwitch.SteamRunning || next == Transport.Photon && TransportSwitch.PhotonAvailable)
            {
                return next;
            }
        }

        return now;
    }

    private void SetJoinField(string text)
    {
        if (m_FieldsByName)
        {
            Configs.JoinRoom = text;
        }
        else
        {
            Configs.JoinAddress = text;
        }
    }

    public void Show()
    {
        ClosePicker();
        m_Name.text = Configs.PlayerName;
        m_FieldsByName = Session.Instance != null && Session.Instance.ByRoomName;
        m_Address.text = JoinField(m_FieldsByName);
        m_Password.text = Configs.RoomPassword;
        m_RoomName.text = Configs.RoomName;
        Refresh();
        AnimateShow();
    }

    /// <summary>
    /// N-03: a friend's room on Steam (an invite, Join Game): the screen opens with the room's name in the Join field and joins
    /// it as its Join does. A password the room asks for is asked here, as for any join.
    /// </summary>
    public void ShowAndJoin(string room)
    {
        Configs.JoinRoom = room;
        if (!Open)
        {
            Show();
        }

        m_FieldsByName = true;
        m_Address.text = room;
        Refresh();
        JoinFromScreen(room).Forget();
    }

    public override void Hide()
    {
        Remember();
        base.Hide();
    }

    private void Remember()
    {
        if (m_Name != null)
        {
            Configs.PlayerName = m_Name.text;
            SetJoinField(m_Address.text);
            Configs.RoomPassword = m_Password.text;
            Configs.RoomName = m_RoomName.text;
        }
    }

    private void Update()
    {
        if (Open && Time.realtimeSinceStartup >= m_NextRefresh)
        {
            Refresh();
        }
    }

    private void Refresh()
    {
        m_NextRefresh = Time.realtimeSinceStartup + 0.2f;
        Session session = Session.Instance;
        if (session == null)
        {
            return;
        }

        Transport transport = TransportSwitch.InUse;
        bool steam = transport == Transport.Steam;
        bool photon = transport == Transport.Photon;
        bool byName = transport != Transport.Address;
        if (byName != m_FieldsByName)
        {
            // The connection changed (here, in the Mods tab or by a friend's invite): the Join field holds the other's
            m_FieldsByName = byName;
            m_Address.text = JoinField(byName);
        }

        m_ConnectionCaption.text = Words.Get(Words.ConnectionCaption);
        m_ConnectionLine.text = photon ? Words.Get(Words.ConnectionPhoton, Configs.PhotonRegion)
            : Words.Get(steam ? Words.ConnectionSteam : TransportSwitch.SteamRunning ? Words.ConnectionAddress : Words.ConnectionNoSteam);
        Transport next = NextTransport(transport);
        string connectionLabel = next switch
        {
            Transport.Steam => Words.UseSteamButton,
            Transport.Photon => Words.UsePhotonButton,
            _ => Words.UseAddressButton,
        };
        if (m_ConnectionLabel.key != connectionLabel)
        {
            m_ConnectionLabel.key = connectionLabel;
            m_ConnectionLabel.SetText();
        }

        m_Connection.interactable = !session.InRoom && !session.Busy && next != transport;
        Avatars.Choice avatar = Avatars.Find(Avatars.Local(LocalActor()));
        m_NameCaption.text = Words.Get(Words.AvatarCaption, avatar?.Name ?? "-");
        m_Avatar.sprite = avatar?.Sprite;
        m_Avatar.enabled = avatar != null;
        m_AvatarButton.interactable = Avatars.Offered.Count > 0;
        m_HostCaption.text = Words.Get(steam ? Words.HostCaptionSteam : photon ? Words.HostCaptionPhoton : Words.HostCaption);
        m_JoinCaption.text = Words.Get(steam ? Words.JoinCaptionSteam : photon ? Words.JoinCaptionPhoton : Words.JoinCaption);
        m_PasswordCaption.text = Words.Get(Words.PasswordCaption);
        m_SessionsCaption.text = Words.Get(Words.SessionsCaption);
        m_SessionsLine.text = photon ? Words.Get(Words.SessionsLinePhoton, Configs.PhotonRegion)
            : Words.Get(steam ? Words.SessionsLineSteam : Words.SessionsLine, Configs.Port);
        m_HostLine.text = session.IsHost ? Words.Get(steam ? Words.HostingSteam : photon ? Words.HostingPhoton : Words.Hosting, session.RoomName) : Words.Get(Words.HostDescription, Configs.Port);
        // On Steam and Photon: the name field until hosting, then the line with the room's name; on the address, the line
        m_RoomName.gameObject.SetActive(byName && !session.IsHost);
        m_HostLine.gameObject.SetActive(!byName || session.IsHost);

        string hostLabel = session.IsHost ? Words.CloseButton : Words.HostButton;
        if (m_HostLabel.key != hostLabel)
        {
            m_HostLabel.key = hostLabel;
            m_HostLabel.SetText();
        }

        string whyNotHost = session.WhyNot(hosting: true);
        string whyNotJoin = session.WhyNot(hosting: false);
        m_Host.interactable = session.IsHost ? !session.Busy : whyNotHost == null;
        m_Join.interactable = whyNotJoin == null;
        m_Find.interactable = whyNotJoin == null;
        m_Name.interactable = !session.InRoom && !session.Busy;
        m_Address.interactable = !session.InRoom && !session.Busy;
        m_Password.interactable = !session.InRoom && !session.Busy;
        m_RoomName.interactable = !session.InRoom && !session.Busy;

        bool fresh = session.Notice.Length > 0 && Time.realtimeSinceStartup - session.NoticeAt < 60f;
        if (session.Busy)
        {
            m_Status.text = PlayersPanel.StatusLine(session);
        }
        else if (fresh)
        {
            m_Status.text = session.Notice;
        }
        else if (!session.InRoom && whyNotHost != null)
        {
            m_Status.text = Words.Get(Words.NotNow, whyNotHost);
        }
        else
        {
            m_Status.text = "";
        }
    }

    // ---- P-07: the avatar picker ----

    private static int LocalActor() => Session.Instance?.Layer?.GetLocalPlayer()?.ActorID ?? 1;

    public bool PickerOpen => m_Picker != null && m_Picker.activeSelf;

    private void TogglePicker()
    {
        if (PickerOpen)
        {
            ClosePicker();
            return;
        }

        if (m_Picker == null)
        {
            BuildPicker();
        }

        // A DLC's portrait only where its check says yes (docs/DLC.md): the session or the profile may have changed since
        string current = Avatars.Local(LocalActor());
        foreach ((string key, Outline mark, Button button) in m_PickerChoices)
        {
            mark.enabled = key == current;
            button.gameObject.SetActive(Avatars.Find(key) != null);
        }

        m_Picker.SetActive(true);
        m_Picker.transform.SetAsLastSibling();
    }

    private void ClosePicker()
    {
        if (m_Picker != null)
        {
            m_Picker.SetActive(false);
        }
    }

    /// <summary>A panel over the screen's rows, on a profile slot's background: the header and a grid of every portrait.</summary>
    private void BuildPicker()
    {
        m_Picker = new GameObject("AvatarPicker", typeof(RectTransform));
        m_Picker.layer = content.gameObject.layer;
        RectTransform rect = (RectTransform)m_Picker.transform;
        rect.SetParent(content, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(90f, 90f);
        rect.offsetMax = new Vector2(-90f, -195f);
        // An opaque panel: a profile slot's background is see-through, and the rows under it showed
        Image background = m_Picker.AddComponent<Image>();
        background.color = new Color(0.09f, 0.11f, 0.09f, 0.98f);
        Outline rim = m_Picker.AddComponent<Outline>();
        rim.effectColor = new Color(0.62f, 0.52f, 0.33f, 0.9f);
        rim.effectDistance = new Vector2(2f, -2f);

        TMP_Text header = Instantiate(m_NameCaption, rect, false);
        header.name = "Header";
        RectTransform headerRect = header.rectTransform;
        headerRect.anchorMin = headerRect.anchorMax = new Vector2(0f, 1f);
        headerRect.pivot = new Vector2(0f, 1f);
        headerRect.anchoredPosition = new Vector2(24f, -14f);
        headerRect.sizeDelta = new Vector2(760f, 30f);
        header.text = Words.Get(Words.AvatarHeader);

        GameObject grid = new GameObject("Grid", typeof(RectTransform));
        grid.layer = m_Picker.layer;
        RectTransform gridRect = (RectTransform)grid.transform;
        gridRect.SetParent(rect, false);
        gridRect.anchorMin = Vector2.zero;
        gridRect.anchorMax = Vector2.one;
        gridRect.offsetMin = new Vector2(24f, 20f);
        gridRect.offsetMax = new Vector2(-24f, -54f);
        GridLayoutGroup layout = grid.AddComponent<GridLayoutGroup>();
        layout.cellSize = new Vector2(78f, 78f);
        layout.spacing = new Vector2(12f, 12f);
        layout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        layout.constraintCount = 8;
        layout.childAlignment = TextAnchor.UpperCenter;

        foreach (Avatars.Choice choice in Avatars.All)
        {
            GameObject cell = new GameObject("Avatar " + choice.Key, typeof(RectTransform));
            cell.layer = grid.layer;
            cell.transform.SetParent(gridRect, false);
            Image image = cell.AddComponent<Image>();
            image.sprite = choice.Sprite;
            image.preserveAspect = true;
            Outline mark = cell.AddComponent<Outline>();
            mark.effectColor = new Color(0.98f, 0.82f, 0.36f, 1f);
            mark.effectDistance = new Vector2(4f, -4f);
            mark.enabled = false;
            Button button = cell.AddComponent<Button>();
            button.targetGraphic = image;
            string key = choice.Key;
            button.onClick.AddListener(() => PickAvatar(key));
            m_PickerChoices.Add((key, mark, button));
        }

        m_Picker.SetActive(false);
    }

    private void PickAvatar(string key)
    {
        Configs.Avatar = key;
        ClosePicker();
        Refresh();
    }

    /// <summary>Test aid: the picker opened and a portrait pressed as a click does; null, or why not.</summary>
    public string PressAvatar(string key)
    {
        if (!Open)
        {
            return "the Multiplayer screen is not open";
        }

        if (!PickerOpen)
        {
            TogglePicker();
        }

        (string key, Outline mark, Button button) choice = m_PickerChoices.FirstOrDefault(c => c.key == key);
        if (choice.button == null)
        {
            return $"no avatar {key}";
        }

        if (!choice.button.gameObject.activeInHierarchy)
        {
            return $"avatar {key} is not offered here (a DLC this game may not show)";
        }

        choice.button.onClick.Invoke();
        return null;
    }

    public Dictionary<string, object> AvatarReport() => new()
    {
        ["avatar"] = Avatars.Local(LocalActor()),
        ["shown"] = m_Avatar != null && m_Avatar.enabled ? m_Avatar.sprite?.name : null,
        ["caption"] = m_NameCaption?.text,
        ["pickerOpen"] = PickerOpen,
        ["choices"] = m_PickerChoices.Count(c => c.button != null && c.button.gameObject.activeSelf),
    };

    /// <summary>N-04, N-06: the next connection (Steam, Photon, the address), at once (the setting changes with it).</summary>
    private void OnConnection()
    {
        Remember();
        Configs.Connection = Configs.ConnectionName(NextTransport(TransportSwitch.InUse));
        SwitchNow().Forget();
    }

    private async UniTaskVoid SwitchNow()
    {
        await Session.Instance.SelectTransport();
        Refresh();
    }

    private void OnHost()
    {
        Remember();
        if (Session.Instance.IsHost)
        {
            Session.Instance.Leave().Forget();
        }
        else
        {
            HostAndOpenWorldMap().Forget();
        }

        Refresh();
    }

    /// <summary>
    /// Hosts from the menu, then goes to this profile's world map, which is what the guests are shown (U-02). If the
    /// session cannot be opened the player stays in the screen with the reason. A settlement in progress is not carried
    /// on yet (L-03): the host goes to the world map all the same.
    /// </summary>
    private static async UniTaskVoid HostAndOpenWorldMap()
    {
        Result result = await Session.Instance.Host();
        if (result.Successful && GameState.Current == GameState.Phase.Menu)
        {
            Plugin.Log.LogInfo("[Session] Hosting from the main menu: going to the world map.");
            GameState.Main.LoadWorldMap().Forget();
        }
    }

    /// <summary>N-05: the open sessions' screen; this one stays under it and shows the join that starts there.</summary>
    private void OnFind()
    {
        Remember();
        MenuDoor.Instance?.ListPopup?.Show();
    }

    /// <summary>N-05: a session picked in the list: its room's name or address in the Join field, and joined as Join does.</summary>
    public void JoinListed(string room)
    {
        if (!Open)
        {
            Show();
        }

        SetJoinField(room);
        m_Address.text = room;
        Refresh();
        JoinFromScreen(room).Forget();
    }

    private void OnJoin()
    {
        Remember();
        JoinFromScreen(m_Address.text).Forget();
        Refresh();
    }

    /// <summary>
    /// Until when (Time.realtimeSinceStartup) the screen opens again by itself on the next main menu: a join from it
    /// failed after the game had changed to the session's profile, so the menu it was pressed in is gone, and the player
    /// is shown why there, with another try (U-02).
    /// </summary>
    public static float ReopenUntil { get; set; } = -1f;

    internal static async UniTaskVoid JoinFromScreen(string address)
    {
        Result result = await Session.Instance.Join(address);
        if (!result.Successful && (SessionProfile.Active || SessionProfile.Changing))
        {
            ReopenUntil = Time.realtimeSinceStartup + 120f;
        }
    }
}
