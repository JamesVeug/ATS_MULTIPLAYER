using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Scripts.DirectLayer;
using RealtimeService.Scripts.HostRelay;
using RealtimeService.Scripts.SteamworksNetLayer;
using RealtimeService.Service;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>
/// N-04: the one transport everything else looks up (<c>GetComponentInChildren&lt;IRealtimeLayer&gt;</c> finds this before the
/// two below it), passing every call to the connection chosen now: Steam (the library's <see cref="SteamService"/>) or the host's
/// address (<see cref="DirectService"/>). Both layers live side by side; the choice changes only out of a session
/// (<see cref="Session.SelectTransport"/>), so a player picks it in the Multiplayer screen without starting the game again.
/// <list type="bullet">
/// <item>Listeners are added to both layers, so whichever is chosen reaches every service. Only the chosen one is ever
/// connected: a change disconnects the other on purpose (no recovery follows a manual disconnection).</item>
/// <item>The player's details and the config go to both.</item>
/// <item>Steam's friends (<see cref="IFriendInvites"/>) are always Steam's, whichever is chosen: a friend's invite arrives
/// while the game is set to the address too, and changes it to Steam (<see cref="FriendJoins"/>).</item>
/// </list>
/// </summary>
internal class TransportSwitch : MonoBehaviour, IRealtimeLayer, IFriendInvites
{
    public static TransportSwitch Instance { get; private set; }

    public SteamService SteamLayer { get; private set; }
    public DirectService DirectLayer { get; private set; }

    /// <summary>The connection in use now.</summary>
    public HostRelayService Active { get; private set; }

    /// <summary>The connection in use now is Steam.</summary>
    public static bool UsingSteam => Instance != null && Instance.Active == Instance.SteamLayer;

    /// <summary>Steam runs in this game (a copy started on Steam).</summary>
    public static bool SteamRunning => SteamService.SteamRunning;

    /// <summary>
    /// The game's <c>SteamManager</c> was made (only a copy started on Steam makes it: the game's platform service) and its Steam
    /// start succeeded. Never <c>SteamManager.Initialized</c>: its getter makes a manager when there is none, which on a copy
    /// from another store fails to find Steam and quits the game.
    /// </summary>
    private static bool GameStartedSteam() => SteamManager.s_instance != null && SteamManager.s_instance.m_bInitialized;

    /// <summary>The start of this mod's keys in a Steam lobby's data (ats_mp_room, ats_mp_listed...).</summary>
    private const string LobbyKeyPrefix = "ats_mp_";

    private bool m_Switching;

    /// <summary>Made first under the realtime manager's object, before every component that looks the transport up.</summary>
    public static TransportSwitch Create(Transform parent)
    {
        GameObject root = new GameObject("Transport");
        root.transform.SetParent(parent, false);
        TransportSwitch transport = root.AddComponent<TransportSwitch>();

        // The library's Steam layer asks this game whether Steam runs, and writes this mod's lobby keys
        SteamService.SteamStarted = GameStartedSteam;
        GameObject steam = new GameObject("SteamService");
        steam.transform.SetParent(root.transform, false);
        transport.SteamLayer = steam.AddComponent<SteamService>();
        transport.SteamLayer.LobbyKeyPrefix = LobbyKeyPrefix;

        GameObject direct = new GameObject("DirectService");
        direct.transform.SetParent(root.transform, false);
        transport.DirectLayer = direct.AddComponent<DirectService>();

        // The address until Steam is seen running (the game starts Steam a moment after the mods load)
        transport.Active = transport.DirectLayer;
        return transport;
    }

    private void Awake()
    {
        Instance = this;
    }

    /// <summary>
    /// Makes <paramref name="steam"/>'s connection the one in use. Only out of a room, with nothing under way (the caller's
    /// check: <see cref="Session.SelectTransport"/>); false when it cannot change now.
    /// </summary>
    public async UniTask<bool> Select(bool steam)
    {
        HostRelayService wanted = steam ? SteamLayer : DirectLayer;
        if (wanted == Active)
        {
            return true;
        }

        if (m_Switching || Active.HasJoinedRoom || wanted.HasJoinedRoom)
        {
            return false;
        }

        m_Switching = true;
        try
        {
            HostRelayService old = Active;
            if (old.IsConnected)
            {
                await old.Disconnect(); // a manual disconnection: the connection controller starts no recovery
            }

            Active = wanted;
            Plugin.Log.LogInfo("[Session] Connection: " + (steam ? "Steam." : "the host's address."));
            return true;
        }
        finally
        {
            m_Switching = false;
        }
    }

    // ---- IFriendInvites: always Steam's ----

    public bool CanInviteFriends => UsingSteam && SteamLayer.CanInviteFriends;

    public bool OpenInviteDialog() => UsingSteam && SteamLayer.OpenInviteDialog();

    public FriendJoinRequest TakeJoinRequest() => SteamLayer.TakeJoinRequest();

    // ---- IRealtimeLayer: the chosen connection's ----

    public int InstanceID => Active.InstanceID;
    public bool IsConnected => Active.IsConnected;
    public bool LocalPlayerIsHost => Active.LocalPlayerIsHost;
    public int LocalPlayerActorID => Active.LocalPlayerActorID;
    public IRoom CurrentRoom => Active.CurrentRoom;
    public bool HasJoinedRoom => Active.HasJoinedRoom;
    public List<IPlayer> ActivePlayers => Active.ActivePlayers;

