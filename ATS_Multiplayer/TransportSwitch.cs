using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Scripts.DirectLayer;
using RealtimeService.Scripts.HostRelay;
using RealtimeService.Scripts.PhotonService;
using RealtimeService.Scripts.SteamworksNetLayer;
using RealtimeService.Service;
using UnityEngine;

namespace ATS_Multiplayer;

/// <summary>N-04, N-06: the connections a session can run on.</summary>
internal enum Transport
{
    /// <summary>The host's address (the Direct transport).</summary>
    Address,
    /// <summary>Steam: a lobby found by the room's name, Steam's relay between the games (N-01).</summary>
    Steam,
    /// <summary>Photon: a room found by its name on Exit Games' servers in the Photon Region, which relay every packet (N-06).</summary>
    Photon,
}

/// <summary>
/// N-04: the one transport everything else looks up (<c>GetComponentInChildren&lt;IRealtimeLayer&gt;</c> finds this before the
/// layers below it), passing every call to the connection chosen now: Steam (the library's <see cref="SteamService"/>), Photon
/// (the library's <see cref="PhotonService"/>, N-06) or the host's address (<see cref="DirectService"/>). The layers live side by
/// side; the choice changes only out of a session (<see cref="Session.SelectTransport"/>), so a player picks it in the
/// Multiplayer screen without starting the game again.
/// <list type="bullet">
/// <item>Listeners are added to every layer, so whichever is chosen reaches every service. Only the chosen one is ever
/// connected: a change disconnects the other on purpose (no recovery follows a manual disconnection).</item>
/// <item>The player's details and the config go to every layer.</item>
/// <item>Steam's friends (<see cref="IFriendInvites"/>) are always Steam's, whichever is chosen: a friend's invite arrives
/// while the game is set to the address too, and changes it to Steam (<see cref="FriendJoins"/>).</item>
/// </list>
/// </summary>
internal class TransportSwitch : MonoBehaviour, IRealtimeLayer, IFriendInvites
{
    public static TransportSwitch Instance { get; private set; }

    public SteamService SteamLayer { get; private set; }
    public DirectService DirectLayer { get; private set; }
    public PhotonService PhotonLayer { get; private set; }

    /// <summary>The connection in use now.</summary>
    public IRealtimeLayer Active { get; private set; }

    /// <summary>Which connection is in use now.</summary>
    public static Transport InUse => Instance == null ? Transport.Address
        : Instance.Active == (IRealtimeLayer)Instance.SteamLayer ? Transport.Steam
        : Instance.Active == (IRealtimeLayer)Instance.PhotonLayer ? Transport.Photon
        : Transport.Address;

    /// <summary>The connection in use now is Steam.</summary>
    public static bool UsingSteam => InUse == Transport.Steam;

    /// <summary>The connection in use now is Photon (N-06).</summary>
    public static bool UsingPhoton => InUse == Transport.Photon;

    /// <summary>The connection in use now finds a room by its name (Steam, Photon), not by the host's address.</summary>
    public static bool ByRoomName => InUse != Transport.Address;

    /// <summary>N-06: Photon can be used: the mod has a Photon app's id (built in, or the setting's).</summary>
    public static bool PhotonAvailable => !string.IsNullOrEmpty(Configs.PhotonAppId);

    private IRealtimeLayer[] m_Layers;

    /// <summary>The Photon app's id last given to the layer while it was not connected (<see cref="FollowPhotonSettings"/>).</summary>
    private string m_PhotonAppConnected;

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

        // N-06: Photon's layer (with Photon's ConnectionHandler beside it, which the layer requires); connected only when chosen
        GameObject photon = new GameObject("PhotonService");
        photon.transform.SetParent(root.transform, false);
        transport.PhotonLayer = photon.AddComponent<PhotonService>();
        // Photon's round trip (to its server) reaches the others only when this asks the layer to publish it, once a second in a
        // room; the relay layers publish theirs themselves. Without it the players panel and menu showed no ping on Photon.
        photon.AddComponent<PhotonPingServer>();

        transport.m_Layers = new IRealtimeLayer[] { transport.SteamLayer, transport.DirectLayer, transport.PhotonLayer };

