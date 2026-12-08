using System;
using System.Collections.Generic;
using System.Linq;
using Eremite.Model;
using Eremite.Model.Configs;
using Eremite.Services;

namespace ATS_Multiplayer;

/// <summary>
/// W-06, the user's decision of 2026-11-30: the host's DLCs cover its guests for the session.
///
/// What the game's code says (1.11.5R): every DLC's content is in every copy of the game. The installed game has no
/// depot for either DLC (its Steam depots are the game and the Supporter Pack's art), the content is in the game's own
/// asset files, and ownership is one flag set as the game starts from the store's answer
/// (<c>BasePlatformService.VerifyDLCs</c>, Steam's <c>BIsDlcInstalled</c>). Every check of it goes through
/// <c>DLCsService.HasDLC</c>: races, buildings, biomes, effects, goals, capital upgrades, menu skins.
///
/// So a guest's game answers that check with the host's DLCs while it is on the session profile, from the host's snapshot:
/// the host's world shows as the host has it, a DLC only the guest owns is hidden too, and the session profile's load does
/// not take the host's DLCs for a downgrade (<c>DLCsService.CheckForDowngrade</c>: a popup that waits for the player, then
/// marks the saves as old). Nothing is kept: the session profile is never saved and its folder is deleted on the way out.
/// </summary>
internal static class DlcCover
{
    /// <summary>The host's DLCs while this game shows the host's world; null otherwise (and always on the host).</summary>
    public static DLCType? Host { get; private set; }

    /// <summary>TEST AID (<c>test_dlc</c>): false answers with this game's own DLCs even in a session.</summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>
    /// Whether the check is answered with the host's DLCs now: only on the session profile, the host's world. The host's
    /// snapshot comes while the player's own profile is still up (a join from the world map goes by the main menu first);
    /// there the game's own DLCs answer, so nothing of the host's DLCs reaches the player's own profile (docs/DLC.md).
    /// The profile service names the session profile before that profile's services load (<c>PerformLogout</c>), so its
    /// load already sees the host's DLCs.
    /// </summary>
    public static bool Covering => Enabled && Host != null && SessionProfile.Active;

    /// <summary>The DLCs the store says this game owns (none until the platform has loaded).</summary>
    public static DLCType Owned
    {
        get
        {
            IPlatformService platform = GameState.Main?.AppServices?.PlatformService;
            if (platform == null || !platform.Loaded)
            {
                return DLCType.None;
            }

            DLCType owned = DLCType.None;
            foreach (DLCType dlc in Each)
            {
                if (platform.HasDLC(dlc))
                {
                    owned |= dlc;
                }
            }

            return owned;
        }
    }

    private static readonly DLCType[] Each = { DLCType.Frogs, DLCType.Bats };

    /// <summary>The DLCs this game shows now: the host's on the session profile, else its own (what the game's check answers).</summary>
    public static DLCType Shown => Covering ? Host.Value : Owned;

    /// <summary>
    /// Whether this game may show <paramref name="dlc"/>'s content now, for this mod's own use of the game's art (P-07's
    /// avatars): as the game's own check would answer, without needing the profile's services.
    /// </summary>
    public static bool Has(DLCType dlc) => dlc == DLCType.None || (Shown & dlc) == dlc;

    /// <summary>A guest has the host's snapshot: from now on the host's DLCs are this game's.</summary>
    public static void Begin(DLCType host)
    {
        Host = host & DLCType.All;
        DLCType own = Owned;
        DLCType lent = host & ~own;
        DLCType hidden = own & ~host;
        Plugin.Log.LogInfo($"[DLC] Showing the host's DLCs ({Describe(host)}) for the session; this game owns {Describe(own)}." +
                           (lent != DLCType.None ? $" Lent by the host: {Describe(lent)}." : "") +
                           (hidden != DLCType.None ? $" Hidden (the host does not have it): {Describe(hidden)}." : ""));
        if (lent != DLCType.None)
        {
            Session.Tell($"The host's {Names(lent)} is yours to see while you play with them.");
        }
    }

    /// <summary>Back to this game's own DLCs (before changing back to the player's own profile).</summary>
    public static void End()
    {
        if (Host == null)
        {
            return;
        }

        Plugin.Log.LogInfo($"[DLC] Back to this game's own DLCs ({Describe(Owned)}).");
        Host = null;
    }

    /// <summary>"Frogs, Bats", "none".</summary>
    public static string Describe(DLCType dlcs)
    {
        List<string> names = Each.Where(d => (dlcs & d) == d).Select(d => d.ToString()).ToList();
        return names.Count == 0 ? "none" : string.Join(", ", names);
    }

    /// <summary>The DLCs' names as the game shows them ("Keepers of the Stone and Nightwatchers").</summary>
    public static string Names(DLCType dlcs)
    {
        List<string> names = new List<string>();
        foreach (DLCType dlc in Each.Where(d => (dlcs & d) == d))
        {
            string name = null;
            try
            {
                DLCConfig config = GameState.Main?.Settings?.dlcsConfig?.configs?.FirstOrDefault(c => c.type == dlc);
                name = config?.displayName?.Text;
            }
            catch (Exception)
            {
                // The texts may not be loaded: the enum's name will do
            }

            names.Add(string.IsNullOrEmpty(name) ? dlc.ToString() : name);
        }

        return names.Count == 0 ? "no DLC" : string.Join(" and ", names);
    }

    // ---- TEST AID (test_dlc): one Steam account owns the same DLCs in both copies ----

    private static DLCType? s_RealOwned;

    /// <summary>
    /// Makes this game's store answer as if it owned <paramref name="owned"/> (null: what it really owns), never more than
    /// it really owns: a DLC is seen only inside a session whose host bought it (Eremite Games' condition, docs/DLC.md).
    /// </summary>
    public static DLCType TestSetOwned(DLCType? owned)
    {
        if (GameState.Main?.AppServices?.PlatformService is not BasePlatformService platform || !((IService)platform).Loaded)
        {
            throw new InvalidOperationException("this game's store is not one whose DLCs can be set (or not loaded yet)");
        }

        s_RealOwned ??= platform.ownedDLCs;
        DLCType real = s_RealOwned.Value;
        if (owned is { } asked && (asked & ~real & DLCType.All) != DLCType.None)
        {
            throw new InvalidOperationException($"this game really owns {Describe(real)}: the test aid only takes DLCs away, never adds {Describe(asked & ~real)} (docs/DLC.md)");
        }

        platform.ownedDLCs = owned ?? real;
        Plugin.Log.LogWarning($"[DLC] TEST: this game's store now says it owns {Describe(platform.ownedDLCs)} (really {Describe(s_RealOwned.Value)}).");
        return platform.ownedDLCs;
    }
}
