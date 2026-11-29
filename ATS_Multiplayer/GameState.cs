using System;
using Eremite.Controller;
using Eremite.Services;
using UniRx;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ATS_Multiplayer;

/// <summary>
/// Where the game is: starting, loading, in the main menu, on the world map or in a settlement. The game's scene loads
/// can overlap (a menu reload in flight while the menu already looks ready), so the loads are counted and a phase is
/// only reported once they have settled.
/// </summary>
internal static class GameState
{
    public enum Phase
    {
        Starting,
        Loading,
        Menu,
        WorldMap,
        Game,
        Other,
    }

    private static MainController s_Watched;
    private static int s_LoadsStarted;
    private static int s_LoadsFinished;
    private static float s_LastLoadEvent = -100f;

    public static MainController Main => MainController.Instance as MainController;

    public static bool AppReady => Main != null && Main.AppServices != null && Main.AppServices.Loaded;

    public static bool MetaReady => MetaController.Instance != null && MetaController.Instance.MetaServices != null && MetaController.Instance.MetaServices.Loaded;

    public static bool WorldReady => WorldController.Instance != null && WorldController.Instance.WorldServices != null && WorldController.Instance.WorldServices.Loaded;

    public static ProfilesService Profiles => Main?.AppServices?.ProfilesService as ProfilesService;

    public static IMetaServices Meta => MetaReady ? MetaController.Instance.MetaServices : null;

    /// <summary>Called every frame: subscribes to the main controller's scene load events as soon as it exists.</summary>
    public static void Watch()
    {
        MainController main = Main;
        if (main != null && main != s_Watched)
        {
            s_Watched = main;
            s_LoadsStarted = 0;
            s_LoadsFinished = 0;
            main.OnSceneLoadingStarted.Subscribe(_ =>
            {
                s_LoadsStarted++;
                s_LastLoadEvent = Time.realtimeSinceStartup;
            });
            main.OnSceneLoadingFinished.Subscribe(_ =>
            {
                s_LoadsFinished++;
                s_LastLoadEvent = Time.realtimeSinceStartup;
            });
        }

        // A load that never reports its end (cancelled, or it threw) must not leave the game looking busy for good
        if (s_LoadsStarted > s_LoadsFinished && Time.realtimeSinceStartup - s_LastLoadEvent > 120f)
        {
            Plugin.Log.LogWarning($"{s_LoadsStarted - s_LoadsFinished} scene load(s) never finished: no longer counted");
            s_LoadsFinished = s_LoadsStarted;
        }
    }

    public static int SceneLoadsInFlight => Mathf.Max(0, s_LoadsStarted - s_LoadsFinished);

    /// <summary>No scene load in flight, and none ended in the last second (a load fades the loading screen out after its end).</summary>
    public static bool SceneLoadsSettled => SceneLoadsInFlight == 0 && Time.realtimeSinceStartup - s_LastLoadEvent > 1f;

    public static bool LoadingScreenUp
    {
        get
        {
            MainController main = Main;
            return main != null && main.refs != null && main.refs.loadingScreen != null && main.refs.loadingScreen.IsLocked();
        }
    }

    public static Phase Current
    {
        get
        {
            if (!AppReady)
            {
                return Phase.Starting;
            }

            int scene = SceneManager.GetActiveScene().buildIndex;
            if (LoadingScreenUp || scene == 2 || !SceneLoadsSettled)
            {
                return Phase.Loading;
            }

            switch (scene)
            {
                case Scenes.GameIndex:
                    return GameController.IsGameActive && GameController.Instance != null && GameController.Instance.GameServices != null && GameController.Instance.GameServices.Loaded
                        ? Phase.Game
                        : Phase.Loading;
                case Scenes.MenuIndex:
                    return MetaReady ? Phase.Menu : Phase.Loading;
                case Scenes.WorldMapIndex:
                    return MetaReady && WorldReady ? Phase.WorldMap : Phase.Loading;
                default:
                    return Phase.Other;
            }
        }
    }

    /// <summary>A phase by its name on the wire and in the status.</summary>
    public static string Name(Phase phase) => phase.ToString();

    public static Phase Parse(byte value) => Enum.IsDefined(typeof(Phase), (int)value) ? (Phase)value : Phase.Other;
}
