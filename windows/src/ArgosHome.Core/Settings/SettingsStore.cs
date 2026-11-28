using System.Text.Json;

namespace ArgosHome.Core.Settings;

public sealed record AppSettings
{
    /// <summary>IP of the last Fire Stick the app connected to, so the user does not type it again.</summary>
    public string? LastHost { get; init; }
}

/// <summary>Stores the app settings as JSON in %APPDATA%\ArgosHome\settings.json.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _path;
    private readonly Lock _lock = new();

    public SettingsStore()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ArgosHome", "settings.json"))
    {
    }

    public SettingsStore(string path) => _path = path;

    public AppSettings Load()
    {
        lock (_lock)
        {
            try
            {
                return File.Exists(_path)
                    ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path)) ?? new AppSettings()
                    : new AppSettings();
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                // A damaged settings file must never stop the app from opening.
                return new AppSettings();
            }
        }
    }

    public void Save(AppSettings settings)
    {
        lock (_lock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, Json));
            File.Move(temp, _path, overwrite: true);
        }
    }
}
