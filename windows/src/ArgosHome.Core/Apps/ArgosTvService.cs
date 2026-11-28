using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArgosHome.Core.Adb;
using ArgosHome.Core.Jobs;

namespace ArgosHome.Core.Apps;

public sealed record ArgosTvRelease(string Version, string DownloadUrl, long Size);

public sealed record ArgosTvStatus(string? Installed, string? Latest, bool CanInstall, bool InstalledIsNewer, string? Error);

/// <summary>
/// Installs ARGOS TV from its public releases. It never replaces an equal or newer version:
/// the user may be running a test build.
/// </summary>
public sealed partial class ArgosTvService(AdbClient adb, HttpClient http, TimeProvider time)
{
    public const string Package = "app.argos.iptv";
    public const string LatestUrl = "https://api.github.com/repos/davidmarquesrodriguez/argos-tv-releases/releases/latest";
    /// <summary>TVs run the 32-bit build, like argostv.es/d/tv.</summary>
    public const string TvAsset = "ARGOS-TV-android-armeabi-v7a.apk";

    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(10);
    private (ArgosTvRelease Release, DateTimeOffset At)? _cache;

    public async Task<ArgosTvStatus> GetStatusAsync(string serial, CancellationToken ct = default)
    {
        var installed = await GetInstalledVersionAsync(serial, ct);
        ArgosTvRelease? latest = null;
        string? error = null;
        try
        {
            latest = await GetLatestAsync(ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            error = "No se puede consultar la última versión de ARGOS TV. Comprueba la conexión a internet del PC.";
        }

        var newer = installed is not null && latest is not null && Compare(installed, latest.Version) >= 0;
        return new ArgosTvStatus(installed, latest?.Version, latest is not null && !newer, newer, error);
    }

    public async Task InstallAsync(string serial, Job job, CancellationToken ct = default)
    {
        var latest = await GetLatestAsync(ct);
        var installed = await GetInstalledVersionAsync(serial, ct);
        if (installed is not null && Compare(installed, latest.Version) >= 0)
        {
            job.Log($"En el Fire Stick ya está la versión {installed}; la publicada es la {latest.Version}. No se toca.", LogKind.Ok);
            job.Finish("Ya tienes ARGOS TV al día.");
            return;
        }

        var folder = Path.Combine(Path.GetTempPath(), "ArgosHome");
        Directory.CreateDirectory(folder);
        var apk = Path.Combine(folder, $"argos-tv-{latest.Version}.apk");

        job.Log($"Descargando ARGOS TV {latest.Version} de argostv.es…");
        using (var response = await http.GetAsync(latest.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? latest.Size;
            await using var source = await response.Content.ReadAsStreamAsync(ct);
            await using var target = File.Create(apk);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                // Downloading is the first 70 % of the bar; installing, the rest.
                job.SetProgress((int)(done * 70 / Math.Max(total, 1)), 100);
            }
        }
        job.Log("Descargada.", LogKind.Ok);

        job.Log(installed is null ? "Instalando en el Fire Stick…" : $"Actualizando de la {installed} a la {latest.Version}…");
        var result = await adb.InstallAsync(serial, apk, ct);
        File.Delete(apk);
        if (!result.AllOutput.Contains("Success", StringComparison.OrdinalIgnoreCase))
        {
            job.Log(result.AllOutput.Trim(), LogKind.Error);
            job.Finish(result.AllOutput.Contains("UPDATE_INCOMPATIBLE")
                ? "La ARGOS TV del Fire Stick está firmada de otra forma. Desinstálala y vuelve a probar."
                : "No se ha podido instalar ARGOS TV.", failed: true);
            return;
        }
        job.Log($"ARGOS TV {latest.Version} instalada.", LogKind.Ok);
        job.Finish(installed is null ? "ARGOS TV instalada. Ya la tienes en tus favoritas." : "ARGOS TV actualizada.");
    }

    private async Task<string?> GetInstalledVersionAsync(string serial, CancellationToken ct)
    {
        var packages = AdbParsers.ParsePackages(await adb.ShellAsync(serial, $"pm list packages {Package}", ct));
        if (!packages.Contains(Package)) return null;
        return AdbParsers.ParseVersionName(await adb.ShellAsync(serial, $"dumpsys package {Package}", ct)) ?? "?";
    }

    private async Task<ArgosTvRelease> GetLatestAsync(CancellationToken ct)
    {
        if (_cache is { } c && time.GetUtcNow() - c.At < CacheFor) return c.Release;

        using var request = new HttpRequestMessage(HttpMethod.Get, LatestUrl);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("ArgosHome", "1.0"));
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);

        var tag = json.RootElement.GetProperty("tag_name").GetString() ?? throw new InvalidOperationException("Release sin versión.");
        foreach (var asset in json.RootElement.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != TvAsset) continue;
            var release = new ArgosTvRelease(tag.TrimStart('v', 'V'), asset.GetProperty("browser_download_url").GetString()!, asset.GetProperty("size").GetInt64());
            // Only GitHub's own download host is accepted.
            if (!release.DownloadUrl.StartsWith("https://github.com/davidmarquesrodriguez/argos-tv-releases/", StringComparison.Ordinal))
                throw new InvalidOperationException("Dirección de descarga inesperada.");
            _cache = (release, time.GetUtcNow());
            return release;
        }
        throw new InvalidOperationException("La última versión no tiene el APK para la tele.");
    }

    /// <summary>Compares "1.14.0" with "1.13.0-beta": numbers only, missing parts count as 0.</summary>
    public static int Compare(string a, string b)
    {
        var x = Numbers(a);
        var y = Numbers(b);
        for (var i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            var d = (i < x.Length ? x[i] : 0).CompareTo(i < y.Length ? y[i] : 0);
            if (d != 0) return d;
        }
        return 0;
    }

    private static long[] Numbers(string version)
    {
        var core = LeadingVersion().Match(version).Value;
        return core.Split('.', StringSplitOptions.RemoveEmptyEntries).Select(p => long.TryParse(p, out var n) ? n : 0).ToArray();
    }

    [GeneratedRegex(@"^[\d.]+")]
    private static partial Regex LeadingVersion();
}
