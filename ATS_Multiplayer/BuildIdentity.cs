using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Eremite.Model;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// W-06: what a game is built from, compared at a join. Two
/// games that differ desync silently, so the host refuses a guest whose build differs, and a guest refuses a host whose
/// snapshot says the same.
/// <list type="bullet">
/// <item><b>This mod:</b> its version and a hash of the module version IDs of its assemblies (the plugin, the shared
/// contracts, the relay and the Direct transport, LiteNetLib). A module version ID changes with any change to an
/// assembly's code, so two development builds of different code differ whatever the version number says.</item>
/// <item><b>The game:</b> <c>Application.version</c> and <c>Assembly-CSharp</c>'s module version ID.</item>
/// <item><b>Other mods:</b> BepInEx's loaded plugins but this one, by GUID and version, each with its name for the reason
/// a player reads; the harness's ATS_Control (a development tool players do not have) left out.</item>
/// <item><b>DLCs:</b> those this game's store says it owns. Not compared: the host's cover its guests (<see cref="DlcCover"/>).</item>
/// </list>
/// </summary>
internal sealed class BuildIdentity
{
    private const byte Format = 1;

    private static readonly string[] ModAssemblies = { "ATS_Multiplayer", "RealtimeService", "HostRelayLayer", "DirectServiceLayer", "SteamworksNetLayer", "PhotonServiceLayer", "Photon", "Photon3Unity3D", "LiteNetLib" };

    // Development tools players do not have: a difference in them means nothing
    private static readonly string[] IgnoredPluginGuids = { "ATS.Control" };

    public struct PluginEntry
    {
        /// <summary>"GUID@version": what is compared.</summary>
        public string Key;
        public string Name;
        public string Guid => Key.Substring(0, Key.LastIndexOf('@'));
        public string Version => Key.Substring(Key.LastIndexOf('@') + 1);
        public override string ToString() => $"{Name} {Version}";
    }

    public string ModVersion = "";
    public string ModBuild = "";
    public string GameVersion = "";
    public string GameBuild = "";
    public List<PluginEntry> Plugins = new();
    public DLCType DLCs;

    private static string s_ModBuild;

    /// <summary>This game's identity. The DLCs are read again each time: the store answers only once the game has started.</summary>
    public static BuildIdentity Local()
    {
        Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
        Assembly Find(string name) => loaded.FirstOrDefault(a => string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase));

        s_ModBuild ??= ShortHash(string.Join(";", ModAssemblies.Select(n => n + "=" + (Find(n)?.ManifestModule.ModuleVersionId.ToString("N") ?? "missing"))));
        Assembly game = Find("Assembly-CSharp");
        List<PluginEntry> plugins = new List<PluginEntry>();
        try
        {
            foreach (BepInEx.PluginInfo info in BepInEx.Bootstrap.Chainloader.PluginInfos.Values)
            {
                if (info?.Metadata == null || info.Metadata.GUID == Plugin.PLUGIN_GUID || IgnoredPluginGuids.Contains(info.Metadata.GUID))
                {
                    continue;
                }

                plugins.Add(new PluginEntry { Key = $"{info.Metadata.GUID}@{info.Metadata.Version}", Name = info.Metadata.Name ?? info.Metadata.GUID });
            }
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning("[BuildIdentity] Could not list the plugins: " + e.Message);
        }

