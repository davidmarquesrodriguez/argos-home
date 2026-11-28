using System.Reflection;
using System.Text.Json;
using ArgosHome.Core.Launcher;

namespace ArgosHome.Windows;

/// <summary>
/// The launcher APK embedded in the exe at build time (android: gradlew :app:exportToWindows).
/// A build without it still runs; the Launcher section then says so.
/// </summary>
internal sealed class EmbeddedLauncher : IBundledLauncher
{
    private const string ApkResource = "launcher.apk";
    private const string InfoResource = "launcher.json";
    private static readonly Assembly Assembly = typeof(EmbeddedLauncher).Assembly;

    public EmbeddedLauncher()
    {
        using var info = Assembly.GetManifestResourceStream(InfoResource);
        if (info is null || Assembly.GetManifestResourceInfo(ApkResource) is null) return;

        using var json = JsonDocument.Parse(info);
        var root = json.RootElement;
        Version = new LauncherVersion(root.GetProperty("versionCode").GetInt64(), root.GetProperty("versionName").GetString());
    }

    public LauncherVersion? Version { get; }

    public async Task<string> ExtractAsync(CancellationToken ct = default)
    {
        var version = Version ?? throw new InvalidOperationException("Esta versión de Argos Home no incluye el launcher.");
        var folder = Path.Combine(Path.GetTempPath(), "ArgosHome");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"argos-home-{version.VersionCode}.apk");

        await using var source = Assembly.GetManifestResourceStream(ApkResource)!;
        // Always rewritten: a file left in %TEMP% is not trusted.
        await using (var target = File.Create(path))
        {
            await source.CopyToAsync(target, ct);
        }
        return path;
    }
}
