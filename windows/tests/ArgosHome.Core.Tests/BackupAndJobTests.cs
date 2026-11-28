using ArgosHome.Core.Adb;
using ArgosHome.Core.Backups;
using ArgosHome.Core.Jobs;

namespace ArgosHome.Core.Tests;

public sealed class BackupAndJobTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "argoshome-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void Backups_are_listed_newest_first_and_survive_a_damaged_file()
    {
        var store = new BackupStore(_root, TimeProvider.System);
        var first = store.Create("DEV1", "uno", new Dictionary<string, bool> { ["a"] = true });
        var second = store.Create("DEV1", "dos", new Dictionary<string, bool> { ["a"] = false });
        File.WriteAllText(Path.Combine(_root, "DEV1", "backups", "20990101-000000-000.json"), "{ roto");

        var list = store.List("DEV1");

        Assert.Equal([second.Id, first.Id], list.Select(b => b.Id));
        Assert.False(store.Get("DEV1", second.Id)!.PackagesEnabled["a"]);
        Assert.Empty(store.List("OTRO"));
    }

    [Theory]
    [InlineData("..\\..\\settings")]
    [InlineData("20261127-101010-123/../x")]
    [InlineData("")]
    public void Backup_ids_from_outside_are_validated(string id)
    {
        var store = new BackupStore(_root, TimeProvider.System);
        Assert.False(BackupStore.IsValidId(id));
        Assert.Null(store.Get("DEV1", id));
    }

    [Fact]
    public void Device_ids_become_safe_folder_names()
    {
        Assert.Equal("19216811315555", BackupStore.SafeDeviceId("192.168.1.131:5555"));
        Assert.Equal("desconocido", BackupStore.SafeDeviceId("../"));
    }

    [Fact]
    public async Task Only_one_job_runs_at_a_time_and_its_log_is_read_in_pieces()
    {
        var jobs = new JobManager();
        var release = new TaskCompletionSource();
        var job = jobs.TryStart("uno", async j =>
        {
            j.Log("paso 1");
            j.Log("paso 2");
            await release.Task;
            j.Finish("hecho");
        })!;

        Assert.Null(jobs.TryStart("dos", _ => Task.CompletedTask));

        await WaitFor(() => job.Snapshot(0).Lines.Count == 2);
        var page = job.Snapshot(1);
        Assert.Equal(["paso 2"], page.Lines.Select(l => l.Text));
        Assert.Equal(2, page.Next);

        release.SetResult();
        await WaitFor(() => !jobs.IsBusy);
        Assert.Equal(JobState.Done, job.Snapshot(0).State);
        Assert.NotNull(jobs.TryStart("tres", _ => Task.CompletedTask));
    }

    [Fact]
    public async Task A_failing_job_is_marked_failed_with_its_error()
    {
        var jobs = new JobManager();
        var job = jobs.TryStart("falla", _ => throw new TimeoutException("El Fire Stick no respondió."))!;

        await WaitFor(() => !jobs.IsBusy);

        var snapshot = job.Snapshot(0);
        Assert.Equal(JobState.Failed, snapshot.State);
        Assert.Contains(snapshot.Lines, l => l.Kind == LogKind.Error && l.Text.Contains("no respondió"));
    }

    [Fact]
    public void Process_memory_is_read_from_dumpsys_meminfo()
    {
        var memory = AdbParsers.ParseProcessMemory("""
            Applications Memory Usage (in Kilobytes):
            Total PSS by process:
                263,060K: com.amazon.tv.ftvambient (pid 8218 / activities)
                 26,734K: com.amazon.bueller.photos (pid 8088)
                    912K: com.amazon.bueller.photos:sync (pid 8090)

            Total PSS by OOM adjustment:
                999,999K: Native
            """);

        Assert.Equal(3, memory.Count);
        Assert.Equal(263_060L * 1024, memory["com.amazon.tv.ftvambient"]);
        Assert.Equal(912L * 1024, memory["com.amazon.bueller.photos:sync"]);
    }

    [Theory]
    [InlineData("Package com.amazon.bueller.photos new state: disabled-user", true)]
    [InlineData("Package com.amazon.bueller.photos new state: enabled", true)]
    [InlineData("java.lang.SecurityException: Shell cannot change component state for com.amazon.x", false)]
    [InlineData("Error: java.lang.IllegalArgumentException: Unknown package: x", false)]
    public void Pm_results_are_recognised(string output, bool changed) =>
        Assert.Equal(changed, AdbParsers.ParsePackageStateChanged(output));

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }
}
