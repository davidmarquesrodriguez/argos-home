namespace ArgosHome.Core.Apps;

/// <summary>
/// Readable names for apps. adb cannot read an app's label without pulling and decoding its APK,
/// so common apps are named here and the rest get a name made from their package.
/// </summary>
public static class AppLabels
{
    private static readonly Dictionary<string, string> Known = new(StringComparer.Ordinal)
    {
        ["app.argos.iptv"] = "ARGOS TV",
        ["app.argos.home"] = "Argos Home",
        ["com.netflix.ninja"] = "Netflix",
        ["com.disney.disneyplus"] = "Disney+",
        ["com.amazon.firetv.youtube"] = "YouTube",
        ["com.google.android.youtube.tv"] = "YouTube",
        ["com.amazon.avod"] = "Prime Video",
        ["com.amazon.venezia"] = "Appstore",
        ["tv.twitch.android.viewer"] = "Twitch",
        ["tv.twitch.android.app"] = "Twitch",
        ["com.surfshark.vpnclient.android"] = "Surfshark",
        ["ch.protonvpn.android"] = "Proton VPN",
        ["com.nordvpn.android"] = "NordVPN",
        ["com.expressvpn.vpn"] = "ExpressVPN",
        ["com.antena3.atresplayer.tv"] = "Atresplayer",
        ["tv.accedo.mitele_xdk"] = "Mitele",
        ["com.rtve.androidtv"] = "RTVE Play",
        ["cat.ccma.androidtv.tv3"] = "3Cat",
        ["com.spotify.tv.android"] = "Spotify",
        ["com.wbd.stream"] = "Max",
        ["com.hbo.hbonow"] = "HBO Max",
        ["com.dazn"] = "DAZN",
        ["es.plus.yomvi"] = "Movistar Plus+",
        ["es.movistar.plus"] = "Movistar Plus+",
        ["com.filmin.filmin"] = "Filmin",
        ["com.skyshowtime.skyshowtime.google"] = "SkyShowtime",
        ["tv.pluto.android"] = "Pluto TV",
        ["com.apple.atve.amazon.appletv"] = "Apple TV",
        ["com.crunchyroll.crunchyroid"] = "Crunchyroll",
        ["com.plexapp.android"] = "Plex",
        ["org.xbmc.kodi"] = "Kodi",
        ["org.videolan.vlc"] = "VLC",
        ["com.esaba.downloader"] = "Downloader",
        ["com.tivify.tivify"] = "Tivify",
        ["tv.rakuten.androidtv"] = "Rakuten TV",
        ["com.stremio.one"] = "Stremio",
        ["com.teamsmart.videomanager.tv"] = "SmartTube",
        ["com.liskovsoft.smarttubetv"] = "SmartTube",
    };

    // Parts of a package name that never name the app.
    private static readonly HashSet<string> Filler = new(StringComparer.OrdinalIgnoreCase)
    {
        "com", "org", "net", "tv", "es", "app", "apps", "android", "androidtv", "firetv", "amazon", "client", "mobile", "player", "release", "prod", "free",
    };

    public static string For(string package, string? manifestLabel = null)
    {
        if (Known.TryGetValue(package, out var known)) return known;
        if (!string.IsNullOrWhiteSpace(manifestLabel)) return manifestLabel.Trim();

        // "com.example.coolplayer.tv" -> "Coolplayer"
        var part = package.Split('.')
            .Reverse()
            .Select(p => p.Replace('_', ' ').Trim())
            .FirstOrDefault(p => p.Length > 1 && !Filler.Contains(p)) ?? package;
        return char.ToUpperInvariant(part[0]) + part[1..];
    }
}
