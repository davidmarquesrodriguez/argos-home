using ArgosHome.Core.Adb;
using ArgosHome.Core.Jobs;
using ArgosHome.Core.Launcher;

namespace ArgosHome.Core.Tests;

public class LauncherServiceTests
{
    private const string Serial = "192.168.1.131:5555";
    private const string Home = LauncherService.HomeButtonComponent;

    private sealed class FakeBundle(LauncherVersion? version) : IBundledLauncher
    {
        public LauncherVersion? Version { get; } = version;
        public Task<string> ExtractAsync(CancellationToken ct = default) => Task.FromResult(@"C:\temp\argos-home.apk");
    }

    private static FakeProcessRunner Device(string? installedDump, string accessibility = "null", string a11yOn = "0", string listeners = "null") =>
        new FakeProcessRunner()
            .On($"-s {Serial} shell pm list packages app.argos.home", installedDump is null ? "" : "package:app.argos.home\n")
            .On($"-s {Serial} shell dumpsys package app.argos.home", installedDump ?? "")
            .On($"-s {Serial} shell settings get secure enabled_accessibility_services", accessibility + "\n")
            .On($"-s {Serial} shell settings get secure accessibility_enabled", a11yOn + "\n")
            .On($"-s {Serial} shell settings get secure enabled_notification_listeners", listeners + "\n")
            .On($"-s {Serial} install -r C:\\temp\\argos-home.apk", "Performing Streamed Install\nSuccess\n")
            .On($"-s {Serial} shell cmd notification allow_listener {LauncherService.MediaListenerComponent}", "")
            .On($"-s {Serial} shell cmd package compile -m speed -f app.argos.home", "Success\n")
            .On($"-s {Serial} shell settings put secure accessibility_enabled 1", "")
            .On($"-s {Serial} shell dumpsys hdmi_control", "    mDeviceInfo: CEC: logical_address: 0x04 device_type: 4 vendor_id: 3303 display_name: Fire TV power_status: 0 physical_address: 0x4000 port_id: 0\n")
            .On($"-s {Serial} shell am start -n app.argos.home/.MainActivity --ei fire_tv_hdmi 4", "");

    private static LauncherService Service(FakeProcessRunner runner, long bundledCode = 2) =>
        new(new AdbClient(runner, () => "adb.exe"), new FakeBundle(new LauncherVersion(bundledCode, "0.2.0")));

    private static async Task<JobSnapshot> RunAsync(Func<Job, Task> work)
    {
        var job = new Job("t", "t", TimeProvider.System);
        await work(job);
        return job.Snapshot(0);
    }

    [Fact]
    public async Task First_install_grants_now_playing_and_turns_on_the_home_button()
    {
        var runner = Device(installedDump: null)
            .On($"-s {Serial} shell settings put secure enabled_accessibility_services '{Home}'", "");

        var result = await RunAsync(job => Service(runner).InstallAsync(Serial, job));

        Assert.Equal(JobState.Done, result.State);
        Assert.Contains($"-s {Serial} install -r C:\\temp\\argos-home.apk", runner.Calls);
        Assert.Contains($"-s {Serial} shell cmd notification allow_listener {LauncherService.MediaListenerComponent}", runner.Calls);
        Assert.Contains($"-s {Serial} shell settings put secure enabled_accessibility_services '{Home}'", runner.Calls);
        Assert.Contains($"-s {Serial} shell am start -n app.argos.home/.MainActivity --ei fire_tv_hdmi 4", runner.Calls);
    }

    [Fact]
    public async Task The_launcher_is_compiled_after_installing_and_before_opening()
    {
        var runner = Device("versionCode=1\n");

        var result = await RunAsync(job => Service(runner).InstallAsync(Serial, job));

        var compile = runner.Calls.IndexOf($"-s {Serial} shell cmd package compile -m speed -f app.argos.home");
        Assert.True(compile > runner.Calls.FindIndex(c => c.Contains(" install ")));
        Assert.True(compile < runner.Calls.FindIndex(c => c.Contains("am start")));
        Assert.DoesNotContain(result.Lines, l => l.Kind == LogKind.Warning);
    }

    [Fact]
    public async Task A_failed_compilation_does_not_fail_the_install()
    {
        var runner = Device("versionCode=1\n").OnFirst($"-s {Serial} shell cmd package compile -m speed -f app.argos.home", "Failure: package not found");

        var result = await RunAsync(job => Service(runner).InstallAsync(Serial, job));

        Assert.Equal(JobState.Done, result.State);
        Assert.Contains(result.Lines, l => l.Kind == LogKind.Warning);
    }

    [Fact]
    public async Task A_newer_launcher_on_the_device_is_never_replaced()
    {
        var runner = Device("versionCode=5 minSdk=25 targetSdk=35\n    versionName=0.5.0\n");

        var result = await RunAsync(job => Service(runner, bundledCode: 2).InstallAsync(Serial, job));

        Assert.Equal("Ya tienes una versión más nueva del launcher.", result.Summary);
        Assert.DoesNotContain(runner.Calls, c => c.Contains(" install "));
    }

    [Fact]
    public async Task An_update_keeps_the_users_home_button_choice()
    {
        var runner = Device("versionCode=1 minSdk=25 targetSdk=35\n    versionName=0.1.0\n");

        await RunAsync(job => Service(runner).InstallAsync(Serial, job));

        Assert.Contains($"-s {Serial} install -r C:\\temp\\argos-home.apk", runner.Calls);
        Assert.DoesNotContain(runner.Calls, c => c.Contains("enabled_accessibility_services '"));
    }

    [Fact]
    public async Task Home_button_is_added_and_removed_without_touching_other_services()
    {
        const string other = "com.example/.Reader";
        var runner = Device("versionCode=1\n", accessibility: $"{other}:{Home}", a11yOn: "1")
            .On($"-s {Serial} shell settings put secure enabled_accessibility_services '{other}'", "");
        var service = Service(runner);

        await service.SetHomeButtonAsync(Serial, false);

        Assert.Contains($"-s {Serial} shell settings put secure enabled_accessibility_services '{other}'", runner.Calls);
        Assert.Contains($"-s {Serial} shell settings put secure accessibility_enabled 1", runner.Calls);
    }

    [Fact]
    public async Task Status_reports_versions_and_permissions()
    {
        var runner = Device("versionCode=1 minSdk=25\n    versionName=0.1.0\n", accessibility: Home, a11yOn: "1", listeners: LauncherService.MediaListenerComponent);

        var status = await Service(runner, bundledCode: 2).GetStatusAsync(Serial);

        Assert.Equal(new LauncherVersion(1, "0.1.0"), status.Installed);
        Assert.True(status.UpdateAvailable);
        Assert.True(status.HomeButton);
        Assert.True(status.NowPlayingAccess);
    }
}
