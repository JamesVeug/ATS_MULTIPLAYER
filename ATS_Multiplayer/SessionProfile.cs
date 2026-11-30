using System;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using Eremite.Controller;
using Eremite.Services;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// How a guest plays the host's world without touching its own saves: a game profile of this mod's, in memory only.
///
/// The game keeps each profile's progress (MetaSave.save), world map (WorldSave.save) and settlement (Save.save) in the
/// profile's folder, and changes profile by destroying the profile's services and loading the menu again
/// (<c>ProfilesService.PerformLogout</c>). A guest writes the host's files into this profile's folder and changes to it the
/// same way, so everything the game shows is read from the host's files by the game's own loading code. The profile is
/// never added to the game's list of profiles (Profiles.save never names it), its folder is outside the game's save folder
/// (Steam's cloud does not take it), and nothing is saved while it is in use (<c>Patches/SessionProfile_Patches</c>). Leaving
/// the session changes back to the player's own profile, which was never written.
/// </summary>
internal static class SessionProfile
{
    /// <summary>The guest's profile. Not in <c>ProfilesService.Manifest</c>.</summary>
    public static readonly ProfileData Profile = new ProfileData { id = "ATS-Multiplayer-Session", name = "Multiplayer" };

    /// <summary>The profile to go back to: the one in use when this game first changed to the session's.</summary>
    public static ProfileData Own { get; private set; }

    /// <summary>A change of profile is running (the menu is loading).</summary>
    public static bool Changing { get; private set; }

    /// <summary>The game is on the session's profile: it shows the host's world, and saves nothing.</summary>
    public static bool Active
    {
        get
        {
            ProfilesService profiles = GameState.Profiles;
            return profiles != null && profiles.Current == Profile;
        }
    }

    /// <summary>Beside the game's save folder, not inside it: Steam's cloud takes everything inside.</summary>
    public static string Folder => Path.Combine(Application.persistentDataPath + " Multiplayer", "Session-" + Configs.PlayerId);

    public static string BackupFolder => Path.Combine(Folder, "Backups");

    /// <summary>Replaces the folder's contents with the host's files (name to contents).</summary>
    public static void WriteFiles(IReadOnlyDictionary<string, byte[]> files)
    {
        string folder = Folder;
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        Directory.CreateDirectory(folder);
        foreach (KeyValuePair<string, byte[]> file in files)
        {
            // A name only: a path from the network never leaves the folder
            string name = Path.GetFileName(file.Key);
            if (string.IsNullOrEmpty(name) || name != file.Key)
            {
                throw new InvalidDataException($"'{file.Key}' is not a plain file name");
            }

            File.WriteAllBytes(Path.Combine(folder, name), file.Value);
        }
    }

    public static void DeleteFiles()
    {
        try
        {
            if (Directory.Exists(Folder))
            {
                Directory.Delete(Folder, recursive: true);
            }
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"Could not remove the session's folder {Folder}: {e.Message}");
        }
    }

    /// <summary>Changes to the session's profile (again, to read new files): the menu loads with the host's progress.</summary>
    public static UniTask<bool> Enter()
    {
        ProfilesService profiles = GameState.Profiles;
        if (profiles != null && profiles.Current != Profile)
        {
            Own = profiles.Current;
        }

        return ChangeTo(Profile);
    }

    /// <summary>Changes back to the player's own profile. True at once when the game is not on the session's.</summary>
    public static async UniTask<bool> Exit()
    {
        // The player's own profile loads with the player's own DLCs
        DlcCover.End();
        if (!Active)
        {
            return true;
        }

        ProfilesService profiles = GameState.Profiles;
        ProfileData own = Own != null && profiles.Manifest.Contains(Own) ? Own : profiles.Manifest[0];
        bool changed = await ChangeTo(own);
        if (changed)
        {
            DeleteFiles();
        }

        return changed;
    }

    /// <summary>
    /// The profile service's own change, without <c>ChangeProfile</c>'s write of the list of profiles. Waits for the menu.
    /// The change is made again if the profile's services already existed when the profile was set: another menu load in
    /// flight made them, and they have read the old profile's progress.
    /// </summary>
    private static async UniTask<bool> ChangeTo(ProfileData profile)
    {
        if (Changing)
        {
            Plugin.Log.LogWarning("A profile change is already running.");
            return false;
        }

        Changing = true;
        try
        {
            ProfilesService profiles = GameState.Profiles;
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                if (!await WaitFor(() => GameState.Current is GameState.Phase.Menu or GameState.Phase.WorldMap, 60f))
                {
                    Plugin.Log.LogError($"Cannot change profile: the game is neither in the menu nor on the world map ({GameState.Current}).");
                    return false;
                }

                bool early = false;
                Plugin.Log.LogInfo($"Changing profile to '{profiles.GetProfileDisplayName(profile)}' ({profiles.GetProfileFolderPath(profile)}), attempt {attempt}.");
                await profiles.PerformLogout(profile, _ => early = MetaController.Instance != null);
                if (!await WaitFor(() => GameState.Current == GameState.Phase.Menu, 90f))
                {
                    Plugin.Log.LogError($"The menu did not come back after the profile change ({GameState.Current}).");
                    return false;
                }

                if (!early)
                {
                    return true;
                }

                Plugin.Log.LogWarning("The profile's services were made before the change (a menu load in flight): changing again.");
            }

            Plugin.Log.LogError("The profile's services kept loading before the change: the game may show the wrong profile's progress.");
            return false;
        }
        catch (Exception e)
        {
            Plugin.Log.LogError($"The profile change failed: {e}");
            return false;
        }
        finally
        {
            Changing = false;
        }
    }

    internal static async UniTask<bool> WaitFor(Func<bool> condition, float seconds)
    {
        float deadline = Time.realtimeSinceStartup + seconds;
        while (!condition())
        {
            if (Time.realtimeSinceStartup > deadline)
            {
                return false;
            }

            await UniTask.Yield();
        }

        return true;
    }
}
