using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using Eremite.View;
using Eremite.View.Popups;
using Eremite.Voting;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ATS_Multiplayer;

/// <summary>
/// N-05: the open sessions' screen, opened by the Multiplayer screen's Find: a copy of the menu's Profiles popup like that
/// screen (its frame, header, close button and Esc), a line saying where it looks and what it found, Refresh, and a row
/// per session (its room or address, the host, the players, a password, or why it cannot be joined) with Join. Join closes
/// it and joins from the Multiplayer screen, which shows the join's steps and, for a session with a password, takes it.
/// The list is kept while the screen is open, and no longer.
/// </summary>
internal class SessionListPopup : Popup
{
    public const string ObjectName = "MultiplayerSessionsPopup";
    private const int MaxRows = 6;

    private TMP_Text m_LookingCaption;
    private TMP_Text m_LookingLine;
    private readonly List<(Transform row, TMP_Text caption, TMP_Text line, Button join)> m_Rows = new();
    private readonly List<string> m_RowRooms = new();
    // P-07: each row's host avatar
    private readonly List<Image> m_RowAvatars = new();
    private float m_NextRefresh;
    private string m_Joined = "";

    public bool Open => content != null && IsShown();

    public static SessionListPopup Create(Transform canvas, ProfilesPopup profiles)
    {
        GameObject holder = new GameObject("MultiplayerSessionsHolder");
        holder.SetActive(false);
        holder.transform.SetParent(canvas, false);
        try
        {
            GameObject clone = Instantiate(profiles.gameObject, holder.transform, false);
            clone.name = ObjectName;
            ProfilesPopup source = clone.GetComponent<ProfilesPopup>();
            SessionListPopup popup = clone.AddComponent<SessionListPopup>();
            MultiplayerPopup.CopyPopupSettings(popup, source);
            DestroyImmediate(source);
            popup.BuildContent();

            clone.transform.SetParent(canvas, false);
            clone.transform.SetSiblingIndex(profiles.transform.GetSiblingIndex() + 2);
            return popup;
        }
        finally
        {
            Destroy(holder);
        }
    }

    private void BuildContent()
    {
        float step = MultiplayerPopup.RowHeight + MultiplayerPopup.RowGap;
        content.sizeDelta = new Vector2(1000f, 270f + (MaxRows + 1) * step);

        LocalizationText header = content.Find("HeaderText").GetComponent<LocalizationText>();
        header.key = Words.ListHeader;
        Button close = content.Find("Background_04/HideButton").GetComponent<Button>();
        close.onClick = new Button.ButtonClickedEvent();
        close.onClick.AddListener(Hide);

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

        // Where it looks, what it found, and Refresh
        Transform row = MultiplayerPopup.Row(slot, rowsRect, 0);
        m_LookingCaption = MultiplayerPopup.Caption(row);
        m_LookingCaption.rectTransform.sizeDelta = new Vector2(800f, 26f);
        m_LookingLine = MultiplayerPopup.Line(row);
        Destroy(row.Find("Name").gameObject);
        MultiplayerPopup.RowButton(row, Words.RefreshButton, () => Restart().Forget(), out _);

        for (int i = 0; i < MaxRows; i++)
        {
            Transform session = MultiplayerPopup.Row(slot, rowsRect, i + 1);
            TMP_Text caption = MultiplayerPopup.Caption(session);
            caption.rectTransform.sizeDelta = new Vector2(500f, 26f);
            caption.rectTransform.anchoredPosition = new Vector2(88f, caption.rectTransform.anchoredPosition.y);
            TMP_Text line = MultiplayerPopup.Line(session);
            line.rectTransform.anchoredPosition = new Vector2(88f, line.rectTransform.anchoredPosition.y);
            line.rectTransform.sizeDelta = new Vector2(500f, line.rectTransform.sizeDelta.y);
            Image avatar = new GameObject("Avatar", typeof(RectTransform)).AddComponent<Image>();
            avatar.gameObject.layer = session.gameObject.layer;
            avatar.transform.SetParent(session, false);
            RectTransform avatarRect = avatar.rectTransform;
            avatarRect.anchorMin = avatarRect.anchorMax = new Vector2(0f, 1f);
            avatarRect.pivot = new Vector2(0f, 0.5f);
            avatarRect.anchoredPosition = new Vector2(20f, -40f);
            avatarRect.sizeDelta = new Vector2(56f, 56f);
            avatar.preserveAspect = true;
            avatar.raycastTarget = false;
            m_RowAvatars.Add(avatar);
            Destroy(session.Find("Name").gameObject);
            int index = i;
            Button join = MultiplayerPopup.RowButton(session, Words.JoinButton, () => OnJoin(index), out _);
            session.gameObject.SetActive(false);
            m_Rows.Add((session, caption, line, join));
            m_RowRooms.Add("");
        }

        foreach (string part in new[] { "TabsButtons", "Main", "Ironman" })
        {
            Transform child = content.Find(part);
            if (child != null)
            {
                DestroyImmediate(child.gameObject);
            }
        }
    }

