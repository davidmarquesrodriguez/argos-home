using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArgosHome.Core.Adb;
using ArgosHome.Core.Backups;
using ArgosHome.Core.Cleanup;
using ArgosHome.Core.Jobs;
using ArgosHome.Core.Launcher;

namespace ArgosHome.Core.Benchmark;

public sealed record AppStartTime(string Name, int? Milliseconds);

/// <summary>Frames the launcher drew while a fixed series of remote keys was pressed, from <c>dumpsys gfxinfo</c>.</summary>
public sealed record NavigationFrames(int Frames, double JankyPercent, int Percentile90Ms);

/// <summary>One measurement of the Fire Stick, saved on the PC to compare before and after.</summary>
public sealed record BenchmarkResult(
    string Id,
    DateTimeOffset At,
    string Label,
    long RamAvailableBytes,
    long RamTotalBytes,
    int Processes,
    double CpuBusyPercent,
    // RAM used by Amazon's own apps and services (com.amazon.*), its home screen included.
    long AmazonRamBytes,
    string HomeScreen,
    long HomeScreenRamBytes,
    IReadOnlyList<AppStartTime> AppStarts,
    int DisabledApps,
    bool ArgosHomeActive,
    // Null in measurements made before it existed, or when the Amazon home is the one in use.
    NavigationFrames? Navigation = null);

/// <summary>
/// Measures how light and quick the Fire Stick is right now: free RAM, processes, CPU at rest,
/// the RAM Amazon's services take and how long the usual apps take to open from cold.
/// </summary>
public sealed partial class BenchmarkService(AdbClient adb, BackupStore store, CleanupService cleanup)
{
    /// <summary>The apps whose start time is measured, when installed.</summary>
    public static readonly IReadOnlyList<(string Name, string Package, string Activity)> Apps =
    [
        ("ARGOS TV", "app.argos.iptv", "app.argos.iptv/.MainActivity"),
        ("Netflix", "com.netflix.ninja", "com.netflix.ninja/.MainActivity"),
        ("Prime Video", "com.amazon.firebat", "com.amazon.firebat/com.amazon.pyrocore.IgnitionActivity"),
    ];

    private const int Runs = 3;

    /// <summary>Readings of CPU and memory taken at rest; the median is kept.</summary>
    public int Samples { get; init; } = 5;

    /// <summary>Time left after pressing Home before measuring; zero in tests.</summary>
    public TimeSpan Rest { get; init; } = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(40);
    private static readonly TimeSpan KeysTimeout = TimeSpan.FromSeconds(20);

    /// <summary>How long the CPU is watched at rest; zero in tests.</summary>
    public TimeSpan CpuWindow { get; init; } = TimeSpan.FromSeconds(6);

    /// <summary>Pauses between steps; zero in tests.</summary>
    public TimeSpan Pause { get; init; } = TimeSpan.FromSeconds(3);

