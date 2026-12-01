using System;
using System.Linq;
using Eremite.View;
using Eremite.View.Menu;
using Eremite.Voting;
using UnityEngine;
using UnityEngine.UI;

namespace ATS_Multiplayer;

/// <summary>
/// The Multiplayer card of the main menu (docs/BACKLOG.md, U-01): a copy of the game's Options card with its own script
/// taken off before it starts, its label one of this mod's texts, beside Play, Options and Quit. It opens
/// <see cref="MultiplayerPopup"/>. Made again each time the menu scene loads, once the menu stands still (the game's
/// start loads the menu more than once).
/// </summary>
internal class MenuDoor : MonoBehaviour
{
    public const string CardName = "MultiplayerCard";

    private float m_NextCheck;
    private int m_FailedCanvas;

    public static MenuDoor Instance { get; private set; }

    /// <summary>The card is on the menu now.</summary>
    public static bool CardShown => Instance != null && Instance.m_Card != null && Instance.m_Card.activeInHierarchy;

    public MultiplayerPopup Popup { get; private set; }

    /// <summary>N-05: the open sessions' screen, opened by the Multiplayer screen's Find.</summary>
    public SessionListPopup ListPopup { get; private set; }

    private GameObject m_Card;

    private void Awake()
    {
        Instance = this;
    }

    private void Update()
    {
        if (Time.realtimeSinceStartup < m_NextCheck)
        {
            return;
        }

        m_NextCheck = Time.realtimeSinceStartup + 0.25f;
        if (m_Card != null || GameState.Current != GameState.Phase.Menu)
        {
            return;
        }

        GameObject canvas = GameObject.Find("MainMenuCanvas");
        Transform buttons = canvas != null ? canvas.transform.Find("MainButtons") : null;
        if (buttons == null || canvas.GetInstanceID() == m_FailedCanvas)
        {
            return;
        }

        try
        {
            Build(canvas.transform, buttons);
            Plugin.Log.LogInfo("The Multiplayer card is on the main menu.");

            // A join from the screen failed after its menu was gone: the screen again, with why
            Session session = Session.Instance;
            if (Time.realtimeSinceStartup < MultiplayerPopup.ReopenUntil && session != null && !session.Busy && !session.InRoom && !SessionProfile.Active)
            {
                MultiplayerPopup.ReopenUntil = -1f;
                Popup.Show();
            }
        }
        catch (Exception e)
        {
            // Once per menu: a game update that moved the menu's parts must not log every quarter second
            m_FailedCanvas = canvas.GetInstanceID();
            Plugin.Log.LogError($"The Multiplayer card could not be made: {e}");
            if (m_Card != null)
            {
                Destroy(m_Card);
                m_Card = null;
            }
        }
    }

    private void Build(Transform canvas, Transform buttons)
    {
        OptionsButton options = buttons.GetComponentInChildren<OptionsButton>(true) ?? throw new InvalidOperationException("no Options card");
        ProfilesPopup profiles = canvas.GetComponentInChildren<ProfilesPopup>(true) ?? throw new InvalidOperationException("no Profiles popup");

        Popup = MultiplayerPopup.Create(canvas, profiles);
        ListPopup = SessionListPopup.Create(canvas, profiles);

        // The card: made under an inactive holder, so the copy of the Options card's script never starts
        GameObject holder = new GameObject("MultiplayerCardHolder");
        holder.SetActive(false);
        holder.transform.SetParent(buttons, false);
        try
        {
            GameObject card = Instantiate(options.gameObject, holder.transform, false);
            card.name = CardName;
            DestroyImmediate(card.GetComponent<OptionsButton>());

            Button button = card.GetComponent<Button>();
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(() => Popup.Show());

            LocalizationText label = card.GetComponentInChildren<LocalizationText>(true);
            label.key = Words.Card;
            Crests(card.transform);

            // Second, after Play
            card.transform.SetParent(buttons, false);
            card.transform.SetSiblingIndex(options.transform.GetSiblingIndex());
            m_Card = card;
        }
        finally
        {
            Destroy(holder);
        }
    }

    /// <summary>
    /// The card is a copy of the Options card, whose picture is its medallion: two of the game's species crests over it,
    /// side by side, tell the two cards apart. Left as the Options picture if the crests are not loaded.
    /// </summary>
    private static void Crests(Transform card)
    {
        Sprite[] sprites = Resources.FindObjectsOfTypeAll<Sprite>();
        Sprite left = sprites.FirstOrDefault(s => s.name == "Crest Human");
        Sprite right = sprites.FirstOrDefault(s => s.name == "Crest Beaver");
        if (left == null || right == null)
        {
            Plugin.Log.LogWarning("The species crests are not loaded: the Multiplayer card keeps the Options picture.");
            return;
        }

        Crest(card, "CrestRight", right, 52f);
        Crest(card, "CrestLeft", left, -52f);
    }

    private static void Crest(Transform card, string name, Sprite sprite, float x)
    {
        GameObject crest = new GameObject(name, typeof(RectTransform));
        RectTransform rect = (RectTransform)crest.transform;
        rect.SetParent(card, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
        rect.anchoredPosition = new Vector2(x, -238f);
        rect.sizeDelta = new Vector2(168f, 168f);
        Image image = crest.AddComponent<Image>();
        image.sprite = sprite;
        image.preserveAspect = true;
        image.raycastTarget = false;
    }
}
