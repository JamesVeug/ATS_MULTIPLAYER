using System;
using System.IO;
using Eremite;
using Eremite.Buildings;
using Eremite.Buildings.UI;
using Eremite.Controller;
using Eremite.MapTools;
using Eremite.Services;
using Eremite.View.HUD;
using Eremite.View.HUD.Construction;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// P-03: what a player is doing in the settlement, beside their pointer: the object they have selected (its panel open), the
/// harvest tool's circle (marking or unmarking trees), the building they are about to place (the build menu's plan), and what
/// their remove tool points at. Read from the game's own state of its UI (never the settlement's), sent with the pointers.
/// Every object is a rectangle of fields (<see cref="Eremite.IMapObject"/>'s field and size), the same on every game.
/// </summary>
internal sealed class ActivityState
{
    public bool Selected;
    public Vector2Int SelectedField;
    public Vector2Int SelectedSize;

    public bool Harvest;
    public Vector3 HarvestPosition;
    public float HarvestRadius;
    public bool HarvestCancel;

    public bool Plan;
    public string PlanModel = "";
    public Vector2Int PlanField;
    public Vector2Int PlanSize;
    public bool PlanFits;
    /// <summary>The plan is a building being moved (the game's copy that follows the pointer), not a new one.</summary>
    public bool PlanMoving;
    /// <summary>The plan's entrance on the ground (x, z): which way it is turned.</summary>
    public Vector2 PlanEntrance;

    public bool Remove;
    public Vector2Int RemoveField;
    public Vector2Int RemoveSize;

    public bool Any => Selected || Harvest || Plan || Remove;

    /// <summary>While the harvest circle or a plan follows the pointer: sent more often, so the others' copy moves smoothly.</summary>
    public bool Follows => Harvest || Plan;

    /// <summary>The copy the game's building mover makes of a building being moved (it follows the pointer); set by a patch.</summary>
    public static Building MovingCopy { get; set; }

    /// <summary>
    /// TEST AID (test_activity {hover}): the building the remove tool counts as under the pointer, instead of the mouse's hover
    /// (the game sets its hover from the real mouse every frame; the harness moves none). 0: the mouse's again.
    /// </summary>
    public static int TestHover { get; set; }

    /// <summary>What this game is doing now; nothing outside a settlement.</summary>
    public static ActivityState Local()
    {
        ActivityState state = new ActivityState();
        IGameServices game = GameController.Instance?.GameServices;
        if (game == null || !game.Loaded || GameState.Current != GameState.Phase.Game)
        {
            return state;
        }

        try
        {
            // Selected: the object whose panel is open, as the game's pick holds it. A deposit's, lake's, spring's or tree's
            // pick stays after its panel closes (their panels never unpick): such a pick counts only while its panel shows
            if (game.GameInputService.PickedObject.Value is { } picked && !picked.Destroyed
                && (picked is Building || PreviewPanel.currentPreview != null && PreviewPanel.currentPreview.IsActive()))
            {
                state.Selected = true;
                state.SelectedField = picked.Field;
                state.SelectedSize = picked.Size;
            }

            // The harvest tool: its circle follows the pointer (radius 2, 1 with the modifier); another material when unmarking
            if (game.ModeService.HarvestMode.Value && Selector() is { } selector && selector.content != null && selector.content.activeInHierarchy)
            {
                state.Harvest = true;
                state.HarvestPosition = selector.toMove.localPosition;
                state.HarvestRadius = selector.activeRadius;
                state.HarvestCancel = selector.meshRenderer != null && selector.meshRenderer.sharedMaterial == selector.cancelMaterial;
            }

            // The build menu's plan, following the pointer until the click (roads and fields are drags: not shown)
            if (game.ModeService.BuildingConstructionMode.Value && Panel() is { currentRequest: BuildingRequest request }
                && request.currentBuilding is { } plan && plan != null && !plan.IsRemoved.Value)
            {
                SetPlan(state, plan, moving: false);
            }

            // A building being moved: the game's copy of it, following the pointer until the click
            if (game.ModeService.BuildingMovingMode.Value && MovingCopy is { } copy && copy != null && !copy.IsRemoved.Value)
            {
                SetPlan(state, copy, moving: true);
            }

            // The remove tool: the building under the pointer
            Building hovered = TestHover != 0
                ? game.BuildingsService.Buildings.TryGetValue(TestHover, out Building held) ? held : null
                : game.GameInputService.MouseoverObject.Value as Building;
            if (game.ModeService.BuildingDestructionMode.Value && hovered is { } target && target != null && !target.Destroyed)
            {
                state.Remove = true;
                state.RemoveField = target.Field;
                state.RemoveSize = target.Size;
            }
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"[Activity] Could not read what this player is doing: {e.Message}");
        }

