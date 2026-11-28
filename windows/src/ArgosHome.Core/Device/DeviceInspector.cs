using ArgosHome.Core.Adb;
using ArgosHome.Core.Apps;

namespace ArgosHome.Core.Device;

/// <summary>Reads the Fire Stick's model, system, memory, storage and whether ARGOS TV is installed.</summary>
public sealed class DeviceInspector(AdbClient adb)
{
    public async Task<DeviceInfo> InspectAsync(string serial, CancellationToken ct = default)
    {
        var props = AdbParsers.ParseGetprop(await adb.ShellAsync(serial, "getprop", ct));
        var memory = AdbParsers.ParseMemInfo(await adb.ShellAsync(serial, "cat /proc/meminfo", ct));
        var storage = AdbParsers.ParseDf(await adb.ShellAsync(serial, "df -k /data", ct));
        var argos = await FindArgosTvAsync(serial, ct);

        var modelCode = Prop(props, "ro.product.model") ?? "Desconocido";
        var android = Prop(props, "ro.build.version.release") ?? "?";
        // Fire OS exposes its own version name, e.g. "Fire OS 8.1.0.3 (PS8130/4022)".
        var system = Prop(props, "ro.build.version.name") is { } name && name.Contains("Fire OS", StringComparison.OrdinalIgnoreCase)
            ? name
            : $"Android {android}";

        return new DeviceInfo(
            Serial: serial,
            ModelCode: modelCode,
            ModelName: FireTvModels.NameFor(modelCode),
            Manufacturer: Prop(props, "ro.product.manufacturer") ?? "?",
            SystemVersion: system,
            AndroidVersion: android,
            RamTotalBytes: memory?.TotalBytes,
            RamAvailableBytes: memory?.AvailableBytes,
            StorageTotalBytes: storage?.TotalBytes,
            StorageAvailableBytes: storage?.AvailableBytes,
            ArgosTv: argos);
    }

    /// <summary>ARGOS TV is looked up by its exact package, never by a name that merely contains "argos" (Argos Home is app.argos.home).</summary>
    private async Task<InstalledApp?> FindArgosTvAsync(string serial, CancellationToken ct)
    {
        var packages = AdbParsers.ParsePackages(await adb.ShellAsync(serial, $"pm list packages {ArgosTvService.Package}", ct));
        if (!packages.Contains(ArgosTvService.Package)) return null;

        var dump = await adb.ShellAsync(serial, $"dumpsys package {ArgosTvService.Package}", ct);
        return new InstalledApp(ArgosTvService.Package, AdbParsers.ParseVersionName(dump));
    }

    private static string? Prop(IReadOnlyDictionary<string, string> props, string key) =>
        props.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;
}
