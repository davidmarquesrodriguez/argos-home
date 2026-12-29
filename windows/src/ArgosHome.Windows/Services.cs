using ArgosHome.Core.Adb;
using ArgosHome.Core.Apps;
using ArgosHome.Core.Backups;
using ArgosHome.Core.Benchmark;
using ArgosHome.Core.Cleanup;
using ArgosHome.Core.Device;
using ArgosHome.Core.Jobs;
using ArgosHome.Core.Launcher;
using ArgosHome.Core.Network;
using ArgosHome.Core.Processes;
using ArgosHome.Core.Settings;
using ArgosHome.Core.Tuning;

namespace ArgosHome.Windows;

/// <summary>The app's services, one of each while it is open.</summary>
internal sealed class Services : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(5) };

    public Services()
    {
        var backups = new BackupStore();
        Adb = new AdbClient(new ProcessRunner(), new AdbLocator());
        Connection = new ConnectionService(Adb, Settings);
        Inspector = new DeviceInspector(Adb);
        Cleanup = new CleanupService(Adb, backups);
        Launcher = new LauncherService(Adb, new EmbeddedLauncher());
        Quick = new QuickActions(Adb);
        ArgosTv = new ArgosTvService(Adb, _http, TimeProvider.System);
        Apps = new AppsService(Adb);
        Benchmark = new BenchmarkService(Adb, backups, Cleanup);
    }

    public SettingsStore Settings { get; } = new();
    public NetworkScanner Scanner { get; } = new();
    public JobManager Jobs { get; } = new(TimeProvider.System);
    public AdbClient Adb { get; }
    public ConnectionService Connection { get; }
    public DeviceInspector Inspector { get; }
    public CleanupService Cleanup { get; }
    public LauncherService Launcher { get; }
    public QuickActions Quick { get; }
    public ArgosTvService ArgosTv { get; }
    public AppsService Apps { get; }
    public BenchmarkService Benchmark { get; }

    public void Dispose() => _http.Dispose();
}
