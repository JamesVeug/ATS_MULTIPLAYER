using System;
using System.Collections.Generic;
using System.Linq;
using ATS_Multiplayer.Services;
using Eremite;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace ATS_Multiplayer;

/// <summary>
/// P-04: the chat on screen, in a session on every screen (the main menu, the world map, the settlement; P-05), drawn over
/// the game's popups so it stays readable while a pick's window is open: the latest lines at the bottom left
/// (each player's name in their pointer's colour, the action notices in a paler ink), fading after a while, and a text
/// field the Chat Key opens. Enter sends the line and closes the field, Esc closes it. While the field has the keyboard the
/// game's own keys are locked, as the game locks them for its own text fields. Made of the game's parts, like the players
/// panel: its tooltip frame and fonts on the scene's main canvas.
/// </summary>
internal class ChatWindow : MonoBehaviour
{
    private const float Width = 470f;
    private const float Pad = 12f;
    private const int MaxLines = 8;
    private const float LineSeconds = 25f;
    private const float WorldMapLeft = 500f;

    private static readonly Color Ink = new Color(0.93f, 0.89f, 0.80f, 1f);
    private static readonly Color Faint = new Color(0.78f, 0.74f, 0.64f, 1f);

    public static ChatWindow Instance { get; private set; }

    private sealed class Line
    {
        public string Name;
        public int Actor;
        public string Text;
        public bool Notice;
        public float At;
    }

    private static readonly List<Line> s_Lines = new();
    private static int s_Shown;

    private Canvas m_Canvas;
    private GameObject m_Root;
    private TMP_Text m_Log;
    private TMP_InputField m_Input;
    private bool m_Open;
    private int m_ClosedFrame = -1;
    private float m_NextRefresh;
    private string m_LastSubmit = "";

    private void Awake() => Instance = this;

    // ---- lines ----

    public static void Add(string name, int actor, string text)
    {
        s_Lines.Add(new Line { Name = name, Actor = actor, Text = text, At = Time.realtimeSinceStartup });
        Trim();
    }

    /// <summary>An action notice; <paramref name="again"/> replaces the player's last notice when it is the last line (its count went up).</summary>
    public static void AddNotice(int actor, string text, bool again)
    {
        Line last = s_Lines.LastOrDefault();
        if (again && last != null && last.Notice && last.Actor == actor)
        {
            last.Text = text;
            last.At = Time.realtimeSinceStartup;
            return;
        }

        s_Lines.Add(new Line { Actor = actor, Text = text, Notice = true, At = Time.realtimeSinceStartup });
        Trim();
    }

    private static void Trim()
    {
        while (s_Lines.Count > 40)
        {
            s_Lines.RemoveAt(0);
        }

        if (Instance != null)
        {
            Instance.m_NextRefresh = 0f;
        }
    }

    // ---- the field ----

    private static bool InSession(out Session session)
    {
        session = Session.Instance;
        return session != null && session.InRoom && GameState.Current is GameState.Phase.Menu or GameState.Phase.WorldMap or GameState.Phase.Game;
    }

    private void Update()
    {
        bool inSession = InSession(out _);
        if (!inSession)
        {
            if (m_Open)
            {
                Close();
            }

            if (s_Lines.Count > 0 && Session.Instance != null && !Session.Instance.InRoom)
            {
                s_Lines.Clear();
            }
        }

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && inSession)
        {
            if (m_Open && keyboard.escapeKey.wasPressedThisFrame)
            {
                Close();
            }
            else if (!m_Open && Time.frameCount != m_ClosedFrame && Configs.ChatKey != Key.None && keyboard[Configs.ChatKey].wasPressedThisFrame && !OtherFieldTyping())
            {
                Open();
            }
        }

        if (m_Open && m_Input != null && !m_Input.isFocused && EventSystem.current != null && EventSystem.current.currentSelectedGameObject != m_Input.gameObject)
        {
            // Clicked away: the field closes as the game's own fields let go of the keyboard
            Close();
        }