        return state;
    }

    private static void SetPlan(ActivityState state, Building plan, bool moving)
    {
        state.Plan = true;
        state.PlanMoving = moving;
        state.PlanModel = plan.ModelName;
        state.PlanField = plan.Field;
        state.PlanSize = plan.Size;
        state.PlanFits = plan.CanBePlaced();
        try
        {
            // B-02: where the game draws the entrance's icon on a plan (a child of the entrance, out in front of the door)
            GameObject icon = plan.BuildingView != null ? plan.BuildingView.entranceIcon : null;
            Vector3 at = icon != null ? icon.transform.position : plan.Entrance;
            state.PlanEntrance = new Vector2(at.x, at.z);
        }
        catch (Exception)
        {
            state.PlanEntrance = new Vector2(plan.Field.x + plan.Size.x * 0.5f, plan.Field.y);
        }
    }

    private static HarvestAreaSelector s_Selector;
    private static BuildingsPanel s_Panel;

    /// <summary>The scene's harvest circle (the game's own, one per settlement scene).</summary>
    public static HarvestAreaSelector Selector() => s_Selector != null ? s_Selector : s_Selector = UnityEngine.Object.FindObjectOfType<HarvestAreaSelector>(true);

    /// <summary>The scene's build menu.</summary>
    public static BuildingsPanel Panel() => s_Panel != null ? s_Panel : s_Panel = UnityEngine.Object.FindObjectOfType<BuildingsPanel>(true);

    public void Write(BinaryWriter writer)
    {
        byte flags = (byte)((Selected ? 1 : 0) | (Harvest ? 2 : 0) | (Plan ? 4 : 0) | (Remove ? 8 : 0) | (HarvestCancel ? 16 : 0) | (PlanFits ? 32 : 0)
                            | (PlanMoving ? 64 : 0));
        writer.Write(flags);
        if (Selected)
        {
            WriteRect(writer, SelectedField, SelectedSize);
        }

        if (Harvest)
        {
            writer.Write(HarvestPosition.x);
            writer.Write(HarvestPosition.y);
            writer.Write(HarvestPosition.z);
            writer.Write(HarvestRadius);
        }

        if (Plan)
        {
            writer.Write(PlanModel ?? "");
            WriteRect(writer, PlanField, PlanSize);
            writer.Write(PlanEntrance.x);
            writer.Write(PlanEntrance.y);
        }

        if (Remove)
        {
            WriteRect(writer, RemoveField, RemoveSize);
        }
    }

    public static ActivityState Read(BinaryReader reader)
    {
        ActivityState state = new ActivityState();
        byte flags = reader.ReadByte();
        state.Selected = (flags & 1) != 0;
        state.Harvest = (flags & 2) != 0;
        state.Plan = (flags & 4) != 0;
        state.Remove = (flags & 8) != 0;
        state.HarvestCancel = (flags & 16) != 0;
        state.PlanFits = (flags & 32) != 0;
        state.PlanMoving = (flags & 64) != 0;
        if (state.Selected)
        {
            (state.SelectedField, state.SelectedSize) = ReadRect(reader);
        }

        if (state.Harvest)
        {
            state.HarvestPosition = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            state.HarvestRadius = reader.ReadSingle();
        }

        if (state.Plan)
        {
            state.PlanModel = reader.ReadString();
            (state.PlanField, state.PlanSize) = ReadRect(reader);
            state.PlanEntrance = new Vector2(reader.ReadSingle(), reader.ReadSingle());
        }

        if (state.Remove)
        {
            (state.RemoveField, state.RemoveSize) = ReadRect(reader);
        }

        return state;
    }

    private static void WriteRect(BinaryWriter writer, Vector2Int field, Vector2Int size)
    {
        writer.Write((short)field.x);
        writer.Write((short)field.y);
        writer.Write((byte)Mathf.Clamp(size.x, 0, 255));
        writer.Write((byte)Mathf.Clamp(size.y, 0, 255));
    }

    private static (Vector2Int, Vector2Int) ReadRect(BinaryReader reader) =>
        (new Vector2Int(reader.ReadInt16(), reader.ReadInt16()), new Vector2Int(reader.ReadByte(), reader.ReadByte()));

    /// <summary>The same as another (what is sent again only on a change, and as a keep-alive).</summary>
    public bool SameAs(ActivityState other)
    {
        if (other == null)
        {
            return false;
        }

        return Selected == other.Selected && SelectedField == other.SelectedField && SelectedSize == other.SelectedSize
               && Harvest == other.Harvest && (HarvestPosition - other.HarvestPosition).sqrMagnitude < 0.0004f && Mathf.Approximately(HarvestRadius, other.HarvestRadius) && HarvestCancel == other.HarvestCancel
               && Plan == other.Plan && PlanModel == other.PlanModel && PlanField == other.PlanField && PlanSize == other.PlanSize && PlanFits == other.PlanFits
               && PlanMoving == other.PlanMoving && (PlanEntrance - other.PlanEntrance).sqrMagnitude < 0.0004f
               && Remove == other.Remove && RemoveField == other.RemoveField && RemoveSize == other.RemoveSize;
    }

    public object Report() => new System.Collections.Generic.Dictionary<string, object>
    {
        ["selected"] = Selected ? Rect(SelectedField, SelectedSize) : null,
        ["harvest"] = Harvest ? new System.Collections.Generic.Dictionary<string, object>
        {
            ["position"] = new[] { Math.Round(HarvestPosition.x, 2), Math.Round(HarvestPosition.z, 2) },
            ["radius"] = HarvestRadius,
            ["cancel"] = HarvestCancel,
        } : null,
        ["plan"] = Plan ? new System.Collections.Generic.Dictionary<string, object>
        {
            ["building"] = PlanModel, ["rect"] = Rect(PlanField, PlanSize), ["fits"] = PlanFits, ["moving"] = PlanMoving,
            ["entrance"] = new[] { Math.Round(PlanEntrance.x, 2), Math.Round(PlanEntrance.y, 2) },
        } : null,
        ["remove"] = Remove ? Rect(RemoveField, RemoveSize) : null,
    };

    private static int[] Rect(Vector2Int field, Vector2Int size) => new[] { field.x, field.y, size.x, size.y };
}

