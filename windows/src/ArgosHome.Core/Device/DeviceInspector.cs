using ArgosHome.Core.Adb;
using ArgosHome.Core.Apps;

namespace ArgosHome.Core.Device;

/// <summary>Reads the Fire Stick's model, system, memory, storage and whether ARGOS TV is installed.</summary>
public sealed class DeviceInspector(AdbClient adb)
{
    public async Task<DeviceInfo> InspectAsync(string serial, CancellationToken ct = default)
    {
        var answers = await adb.ShellAllAsync(serial,
            ["getprop", "cat /proc/meminfo", "df -k /data", $"pm list packages {ArgosTvService.Package}", $"dumpsys package {ArgosTvService.Package}"], ct);
        var props = AdbParsers.ParseGetprop(answers[0]);
        var memory = AdbParsers.ParseMemInfo(answers[1]);
        var storage = AdbParsers.ParseDf(answers[2]);
        // Looked up by its exact package, never by a name that merely contains "argos" (Argos Home is app.argos.home).
        var argos = AdbParsers.ParsePackages(answers[3]).Contains(ArgosTvService.Package)
            ? new InstalledApp(ArgosTvService.Package, AdbParsers.ParseVersionName(answers[4]))
            : null;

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

    private static string? Prop(IReadOnlyDictionary<string, string> props, string key) =>
        props.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;
}
