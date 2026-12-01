using System;
using System.Collections.Generic;
using System.Linq;
using ATS_Multiplayer.Services;
using Eremite.Controller;
using Eremite.View.HUD;
using Eremite.View.HUD.Orders;
using Eremite.View.Popups;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ATS_Multiplayer;

/// <summary>
/// P-06: who voted for what, on the pick's own window. While a vote is open (V-01) and its window is shown on this game
/// (the cornerstones', the blueprints', the newcomers', an order slot's), each option the players voted for carries a tag
/// with their names in their pointers' colours just above its button (Pick, Decline, Reroll, see more; under a newcomers group's Accept). The tags are
/// siblings of the window's own buttons (they move and scale with their cards), drawn from the vote board every game
/// already has (the host's own, a guest's copy: the <c>votes</c> part), and never take a click.
/// </summary>
internal static class VoteMarks
{
    private const string TagName = "MultiplayerVoteTag";
    private const float Every = 0.25f;

    private static float s_Next;
    private static readonly Dictionary<string, Popup> s_Popups = new();
    private static readonly List<string> s_Shown = new();
    private static TMP_FontAsset s_Font;

    /// <summary>Every frame on every game (<see cref="ActionSyncService"/>).</summary>
    public static void Update()
    {
        if (Time.unscaledTime < s_Next)
        {
            return;
        }

        s_Next = Time.unscaledTime + Every;
        s_Shown.Clear();
        if (Session.Instance == null || !Session.Instance.InRoom || GameController.Instance?.GameServices == null || GameState.Current != GameState.Phase.Game)
        {
            s_Used.Clear();
            HideUnused();
            return;
        }

        try
        {
            s_Used.Clear();
            List<Votes.VoteShown> votes = Votes.Current.votes;
            Mark<RewardPickPopup>(Votes.Cornerstone, votes, popup => Cornerstones((RewardPickPopup)popup));
            Mark<ReputationRewardsPopup>(Votes.Blueprint, votes, popup => Blueprints((ReputationRewardsPopup)popup));
            Mark<NewcomersPopup>(Votes.Newcomers, votes, popup => Newcomers((NewcomersPopup)popup));
            Mark<OrderPickPopup>(Votes.Order, votes, popup => Orders((OrderPickPopup)popup));
            HideUnused();
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"[VoteMarks] {e.GetType().Name}: {e.Message}");
            s_Next = Time.unscaledTime + 5f;
        }
    }

    /// <summary>The places on a window where an option's voters show: the option's name and its slot or button (the tag goes on its button).</summary>
    private readonly struct Place
    {
        public readonly string Option;
        public readonly Component Target;

        /// <summary>Under the button instead of over it (the newcomers' window has each group's goods and their amounts just above).</summary>
        public readonly bool Below;

        public Place(string option, Component target, bool below = false)
        {
            Option = option;
            Below = below;
            Target = target == null ? null : target is Button ? target : ButtonOf(target) ?? target;
        }

        /// <summary>A slot's pick button: its own field (<c>button</c>, an order's <c>pickButton</c>), not a preview's.</summary>
        private static Button ButtonOf(Component slot)
        {
            foreach (string name in new[] { "button", "pickButton" })
            {
                if (slot.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)?.GetValue(slot) is Button button && button != null)
                {
                    return button;
                }
            }

            return slot.GetComponentInChildren<Button>(true);
        }
    }

    private static void Mark<T>(string kind, List<Votes.VoteShown> votes, Func<Popup, (int slot, List<Place> places)> placesOf) where T : Popup
    {
        if (!s_Popups.TryGetValue(kind, out Popup popup) || popup == null)
        {
            popup = UnityEngine.Object.FindObjectOfType<T>(true);
            s_Popups[kind] = popup;
        }

        if (popup == null || !popup.IsShown())
        {
            return;
        }

        (int slot, List<Place> places) = placesOf(popup);
        string key = Votes.Key(kind, slot);
        Votes.VoteShown vote = key == null ? null : votes.FirstOrDefault(v => v.kind == kind && v.key == key);
        foreach (Place place in places)
        {
            if (place.Target == null)
            {
                continue;
            }

            List<Votes.VoteChoice> voters = vote?.choices.Where(c => c.option == place.Option).ToList() ?? new List<Votes.VoteChoice>();
            Show(place, voters);
            if (voters.Count > 0)
            {
                s_Shown.Add($"{kind} {place.Option}: {string.Join(", ", voters.Select(v => v.player))}");
            }
        }
    }

    private static (int, List<Place>) Cornerstones(RewardPickPopup popup)
    {
        List<Place> places = popup.slots.Where(s => s != null && s.gameObject.activeSelf && s.model != null).Select(s => new Place(s.model.Name, s)).ToList();
        places.Add(new Place("decline", popup.skipButton));
        places.Add(new Place("reroll", popup.rerollButton));
        places.Add(new Place("extend", popup.extendSlot));
        return (-1, places);
    }

    private static (int, List<Place>) Blueprints(ReputationRewardsPopup popup)
    {
        List<Place> places = popup.slots.Where(s => s != null && s.gameObject.activeSelf && s.model != null).Select(s => new Place(s.model.Name, s)).ToList();
        places.Add(new Place("reroll", popup.rerollButton));
        places.Add(new Place("extend", popup.extendSlot));
        return (-1, places);
    }

    private static (int, List<Place>) Newcomers(NewcomersPopup popup) =>
        (-1, popup.slots.Where(s => s != null && s.gameObject.activeSelf).Select(s => new Place($"group:{s.index}", s, true)).ToList());

    private static (int, List<Place>) Orders(OrderPickPopup popup)
    {
        int slot = popup.order == null ? -1 : GameController.Instance.GameServices.OrdersService.Orders.IndexOf(popup.order);
        return (slot, popup.slots.Where(s => s != null && s.gameObject.activeSelf).Select(s => new Place($"pick:{s.index}", s)).ToList());
    }

    // ---- a tag ----

    private static void HideUnused()
    {
        s_Tags.RemoveAll(t => t == null);
        foreach (GameObject gone in s_Signatures.Keys.Where(t => t == null).ToList())
        {
            s_Signatures.Remove(gone);
        }

        foreach (GameObject tag in s_Tags)
        {
            if (!s_Used.Contains(tag) && tag.activeSelf)
            {
                tag.SetActive(false);
            }
        }
    }

    /// <summary>Every tag made, so a pass hides those it did not show (an option rerolled away, a vote closed).</summary>
    private static readonly List<GameObject> s_Tags = new();
    private static readonly HashSet<GameObject> s_Used = new();

    /// <summary>
    /// An option's tag: a sibling of its button (a child would take the button's own material, which greys its colours),
    /// sitting just above the button, named by the option.
    /// </summary>
    private static void Show(Place place, List<Votes.VoteChoice> voters)
    {
        if (voters.Count == 0 || place.Target.transform.parent == null)
        {
            return;
        }

        RectTransform button = (RectTransform)place.Target.transform;
        Transform parent = button.parent;
        string name = $"{TagName}:{place.Option}";
        Transform existing = parent.Find(name);
        GameObject tag = existing != null ? existing.gameObject : Make(parent, name);
        s_Used.Add(tag);
        tag.SetActive(true);
        tag.transform.SetAsLastSibling();
        RectTransform rect = (RectTransform)tag.transform;
        rect.anchorMin = rect.anchorMax = button.anchorMin;
        rect.pivot = new Vector2(0.5f, place.Below ? 1f : 0f);
        float x = button.anchoredPosition.x + (0.5f - button.pivot.x) * button.rect.width;
        rect.anchoredPosition = place.Below
            ? new Vector2(x, button.anchoredPosition.y - button.pivot.y * button.rect.height - 3f)
            : new Vector2(x, button.anchoredPosition.y + (1f - button.pivot.y) * button.rect.height + 3f);
        // P-07: each voter's avatar and name in their colour, side by side; made again when the voters change
        List<(string name, Color color, Sprite avatar)> shown = voters.Select(v => (v.player ?? "?", PointerSyncService.ColorOf(v.actor), Avatars.SpriteOf(Avatars.KeyOfActor(v.actor)))).ToList();
        string signature = string.Join("|", shown.Select(v => $"{v.name}/{v.color}/{(v.avatar != null ? v.avatar.name : "")}"));
        if (s_Signatures.TryGetValue(tag, out string was) && was == signature)
        {
            return;
        }

        s_Signatures[tag] = signature;
        for (int i = tag.transform.childCount - 1; i >= 0; i--)
        {
            UnityEngine.Object.Destroy(tag.transform.GetChild(i).gameObject);
        }

        float cursor = 10f;
        foreach ((string voter, Color color, Sprite avatar) in shown)
        {
            if (avatar != null)
            {
                Image picture = new GameObject("Avatar", typeof(RectTransform)).AddComponent<Image>();
                picture.gameObject.layer = tag.layer;
                picture.transform.SetParent(tag.transform, false);
                RectTransform pictureRect = picture.rectTransform;
                pictureRect.anchorMin = pictureRect.anchorMax = new Vector2(0f, 0.5f);
                pictureRect.pivot = new Vector2(0f, 0.5f);
                pictureRect.anchoredPosition = new Vector2(cursor, 0f);
                pictureRect.sizeDelta = new Vector2(26f, 26f);
                picture.sprite = avatar;
                picture.preserveAspect = true;
                picture.raycastTarget = false;
                cursor += 30f;
            }

            TextMeshProUGUI text = new GameObject("Name", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            text.gameObject.layer = tag.layer;
            text.transform.SetParent(tag.transform, false);
            text.font = s_Font;
            text.fontSize = 20f;
            text.color = color;
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.enableWordWrapping = false;
            text.richText = false;
            text.raycastTarget = false;
            text.text = voter;
            float width = text.GetPreferredValues(voter, 300f, 0f).x + 2f;
            RectTransform textRect = text.rectTransform;
            textRect.anchorMin = textRect.anchorMax = new Vector2(0f, 0.5f);
            textRect.pivot = new Vector2(0f, 0.5f);
            textRect.anchoredPosition = new Vector2(cursor, 0f);
            textRect.sizeDelta = new Vector2(width, 28f);
            cursor += width + 14f;
        }

        ((RectTransform)tag.transform).sizeDelta = new Vector2(cursor - 14f + 10f, 34f);
    }

    /// <summary>What each tag shows now (its voters, colours and avatars), so it is made again only when that changes.</summary>
    private static readonly Dictionary<GameObject, string> s_Signatures = new();

    private static GameObject Make(Transform parent, string name)
    {
        s_Font ??= Resources.FindObjectsOfTypeAll<TMP_FontAsset>().FirstOrDefault(f => f.name.Contains("Roboto-Condensed")) ?? TMP_Settings.defaultFontAsset;

        GameObject tag = new GameObject(name, typeof(RectTransform));
        s_Tags.Add(tag);
        tag.layer = parent.gameObject.layer;
        tag.transform.SetParent(parent, false);
        RectTransform rect = (RectTransform)tag.transform;
        rect.sizeDelta = new Vector2(120f, 32f);
        // A plain dark band: the tooltip frame's border took most of so small a tag
        Image frame = tag.AddComponent<Image>();
        frame.color = new Color(0.07f, 0.06f, 0.05f, 0.88f);
        frame.raycastTarget = false;
        Outline rim = tag.AddComponent<Outline>();
        rim.effectColor = new Color(0.78f, 0.66f, 0.42f, 0.9f);
        rim.effectDistance = new Vector2(1.5f, -1.5f);

        return tag;
    }

    public static List<string> Report() => new(s_Shown);
}