        // The address until Steam is seen running (the game starts Steam a moment after the mods load) or Photon is chosen
        transport.Active = transport.DirectLayer;
        return transport;
    }

    private void Awake()
    {
        Instance = this;
    }

    /// <summary>The layer of a connection.</summary>
    public IRealtimeLayer Layer(Transport transport) => transport switch
    {
        Transport.Steam => SteamLayer,
        Transport.Photon => PhotonLayer,
        _ => DirectLayer,
    };

    /// <summary>
    /// Makes <paramref name="transport"/> the connection in use. Only out of a room, with nothing under way (the caller's check:
    /// <see cref="Session.SelectTransport"/>); false when it cannot change now.
    /// </summary>
    public async UniTask<bool> Select(Transport transport)
    {
        IRealtimeLayer wanted = Layer(transport);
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
            IRealtimeLayer old = Active;
            if (old.IsConnected)
            {
                await old.Disconnect(); // a manual disconnection: the connection controller starts no recovery
            }

            Active = wanted;
            Plugin.Log.LogInfo("[Session] Connection: " + (transport switch { Transport.Steam => "Steam.", Transport.Photon => "Photon.", _ => "the host's address." }));
            return true;
        }
        finally
        {
            m_Switching = false;
        }
    }

    /// <summary>
    /// N-06: Photon, connected out of a room to another region or app than the settings now ask for, is disconnected so that its
    /// next connection (a host, a join, the list) goes where they say: Photon reads both only as it connects.
    /// </summary>
    public async UniTask FollowPhotonSettings()
    {
        PhotonService photon = PhotonLayer;
        if (photon == null || !photon.IsConnected || photon.HasJoinedRoom || m_Switching)
        {
            return;
        }

        string region = photon.ConnectedRegion ?? "";
        string wantedRegion = Configs.PhotonRegionCode;
        bool sameRegion = region.Split('/')[0].Equals(wantedRegion, System.StringComparison.OrdinalIgnoreCase);
        bool sameApp = m_PhotonAppConnected == null || m_PhotonAppConnected == Configs.PhotonAppId;
        if (sameRegion && sameApp)
        {
            return;
        }

        Plugin.Log.LogInfo($"[Session] Photon: connected to {region}, the settings ask for {wantedRegion}{(sameApp ? "" : " in another app")}: reconnecting.");
        await photon.Disconnect();
        m_PhotonAppConnected = Configs.PhotonAppId; // its next connection's (the config has it: Session.ApplyConfig)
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
        foreach (IRealtimeLayer layer in m_Layers)
        {
            layer.SetLocalPlayerDetails(properties);
        }
    }

    public void SetConfig(RealtimeConfig config)
    {
        foreach (IRealtimeLayer layer in m_Layers)
        {
            layer.SetConfig(config);
        }

        // The app Photon connects with is the config's as it connects: remembered while it is not connected
        if (config != null && !PhotonLayer.IsConnected)
        {
            m_PhotonAppConnected = config.AppId;
        }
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
        foreach (IRealtimeLayer layer in m_Layers)
        {
            layer.AddOnReceivePacketListener(listener);
        }
    }

    public void RemoveOnReceivePacketListener(IRealtimePacketListener listener)
    {
        foreach (IRealtimeLayer layer in m_Layers)
        {
            layer.RemoveOnReceivePacketListener(listener);
        }
    }

    public void AddOnPlayerChangedListener(IPlayerChangedListener listener)
    {
        foreach (IRealtimeLayer layer in m_Layers)
        {
            layer.AddOnPlayerChangedListener(listener);
        }
    }

    public void RemoveOnPlayerChangedListener(IPlayerChangedListener listener)
    {
        foreach (IRealtimeLayer layer in m_Layers)
        {
            layer.RemoveOnPlayerChangedListener(listener);
        }
    }

    public void AddOnConnectionChangedListener(IRealtimeConnectionChangedListener listener)
    {
        foreach (IRealtimeLayer layer in m_Layers)
        {
            layer.AddOnConnectionChangedListener(listener);
        }
    }

    public void RemoveOnConnectionChangedListener(IRealtimeConnectionChangedListener listener)
    {
        foreach (IRealtimeLayer layer in m_Layers)
        {
            layer.RemoveOnConnectionChangedListener(listener);
        }
    }

    public void AddOnNetworkObjectChangeListener(IRealtimeObjectUpdateListener listener)
    {
        foreach (IRealtimeLayer layer in m_Layers)
        {
            layer.AddOnNetworkObjectChangeListener(listener);
        }
    }

    public void RemoveOnNetworkObjectChangeListener(IRealtimeObjectUpdateListener listener)
    {
        foreach (IRealtimeLayer layer in m_Layers)
        {
            layer.RemoveOnNetworkObjectChangeListener(listener);
        }
    }

    public void AddOnRoomChangedListener(IRoomChangedListener listener)
    {
        foreach (IRealtimeLayer layer in m_Layers)
        {
            layer.AddOnRoomChangedListener(listener);
        }
    }

    public void RemoveOnRoomChangedListener(IRoomChangedListener listener)
    {
        foreach (IRealtimeLayer layer in m_Layers)
        {
            layer.RemoveOnRoomChangedListener(listener);
        }
    }

    public void Log(string message) => Active.Log(message);
    public void LogWarning(string message) => Active.LogWarning(message);
    public void LogError(string message) => Active.LogError(message);
}
