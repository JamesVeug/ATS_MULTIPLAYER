using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Eremite.View;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace ATS_Multiplayer;

/// <summary>
/// A test aid for building this mod's UI from the game's own parts: any loaded object's subtree as text (components,
/// rect, texts and their localisation keys), and objects found by part of their path. Read-only.
/// </summary>
internal static class UiTree
{
    /// <summary>Every loaded object (inactive ones too) whose path contains <paramref name="text"/>, up to <paramref name="limit"/>.</summary>
    public static List<string> Find(string text, int limit)
    {
        return AllTransforms()
            .Select(Path)
            .Where(p => p.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0)
            .Distinct()
            .OrderBy(p => p.Length)
            .Take(limit)
            .ToList();
    }

    /// <summary>Every loaded object (inactive ones too) with a component whose type name is <paramref name="type"/>.</summary>
    public static List<string> WithComponent(string type, int limit)
    {
        return AllTransforms()
            .Where(t => t.GetComponents<Component>().Any(c => c != null && c.GetType().Name == type))
            .Select(Path)
            .Distinct()
            .OrderBy(p => p.Length)
            .Take(limit)
            .ToList();
    }

    /// <summary>The loaded sprites whose name contains <paramref name="text"/>, with their size.</summary>
    public static List<string> Sprites(string text, int limit)
    {
        return Resources.FindObjectsOfTypeAll<Sprite>()
            .Where(s => s.name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0)
            .Select(s => $"{s.name} {s.rect.width:0}x{s.rect.height:0} ({s.texture?.name})")
            .Distinct()
            .OrderBy(s => s)
            .Take(limit)
            .ToList();
    }

    /// <summary>The subtree under the object at <paramref name="path"/> (a full path, as <see cref="Find"/> gives).</summary>
    public static string Dump(string path, int depth, bool inactive)
    {
        Transform root = AllTransforms().FirstOrDefault(t => Path(t) == path);
        if (root == null)
        {
            throw new ArgumentException($"no loaded object at {path}");
        }

        StringBuilder text = new StringBuilder();
        Dump(root, 0, depth, inactive, text);
        return text.ToString();
    }

    private static IEnumerable<Transform> AllTransforms()
    {
        // Objects in a loaded scene (DontDestroyOnLoad included), not prefabs and assets
        return Resources.FindObjectsOfTypeAll<Transform>().Where(t => t.gameObject.scene.IsValid() && t.hideFlags == HideFlags.None);
    }

    public static string Path(Transform transform)
    {
        List<string> parts = new List<string>();
        for (Transform t = transform; t != null; t = t.parent)
        {
            parts.Add(t.name);
        }

        parts.Reverse();
        return transform.gameObject.scene.name + ":" + string.Join("/", parts);
    }

    private static void Dump(Transform node, int level, int depth, bool inactive, StringBuilder text)
    {
        if (!inactive && !node.gameObject.activeSelf)
        {
            return;
        }

        text.Append(' ', level * 2).Append(node.name);
        if (!node.gameObject.activeSelf)
        {
            text.Append(" [off]");
        }

        IEnumerable<string> components = node.GetComponents<Component>()
            .Where(c => c != null && !(c is Transform) && !(c is CanvasRenderer))
            .Select(Describe);
        text.Append(" (").Append(string.Join(", ", components)).Append(')');
        if (node is RectTransform rect)
        {
            text.Append($" pos {rect.anchoredPosition.x:0},{rect.anchoredPosition.y:0} size {rect.sizeDelta.x:0}x{rect.sizeDelta.y:0}");
            if (rect.anchorMin != rect.anchorMax || rect.anchorMin != new Vector2(0.5f, 0.5f))
            {
                text.Append($" anchors {rect.anchorMin.x:0.##},{rect.anchorMin.y:0.##}-{rect.anchorMax.x:0.##},{rect.anchorMax.y:0.##}");
            }

            if (rect.pivot != new Vector2(0.5f, 0.5f))
            {
                text.Append($" pivot {rect.pivot.x:0.##},{rect.pivot.y:0.##}");
            }
        }

        text.Append('\n');
        if (level >= depth)
        {
            if (node.childCount > 0)
            {
                text.Append(' ', (level + 1) * 2).Append($"... {node.childCount} children\n");
            }

            return;
        }

        foreach (Transform child in node)
        {
            Dump(child, level + 1, depth, inactive, text);
        }
    }

    private static string Describe(Component component)
    {
        string name = component.GetType().Name;
        switch (component)
        {
            case TMP_Text tmp:
                string value = tmp.text ?? "";
                return $"{name} '{(value.Length > 40 ? value.Substring(0, 40) + "…" : value)}' {tmp.fontSize:0}pt {tmp.font?.name}";
            case LocalizationText loca:
                return $"{name} key={loca.Key}";
            case Image image:
                return $"{name} {(image.sprite != null ? image.sprite.name : "-")}{(image.enabled ? "" : " [off]")}";
            case Behaviour behaviour when !behaviour.enabled:
                return name + " [off]";
            default:
                return name;
        }
    }
}
