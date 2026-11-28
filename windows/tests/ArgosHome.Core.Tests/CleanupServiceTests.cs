using ArgosHome.Core.Adb;
using ArgosHome.Core.Backups;
using ArgosHome.Core.Cleanup;
using ArgosHome.Core.Jobs;

namespace ArgosHome.Core.Tests;

public sealed class CleanupServiceTests : IDisposable
{
    private const string Serial = "192.168.1.131:5555";
    private const string Photos = "com.amazon.bueller.photos";
    private const string Music = "com.amazon.bueller.music";
    private const string Metrics = "com.amazon.device.metrics";
    private const string Alexa = "com.amazon.vizzini";
    private const string Prime = "com.amazon.firebat";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "argoshome-tests-" + Guid.NewGuid().ToString("N"));
    private readonly BackupStore _store;

    public CleanupServiceTests() => _store = new BackupStore(_root, TimeProvider.System);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static string List(params string[] packages) => string.Concat(packages.Select(p => $"package:{p}\n"));

    private static FakeProcessRunner Device(params string[] disabledSequence) => new FakeProcessRunner()
        .On($"-s {Serial} shell getprop ro.serialno", "G070AB1234567890\n")
        .On($"-s {Serial} shell pm list packages", List(Photos, Music, Metrics, Alexa, Prime, "app.argos.iptv"))
        .OnSequence($"-s {Serial} shell pm list packages -d", disabledSequence.Length > 0 ? disabledSequence : [""])
        .OnSequence($"-s {Serial} shell cat /proc/meminfo", "MemTotal: 1710032 kB\nMemAvailable: 367012 kB\n", "MemTotal: 1710032 kB\nMemAvailable: 512000 kB\n")
        .On($"-s {Serial} shell settings list global", "window_animation_scale=1.0\ntransition_animation_scale=1.0\nheads_up_notifications_enabled=1\n")
        .On($"-s {Serial} shell settings list secure", "limit_ad_tracking=0\nUSAGE_METRICS_UPLOAD_ENABLED=1\nadvertisingIdApp:interestBasedAds:value=1\n")
        .On($"-s {Serial} shell dumpsys meminfo", """
            Total PSS by process:
                 45,586K: com.amazon.vizzini (pid 2376)
                 26,734K: com.amazon.bueller.photos (pid 8088)
                  1,024K: com.amazon.bueller.photos:sync (pid 8090)

            Total PSS by OOM adjustment:
            """);

    private CleanupService Service(FakeProcessRunner runner) =>
        new(new AdbClient(runner, () => "adb.exe"), _store) { SettleDelay = TimeSpan.Zero, PersistDelay = TimeSpan.Zero };

    private static async Task<JobSnapshot> RunAsync(Func<Job, Task> work)
    {
        var job = new Job("test", "test", TimeProvider.System);
        await work(job);
        return job.Snapshot(0);
    }

    [Fact]
    public async Task First_visit_suggests_the_safe_group_and_measures_ram()
    {
        var state = await Service(Device()).GetStateAsync(Serial);

        Assert.Equal("G070AB1234567890", state.DeviceId);
        Assert.False(state.HasBackups);
        var photos = state.Items.Single(i => i.Id == "photos");
        Assert.True(photos.Selected);
        Assert.Equal((26_734L + 1_024) * 1024, photos.RamBytes);
        Assert.False(state.Items.Single(i => i.Id == "alexa").Selected);
        Assert.False(state.Items.Single(i => i.Id == "prime").Selected);
        // Items the device does not have are not listed.
        Assert.DoesNotContain(state.Items, i => i.Id == "kindle");
    }

    [Fact]
    public async Task Apply_saves_the_original_state_first_and_reports_protected_packages()
    {
        var runner = Device("", List(Photos, Music))
            .On($"-s {Serial} shell pm disable-user --user 0 {Photos}", $"Package {Photos} new state: disabled-user\n")
            .On($"-s {Serial} shell pm disable-user --user 0 {Music}", $"Package {Music} new state: disabled-user\n")
            .On($"-s {Serial} shell pm disable-user --user 0 {Metrics}", "", "java.lang.SecurityException: Shell cannot change component state", 255);

        var result = await RunAsync(job => Service(runner).ApplyAsync(Serial, ["photos", "music", "telemetry", "prime"], null, job));

        Assert.Equal(JobState.Done, result.State);
        Assert.Contains(result.Lines, l => l.Kind == LogKind.Warning && l.Text.Contains(Metrics));
        Assert.Contains("RAM libre", result.Summary);
        Assert.DoesNotContain(runner.Calls, c => c.Contains(Prime) || c.Contains(Alexa));

        var backup = Assert.Single(_store.List("G070AB1234567890"));
        Assert.Equal("Estado original del Fire Stick", backup.Description);
        Assert.True(backup.PackagesEnabled[Photos]);
        Assert.False(backup.PackagesEnabled.ContainsKey(Prime));
        Assert.Equal([Music, Photos], _store.GetDevice("G070AB1234567890").DisabledByArgos);
    }

    [Fact]
    public async Task Apply_with_nothing_to_change_does_not_create_a_backup()
    {
        var result = await RunAsync(job => Service(Device(List(Photos))).ApplyAsync(Serial, ["photos"], null, job));

        Assert.Equal("No había cambios que aplicar.", result.Summary);
        Assert.Empty(_store.List("G070AB1234567890"));
    }

    [Fact]
    public async Task Restore_turns_packages_back_on_and_backs_up_the_current_state()
    {
        var original = _store.Create("G070AB1234567890", "Estado original del Fire Stick",
            new Dictionary<string, bool> { [Photos] = true, [Music] = true, [Metrics] = true });
        var runner = Device(List(Photos, Music), "")
            .On($"-s {Serial} shell pm enable {Photos}", $"Package {Photos} new state: enabled\n")
            .On($"-s {Serial} shell pm enable {Music}", $"Package {Music} new state: enabled\n");

        var result = await RunAsync(job => Service(runner).RestoreAsync(Serial, original.Id, job));

        Assert.Equal(JobState.Done, result.State);
        Assert.Contains($"-s {Serial} shell pm enable {Photos}", runner.Calls);
        Assert.DoesNotContain(runner.Calls, c => c.Contains($"enable {Metrics}"));
        Assert.Equal(2, _store.List("G070AB1234567890").Count);
        Assert.Empty(_store.GetDevice("G070AB1234567890").DisabledByArgos);
    }

    [Fact]
    public async Task Speed_and_privacy_settings_are_backed_up_and_written()
    {
        var runner = Device(List(Photos));
        runner.OnPrefix($"-s {Serial} shell settings ", "");
        var tuning = new Tuning.TuningChoice("0.5", LimitAdTracking: true, NoUsageData: false, QuietNotifications: false);

        var result = await RunAsync(job => Service(runner).ApplyAsync(Serial, ["photos"], tuning, job));

        Assert.Equal(JobState.Done, result.State);
        Assert.Contains($"-s {Serial} shell settings put global window_animation_scale '0.5'", runner.Calls);
        Assert.Contains($"-s {Serial} shell settings put global animator_duration_scale '0.5'", runner.Calls);
        Assert.Contains($"-s {Serial} shell settings put secure limit_ad_tracking '1'", runner.Calls);
        Assert.Contains($"-s {Serial} shell settings put secure advertisingIdApp:interestBasedAds:value '0'", runner.Calls);
        // Already as wanted: not touched.
        Assert.DoesNotContain(runner.Calls, c => c.Contains("USAGE_METRICS_UPLOAD_ENABLED '"));

        var backup = Assert.Single(_store.List("G070AB1234567890"));
        Assert.Equal("1.0", backup.Settings!["global/window_animation_scale"]);
        Assert.Null(backup.Settings["global/animator_duration_scale"]);
    }

    [Fact]
    public async Task Restore_puts_settings_back_and_removes_the_ones_that_did_not_exist()
    {
        var original = _store.Create("G070AB1234567890", "Estado original del Fire Stick", new Dictionary<string, bool>(),
            new Dictionary<string, string?> { ["global/window_animation_scale"] = "0.5", ["global/animator_duration_scale"] = null, ["global/evil"] = "x" });
        var runner = Device();
        runner.OnPrefix($"-s {Serial} shell settings ", "");
        // The device now has animator_duration_scale set, which did not exist in the backup.
        runner.OnFirst($"-s {Serial} shell settings list global", "window_animation_scale=1.0\nanimator_duration_scale=1.0\n");

        await RunAsync(job => Service(runner).RestoreAsync(Serial, original.Id, job));

        Assert.Contains($"-s {Serial} shell settings put global window_animation_scale '0.5'", runner.Calls);
        Assert.Contains($"-s {Serial} shell settings delete global animator_duration_scale", runner.Calls);
        Assert.DoesNotContain(runner.Calls, c => c.Contains("evil"));
    }

    [Fact]
    public async Task Alexa_coming_back_after_a_restart_is_not_reported_as_reactivated()
    {
        _store.Create("G070AB1234567890", "Estado original del Fire Stick", new Dictionary<string, bool> { [Alexa] = true });
        // Fire OS turns com.amazon.vizzini back on at every start.
        _store.SaveDevice("G070AB1234567890", new DeviceRecord { DisabledByArgos = [Alexa] });

        var state = await Service(Device()).GetStateAsync(Serial);

        Assert.False(state.Items.Single(i => i.Id == "alexa").Reactivated);
    }

    [Fact]
    public async Task Packages_turned_back_on_by_an_update_are_flagged_and_ticked()
    {
        _store.Create("G070AB1234567890", "Estado original del Fire Stick", new Dictionary<string, bool> { [Photos] = true });
        _store.SaveDevice("G070AB1234567890", new DeviceRecord { DisabledByArgos = [Photos, Music] });

        var state = await Service(Device(List(Music))).GetStateAsync(Serial);

        var photos = state.Items.Single(i => i.Id == "photos");
        Assert.True(photos.Reactivated);
        Assert.True(photos.Selected);
        Assert.False(state.Items.Single(i => i.Id == "music").Reactivated);
        // After the first visit the boxes show the real state, not the suggestion.
        Assert.False(state.Items.Single(i => i.Id == "telemetry").Selected);
    }
}
