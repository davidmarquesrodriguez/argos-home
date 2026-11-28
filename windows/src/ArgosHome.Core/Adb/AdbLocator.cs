namespace ArgosHome.Core.Adb;

/// <summary>
/// Finds adb.exe. Order: ARGOSHOME_ADB variable, a platform-tools folder next to the app,
/// the PATH, ANDROID_HOME / ANDROID_SDK_ROOT and the default Android Studio SDK folder.
/// </summary>
public sealed class AdbLocator
{
    private readonly Func<string, string?> _getEnvironmentVariable;
    private readonly Func<string, bool> _fileExists;
    private readonly string _appDirectory;
    private readonly string _localAppData;

    public AdbLocator()
        : this(Environment.GetEnvironmentVariable, File.Exists, AppContext.BaseDirectory,
               Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))
    {
    }

    public AdbLocator(Func<string, string?> getEnvironmentVariable, Func<string, bool> fileExists, string appDirectory, string localAppData)
    {
        _getEnvironmentVariable = getEnvironmentVariable;
        _fileExists = fileExists;
        _appDirectory = appDirectory;
        _localAppData = localAppData;
    }

    public string? Find() => Candidates().FirstOrDefault(_fileExists);

    public IEnumerable<string> Candidates()
    {
        const string exe = "adb.exe";

        var explicitPath = _getEnvironmentVariable("ARGOSHOME_ADB");
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            yield return explicitPath;
        }

        yield return Path.Combine(_appDirectory, "platform-tools", exe);

        var path = _getEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(path))
        {
            foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                yield return Path.Combine(dir.Trim('"'), exe);
            }
        }

        foreach (var variable in new[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
        {
            var sdk = _getEnvironmentVariable(variable);
            if (!string.IsNullOrWhiteSpace(sdk))
            {
                yield return Path.Combine(sdk, "platform-tools", exe);
            }
        }

        if (!string.IsNullOrEmpty(_localAppData))
        {
            yield return Path.Combine(_localAppData, "Android", "Sdk", "platform-tools", exe);
        }
    }
}