/// <summary>
/// P-03: another player's activity drawn in this game's settlement, in their colour: a frame on the ground around what they
/// have selected, their plan as a footprint (paler and edged in red where it cannot be placed), a red frame around what
/// their remove tool points at, and a copy of the game's own harvest circle where theirs is. Made in the settlement's scene
/// (gone with it), never on the grid nor in the state, and never under this player's pointer: it takes no clicks.
/// </summary>
internal sealed class ActivityView
{
    private static readonly Color RemoveColor = new Color(0.95f, 0.3f, 0.25f, 1f);
    private const float Lift = 0.06f;

    private static Shader s_Shader;

    // Each with its colour as the material's own (the line's vertex colours are not drawn by every shader)
    private Material m_LineMaterial;
    private Material m_BadMaterial;
    private Material m_RemoveMaterial;
    private Material m_FillMaterial;
    private Material m_BadFillMaterial;

    private readonly Color m_Color;
    private GameObject m_Root;
    private LineRenderer m_Selected;
    private LineRenderer m_PlanEdge;
    private MeshFilter m_PlanFill;
    private LineRenderer m_Remove;
    private LineRenderer m_Entrance;
    private LineRenderer m_EntranceMark;
    private LineRenderer m_Ring;
    private const int RingPoints = 40;
    private GameObject m_Harvest;
    private Transform m_HarvestMove;
    private Transform m_HarvestScale;
    private MeshRenderer m_HarvestRenderer;

    // What is drawn glides to what was last heard (samples come ten times a second): the harvest circle and the plan
    private const float Glide = 18f;
    private const float JumpOver = 8f;
    private Vector3 m_HarvestAt;
    private Vector2 m_PlanAt;
    private Vector2 m_EntranceAt;
    private bool m_HarvestWas;
    private bool m_PlanWas;

    public ActivityView(Color color)
    {
        m_Color = color;
    }

