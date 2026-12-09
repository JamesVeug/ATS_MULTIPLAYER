using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using RealtimeService.Scripts;

namespace ATS_Multiplayer;

/// <summary>
/// N-05: the open sessions, through the shared room list (<see cref="IRoomBrowser"/>) of the connection in use: on Steam
/// every listed lobby of this mod (the library's <c>SteamService.Browsing.cs</c>), on Photon every visible room of the Photon
/// Region's lobby (<c>PhotonService.Browsing.cs</c>, N-06), on the address the hosts of the local network that
/// answer on the port (the Direct transport's broadcast). A host lists its session with the setting List My Session, with
/// its name, whether it has a password and the mod's version; this mod's rooms are told from other games' on the same
/// transport by their "game" value.
/// </summary>
internal static class SessionList
{
    private const string GameKey = "game";
    private const string GameValue = "ats";

    /// <summary>One open session as the list shows it.</summary>
    public sealed class Entry
    {
        /// <summary>What a join takes: the Steam room's name, or the host's address.</summary>
        public string Room;
        public string Host;
        public int Players;
        public int MaxPlayers;
        public bool Password;
        public bool Own;
        public string Version;

        /// <summary>P-07: the host's avatar (a key of <see cref="Avatars"/>), or none.</summary>
        public string Avatar;

        public bool OtherVersion => Version != Plugin.PLUGIN_VERSION;

        public bool Joinable => !Own && !OtherVersion && (MaxPlayers <= 0 || Players < MaxPlayers);
    }

    private static IRoomBrowser Browser => TransportSwitch.Instance?.Active as IRoomBrowser;

    /// <summary>The list is being kept up to date.</summary>
    public static bool Browsing => Browser?.IsBrowsing == true;

    public static string LastError { get; private set; } = "";

    /// <summary>The host, before it makes its room: how its room is listed.</summary>
    public static void ListHostedRoom()
    {
        HostedRoomListing listing = new HostedRoomListing { Public = Configs.ListSession };
        listing.Properties[GameKey] = GameValue;
        listing.Properties["host"] = Configs.PlayerName;
        listing.Properties["password"] = Configs.RoomPassword.Length > 0 ? "1" : "0";
        listing.Properties["version"] = Plugin.PLUGIN_VERSION;
        // P-07: the host's avatar beside its name in the others' list
        listing.Properties["avatar"] = Avatars.Local(1) ?? ""; // the host is actor 1 in the relay
        Browser?.SetHostedRoomListing(listing);
    }

    /// <summary>Starts keeping the list, out of a session, on the connection the Connection setting asks for.</summary>
    public static async UniTask<Result> Start()
    {
        Session session = Session.Instance;
        string why = session == null ? "the mod has not started" : session.WhyNot(hosting: false);
        if (why != null)
        {
            LastError = why;
            return Result.Failure(-1, why);
        }

        await session.SelectTransport();
        // The port the local network's hosts are asked on is the Port setting, which reaches the transport here
        session.ApplyConfig();
        await TransportSwitch.Instance.FollowPhotonSettings(); // N-06: the Photon Region's list, as set now
        IRoomBrowser browser = Browser;
        if (browser == null)
        {
            LastError = "this connection has no list of sessions";
            return Result.Failure(-1, LastError);
        }

        if (!TransportSwitch.Instance.Active.IsConnected)
        {
            Result connected = await TransportSwitch.Instance.Active.ConnectToServer();
            if (!connected)
            {
                LastError = connected.Message;
                return connected;
            }
        }

        Result result = await browser.StartBrowsing();
        LastError = result ? "" : result.Message;
        return result;
    }

    public static void Stop() => Browser?.StopBrowsing();

    /// <summary>This mod's open sessions seen, the joinable first, then by name.</summary>
    public static List<Entry> Rooms()
    {
        IRoomBrowser browser = Browser;
        if (browser == null || !browser.IsBrowsing)
        {
            return new List<Entry>();
        }

        return browser.GetListedRooms()
            .Where(r => r.Get(GameKey) == GameValue && r.IsOpen)
            .Select(r => new Entry
            {
                Room = r.Name,
                Host = r.Get("host") ?? "?",
                Players = r.PlayerCount,
                MaxPlayers = r.MaxPlayers,
                Password = r.Get("password") == "1",
                Own = r.Get("own") == "1",
                Version = r.Get("version") ?? "?",
                Avatar = r.Get("avatar"),
            })
            .OrderBy(e => e.Joinable ? 0 : 1).ThenBy(e => e.Host).ThenBy(e => e.Room)
            .ToList();
    }

    public static Dictionary<string, object> Report() => new()
    {
        ["browsing"] = Browsing,
        ["connection"] = Configs.ConnectionName(TransportSwitch.InUse),
        ["listMySession"] = Configs.ListSession,
        ["hostedListed"] = Browser?.CurrentRoomListed,
        ["lastError"] = LastError,
        ["rooms"] = Rooms().Select(e => new Dictionary<string, object>
        {
            ["room"] = e.Room, ["host"] = e.Host, ["players"] = e.Players, ["maxPlayers"] = e.MaxPlayers,
            ["password"] = e.Password, ["own"] = e.Own, ["version"] = e.Version, ["joinable"] = e.Joinable, ["avatar"] = e.Avatar,
        }).ToList(),
        ["popup"] = MenuDoor.Instance?.ListPopup?.Report(),
    };
}