    public void SetRoomProperties(IRealtimeRoomProperties properties) => Active.SetRoomProperties(properties);

    public void SetLocalPlayerDetails(IRealtimePlayerProperties properties)
    {
        SteamLayer.SetLocalPlayerDetails(properties);
        DirectLayer.SetLocalPlayerDetails(properties);
    }

    public void SetConfig(RealtimeConfig config)
    {
        SteamLayer.SetConfig(config);
        DirectLayer.SetConfig(config);
    }

    public IPlayer GetLocalPlayer() => Active.GetLocalPlayer();
    public IPlayer GetHostPlayer() => Active.GetHostPlayer();
    public IPlayer GetPlayerByActorID(int actorID) => Active.GetPlayerByActorID(actorID);
    public IPlayer GetPlayerByUniqueID(int playerUniqueID) => Active.GetPlayerByUniqueID(playerUniqueID);

    public UniTask<Result> ConnectToServer() => Active.ConnectToServer();
    public UniTask<Result> Disconnect() => Active.Disconnect();
    public UniTask<Result> CreateRoom(string roomName = null) => Active.CreateRoom(roomName);
    public UniTask<Result> JoinRoom(string roomName, bool createIfNotExists = false) => Active.JoinRoom(roomName, createIfNotExists);
    public UniTask<Result> JoinRandomRoom() => Active.JoinRandomRoom();
    public UniTask<Result> LeaveRoom(bool becomeInactive = false) => Active.LeaveRoom(becomeInactive);

    public void SendCustomPacket(PacketCodes code, byte[] data, int actorID, int sequenceID = 0, int originallyFromActorID = 0)
        => Active.SendCustomPacket(code, data, actorID, sequenceID, originallyFromActorID);

    public void SendCustomPacket(PacketCodes code, byte[] data, int[] actorIDs, int sequenceID = 0, int originallyFromActorID = 0)
        => Active.SendCustomPacket(code, data, actorIDs, sequenceID, originallyFromActorID);

    public void BroadcastPacket(PacketCodes code, byte[] data, bool includeLocalPlayer, int sequenceID, int originallyFromActorID = 0)
        => Active.BroadcastPacket(code, data, includeLocalPlayer, sequenceID, originallyFromActorID);

    public void SendUnreliablePacket(PacketCodes code, byte[] data, int[] actorIDs, int originallyFromActorID = 0)
        => Active.SendUnreliablePacket(code, data, actorIDs, originallyFromActorID);

    public void AddOnReceivePacketListener(IRealtimePacketListener listener)
    {
        SteamLayer.AddOnReceivePacketListener(listener);
        DirectLayer.AddOnReceivePacketListener(listener);
    }

    public void RemoveOnReceivePacketListener(IRealtimePacketListener listener)
    {
        SteamLayer.RemoveOnReceivePacketListener(listener);
        DirectLayer.RemoveOnReceivePacketListener(listener);
    }

    public void AddOnPlayerChangedListener(IPlayerChangedListener listener)
    {
        SteamLayer.AddOnPlayerChangedListener(listener);
        DirectLayer.AddOnPlayerChangedListener(listener);
    }

    public void RemoveOnPlayerChangedListener(IPlayerChangedListener listener)
    {
        SteamLayer.RemoveOnPlayerChangedListener(listener);
        DirectLayer.RemoveOnPlayerChangedListener(listener);
    }

    public void AddOnConnectionChangedListener(IRealtimeConnectionChangedListener listener)
    {
        SteamLayer.AddOnConnectionChangedListener(listener);
        DirectLayer.AddOnConnectionChangedListener(listener);
    }

    public void RemoveOnConnectionChangedListener(IRealtimeConnectionChangedListener listener)
    {
        SteamLayer.RemoveOnConnectionChangedListener(listener);
        DirectLayer.RemoveOnConnectionChangedListener(listener);
    }

    public void AddOnNetworkObjectChangeListener(IRealtimeObjectUpdateListener listener)
    {
        SteamLayer.AddOnNetworkObjectChangeListener(listener);
        DirectLayer.AddOnNetworkObjectChangeListener(listener);
    }

    public void RemoveOnNetworkObjectChangeListener(IRealtimeObjectUpdateListener listener)
    {
        SteamLayer.RemoveOnNetworkObjectChangeListener(listener);
        DirectLayer.RemoveOnNetworkObjectChangeListener(listener);
    }

    public void AddOnRoomChangedListener(IRoomChangedListener listener)
    {
        SteamLayer.AddOnRoomChangedListener(listener);
        DirectLayer.AddOnRoomChangedListener(listener);
    }

    public void RemoveOnRoomChangedListener(IRoomChangedListener listener)
    {
        SteamLayer.RemoveOnRoomChangedListener(listener);
        DirectLayer.RemoveOnRoomChangedListener(listener);
    }

    public void Log(string message) => Active.Log(message);
    public void LogWarning(string message) => Active.LogWarning(message);
    public void LogError(string message) => Active.LogError(message);
}
