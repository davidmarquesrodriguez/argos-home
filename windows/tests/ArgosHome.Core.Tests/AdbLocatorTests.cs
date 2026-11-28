using ArgosHome.Core.Adb;
using ArgosHome.Core.Settings;

namespace ArgosHome.Core.Tests;

public class AdbLocatorTests
{
    [Fact]
    public void Find_prefers_explicit_variable_then_app_folder_then_path_then_sdk()
    {
        var env = new Dictionary<string, string?>
        {
            ["PATH"] = @"C:\tools;C:\other",
            ["ANDROID_HOME"] = @"D:\sdk",
        };
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"C:\other\adb.exe",
            @"D:\sdk\platform-tools\adb.exe",
        };
        var locator = new AdbLocator(k => env.GetValueOrDefault(k), existing.Contains, @"C:\app", @"C:\Users\me\AppData\Local");

        Assert.Equal(@"C:\other\adb.exe", locator.Find());

        existing.Add(@"C:\app\platform-tools\adb.exe");
        Assert.Equal(@"C:\app\platform-tools\adb.exe", locator.Find());
    }

    [Fact]
    public void Find_falls_back_to_android_studio_sdk_folder()
    {
        var expected = @"C:\Users\me\AppData\Local\Android\Sdk\platform-tools\adb.exe";
        var locator = new AdbLocator(_ => null, p => p == expected, @"C:\app", @"C:\Users\me\AppData\Local");
        Assert.Equal(expected, locator.Find());
    }

    [Fact]
    public void Find_returns_null_when_adb_is_nowhere()
    {
        var locator = new AdbLocator(_ => null, _ => false, @"C:\app", @"C:\Users\me\AppData\Local");
        Assert.Null(locator.Find());
    }
}

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"argoshome-settings-{Guid.NewGuid():N}", "settings.json");

    [Fact]
    public void Save_and_load_round_trip()
    {
        var store = new SettingsStore(_path);
        store.Save(new AppSettings { LastHost = "192.168.1.47" });
        Assert.Equal("192.168.1.47", new SettingsStore(_path).Load().LastHost);
    }

    [Fact]
    public void Load_returns_defaults_for_a_damaged_file()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, "{ not json");
        Assert.Null(new SettingsStore(_path).Load().LastHost);
    }

    public void Dispose()
    {
        var dir = Path.GetDirectoryName(_path)!;
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }
}
