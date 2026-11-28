using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArgosHome.Core.Adb;
using ArgosHome.Core.Jobs;
using ArgosHome.Core.Launcher;

namespace ArgosHome.Core.Apps;

/// <summary>An app the user installed (not part of Fire OS).</summary>
public sealed record UserApp(string Package, string Label, string? VersionName, long? VersionCode, long? SizeBytes);

public enum ApkVerdict
{
    /// <summary>The app is not on the Fire Stick: it will be installed.</summary>
    Install,
    /// <summary>The APK is newer than the installed app: it will be updated, keeping its data.</summary>
    Update,
    /// <summary>The Fire Stick already has this exact version.</summary>
    SameVersion,
    /// <summary>The Fire Stick has a newer version: installing would downgrade it, so it is refused.</summary>
    Older,
    /// <summary>It is Argos Home itself, which is installed from the Launcher section.</summary>
    IsLauncher,
    /// <summary>The APK only has native code for processors the Fire Stick does not have.</summary>
    WrongProcessor,
    /// <summary>The APK needs a newer Android than the Fire Stick runs.</summary>
    AndroidTooOld,
}

/// <summary>What the page shows before installing an APK.</summary>
public sealed record ApkCheck(
    string Token,
    string FileName,
    string Package,
    string Label,
    string? VersionName,
    long VersionCode,
    string? InstalledVersionName,
    long? InstalledVersionCode,
    ApkVerdict Verdict,
    bool CanInstall,
    string Message);

/// <summary>Lists, uninstalls and installs the user's own apps on the Fire Stick. It never downgrades an app.</summary>
public sealed partial class AppsService(AdbClient adb)
{
    private static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(60);
    private static readonly string UploadFolder = Path.Combine(Path.GetTempPath(), "ArgosHome", "apk");

    private readonly Lock _lock = new();
    private (string Token, string Path, string FileName)? _upload;

    public async Task<IReadOnlyList<UserApp>> ListAsync(string serial, CancellationToken ct = default)
    {
        var packages = await ListUserPackagesAsync(serial, ct);
        if (packages.Count == 0) return [];

        var script = string.Join("; ", packages.Select(p => $"echo @{p}; dumpsys package {p} | grep -E 'versionCode=|versionName='"));
        var versions = ParseVersions(await adb.ShellAsync(serial, script, ct, ListTimeout));
        var sizes = ParseDiskStats(await adb.ShellAsync(serial, "dumpsys diskstats", ct, ListTimeout));

        return packages
            .Select(p =>
            {
                versions.TryGetValue(p, out var v);
                return new UserApp(p, AppLabels.For(p), v.Name, v.Code, sizes.TryGetValue(p, out var size) ? size : null);
            })
            .OrderBy(a => a.Label, StringComparer.Create(CultureInfo.GetCultureInfo("es-ES"), CompareOptions.IgnoreCase))
            .ToList();
    }

    public async Task UninstallAsync(string serial, string package, Job job, CancellationToken ct = default)
    {
        var label = AppLabels.For(package);
        if (!(await ListUserPackagesAsync(serial, ct)).Contains(package))
        {
            job.Finish($"{label} ya no está en el Fire Stick, o no se puede desinstalar desde aquí.", failed: true);
            return;
        }

        job.Log($"Desinstalando {label} ({package})…");
        job.SetProgress(30, 100);
        var result = await adb.ShellResultAsync(serial, $"pm uninstall {package}", ct, TimeSpan.FromSeconds(60));
        if (!result.AllOutput.Contains("Success", StringComparison.OrdinalIgnoreCase))
        {
            job.Log(result.AllOutput.Trim(), LogKind.Error);
            job.Finish($"No se ha podido desinstalar {label}.", failed: true);
            return;
        }
        job.Log($"{label} desinstalada.", LogKind.Ok);
        job.Finish($"{label} desinstalada. Si estaba en tus favoritas, desaparece del dock.");
    }

    /// <summary>Keeps an uploaded APK (only the last one) and says what installing it would do.</summary>
    public async Task<ApkCheck> CheckUploadAsync(string serial, Stream body, string fileName, CancellationToken ct = default)
    {
        Directory.CreateDirectory(UploadFolder);
        var token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
        var path = Path.Combine(UploadFolder, $"{token}.apk");
        await using (var file = File.Create(path))
        {
            await body.CopyToAsync(file, ct);
        }

        var safeName = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "app.apk";
        lock (_lock)
        {
            if (_upload is { } old) TryDelete(old.Path);
            _upload = (token, path, safeName);
        }

        try
        {
            return await CheckAsync(serial, token, path, safeName, ct);
        }
        catch (InvalidApkException)
        {
            Forget(token);
            throw;
        }
    }

