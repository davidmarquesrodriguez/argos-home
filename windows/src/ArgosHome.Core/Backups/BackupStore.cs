using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ArgosHome.Core.Backups;

/// <summary>
/// The state of the Fire Stick before a change: for each managed package, whether it was enabled,
/// and the value of each system setting the app changes ("global/window_animation_scale" → "1.0",
/// or null when the setting did not exist). Backups made before settings existed have none.
/// </summary>
public sealed record Backup(
    string Id,
    DateTimeOffset CreatedAt,
    string Description,
    IReadOnlyDictionary<string, bool> PackagesEnabled,
    IReadOnlyDictionary<string, string?>? Settings = null);

/// <summary>What Argos Home last left disabled, to notice when a Fire OS update turns things back on.</summary>
public sealed record DeviceRecord
{
    public IReadOnlyList<string> DisabledByArgos { get; init; } = [];
}

/// <summary>
/// Stores backups on the PC, one folder per Fire Stick:
/// %APPDATA%\ArgosHome\devices\{deviceId}\backups\{id}.json and ...\{deviceId}\device.json.
/// </summary>
public sealed partial class BackupStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _root;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();

    public BackupStore()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ArgosHome", "devices"), TimeProvider.System)
    {
    }

    public BackupStore(string root, TimeProvider time)
    {
        _root = root;
        _time = time;
    }

    /// <summary>Backups of one device, newest first.</summary>
    public IReadOnlyList<Backup> List(string deviceId)
    {
        var folder = BackupFolder(deviceId);
        if (!Directory.Exists(folder)) return [];

        var backups = new List<Backup>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            if (TryRead<Backup>(file) is { } backup && IsValidId(backup.Id)) backups.Add(backup);
        }
        return backups.OrderByDescending(b => b.CreatedAt).ThenByDescending(b => b.Id, StringComparer.Ordinal).ToList();
    }

    public Backup? Get(string deviceId, string backupId) =>
        IsValidId(backupId) ? TryRead<Backup>(Path.Combine(BackupFolder(deviceId), backupId + ".json")) : null;

    public Backup Create(string deviceId, string description, IReadOnlyDictionary<string, bool> packagesEnabled,
        IReadOnlyDictionary<string, string?>? settings = null)
    {
        lock (_lock)
        {
            var now = _time.GetUtcNow();
            var id = now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            // Two backups in the same millisecond would overwrite each other.
            for (var n = 2; File.Exists(Path.Combine(BackupFolder(deviceId), id + ".json")); n++)
            {
                id = now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "-" + n;
            }

            var backup = new Backup(id, now, description,
                new SortedDictionary<string, bool>(packagesEnabled.ToDictionary(), StringComparer.Ordinal),
                settings is null ? null : new SortedDictionary<string, string?>(settings.ToDictionary(), StringComparer.Ordinal));
            WriteAtomic(Path.Combine(BackupFolder(deviceId), id + ".json"), backup);
            return backup;
        }
    }

    public DeviceRecord GetDevice(string deviceId) =>
        TryRead<DeviceRecord>(Path.Combine(DeviceFolder(deviceId), "device.json")) ?? new DeviceRecord();

    public void SaveDevice(string deviceId, DeviceRecord record)
    {
        lock (_lock)
        {
            WriteAtomic(Path.Combine(DeviceFolder(deviceId), "device.json"), record);
        }
    }

    /// <summary>Saves another kind of record (for example, benchmarks) in its own folder of the device.</summary>
    public void SaveJson<T>(string deviceId, string folder, string id, T value)
    {
        lock (_lock)
        {
            WriteAtomic(Path.Combine(DeviceFolder(deviceId), folder, id + ".json"), value);
        }
    }

    public IReadOnlyList<T> ListJson<T>(string deviceId, string folder) where T : class
    {
        var path = Path.Combine(DeviceFolder(deviceId), folder);
        return Directory.Exists(path)
            ? Directory.EnumerateFiles(path, "*.json").Select(TryRead<T>).OfType<T>().ToList()
            : [];
    }

    public static bool IsValidId(string id) => BackupId().IsMatch(id);

    /// <summary>Turns the device serial into a safe folder name.</summary>
    public static string SafeDeviceId(string serial)
    {
        var clean = new string(serial.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').ToArray());
        return clean.Length > 0 ? clean : "desconocido";
    }

    private string DeviceFolder(string deviceId) => Path.Combine(_root, SafeDeviceId(deviceId));

    private string BackupFolder(string deviceId) => Path.Combine(DeviceFolder(deviceId), "backups");

    private static T? TryRead<T>(string path) where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // A damaged file is skipped instead of breaking the whole list.
            return null;
        }
    }

    private static void WriteAtomic<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Json));
        File.Move(temp, path, overwrite: true);
    }

    [GeneratedRegex(@"^\d{8}-\d{6}-\d{3}(-\d+)?$")]
    private static partial Regex BackupId();
}