    /// <summary>Where the name goes: above the plan, the remove target or the selection (in that order), or null.</summary>
    public Vector3? LabelAt { get; private set; }

    public string LabelWhat { get; private set; } = "";

    public bool Shown => m_Root != null && m_Root.activeSelf;

    public void Hide()
    {
        if (m_Root != null)
        {
            m_Root.SetActive(false);
        }

        if (m_Harvest != null)
        {
            m_Harvest.SetActive(false);
        }

        LabelAt = null;
        m_HarvestWas = m_PlanWas = false;
    }

    public void Destroy()
    {
        if (m_Root != null)
        {
            UnityEngine.Object.Destroy(m_Root);
        }

        if (m_Harvest != null)
        {
            UnityEngine.Object.Destroy(m_Harvest);
        }

        foreach (Material material in new[] { m_LineMaterial, m_BadMaterial, m_RemoveMaterial, m_FillMaterial, m_BadFillMaterial })
        {
            if (material != null)
            {
                UnityEngine.Object.Destroy(material);
            }
        }

        m_Root = null;
        m_Harvest = null;
    }

    public void Show(ActivityState state)
    {
        if (!state.Any)
        {
            Hide();
            return;
        }

        Ensure();
        m_Root.SetActive(true);
        float glide = 1f - Mathf.Exp(-Glide * Time.unscaledDeltaTime);
        SetRect(m_Selected, state.Selected, state.SelectedField, state.SelectedSize, 0f);
        SetRect(m_Remove, state.Remove, state.RemoveField, state.RemoveSize, -0.1f);

        // The plan: its footprint and an arrow from its middle to its entrance (which way it is turned), gliding
        Vector2 planTarget = new Vector2(state.PlanField.x, state.PlanField.y);
        if (state.Plan && m_PlanWas && (planTarget - m_PlanAt).sqrMagnitude < JumpOver * JumpOver)
        {
            m_PlanAt = Vector2.Lerp(m_PlanAt, planTarget, glide);
            m_EntranceAt = Vector2.Lerp(m_EntranceAt, state.PlanEntrance, glide);
        }
        else
        {
            m_PlanAt = planTarget;
            m_EntranceAt = state.PlanEntrance;
        }

        m_PlanWas = state.Plan;
        SetRect(m_PlanEdge, state.Plan, m_PlanAt, state.PlanSize, 0f);
        m_PlanEdge.sharedMaterial = state.PlanFits ? m_LineMaterial : m_BadMaterial;
        m_PlanFill.gameObject.SetActive(state.Plan);
        m_Entrance.gameObject.SetActive(state.Plan);
        m_EntranceMark.gameObject.SetActive(state.Plan);
        if (state.Plan)
        {
            FillRect(m_PlanFill.mesh, m_PlanAt, state.PlanSize, Color.white);
            m_PlanFill.GetComponent<MeshRenderer>().sharedMaterial = state.PlanFits ? m_FillMaterial : m_BadFillMaterial;
            Vector2 middle = m_PlanAt + new Vector2(state.PlanSize.x, state.PlanSize.y) * 0.5f;
            m_Entrance.sharedMaterial = m_EntranceMark.sharedMaterial = state.PlanFits ? m_LineMaterial : m_BadMaterial;
            m_Entrance.SetPosition(0, new Vector3(middle.x, Lift, middle.y));
            m_Entrance.SetPosition(1, new Vector3(m_EntranceAt.x, Lift, m_EntranceAt.y));
            SetRect(m_EntranceMark, true, m_EntranceAt - new Vector2(0.3f, 0.3f), new Vector2(0.6f, 0.6f), 0f);
        }

        ShowHarvest(state, glide);

        // The name: over the first of these that shows
        if (state.Plan)
        {
            LabelAt = new Vector3(m_PlanAt.x, 0f, m_PlanAt.y + state.PlanSize.y);
            LabelWhat = state.PlanMoving ? "moving " + Display(state.PlanModel) : Display(state.PlanModel);
        }
        else if (state.Remove)
        {
            LabelAt = Corner(state.RemoveField, state.RemoveSize);
            LabelWhat = "remove";
        }
        else if (state.Selected)
        {
            LabelAt = Corner(state.SelectedField, state.SelectedSize);
            LabelWhat = "";
        }
        else
        {
            LabelAt = null; // the harvest circle is under their pointer, which carries the name
            LabelWhat = "";
        }
    }