    public override GameObject GetMainParent() => content.gameObject;

    public void Show()
    {
        Restart().Forget();
        Refresh();
        AnimateShow();
    }

    public override void Hide()
    {
        SessionList.Stop();
        base.Hide();
    }

    private async UniTaskVoid Restart()
    {
        SessionList.Stop();
        await SessionList.Start();
        Refresh();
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
        m_NextRefresh = Time.realtimeSinceStartup + 0.5f;
        Transport transport = TransportSwitch.InUse;
        m_LookingCaption.text = transport == Transport.Photon ? Words.Get(Words.ListLookingPhoton, Configs.PhotonRegion)
            : Words.Get(transport == Transport.Steam ? Words.ListLookingSteam : Words.ListLooking, Configs.Port);
        List<SessionList.Entry> rooms = SessionList.Rooms();
        m_LookingLine.text = SessionList.LastError.Length > 0 ? Words.Get(Words.ListNotNow, SessionList.LastError.TrimEnd('.'))
            : rooms.Count == 0 ? Words.Get(Words.ListNone)
            : Words.Get(Words.ListFound, rooms.Count);

        for (int i = 0; i < m_Rows.Count; i++)
        {
            bool used = i < rooms.Count;
            m_Rows[i].row.gameObject.SetActive(used);
            m_RowRooms[i] = used ? rooms[i].Room : "";
            if (!used)
            {
                continue;
            }

            SessionList.Entry entry = rooms[i];
            m_Rows[i].caption.text = entry.Room;
            Sprite hostAvatar = Avatars.SpriteOf(entry.Avatar);
            m_RowAvatars[i].sprite = hostAvatar;
            m_RowAvatars[i].enabled = hostAvatar != null;
            string more = (entry.Password ? Words.Get(Words.ListPassword) : "")
                + (entry.Own ? Words.Get(Words.ListOwn) : "")
                + (entry.OtherVersion ? Words.Get(Words.ListOtherVersion, entry.Version) : "")
                + (entry.MaxPlayers > 0 && entry.Players >= entry.MaxPlayers ? Words.Get(Words.ListFull) : "");
            m_Rows[i].line.text = Words.Get(Words.ListRow, entry.Host, entry.Players, entry.MaxPlayers > 0 ? entry.MaxPlayers : 8, more) + ".";
            m_Rows[i].join.interactable = entry.Joinable && Session.Instance != null && Session.Instance.WhyNot(hosting: false) == null;
        }
    }

    private void OnJoin(int index)
    {
        string room = index < m_RowRooms.Count ? m_RowRooms[index] : "";
        if (room.Length == 0)
        {
            return;
        }

        m_Joined = room;
        Hide();
        MenuDoor.Instance?.Popup?.JoinListed(room);
    }

    /// <summary>Test aid: a listed session's Join pressed as a click does (by its room or address).</summary>
    public string PressJoin(string room)
    {
        int index = m_RowRooms.IndexOf(room);
        if (!Open || index < 0 || !m_Rows[index].row.gameObject.activeSelf)
        {
            return "that session is not in the list shown";
        }

        if (!m_Rows[index].join.interactable)
        {
            return "that session's Join is greyed";
        }

        m_Rows[index].join.onClick.Invoke();
        return null;
    }

    public Dictionary<string, object> Report() => new()
    {
        ["open"] = Open,
        ["looking"] = m_LookingCaption != null ? m_LookingCaption.text : null,
        ["line"] = m_LookingLine != null ? m_LookingLine.text : null,
        ["rows"] = m_Rows.Select((r, i) => (r, i)).Where(x => x.r.row.gameObject.activeSelf)
            .Select(x => $"{x.r.caption.text} | {x.r.line.text}" + (x.r.join.interactable ? "" : " | Join greyed") + (m_RowAvatars[x.i].enabled ? $" | avatar {m_RowAvatars[x.i].sprite?.name}" : "")).ToList(),
        ["lastJoin"] = m_Joined,
    };
}
