using System;
using System.Collections.Generic;
using System.Linq;
using Eremite.View.Popups.GameMenu;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// U-03: this mod's rows in the API's Mods tab, put right after the API builds them (its prefix on the options popup's set-up):
/// the text fields take a whole name or address (the API's copy of the game's Twitch field keeps that field's few characters),
/// and the Avatar is a dropdown of the pictures this game may show (the species, the DLCs' only where the DLC check says yes,
/// and the traders) instead of a text field for a key.
/// </summary>
[HarmonyPatch]
internal static class ModsTab
{
    private const string NameKey = "Your Name";
    private const string AvatarKey = "Avatar";
    private const string AnchorKey = "Picks"; // a dropdown row of this mod's, to find its section and copy for the avatar
    public const int NameLimit = 24;
    private const int TextLimit = 128;

    public static string LastError { get; private set; } = "";
    public static bool AvatarDropdownMade { get; private set; }
    public static int NumberFieldsRemoved { get; private set; }

    [HarmonyPatch(typeof(OptionsPopup), nameof(OptionsPopup.Initialize))]
    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    private static void Built(OptionsPopup __instance)
    {
        try
        {
            Transform anchor = __instance.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == AnchorKey && t.GetComponentInChildren<TMP_Dropdown>(true) != null);
            Transform section = anchor != null ? anchor.parent : null;
            if (section == null)
            {
                LastError = "this mod's section of the Mods tab was not found";
                return;
            }

            // The API's text rows are copies of the Twitch tab's number row: its number field's component comes along, unset
            // (it would hook the field as it starts and throw when the field loses the focus), with its three digits' limit
            foreach (ReactiveInputFieldInt number in section.GetComponentsInChildren<ReactiveInputFieldInt>(true))
            {
                UnityEngine.Object.DestroyImmediate(number);
                NumberFieldsRemoved++;
            }

            foreach (TMP_InputField field in section.GetComponentsInChildren<TMP_InputField>(true))
            {
                Transform row = Row(field.transform, section);
                field.characterLimit = row != null && row.name == NameKey ? NameLimit : TextLimit;
                // The Twitch field's placeholder (a number) showed in an empty field
                if (field.placeholder is TMP_Text placeholder)
                {
                    placeholder.text = "";
                }
            }

            Transform avatarRow = section.Cast<Transform>().FirstOrDefault(t => t.name == AvatarKey);
            if (avatarRow != null && avatarRow.GetComponentInChildren<TMP_InputField>(true) != null)
            {
                MakeAvatarDropdown(anchor, avatarRow);
            }
        }
        catch (Exception e)
        {
            LastError = e.Message;
            Plugin.Log.LogWarning($"[ModsTab] Could not fix this mod's rows in the Mods tab: {e}");
        }
    }

    /// <summary>The section's child that holds <paramref name="part"/>.</summary>
    private static Transform Row(Transform part, Transform section)
    {
        for (Transform at = part; at != null; at = at.parent)
        {
            if (at.parent == section)
            {
                return at;
            }
        }

        return null;
    }

    private static void MakeAvatarDropdown(Transform template, Transform inputRow)
    {
        GameObject row = UnityEngine.Object.Instantiate(template.gameObject, inputRow.parent);
        row.name = AvatarKey;
        row.transform.SetSiblingIndex(inputRow.GetSiblingIndex());
        inputRow.gameObject.SetActive(false);

        // The template's localised label (the game's "Resolution"), which the API destroys only at the end of the frame
        foreach (Eremite.View.LocalizationText localised in row.GetComponentsInChildren<Eremite.View.LocalizationText>(true))
        {
            UnityEngine.Object.DestroyImmediate(localised);
        }

        TMP_Text label = row.transform.Find("Label")?.GetComponent<TMP_Text>();
        if (label != null)
        {
            label.text = AvatarKey;
        }

        if (row.GetComponent<Eremite.View.HUD.SimpleTooltipTrigger>() is { } tooltip)
        {
            tooltip.descKey = "Your picture in a session, beside your name: a species or a trader (a DLC's species only when you or your host own it). The Multiplayer screen's Picture button picks it too.";
        }

        TMP_Dropdown dropdown = row.GetComponentInChildren<TMP_Dropdown>(true);
        row.AddComponent<AvatarDropdown>().SetUp(dropdown);
        AvatarDropdownMade = true;
    }

    /// <summary>The Avatar dropdown: its choices made again whenever the tab shows (the DLCs this game may show can change).</summary>
    private sealed class AvatarDropdown : MonoBehaviour
    {
        private TMP_Dropdown m_Dropdown;
        private readonly List<string> m_Keys = new();

        public void SetUp(TMP_Dropdown dropdown)
        {
            m_Dropdown = dropdown;
            // The copy keeps the template's listeners made in the editor only; the API's (made in code) stay on the template
            m_Dropdown.onValueChanged.AddListener(Picked);
            Refresh();
        }

        private void OnEnable() => Refresh();

        private void Refresh()
        {
            if (m_Dropdown == null)
            {
                return;
            }

            m_Keys.Clear();
            List<TMP_Dropdown.OptionData> options = new();
            m_Keys.Add("");
            options.Add(new TMP_Dropdown.OptionData("Chosen for you"));
            foreach (Avatars.Choice choice in Avatars.Offered)
            {
                m_Keys.Add(choice.Key);
                options.Add(new TMP_Dropdown.OptionData(choice.Name, choice.Sprite, Color.white));
            }

            m_Dropdown.ClearOptions();
            m_Dropdown.AddOptions(options);
            int at = m_Keys.IndexOf(Avatars.Find(Configs.Avatar) != null ? Configs.Avatar : "");
            m_Dropdown.SetValueWithoutNotify(Mathf.Max(0, at));
            m_Dropdown.RefreshShownValue();
        }

        private void Picked(int index)
        {
            if (index >= 0 && index < m_Keys.Count)
            {
                Configs.Avatar = m_Keys[index];
            }
        }
    }

    public static Dictionary<string, object> Report() => new()
    {
        ["avatarDropdown"] = AvatarDropdownMade,
        ["nameLimit"] = NameLimit,
        ["numberFieldsRemoved"] = NumberFieldsRemoved,
        ["error"] = LastError,
    };
}
