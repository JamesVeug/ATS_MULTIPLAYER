using System;
using System.Linq;
using Eremite.Controller;
using Eremite.View;
using Eremite.View.Menu;
using Eremite.Voting;
using UnityEngine;
using UnityEngine.SceneManagement;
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
    private int m_FailedScreens;
    private bool m_OpenWhenReady;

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

        m_NextCheck = Time.realtimeSinceStartup + 0.1f;

        // B-02: the card as soon as the menu's cards are on screen, beside them; the screens it opens once the menu stands
        // still (the profile loaded: they read it), a click before then opening its screen as soon as it is made
        if (m_Card == null && MenuOnScreen())
        {
            BuildCard();
        }

        if (m_Card != null && Popup == null && GameState.Current == GameState.Phase.Menu)
        {
            BuildScreens();
        }
    }

    /// <summary>The menu's scene up, no loading screen over it and no scene load running (its parts may still be destroyed by a reload: the card goes with them and is made again).</summary>
    private static bool MenuOnScreen() =>
        GameState.AppReady && SceneManager.GetActiveScene().buildIndex == Scenes.MenuIndex && !GameState.LoadingScreenUp && GameState.SceneLoadsInFlight == 0;

    private void BuildCard()
    {
        GameObject canvas = GameObject.Find("MainMenuCanvas");
        Transform buttons = canvas != null ? canvas.transform.Find("MainButtons") : null;
        if (buttons == null || canvas.GetInstanceID() == m_FailedCanvas)
        {
            return;
        }

        try
        {
            Build(buttons);
            Plugin.Log.LogInfo("The Multiplayer card is on the main menu.");
        }
        catch (Exception e)
        {
            // Once per menu: a game update that moved the menu's parts must not log every tenth of a second
            m_FailedCanvas = canvas.GetInstanceID();
            Plugin.Log.LogError($"The Multiplayer card could not be made: {e}");
            if (m_Card != null)
            {
                Destroy(m_Card);
                m_Card = null;
            }
        }
    }

    private void BuildScreens()
    {
        Transform canvas = m_Card.GetComponentInParent<Canvas>()?.rootCanvas.transform;
        if (canvas == null || canvas.GetInstanceID() == m_FailedScreens)
        {
            return;
        }

        try
        {
            ProfilesPopup profiles = canvas.GetComponentInChildren<ProfilesPopup>(true) ?? throw new InvalidOperationException("no Profiles popup");
            Popup = MultiplayerPopup.Create(canvas, profiles);
            ListPopup = SessionListPopup.Create(canvas, profiles);
            Plugin.Log.LogInfo("The Multiplayer screen is ready.");
        }
        catch (Exception e)
        {
            m_FailedScreens = canvas.GetInstanceID();
            Plugin.Log.LogError($"The Multiplayer screen could not be made: {e}");
            return;
        }

        // A join from the screen failed after its menu was gone: the screen again, with why
        Session session = Session.Instance;
        if (Time.realtimeSinceStartup < MultiplayerPopup.ReopenUntil && session != null && !session.Busy && !session.InRoom && !SessionProfile.Active)
        {
            MultiplayerPopup.ReopenUntil = -1f;
            m_OpenWhenReady = true;
        }

        if (m_OpenWhenReady)
        {
            m_OpenWhenReady = false;
            Popup.Show();
        }
    }

    private void OpenScreen()
    {
        if (Popup != null)
        {
            Popup.Show();
        }
        else
        {
            m_OpenWhenReady = true;
        }
    }

    private void Build(Transform buttons)
    {
        OptionsButton options = buttons.GetComponentInChildren<OptionsButton>(true) ?? throw new InvalidOperationException("no Options card");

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
            button.onClick.AddListener(OpenScreen);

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