    private static string Display(string model)
    {
        try
        {
            return MB.Settings.GetBuilding(model)?.displayName?.Text ?? model;
        }
        catch (Exception)
        {
            return model;
        }
    }

    private static Vector3 Corner(Vector2Int field, Vector2Int size) => new Vector3(field.x, 0f, field.y + size.y);

    private void Ensure()
    {
        if (m_Root != null)
        {
            return;
        }

        if (s_Shader == null)
        {
            s_Shader = Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default") ?? Shader.Find("Unlit/Color");
            Plugin.Log.LogInfo($"[Activity] Other players' activity drawn with the shader {(s_Shader != null ? s_Shader.name : "none")}.");
        }

        Color bad = Color.Lerp(m_Color, RemoveColor, 0.7f);
        if (m_LineMaterial == null)
        {
            m_LineMaterial = Tinted(m_Color);
            m_BadMaterial = Tinted(bad);
            m_RemoveMaterial = Tinted(RemoveColor);
            m_FillMaterial = Tinted(new Color(m_Color.r, m_Color.g, m_Color.b, 0.35f));
            m_BadFillMaterial = Tinted(new Color(bad.r, bad.g, bad.b, 0.2f));
        }

        m_Root = new GameObject("MultiplayerActivity");
        m_Selected = Line("Selected", m_LineMaterial, 0.12f);
        m_Remove = Line("Remove", m_RemoveMaterial, 0.16f);
        m_PlanEdge = Line("PlanEdge", m_LineMaterial, 0.1f);
        m_Entrance = Line("PlanEntrance", m_LineMaterial, 0.14f);
        m_Entrance.loop = false;
        m_Entrance.positionCount = 2;
        m_EntranceMark = Line("PlanEntranceMark", m_LineMaterial, 0.12f);
        m_Ring = Line("HarvestRing", m_LineMaterial, 0.08f);
        m_Ring.positionCount = RingPoints;

        GameObject fill = new GameObject("PlanFill");
        fill.transform.SetParent(m_Root.transform, false);
        m_PlanFill = fill.AddComponent<MeshFilter>();
        m_PlanFill.mesh = new Mesh();
        MeshRenderer renderer = fill.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = m_FillMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    private static Material Tinted(Color color) => new Material(s_Shader) { color = color, renderQueue = 3100 };

    private LineRenderer Line(string name, Material material, float width)
    {
        GameObject line = new GameObject(name);
        line.transform.SetParent(m_Root.transform, false);
        LineRenderer renderer = line.AddComponent<LineRenderer>();
        renderer.sharedMaterial = material;
        renderer.useWorldSpace = true;
        renderer.loop = true;
        renderer.positionCount = 4;
        renderer.widthMultiplier = width;
        renderer.startColor = renderer.endColor = Color.white;
        renderer.numCornerVertices = 2;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.alignment = LineAlignment.TransformZ;
        line.transform.rotation = Quaternion.Euler(90f, 0f, 0f); // flat on the ground
        return renderer;
    }

    private static void SetRect(LineRenderer line, bool on, Vector2Int field, Vector2Int size, float grow) =>
        SetRect(line, on, new Vector2(field.x, field.y), new Vector2(size.x, size.y), grow);

    private static void SetRect(LineRenderer line, bool on, Vector2 field, Vector2Int size, float grow) =>
        SetRect(line, on, field, new Vector2(size.x, size.y), grow);

    private static void SetRect(LineRenderer line, bool on, Vector2 field, Vector2 size, float grow)
    {
        line.gameObject.SetActive(on);
        if (!on)
        {
            return;
        }

        float x0 = field.x - grow, z0 = field.y - grow, x1 = field.x + size.x + grow, z1 = field.y + size.y + grow;
        line.SetPosition(0, new Vector3(x0, Lift, z0));
        line.SetPosition(1, new Vector3(x1, Lift, z0));
        line.SetPosition(2, new Vector3(x1, Lift, z1));
        line.SetPosition(3, new Vector3(x0, Lift, z1));
    }

    private static void FillRect(Mesh mesh, Vector2 field, Vector2Int size, Color color)
    {
        float y = Lift * 0.5f;
        mesh.Clear();
        mesh.vertices = new[]
        {
            new Vector3(field.x, y, field.y), new Vector3(field.x + size.x, y, field.y),
            new Vector3(field.x + size.x, y, field.y + size.y), new Vector3(field.x, y, field.y + size.y),
        };
        mesh.colors = new[] { color, color, color, color };
        mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        mesh.RecalculateBounds();
    }

    /// <summary>A copy of the game's own harvest circle (its disc, size and materials), moved where the other player's is.</summary>
    private void ShowHarvest(ActivityState state, float glide)
    {
        // Where the circle is drawn: gliding to the last position heard, jumping when it is new or far
        if (state.Harvest && m_HarvestWas && (state.HarvestPosition - m_HarvestAt).sqrMagnitude < JumpOver * JumpOver)
        {
            m_HarvestAt = Vector3.Lerp(m_HarvestAt, state.HarvestPosition, glide);
        }
        else
        {
            m_HarvestAt = state.HarvestPosition;
        }

        m_HarvestWas = state.Harvest;

        // The game's disc is faint over trees (its own tool also lights the trees under it): a ring at its edge, in the
        // player's colour, red while they unmark
        m_Ring.gameObject.SetActive(state.Harvest);
        if (state.Harvest)
        {
            m_Ring.sharedMaterial = state.HarvestCancel ? m_RemoveMaterial : m_LineMaterial;
            for (int i = 0; i < RingPoints; i++)
            {
                float angle = i * Mathf.PI * 2f / RingPoints;
                m_Ring.SetPosition(i, new Vector3(m_HarvestAt.x + Mathf.Cos(angle) * state.HarvestRadius, Lift, m_HarvestAt.z + Mathf.Sin(angle) * state.HarvestRadius));
            }
        }

        if (!state.Harvest)
        {
            if (m_Harvest != null)
            {
                m_Harvest.SetActive(false);
            }

            return;
        }

        if (m_Harvest == null)
        {
            HarvestAreaSelector selector = ActivityState.Selector();
            if (selector == null || selector.content == null)
            {
                return;
            }

            Transform source = selector.content.transform;
            m_Harvest = UnityEngine.Object.Instantiate(selector.content, source.parent, false);
            m_Harvest.name = "MultiplayerHarvestCircle";
            m_HarvestMove = Same(source, m_Harvest.transform, selector.toMove);
            m_HarvestScale = Same(source, m_Harvest.transform, selector.toScale);
            Transform rendererAt = Same(source, m_Harvest.transform, selector.meshRenderer != null ? selector.meshRenderer.transform : null);
            m_HarvestRenderer = rendererAt != null ? rendererAt.GetComponent<MeshRenderer>() : null;
            Transform cylinderAt = Same(source, m_Harvest.transform, selector.cylinder != null ? selector.cylinder.transform : null);
            if (cylinderAt != null)
            {
                cylinderAt.gameObject.SetActive(false);
            }
        }

        HarvestAreaSelector game = ActivityState.Selector();
        m_Harvest.SetActive(true);
        if (m_HarvestMove != null)
        {
            m_HarvestMove.localPosition = m_HarvestAt;
        }

        if (m_HarvestScale != null)
        {
            m_HarvestScale.localScale = new Vector3(state.HarvestRadius, m_HarvestScale.localScale.y, state.HarvestRadius);
        }

        if (m_HarvestRenderer != null && game != null)
        {
            m_HarvestRenderer.sharedMaterial = state.HarvestCancel ? game.cancelMaterial : game.defaultMaterial;
        }
    }

    /// <summary>The copy's counterpart of <paramref name="part"/>, a child of the original <paramref name="source"/> (or itself).</summary>
    private static Transform Same(Transform source, Transform copy, Transform part)
    {
        if (part == null)
        {
            return null;
        }

        if (part == source)
        {
            return copy;
        }

        string path = part.name;
        for (Transform parent = part.parent; parent != null && parent != source; parent = parent.parent)
        {
            path = parent.name + "/" + path;
        }

        return copy.Find(path);
    }

    public Vector3? HarvestShownAt => m_Harvest != null && m_Harvest.activeInHierarchy && m_HarvestMove != null ? m_HarvestMove.position : null;

    public bool RingShown => m_Ring != null && m_Ring.gameObject.activeInHierarchy;
}