    public async Task InstallUploadAsync(string serial, string token, Job job, CancellationToken ct = default)
    {
        string path, fileName;
        lock (_lock)
        {
            if (_upload is not { } u || u.Token != token || !File.Exists(u.Path))
            {
                job.Finish("Ese APK ya no está preparado. Vuelve a elegir el archivo.", failed: true);
                return;
            }
            (path, fileName) = (u.Path, u.FileName);
        }

        try
        {
            // Checked again right before installing: the Fire Stick may have changed since.
            var check = await CheckAsync(serial, token, path, fileName, ct);
            job.Log($"{check.Label} {check.VersionName ?? check.VersionCode.ToString(CultureInfo.InvariantCulture)} ({check.Package})");
            if (!check.CanInstall)
            {
                job.Log(check.Message, LogKind.Warning);
                job.Finish(check.Message, failed: check.Verdict != ApkVerdict.SameVersion);
                return;
            }

            job.Log(check.Verdict == ApkVerdict.Update
                ? $"Actualizando de la {check.InstalledVersionName ?? "?"} a la {check.VersionName ?? "?"}…"
                : "Instalando en el Fire Stick…");
            job.SetProgress(20, 100);
            var result = await adb.InstallAsync(serial, path, ct);
            if (!result.AllOutput.Contains("Success", StringComparison.OrdinalIgnoreCase))
            {
                job.Log(result.AllOutput.Trim(), LogKind.Error);
                job.Finish(InstallError(result.AllOutput, check.Label), failed: true);
                return;
            }
            job.Log($"{check.Label} instalada.", LogKind.Ok);
            job.Finish(check.Verdict == ApkVerdict.Update
                ? $"{check.Label} actualizada."
                : $"{check.Label} instalada. Ya la tienes en «Todas las apps» del launcher.");
        }
        finally
        {
            Forget(token);
        }
    }

    private async Task<ApkCheck> CheckAsync(string serial, string token, string path, string fileName, CancellationToken ct)
    {
        var apk = ApkManifest.Read(path);
        var label = AppLabels.For(apk.Package, apk.Label);

        string? installedName = null;
        long? installedCode = null;
        if ((await ListPackagesAsync(serial, $"pm list packages {apk.Package}", ct)).Contains(apk.Package))
        {
            var dump = await adb.ShellAsync(serial, $"dumpsys package {apk.Package}", ct);
            installedName = AdbParsers.ParseVersionName(dump);
            installedCode = AdbParsers.ParseVersionCode(dump);
        }

        var deviceAbis = (await adb.ShellAsync(serial, "getprop ro.product.cpu.abilist", ct)).Trim()
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var sdkText = (await adb.ShellAsync(serial, "getprop ro.build.version.sdk", ct)).Trim();
        int? deviceSdk = int.TryParse(sdkText, NumberStyles.None, CultureInfo.InvariantCulture, out var sdk) ? sdk : null;

        var (verdict, message) = Decide(apk, label, installedName, installedCode, deviceAbis, deviceSdk);
        var canInstall = verdict is ApkVerdict.Install or ApkVerdict.Update;
        return new ApkCheck(token, fileName, apk.Package, label, apk.VersionName, apk.VersionCode, installedName, installedCode, verdict, canInstall, message);
    }

    /// <summary>The rules for installing an APK, kept apart so they can be tested without a Fire Stick.</summary>
    public static (ApkVerdict Verdict, string Message) Decide(
        ApkManifestInfo apk, string label, string? installedName, long? installedCode, IReadOnlyCollection<string> deviceAbis, int? deviceSdk)
    {
        var version = apk.VersionName ?? apk.VersionCode.ToString(CultureInfo.InvariantCulture);
        if (apk.Package == LauncherService.Package)
            return (ApkVerdict.IsLauncher, "Es Argos Home. Se instala y se actualiza desde la sección Launcher.");
        if (apk.NativeAbis.Count > 0 && deviceAbis.Count > 0 && !apk.NativeAbis.Any(deviceAbis.Contains))
            return (ApkVerdict.WrongProcessor, $"Este APK es para otro procesador ({string.Join(", ", apk.NativeAbis)}). El Fire Stick necesita la versión {deviceAbis.First()}.");
        if (apk.MinSdk is { } min && deviceSdk is { } have && min > have)
            return (ApkVerdict.AndroidTooOld, $"{label} {version} necesita una versión de Android más nueva que la del Fire Stick.");
        if (installedCode is { } code)
        {
            var installed = installedName ?? code.ToString(CultureInfo.InvariantCulture);
            if (apk.VersionCode < code)
                return (ApkVerdict.Older, $"En el Fire Stick ya tienes la {installed}, que es más nueva que la {version} del APK. No se instala para no bajar de versión.");
            if (apk.VersionCode == code)
                return (ApkVerdict.SameVersion, $"En el Fire Stick ya tienes {label} {installed}. No hace falta instalarla.");
            return (ApkVerdict.Update, $"Se actualizará {label} de la {installed} a la {version}. Se conservan sus datos.");
        }
        return (ApkVerdict.Install, $"Se instalará {label} {version}.");
    }

