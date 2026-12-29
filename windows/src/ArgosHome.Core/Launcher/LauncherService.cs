using ArgosHome.Core.Adb;
using ArgosHome.Core.Jobs;

namespace ArgosHome.Core.Launcher;

public sealed record LauncherVersion(long VersionCode, string? VersionName);

/// <summary>The launcher APK that ships inside this Windows app.</summary>
public interface IBundledLauncher
{
    /// <summary>Null when this build of the app does not carry the APK (for example, a development build).</summary>
    LauncherVersion? Version { get; }

    /// <summary>Writes the APK to a local file and returns its path, for adb to send it.</summary>
    Task<string> ExtractAsync(CancellationToken ct = default);
}

public sealed record LauncherStatus(
    LauncherVersion? Bundled,
    LauncherVersion? Installed,
    bool UpdateAvailable,
    bool HomeButton,
    bool NowPlayingAccess);

/// <summary>Installs Argos Home on the Fire Stick and turns on the Home button and "Lo que suena".</summary>
public sealed class LauncherService(AdbClient adb, IBundledLauncher bundled)
{
    public const string Package = "app.argos.home";
    public const string HomeButtonComponent = "app.argos.home/app.argos.home.home.HomeButtonService";
    public const string MediaListenerComponent = "app.argos.home/app.argos.home.media.MediaListenerService";

    public async Task<LauncherStatus> GetStatusAsync(string serial, CancellationToken ct = default)
    {
        var answers = await adb.ShellAllAsync(serial,
            [
                .. InstalledCommands,
                "settings get secure enabled_accessibility_services",
                "settings get secure accessibility_enabled",
                "settings get secure enabled_notification_listeners",
            ], ct);
        var installed = ParseInstalled(answers[0], answers[1]);
        var services = answers[2].Trim();
        var accessibilityOn = answers[3].Trim() == "1";
        var listeners = answers[4].Trim();

        return new LauncherStatus(
            Bundled: bundled.Version,
            Installed: installed,
            UpdateAvailable: bundled.Version is { } b && (installed is null || b.VersionCode > installed.VersionCode),
            HomeButton: installed is not null && accessibilityOn && SplitComponents(services).Contains(HomeButtonComponent),
            NowPlayingAccess: installed is not null && SplitComponents(listeners).Contains(MediaListenerComponent));
    }

    /// <summary>
    /// Installs or updates the launcher, never over a newer version, then grants what it needs and opens it.
    /// </summary>
    public async Task InstallAsync(string serial, Job job, CancellationToken ct = default)
    {
        var version = bundled.Version ?? throw new InvalidOperationException("Esta versión de Argos Home no incluye el launcher.");
        var installed = await GetInstalledAsync(serial, ct);
        if (installed is not null && installed.VersionCode > version.VersionCode)
        {
            job.Log($"En el Fire Stick ya está la versión {installed.VersionName}, más nueva que la {version.VersionName} que trae esta app. No se toca.", LogKind.Warning);
            job.Finish("Ya tienes una versión más nueva del launcher.");
            return;
        }

        var steps = 5;
        job.Log("Preparando el launcher…");
        var apk = await bundled.ExtractAsync(ct);
        job.SetProgress(1, steps);

        job.Log(installed is null ? "Instalando en el Fire Stick…" : $"Actualizando de la versión {installed.VersionName} a la {version.VersionName}…");
        var result = await adb.InstallAsync(serial, apk, ct);
        if (!result.AllOutput.Contains("Success", StringComparison.OrdinalIgnoreCase))
        {
            job.Log(result.AllOutput.Trim(), LogKind.Error);
            job.Finish(InstallError(result.AllOutput), failed: true);
            return;
        }
        job.Log($"Launcher {version.VersionName} instalado.", LogKind.Ok);
        job.SetProgress(2, steps);

        await adb.ShellAsync(serial, $"cmd notification allow_listener {MediaListenerComponent}", ct);
        job.Log("Permiso para «Lo que suena» concedido.", LogKind.Ok);
        job.SetProgress(3, steps);

        await PrecompileAsync(serial, job, ct);
        job.SetProgress(4, steps);

        if (installed is null)
        {
            // First install: the Home button opens Argos Home from now on. Updates keep the user's choice.
            await SetHomeButtonAsync(serial, true, ct);
            job.Log("El botón Inicio del mando abre ahora Argos Home.", LogKind.Ok);
        }

        // The launcher marks the Fire TV in its list of TV inputs: the HDMI port comes from HDMI-CEC.
        var hdmi = AdbParsers.ParseHdmiPort(await adb.ShellAsync(serial, "dumpsys hdmi_control", ct));
        await adb.ShellAsync(serial, $"am start -n {Package}/.MainActivity" + (hdmi is { } port ? $" --ei fire_tv_hdmi {port}" : ""), ct);
        job.SetProgress(5, steps);
        job.Finish(installed is null ? "Launcher instalado. Ya lo tienes en la tele." : "Launcher actualizado.");
    }