        if (Time.realtimeSinceStartup >= m_NextRefresh)
        {
            m_NextRefresh = Time.realtimeSinceStartup + 0.5f;
            try
            {
                Refresh(inSession);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"[ChatWindow] {e.GetType().Name}: {e.Message}");
                m_NextRefresh = Time.realtimeSinceStartup + 5f;
            }
        }
    }

    /// <summary>Another text field has the keyboard (the town's name, a search): its keys are its text.</summary>
    private bool OtherFieldTyping()
    {
        GameObject selected = EventSystem.current?.currentSelectedGameObject;
        return selected != null && (m_Input == null || selected != m_Input.gameObject) && selected.GetComponent<TMP_InputField>() is { isFocused: true };
    }

    public bool Open()
    {
        if (!InSession(out _) || !EnsureBuilt())
        {
            return false;
        }

        m_Open = true;
        m_Root.SetActive(true);
        m_Input.gameObject.SetActive(true);
        m_Input.text = "";
        EventSystem.current?.SetSelectedGameObject(m_Input.gameObject);
        m_Input.ActivateInputField();
        if (MB.InputService != null && !MB.InputService.HasLock(this))
        {
            MB.InputService.LockInput(this);
        }

        m_NextRefresh = 0f;
        return true;
    }

    public void Close()
    {
        m_Open = false;
        m_ClosedFrame = Time.frameCount;
        if (m_Input != null)
        {
            m_Input.DeactivateInputField();
            m_Input.gameObject.SetActive(false);
            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == m_Input.gameObject)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }
        }

        if (MB.InputService != null && MB.InputService.HasLock(this))
        {
            MB.InputService.ReleaseInput(this);
        }

        m_NextRefresh = 0f;
    }

    private void OnSubmit(string text)
    {
        m_LastSubmit = text ?? "";
        if (m_LastSubmit.Trim().Length > 0)
        {
            ChatService.Instance?.Say(m_LastSubmit);
        }

        Close();
    }

    /// <summary>Test aid (the harness has no keyboard): the field's text set and submitted as Enter does.</summary>
    public bool TypeAndSubmit(string text)
    {
        if (!m_Open && !Open())
        {
            return false;
        }

        m_Input.text = text ?? "";
        m_Input.onSubmit.Invoke(m_Input.text);
        return true;
    }

    // ---- what it shows ----

    private void Refresh(bool inSession)
    {
        float now = Time.realtimeSinceStartup;
        List<Line> lines = s_Lines.Skip(Math.Max(0, s_Lines.Count - MaxLines)).Where(l => m_Open || now - l.At < LineSeconds).ToList();
        bool show = inSession && (m_Open || lines.Count > 0);
        if (!show)
        {
            if (m_Root != null)
            {
                m_Root.SetActive(false);
            }

            return;
        }

        if (!EnsureBuilt())
        {
            return;
        }

        m_Root.SetActive(true);
        // At the bottom left; on the world map right of the game's own panel there (tutorials, deeds)
        ((RectTransform)m_Root.transform).anchoredPosition = new Vector2(GameState.Current == GameState.Phase.WorldMap ? WorldMapLeft : 14f, 230f);
        string text = string.Join("\n", lines.Select(Format));
        if (lines.Count == 0)
        {
            text = $"<color=#{ColorUtility.ToHtmlStringRGB(Faint)}>Type a line for the other players. Enter sends it, Esc closes.</color>";
        }

        m_Log.text = text;
        s_Shown = lines.Count;
        float logHeight = Mathf.Max(20f, m_Log.GetPreferredValues(text, Width - 2f * Pad, 0f).y + 2f);
        RectTransform log = (RectTransform)m_Log.transform;
        log.anchoredPosition = new Vector2(Pad, Pad + (m_Open ? 44f : 0f));
        log.sizeDelta = new Vector2(Width - 2f * Pad, logHeight);
        ((RectTransform)m_Root.transform).sizeDelta = new Vector2(Width, logHeight + 2f * Pad + (m_Open ? 44f : 0f));
    }

    private static string Format(Line line)
    {
        string body = $"<noparse>{line.Text.Replace("</noparse>", "")}</noparse>";
        if (line.Notice)
        {
            return $"<color=#{ColorUtility.ToHtmlStringRGB(Faint)}><i>{body}</i></color>";
        }

        string colour = ColorUtility.ToHtmlStringRGB(PointerSyncService.ColorOf(line.Actor));
        return $"<color=#{colour}><noparse>{line.Name.Replace("</noparse>", "")}</noparse>:</color> {body}";
    }

    // ---- made of the game's parts ----

    private bool EnsureBuilt()
    {
        Canvas canvas = GameState.Main?.AppServices?.BlackboardService?.MainCanvas.Value;
        if (canvas == null && GameState.Current == GameState.Phase.Menu)
        {
            // The main menu's own canvas (the Multiplayer card's)
            canvas = GameObject.Find("MainMenuCanvas")?.GetComponent<Canvas>();
        }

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

        m_Canvas = canvas;
        Build(canvas);
        return true;
    }

    private static T Find<T>(string name) where T : UnityEngine.Object =>
        Resources.FindObjectsOfTypeAll<T>().FirstOrDefault(o => o.name == name) ?? Resources.FindObjectsOfTypeAll<T>().FirstOrDefault(o => o.name.Contains(name));

    private void Build(Canvas canvas)
    {
        TMP_FontAsset font = Find<TMP_FontAsset>("Iowan") ?? TMP_Settings.defaultFontAsset;

        // At the bottom left above the game's own corner, over the game's popups (a canvas of its own sorted on top: a
        // pick's window and its dark blend stay under it, so the players can talk while they choose)
        m_Root = new GameObject("MultiplayerChat", typeof(RectTransform));
        m_Root.layer = canvas.gameObject.layer;
        m_Root.transform.SetParent(canvas.transform, false);
        Canvas onTop = m_Root.AddComponent<Canvas>();
        onTop.overrideSorting = true;
        // On the scene canvas's own sorting layer ("HUD" in a settlement): an overriding canvas otherwise takes "Default", under it
        onTop.sortingLayerID = canvas.sortingLayerID;
        onTop.sortingOrder = 30000;
        m_Root.AddComponent<GraphicRaycaster>();
        RectTransform rect = (RectTransform)m_Root.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 0f);
        rect.anchoredPosition = new Vector2(14f, 230f);
        rect.sizeDelta = new Vector2(Width, 80f);
        Image frame = m_Root.AddComponent<Image>();
        frame.sprite = Find<Sprite>("Popup_Tooltips BG");
        frame.type = Image.Type.Sliced;
        frame.color = frame.sprite != null ? new Color(1f, 1f, 1f, 0.92f) : new Color(0.08f, 0.1f, 0.09f, 0.85f);
        frame.raycastTarget = false;

        m_Log = Text("Log", m_Root.transform, font, 16f);
        m_Log.richText = true;
        RectTransform logRect = (RectTransform)m_Log.transform;
        logRect.anchorMin = logRect.anchorMax = logRect.pivot = new Vector2(0f, 0f);

        m_Input = MakeInput(font);
        m_Input.gameObject.SetActive(false);
        m_Root.SetActive(false);
    }

    private TMP_Text Text(string name, Transform parent, TMP_FontAsset font, float size)
    {
        GameObject child = new GameObject(name, typeof(RectTransform));
        child.layer = m_Root.layer;
        child.transform.SetParent(parent, false);
        TextMeshProUGUI text = child.AddComponent<TextMeshProUGUI>();
        text.font = font;
        text.fontSize = size;
        text.color = Ink;
        text.alignment = TextAlignmentOptions.BottomLeft;
        text.enableWordWrapping = true;
        text.richText = false;
        text.raycastTarget = false;
        return text;
    }

    private TMP_InputField MakeInput(TMP_FontAsset font)
    {
        GameObject box = new GameObject("Input", typeof(RectTransform));
        box.layer = m_Root.layer;
        box.transform.SetParent(m_Root.transform, false);
        RectTransform rect = (RectTransform)box.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 0f);
        rect.anchoredPosition = new Vector2(Pad, Pad);
        rect.sizeDelta = new Vector2(Width - 2f * Pad, 36f);
        Image background = box.AddComponent<Image>();
        background.color = new Color(0.05f, 0.06f, 0.05f, 0.75f);

        GameObject area = new GameObject("Text Area", typeof(RectTransform));
        area.layer = m_Root.layer;
        area.transform.SetParent(box.transform, false);
        area.AddComponent<RectMask2D>();
        RectTransform areaRect = (RectTransform)area.transform;
        areaRect.anchorMin = Vector2.zero;
        areaRect.anchorMax = Vector2.one;
        areaRect.offsetMin = new Vector2(10f, 4f);
        areaRect.offsetMax = new Vector2(-10f, -4f);

        TMP_Text placeholder = Text("Placeholder", area.transform, font, 17f);
        placeholder.text = "Say something…";
        placeholder.color = new Color(Faint.r, Faint.g, Faint.b, 0.6f);
        placeholder.fontStyle = FontStyles.Italic;
        TMP_Text text = Text("Text", area.transform, font, 17f);
        text.enableWordWrapping = false;
        foreach (TMP_Text part in new[] { placeholder, text })
        {
            part.alignment = TextAlignmentOptions.MidlineLeft;
            RectTransform partRect = (RectTransform)part.transform;
            partRect.anchorMin = Vector2.zero;
            partRect.anchorMax = Vector2.one;
            partRect.offsetMin = partRect.offsetMax = Vector2.zero;
        }

        TMP_InputField input = box.AddComponent<TMP_InputField>();
        input.textViewport = areaRect;
        input.textComponent = text;
        input.placeholder = placeholder;
        input.fontAsset = font;
        input.pointSize = 17f;
        input.characterLimit = ChatService.MaxLength;
        input.lineType = TMP_InputField.LineType.SingleLine;
        input.richText = false;
        input.caretColor = Ink;
        input.customCaretColor = true;
        input.onSubmit.AddListener(OnSubmit);
        return input;
    }

    public static Dictionary<string, object> Report() => new()
    {
        ["open"] = Instance != null && Instance.m_Open,
        ["shown"] = Instance != null && Instance.m_Root != null && Instance.m_Root.activeInHierarchy,
        ["linesShown"] = s_Shown,
        ["inputFocused"] = Instance != null && Instance.m_Input != null && Instance.m_Input.isFocused,
        ["inputLocked"] = Instance != null && MB.InputService != null && MB.InputService.HasLock(Instance),
        ["lastSubmit"] = Instance?.m_LastSubmit,
        ["lines"] = s_Lines.Skip(Math.Max(0, s_Lines.Count - 12)).Select(l => l.Notice ? $"[notice] {l.Text}" : $"{l.Name}: {l.Text}").ToList(),
        ["chatKey"] = Configs.ChatKey.ToString(),
    };
}
