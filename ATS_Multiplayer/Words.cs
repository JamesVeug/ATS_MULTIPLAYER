using ATS_API.Localization;
using Eremite;

namespace ATS_Multiplayer;

/// <summary>
/// The mod's texts, as keys of the game's text service (added through the API's <see cref="LocalizationManager"/>, which
/// puts them into the game's texts for the current language and again at a change of language). English only so far.
/// </summary>
internal static class Words
{
    public static string Card { get; private set; }
    public static string Header { get; private set; }
    public static string NameCaption { get; private set; }
    public static string HostCaption { get; private set; }
    public static string HostDescription { get; private set; }
    public static string Hosting { get; private set; }
    public static string HostButton { get; private set; }
    public static string CloseButton { get; private set; }
    public static string JoinCaption { get; private set; }
    public static string JoinButton { get; private set; }
    public static string NotNow { get; private set; }
    public static string ResultWaiting { get; private set; }
    public static string ResultHostLeaving { get; private set; }
    public static string HostCaptionSteam { get; private set; }
    public static string HostingSteam { get; private set; }
    public static string JoinCaptionSteam { get; private set; }
    public static string PasswordCaption { get; private set; }
    public static string ConnectionCaption { get; private set; }
    public static string ConnectionSteam { get; private set; }
    public static string ConnectionAddress { get; private set; }
    public static string ConnectionNoSteam { get; private set; }
    public static string UseSteamButton { get; private set; }
    public static string UseAddressButton { get; private set; }
    public static string HostCaptionPhoton { get; private set; }
    public static string HostingPhoton { get; private set; }
    public static string JoinCaptionPhoton { get; private set; }
    public static string ConnectionPhoton { get; private set; }
    public static string UsePhotonButton { get; private set; }
    public static string SessionsLinePhoton { get; private set; }
    public static string ListLookingPhoton { get; private set; }
    public static string SessionsCaption { get; private set; }
    public static string AvatarCaption { get; private set; }
    public static string AvatarButton { get; private set; }
    public static string AvatarHeader { get; private set; }
    public static string SessionsLine { get; private set; }
    public static string SessionsLineSteam { get; private set; }
    public static string FindButton { get; private set; }
    public static string ListHeader { get; private set; }
    public static string ListLookingSteam { get; private set; }
    public static string ListLooking { get; private set; }
    public static string ListFound { get; private set; }
    public static string ListNone { get; private set; }
    public static string ListNotNow { get; private set; }
    public static string RefreshButton { get; private set; }
    public static string ListRow { get; private set; }
    public static string ListPassword { get; private set; }
    public static string ListOwn { get; private set; }
    public static string ListFull { get; private set; }
    public static string ListOtherVersion { get; private set; }

    /// <summary>Called in the plugin's Awake: the API adds the texts to the game's with its own, before the menu first loads.</summary>
    public static void Register()
    {
        Card = Add("Card", "Multiplayer");
        Header = Add("Header", "Multiplayer");
        NameCaption = Add("NameCaption", "Your name");
        HostCaption = Add("HostCaption", "Host a session");
        HostDescription = Add("HostDescription", "Others join with this computer's address, port {0}.");
        Hosting = Add("Hosting", "Hosting at {0}. Others join with that address.");
        HostButton = Add("HostButton", "Host");
        CloseButton = Add("CloseButton", "Close");
        JoinCaption = Add("JoinCaption", "Join the host at this address");
        JoinButton = Add("JoinButton", "Join");
        NotNow = Add("NotNow", "Not now: {0}.");
        // E-01, E-02: a guest's result screen, whose buttons are the host's
        ResultWaiting = Add("ResultWaiting", "Waiting for {0}");
        ResultHostLeaving = Add("ResultHostLeaving", "{0} is going back to the world map");
        // N-01, N-02: on Steam a room has a name; a session may have a password on either connection
        HostCaptionSteam = Add("HostCaptionSteam", "Host a room on Steam, named (empty: a random name)");
        HostingSteam = Add("HostingSteam", "Hosting room {0} on Steam. Others join with that name.");
        JoinCaptionSteam = Add("JoinCaptionSteam", "Join a room on Steam by its name");
        PasswordCaption = Add("PasswordCaption", "Password (when you host: asked of the others; empty: none)");
        // N-04: the connection, chosen in the screen
        ConnectionCaption = Add("ConnectionCaption", "How you connect");
        ConnectionSteam = Add("ConnectionSteam", "Steam: rooms by name, and your Steam friends.");
        ConnectionAddress = Add("ConnectionAddress", "The host's address: a local network or an open port.");
        ConnectionNoSteam = Add("ConnectionNoSteam", "The host's address (Steam is not running here).");
        UseSteamButton = Add("UseSteamButton", "Use Steam");
        UseAddressButton = Add("UseAddressButton", "Use address");
        // N-06: Photon, rooms by name in the Photon Region
        HostCaptionPhoton = Add("HostCaptionPhoton", "Host a room on Photon, named (empty: a random name)");
        HostingPhoton = Add("HostingPhoton", "Hosting room {0} on Photon. Others join with that name.");
        JoinCaptionPhoton = Add("JoinCaptionPhoton", "Join a room on Photon by its name");
        ConnectionPhoton = Add("ConnectionPhoton", "Photon: rooms by name, through Photon's servers ({0}).");
        UsePhotonButton = Add("UsePhotonButton", "Use Photon");
        SessionsLinePhoton = Add("SessionsLinePhoton", "Sessions other players host on Photon ({0}).");
        ListLookingPhoton = Add("ListLookingPhoton", "Sessions other players host on Photon ({0}) and list");
        // P-07: the player's avatar
        AvatarCaption = Add("AvatarCaption", "Your name, and your picture: {0}");
        AvatarButton = Add("AvatarButton", "Picture");
        AvatarHeader = Add("AvatarHeader", "Pick your picture: the others see it beside your name");
        // N-05: the open sessions' list
        SessionsCaption = Add("SessionsCaption", "Open sessions");
        SessionsLine = Add("SessionsLine", "Sessions hosted on your local network (port {0}).");
        SessionsLineSteam = Add("SessionsLineSteam", "Sessions other players host on Steam.");
        FindButton = Add("FindButton", "Find");
        ListHeader = Add("ListHeader", "Open sessions");
        ListLookingSteam = Add("ListLookingSteam", "Sessions other players host on Steam and list");
        ListLooking = Add("ListLooking", "Sessions hosted on your local network, port {0}");
        ListFound = Add("ListFound", "{0} found. Pick one to join.");
        ListNone = Add("ListNone", "Looking… none found yet.");
        ListNotNow = Add("ListNotNow", "Cannot look now: {0}.");
        RefreshButton = Add("RefreshButton", "Refresh");
        ListRow = Add("ListRow", "Host: {0}. {1} of {2} players{3}");
        ListPassword = Add("ListPassword", ", with a password");
        ListOwn = Add("ListOwn", ". Your own Steam account's: another account joins it");
        ListFull = Add("ListFull", ". Full");
        ListOtherVersion = Add("ListOtherVersion", ". Another version of the mod ({0})");
    }

    private static string Add(string name, string english) => LocalizationManager.NewString(Plugin.PLUGIN_GUID, "Menu", name, english);

    /// <summary>A text in the game's current language.</summary>
    public static string Get(string key, params object[] args) => args.Length == 0 ? MB.TextsService.GetLocaText(key) : string.Format(MB.TextsService.GetLocaText(key), args);
}
