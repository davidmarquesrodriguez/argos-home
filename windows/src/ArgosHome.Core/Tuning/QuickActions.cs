using System.Globalization;
using ArgosHome.Core.Adb;
using ArgosHome.Core.Jobs;

namespace ArgosHome.Core.Tuning;

/// <summary>"Ahora mismo": actions that act at once and need no backup, because nothing stays changed.</summary>
public sealed class QuickActions(AdbClient adb)
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");

    public TimeSpan SettleDelay { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Closes the apps left in the background. They open from scratch the next time.</summary>
    public async Task CloseBackgroundAppsAsync(string serial, Job job, CancellationToken ct = default)
    {
        var before = await AvailableRamAsync(serial, ct);
        job.Log("Cerrando las apps en segundo plano…");
        await adb.ShellAsync(serial, "am kill-all", ct);
        job.SetProgress(1, 2);
        await Task.Delay(SettleDelay, ct);
        var after = await AvailableRamAsync(serial, ct);
        job.SetProgress(2, 2);
        Finish(job, "RAM libre", before, after, "Apps cerradas.");
    }

    /// <summary>Asks Android to empty the apps' caches. Logins and settings are kept.</summary>
    public async Task ClearCachesAsync(string serial, Job job, CancellationToken ct = default)
    {
        var before = await FreeStorageAsync(serial, ct);
        job.Log("Vaciando las cachés de las apps…");
        // Asks for far more space than exists, so Android empties every cache it can.
        await adb.ShellAsync(serial, "pm trim-caches 999G", ct, TimeSpan.FromMinutes(2));
        job.SetProgress(1, 2);
        var after = await FreeStorageAsync(serial, ct);
        job.SetProgress(2, 2);
        Finish(job, "Almacenamiento libre", before, after, "Cachés vaciadas.");
    }

    private static void Finish(Job job, string what, long? before, long? after, string done)
    {
        if (before is { } b && after is { } a)
        {
            var line = $"{what}: {Mb(b)} antes, {Mb(a)} ahora.";
            job.Log(line, a > b ? LogKind.Ok : LogKind.Info);
            job.Finish($"{done} {line}");
        }
        else
        {
            job.Finish(done);
        }
    }

    private async Task<long?> AvailableRamAsync(string serial, CancellationToken ct) =>
        AdbParsers.ParseMemInfo(await adb.ShellAsync(serial, "cat /proc/meminfo", ct))?.AvailableBytes;

    private async Task<long?> FreeStorageAsync(string serial, CancellationToken ct) =>
        AdbParsers.ParseDf(await adb.ShellAsync(serial, "df -k /data", ct))?.AvailableBytes;

    private static string Mb(long bytes) => (bytes / 1024 / 1024).ToString("N0", Spanish) + " MB";
}