        plugins.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
        return new BuildIdentity
        {
            ModVersion = Plugin.PLUGIN_VERSION,
            ModBuild = s_ModBuild,
            GameVersion = Application.version ?? "",
            GameBuild = game != null ? game.ManifestModule.ModuleVersionId.ToString("N").Substring(0, 8) : "missing",
            Plugins = plugins,
            DLCs = DlcCover.Owned,
        };
    }

    private static string ShortHash(string text)
    {
        using SHA256 sha = SHA256.Create();
        byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
        return BitConverter.ToString(hash, 0, 4).Replace("-", "").ToLowerInvariant();
    }

    public void Write(BinaryWriter writer)
    {
        writer.Write(Format);
        writer.Write(ModVersion);
        writer.Write(ModBuild);
        writer.Write(GameVersion);
        writer.Write(GameBuild);
        writer.Write(Plugins.Count);
        foreach (PluginEntry plugin in Plugins)
        {
            writer.Write(plugin.Key);
            writer.Write(plugin.Name);
        }

        writer.Write((int)DLCs);
    }

    /// <summary>Reads an identity; false (and null) when there is none or it is not one this version reads.</summary>
    public static bool TryRead(BinaryReader reader, out BuildIdentity identity)
    {
        identity = null;
        try
        {
            if (reader.BaseStream.Position >= reader.BaseStream.Length || reader.ReadByte() != Format)
            {
                return false;
            }

            BuildIdentity read = new BuildIdentity
            {
                ModVersion = reader.ReadString(),
                ModBuild = reader.ReadString(),
                GameVersion = reader.ReadString(),
                GameBuild = reader.ReadString(),
            };
            int count = reader.ReadInt32();
            if (count < 0 || count > 1000)
            {
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                string key = reader.ReadString();
                string name = reader.ReadString();
                if (key.IndexOf('@') <= 0)
                {
                    return false;
                }

                read.Plugins.Add(new PluginEntry { Key = key, Name = name });
            }

            read.DLCs = (DLCType)reader.ReadInt32() & DLCType.All;
            identity = read;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Why a guest cannot play with this host, in words for the guest ("the host", "you"), or null when it can. Either may
    /// be null: a version of this mod from before the check.
    /// </summary>
    public static string Mismatch(BuildIdentity host, BuildIdentity guest)
    {
        if (host == null)
        {
            return "the host runs an older version of the Multiplayer mod";
        }

        if (guest == null)
        {
            return "you run an older version of the Multiplayer mod";
        }

        List<string> reasons = new List<string>();
        if (host.ModVersion != guest.ModVersion)
        {
            reasons.Add($"the Multiplayer mod differs (the host has {host.ModVersion}, you have {guest.ModVersion})");
        }
        else if (host.ModBuild != guest.ModBuild)
        {
            reasons.Add($"the Multiplayer mod differs (both {host.ModVersion}, but built from different code: the host's {host.ModBuild}, yours {guest.ModBuild})");
        }

        if (host.GameVersion != guest.GameVersion)
        {
            reasons.Add($"the game differs (the host has {host.GameVersion}, you have {guest.GameVersion})");
        }
        else if (host.GameBuild != guest.GameBuild)
        {
            reasons.Add($"the game differs (both {host.GameVersion}, but different builds: the host's {host.GameBuild}, yours {guest.GameBuild})");
        }

        string mods = ModsDiffer(host, guest);
        if (mods != null)
        {
            reasons.Add(mods);
        }

        return reasons.Count == 0 ? null : string.Join("; ", reasons);
    }

    /// <summary>"other mods differ (...)": the mods only one game has, and those both have in different versions; null when equal.</summary>
    private static string ModsDiffer(BuildIdentity host, BuildIdentity guest)
    {
        Dictionary<string, PluginEntry> hosts = host.Plugins.GroupBy(p => p.Guid).ToDictionary(g => g.Key, g => g.First());
        Dictionary<string, PluginEntry> guests = guest.Plugins.GroupBy(p => p.Guid).ToDictionary(g => g.Key, g => g.First());
        List<string> onlyHost = hosts.Keys.Except(guests.Keys).Select(k => hosts[k].ToString()).OrderBy(s => s).ToList();
        List<string> onlyGuest = guests.Keys.Except(hosts.Keys).Select(k => guests[k].ToString()).OrderBy(s => s).ToList();
        List<string> versions = hosts.Keys.Intersect(guests.Keys).Where(k => hosts[k].Version != guests[k].Version)
            .Select(k => $"{hosts[k].Name}: the host's {hosts[k].Version}, yours {guests[k].Version}").OrderBy(s => s).ToList();
        if (onlyHost.Count == 0 && onlyGuest.Count == 0 && versions.Count == 0)
        {
            return null;
        }

        List<string> parts = new List<string>();
        if (onlyHost.Count > 0)
        {
            parts.Add("only the host has " + string.Join(", ", onlyHost));
        }

        if (onlyGuest.Count > 0)
        {
            parts.Add("only you have " + string.Join(", ", onlyGuest));
        }

        if (versions.Count > 0)
        {
            parts.Add("different versions of " + string.Join(", ", versions));
        }

        return "the other mods differ (" + string.Join("; ", parts) + "): everyone in a session needs the same mods";
    }

    public override string ToString() => $"Multiplayer {ModVersion} build {ModBuild}, game {GameVersion} build {GameBuild}, {Plugins.Count} other mod(s), DLC {DlcCover.Describe(DLCs)}";

    public Dictionary<string, object> Report() => new()
    {
        ["modVersion"] = ModVersion,
        ["modBuild"] = ModBuild,
        ["gameVersion"] = GameVersion,
        ["gameBuild"] = GameBuild,
        ["plugins"] = Plugins.Select(p => p.Key + " (" + p.Name + ")").ToList(),
        ["dlcs"] = DlcCover.Describe(DLCs),
    };
}