    public static string InstallError(string output, string label) =>
        output switch
        {
            _ when output.Contains("UPDATE_INCOMPATIBLE") || output.Contains("INCONSISTENT_CERTIFICATES") =>
                $"La {label} del Fire Stick está firmada de otra forma que este APK. Desinstálala primero si quieres cambiarla por esta.",
            _ when output.Contains("VERSION_DOWNGRADE") => $"El Fire Stick tiene una versión más nueva de {label}. No se ha instalado.",
            _ when output.Contains("NO_MATCHING_ABIS") => "Este APK es para otro procesador. Busca la versión armeabi-v7a.",
            _ when output.Contains("OLDER_SDK") => $"{label} necesita una versión de Android más nueva que la del Fire Stick.",
            _ when output.Contains("INSUFFICIENT_STORAGE") => "No hay espacio suficiente en el Fire Stick. Desinstala alguna app y vuelve a probar.",
            _ when output.Contains("INVALID_APK") || output.Contains("PARSE_FAILED") => "El Fire Stick dice que el APK está dañado o no es válido.",
            _ => $"No se ha podido instalar {label}.",
        };

    /// <summary>Apps installed by the user, without Fire OS overlays, Argos Home and ARGOS TV (they have their own sections).</summary>
    private async Task<IReadOnlyList<string>> ListUserPackagesAsync(string serial, CancellationToken ct) =>
        (await ListPackagesAsync(serial, "pm list packages -3", ct))
            .Where(IsListed)
            .ToList();

    public static bool IsListed(string package) =>
        package != LauncherService.Package
        && package != ArgosTvService.Package
        && !package.Contains(".overlay.", StringComparison.Ordinal);

    private async Task<IReadOnlyList<string>> ListPackagesAsync(string serial, string command, CancellationToken ct) =>
        AdbParsers.ParsePackages(await adb.ShellAsync(serial, command, ct));

    /// <summary>Parses the "@package" + versionCode/versionName lines printed by the list script.</summary>
    public static Dictionary<string, (string? Name, long? Code)> ParseVersions(string output)
    {
        var result = new Dictionary<string, (string? Name, long? Code)>(StringComparer.Ordinal);
        string? current = null;
        var block = new List<string>();
        void Flush()
        {
            if (current is null) return;
            var text = string.Join('\n', block);
            result[current] = (AdbParsers.ParseVersionName(text), AdbParsers.ParseVersionCode(text));
        }
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith('@'))
            {
                Flush();
                current = line[1..].Trim();
                block.Clear();
            }
            else
            {
                block.Add(line);
            }
        }
        Flush();
        return result;
    }

    /// <summary>
    /// Reads the per-app sizes of <c>dumpsys diskstats</c> (code + data + cache), lines like
    /// <c>Package Names: ["a","b"]</c> and <c>App Sizes: [1,2]</c>. Fire OS refreshes them now and then, so a new app may be missing.
    /// </summary>
    public static Dictionary<string, long> ParseDiskStats(string output)
    {
        var lists = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (Match m in DiskStatsLine().Matches(output))
        {
            try
            {
                lists[m.Groups["k"].Value] = JsonDocument.Parse(m.Groups["v"].Value).RootElement.Clone();
            }
            catch (JsonException)
            {
                // A damaged line only means no sizes.
            }
        }

        var result = new Dictionary<string, long>(StringComparer.Ordinal);
        if (!lists.TryGetValue("Package Names", out var names) || names.ValueKind != JsonValueKind.Array) return result;
        long At(string key, int i) =>
            lists.TryGetValue(key, out var a) && a.ValueKind == JsonValueKind.Array && i < a.GetArrayLength() && a[i].TryGetInt64(out var n) ? n : 0;

        for (var i = 0; i < names.GetArrayLength(); i++)
        {
            if (names[i].GetString() is not { } name) continue;
            result[name] = At("App Sizes", i) + At("App Data Sizes", i) + At("Cache Sizes", i);
        }
        return result;
    }

    private void Forget(string token)
    {
        lock (_lock)
        {
            if (_upload is { } u && u.Token == token)
            {
                TryDelete(u.Path);
                _upload = null;
            }
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // A leftover file in %TEMP% is harmless.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [GeneratedRegex(@"^(?<k>Package Names|App Sizes|App Data Sizes|Cache Sizes): (?<v>\[.*\])\s*$", RegexOptions.Multiline)]
    private static partial Regex DiskStatsLine();
}