    /// <summary>
    /// On install Fire OS only compiles the parts listed in the profiles of the libraries, not the launcher's own
    /// code. Compiling all of it takes slow frames from about 9 % to 1 % (Fire TV Stick 4K Max). If it fails the
    /// launcher works the same, only less smoothly.
    /// </summary>
    private async Task PrecompileAsync(string serial, Job job, CancellationToken ct)
    {
        job.Log("Preparándolo para que vaya fluido desde el primer momento…");
        try
        {
            var result = await adb.ShellResultAsync(serial, $"cmd package compile -m speed -f {Package}", ct, CompileTimeout);
            if (result.AllOutput.Contains("Success", StringComparison.OrdinalIgnoreCase)) return;
        }
        catch (TimeoutException)
        {
            // Reported below, like any other failure.
        }
        job.Log("No se ha podido preparar por adelantado: Fire OS lo hará solo más adelante.", LogKind.Warning);
    }

    private static readonly TimeSpan CompileTimeout = TimeSpan.FromMinutes(2);

    /// <summary>Adds or removes the Home button service, keeping any other accessibility service the user has.</summary>
    public async Task SetHomeButtonAsync(string serial, bool enabled, CancellationToken ct = default)
    {
        var current = SplitComponents(await GetSecureAsync(serial, "enabled_accessibility_services", ct)).ToList();
        current.RemoveAll(c => c == HomeButtonComponent);
        if (enabled) current.Add(HomeButtonComponent);

        if (current.Count == 0)
        {
            await adb.ShellAsync(serial, "settings delete secure enabled_accessibility_services", ct);
            await adb.ShellAsync(serial, "settings put secure accessibility_enabled 0", ct);
        }
        else
        {
            await adb.ShellAsync(serial, $"settings put secure enabled_accessibility_services {Quote(string.Join(':', current))}", ct);
            await adb.ShellAsync(serial, "settings put secure accessibility_enabled 1", ct);
        }
    }

    private async Task<LauncherVersion?> GetInstalledAsync(string serial, CancellationToken ct)
    {
        var answers = await adb.ShellAllAsync(serial, InstalledCommands, ct);
        return ParseInstalled(answers[0], answers[1]);
    }

    private static readonly string[] InstalledCommands = [$"pm list packages {Package}", $"dumpsys package {Package}"];

    private static LauncherVersion? ParseInstalled(string packages, string dump) =>
        AdbParsers.ParsePackages(packages).Contains(Package) && AdbParsers.ParseVersionCode(dump) is { } code
            ? new LauncherVersion(code, AdbParsers.ParseVersionName(dump))
            : null;

    private async Task<string> GetSecureAsync(string serial, string key, CancellationToken ct) =>
        (await adb.ShellAsync(serial, $"settings get secure {key}", ct)).Trim();

    internal static IReadOnlyList<string> SplitComponents(string value) =>
        value is "" or "null"
            ? []
            : value.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Values come back from the device itself; single quotes keep the shell from reading them.</summary>
    private static string Quote(string value) => "'" + value.Replace("'", "'\\''") + "'";

    private static string InstallError(string output) => output switch
    {
        _ when output.Contains("INSTALL_FAILED_UPDATE_INCOMPATIBLE") =>
            "El launcher del Fire Stick está firmado con otra clave. Desinstálalo desde Ajustes de Fire TV y vuelve a instalar.",
        _ when output.Contains("INSTALL_FAILED_VERSION_DOWNGRADE") => "En el Fire Stick hay una versión más nueva del launcher.",
        _ when output.Contains("INSUFFICIENT_STORAGE") => "No queda espacio en el Fire Stick. Libera espacio y vuelve a probar.",
        _ => "No se ha podido instalar el launcher.",
    };
}
