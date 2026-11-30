using System;
using System.Linq;
using Cysharp.Threading.Tasks;
using Eremite.View.Popups;
using Eremite.WorldMap.UI;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ATS_Multiplayer.Patches;

/// <summary>
/// U-04: the session in the game's own menus. The world map's menu and the settlement's game menu get one more of their
/// buttons, above Save &amp; Quit: Close the session (the host), Leave the session (a guest), or, on the world map out of a
/// session, Host a session. A copy of the menu's Options button, so it looks and sounds as the others do.
/// </summary>
[HarmonyPatch]
internal static class SessionMenus_Patches
{
    private const string Name = "MultiplayerSession";

    [HarmonyPatch(typeof(WorldMenuPopup), nameof(WorldMenuPopup.Show))]
    [HarmonyPostfix]
    private static void WorldMenu(WorldMenuPopup __instance) => SetUp(__instance.optionsButton, __instance.Hide, onWorldMap: true);

    [HarmonyPatch(typeof(GameMenuPopup), nameof(GameMenuPopup.Show))]
    [HarmonyPostfix]
    private static void GameMenu(GameMenuPopup __instance) => SetUp(__instance.optionsButton, __instance.Close, onWorldMap: false);

    private static void SetUp(Button template, Action closeMenu, bool onWorldMap)
    {
        try
        {
            Session session = Session.Instance;
            if (template == null || session == null)
            {
                return;
            }

            Transform column = template.transform.parent;
            Transform existing = column.Find(Name);
            Button button = existing != null ? existing.GetComponent<Button>() : Copy(template, column);

            string words = session.IsHost ? "Close the session"
                : session.IsGuest ? "Leave the session"
                : onWorldMap && session.WhyNot(hosting: true) == null ? "Host a session"
                : null;
            button.gameObject.SetActive(words != null);
            if (words == null)
            {
                return;
            }

            button.GetComponentInChildren<TMP_Text>(true).text = words;
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() =>
            {
                closeMenu();
                if (session.InRoom)
                {
                    session.Leave().Forget();
                }
                else
                {
                    session.Host().Forget();
                }
            });
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"[SessionMenus] The menu's session button could not be set up: {e.Message}");
        }
    }

    /// <summary>A copy of the menu's button, above its Save &amp; Quit, with its own words (the game's text key taken off).</summary>
    private static Button Copy(Button template, Transform column)
    {
        GameObject copy = UnityEngine.Object.Instantiate(template.gameObject, column);
        copy.name = Name;
        foreach (Component localization in copy.GetComponentsInChildren<Component>(true).Where(c => c != null && c.GetType().Name == "LocalizationText"))
        {
            UnityEngine.Object.DestroyImmediate(localization);
        }

        Transform quit = column.Cast<Transform>().FirstOrDefault(t => t.GetComponent<QuitWorldButton>() != null || t.GetComponent<QuitGameButton>() != null);
        if (quit != null)
        {
            copy.transform.SetSiblingIndex(quit.GetSiblingIndex());
        }

        Button button = copy.GetComponent<Button>();
        button.onClick = new Button.ButtonClickedEvent();
        return button;
    }
}
