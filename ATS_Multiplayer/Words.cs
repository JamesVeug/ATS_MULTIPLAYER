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
    }

    private static string Add(string name, string english) => LocalizationManager.NewString(Plugin.PLUGIN_GUID, "Menu", name, english);

    /// <summary>A text in the game's current language.</summary>
    public static string Get(string key, params object[] args) => args.Length == 0 ? MB.TextsService.GetLocaText(key) : string.Format(MB.TextsService.GetLocaText(key), args);
}