    public async Task<BenchmarkResult> RunAsync(string serial, string? label, Job job, CancellationToken ct = default)
    {
        var deviceId = await cleanup.GetDeviceIdAsync(serial, ct);
        var argosHome = (await adb.ShellAsync(serial, "settings get secure enabled_accessibility_services", ct)).Contains(LauncherService.HomeButtonComponent);
        var disabled = AdbParsers.ParsePackages(await adb.ShellAsync(serial, "pm list packages -d", ct)).Count(CleanupCatalog.ManagedPackages.Contains);
        var totalSteps = 1 + Samples + Apps.Count + (argosHome ? 1 : 0);
        var step = 0;

        job.Log("Volviendo al inicio y dejando reposar el Fire Stick…");
        await adb.ShellAsync(serial, "input keyevent KEYCODE_HOME", ct);
        // Pressing Home wakes the Amazon home too; give it time to settle before measuring.
        await Task.Delay(Rest, ct);
        job.SetProgress(++step, totalSteps);

        // A single reading moves a lot with whatever Fire OS is doing at that moment: the median of
        // several, a few seconds apart, is what gets compared.
        var cpus = new List<double>();
        var free = new List<long>();
        var processCounts = new List<int>();
        var amazonRam = new List<long>();
        var homeRams = new List<long>();
        long total = 0;
        var homePackage = argosHome ? LauncherService.Package : "com.amazon.tv.launcher";
        for (var i = 0; i < Samples; i++)
        {
            job.Log($"Muestra {i + 1} de {Samples}…");
            // CPU first: dumpsys meminfo itself keeps the CPU busy.
            cpus.Add(await CpuBusyAsync(serial, ct));
            var memory = AdbParsers.ParseMemInfo(await adb.ShellAsync(serial, "cat /proc/meminfo", ct));
            free.Add(memory?.AvailableBytes ?? 0);
            total = memory?.TotalBytes ?? total;
            processCounts.Add((await adb.ShellAsync(serial, "ps -A -o NAME", ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length - 1);
            var pss = AdbParsers.ParseProcessMemory(await adb.ShellAsync(serial, "dumpsys meminfo", ct, TimeSpan.FromSeconds(30)));
            amazonRam.Add(pss.Where(p => p.Key.StartsWith("com.amazon.", StringComparison.Ordinal)).Sum(p => p.Value));
            homeRams.Add(pss.Where(p => p.Key == homePackage || p.Key.StartsWith(homePackage + ":", StringComparison.Ordinal)).Sum(p => p.Value));
            job.SetProgress(++step, totalSteps);
            if (i < Samples - 1) await Task.Delay(Pause * 3, ct);
        }
        var cpu = Median(cpus);
        var processes = (int)Median(processCounts.Select(p => (double)p).ToList());
        var amazon = (long)Median(amazonRam.Select(a => (double)a).ToList());
        var homeRam = (long)Median(homeRams.Select(h => (double)h).ToList());
        var available = (long)Median(free.Select(f => (double)f).ToList());
        job.Log($"RAM libre {Mb(available)} · {processes} procesos · CPU en reposo {cpu:0.#} % · servicios de Amazon {Mb(amazon)} (mediana de {Samples}).", LogKind.Ok);

        var installed = AdbParsers.ParsePackages(await adb.ShellAsync(serial, "pm list packages", ct)).ToHashSet(StringComparer.Ordinal);
        var starts = new List<AppStartTime>();
        foreach (var (name, package, activity) in Apps)
        {
            if (!installed.Contains(package))
            {
                job.SetProgress(++step, totalSteps);
                continue;
            }
            job.Log($"Abriendo {name} {Runs} veces desde cero…");
            var times = new List<int>();
            for (var i = 0; i < Runs; i++)
            {
                await adb.ShellAsync(serial, $"am force-stop {package}", ct);
                await Task.Delay(Pause, ct);
                var output = await adb.ShellAsync(serial, $"am start -W -n {activity}", ct, StartTimeout);
                if (ParseTotalTime(output) is { } ms) times.Add(ms);
                await Task.Delay(Pause, ct);
                await adb.ShellAsync(serial, "input keyevent KEYCODE_HOME", ct);
                await Task.Delay(Pause, ct);
            }
            await adb.ShellAsync(serial, $"am force-stop {package}", ct);
            var median = times.Count == 0 ? (int?)null : times.Order().ElementAt(times.Count / 2);
            starts.Add(new AppStartTime(name, median));
            job.Log(median is { } m ? $"{name}: {m / 1000.0:0.00} s" : $"{name}: no se ha podido medir", median is null ? LogKind.Warning : LogKind.Ok);
            job.SetProgress(++step, totalSteps);
        }

        NavigationFrames? navigation = null;
        if (argosHome)
        {
            job.Log("Moviéndose por «Todas las apps» del launcher…");
            navigation = await NavigationAsync(serial, ct);
            job.Log(navigation is { } n
                ? $"Navegación: {n.JankyPercent:0.#} % de fotogramas lentos · 90 % en {n.Percentile90Ms} ms o menos ({n.Frames} fotogramas)."
                : "Navegación: no se ha podido medir.", navigation is null ? LogKind.Warning : LogKind.Ok);
            job.SetProgress(++step, totalSteps);
        }

        var result = new BenchmarkResult(
            Id: DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture),
            At: DateTimeOffset.UtcNow,
            Label: string.IsNullOrWhiteSpace(label) ? (argosHome || disabled > 0 ? "Optimizado" : "Sin optimizar") : label.Trim()[..Math.Min(label.Trim().Length, 40)],
            RamAvailableBytes: available,
            RamTotalBytes: total,
            Processes: processes,
            CpuBusyPercent: Math.Round(cpu, 1),
            AmazonRamBytes: amazon,
            HomeScreen: argosHome ? "Argos Home" : "Inicio de Amazon",
            HomeScreenRamBytes: homeRam,
            AppStarts: starts,
            DisabledApps: disabled,
            ArgosHomeActive: argosHome,
            Navigation: navigation);
        store.SaveJson(deviceId, "benchmarks", result.Id, result);
        job.Finish("Medición guardada.");
        return result;
    }

    public async Task<IReadOnlyList<BenchmarkResult>> ListAsync(string serial, CancellationToken ct = default)
    {
        var deviceId = await cleanup.GetDeviceIdAsync(serial, ct);
        return store.ListJson<BenchmarkResult>(deviceId, "benchmarks").OrderBy(r => r.At).ToList();
    }

    /// <summary>Share of time the CPU was busy over 5 seconds, from two readings of /proc/stat.</summary>
    private async Task<double> CpuBusyAsync(string serial, CancellationToken ct)
    {
        var a = ParseCpu(await adb.ShellAsync(serial, "head -1 /proc/stat", ct));
        await Task.Delay(CpuWindow, ct);
        var b = ParseCpu(await adb.ShellAsync(serial, "head -1 /proc/stat", ct));
        var total = b.Total - a.Total;
        return total <= 0 ? 0 : 100.0 * (total - (b.Idle - a.Idle)) / total;
    }

    /// <summary>
    /// Opens the launcher's app list and walks it with the arrows, always the same way. OK is never pressed,
    /// so nothing is opened. The launcher is not force-stopped: Android would turn its Home button service off.
    /// </summary>
    private async Task<NavigationFrames?> NavigationAsync(string serial, CancellationToken ct)
    {
        const string open = $"am start -n {LauncherService.Package}/.MainActivity";
        await adb.ShellAsync(serial, open, ct);
        await Task.Delay(Pause, ct);
        await adb.ShellAsync(serial, $"dumpsys gfxinfo {LauncherService.Package} reset", ct);
        await adb.ShellAsync(serial, $"{open} --ez open_all_apps true", ct);
        await Task.Delay(Pause, ct);
        foreach (var keys in new[] { "22 22 22 22 22", "20 20 20", "21 21 21 21 21", "19 19 19" })
        {
            await adb.ShellAsync(serial, $"input keyevent {keys}", ct, KeysTimeout);
        }
        await Task.Delay(Pause, ct);
        var frames = ParseGfxInfo(await adb.ShellAsync(serial, $"dumpsys gfxinfo {LauncherService.Package}", ct));
        await adb.ShellAsync(serial, open, ct);
        return frames;
    }

    /// <summary>Reads the summary <c>dumpsys gfxinfo</c> prints before the frame histogram.</summary>
    public static NavigationFrames? ParseGfxInfo(string output)
    {
        var total = GfxTotal().Match(output);
        var janky = GfxJanky().Match(output);
        var p90 = GfxPercentile90().Match(output);
        if (!total.Success || !janky.Success || !p90.Success) return null;
        var frames = int.Parse(total.Groups["n"].Value, CultureInfo.InvariantCulture);
        if (frames == 0) return null;
        var slow = int.Parse(janky.Groups["n"].Value, CultureInfo.InvariantCulture);
        return new NavigationFrames(frames, Math.Round(100.0 * slow / frames, 1), int.Parse(p90.Groups["ms"].Value, CultureInfo.InvariantCulture));
    }

    private static double Median(List<double> values)
    {
        if (values.Count == 0) return 0;
        var sorted = values.Order().ToList();
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }

    /// <summary>"cpu  user nice system idle iowait irq softirq steal": idle counts idle and iowait.</summary>
    public static (long Total, long Idle) ParseCpu(string line)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1)
            .Select(p => long.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : 0).ToArray();
        if (parts.Length < 5) return (0, 0);
        return (parts.Take(8).Sum(), parts[3] + parts[4]);
    }

    /// <summary><c>am start -W</c> prints "TotalTime: 1234" once the first frame is drawn.</summary>
    public static int? ParseTotalTime(string output)
    {
        var match = TotalTimeLine().Match(output);
        return match.Success ? int.Parse(match.Groups["ms"].Value, CultureInfo.InvariantCulture) : null;
    }

    private static string Mb(long bytes) => (bytes / 1024 / 1024).ToString("N0", CultureInfo.GetCultureInfo("es-ES")) + " MB";

    [GeneratedRegex(@"TotalTime:\s*(?<ms>\d+)")]
    private static partial Regex TotalTimeLine();

    [GeneratedRegex(@"Total frames rendered:\s*(?<n>\d+)")]
    private static partial Regex GfxTotal();

    [GeneratedRegex(@"Janky frames:\s*(?<n>\d+)")]
    private static partial Regex GfxJanky();

    [GeneratedRegex(@"90th percentile:\s*(?<ms>\d+)ms")]
    private static partial Regex GfxPercentile90();
}
