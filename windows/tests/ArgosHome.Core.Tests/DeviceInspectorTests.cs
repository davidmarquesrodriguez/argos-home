using ArgosHome.Core.Adb;
using ArgosHome.Core.Device;

namespace ArgosHome.Core.Tests;

public class DeviceInspectorTests
{
    private const string Serial = "192.168.1.47:5555";

    private static FakeProcessRunner BaseRunner(string packages) => new FakeProcessRunner()
        .On($"-s {Serial} shell getprop", """
            [ro.build.version.name]: [Fire OS 8.1.0.3 (PS8130/4022)]
            [ro.build.version.release]: [11]
            [ro.product.model]: [AFTKRT]
            [ro.product.manufacturer]: [Amazon]
            """)
        .On($"-s {Serial} shell cat /proc/meminfo", "MemTotal: 1974676 kB\nMemAvailable: 1102336 kB\n")
        .On($"-s {Serial} shell df -k /data", "Filesystem 1K-blocks Used Available Use% Mounted on\n/dev/block/dm-5 10645216 1325504 9301760 13% /data\n")
        .On($"-s {Serial} shell pm list packages app.argos.iptv", packages);

    [Fact]
    public async Task Inspect_reads_model_system_memory_storage_and_argos_tv()
    {
        // Argos Home (app.argos.home) is also installed and must not be taken for ARGOS TV.
        var runner = BaseRunner("package:app.argos.home\npackage:app.argos.iptv\n")
            .On($"-s {Serial} shell dumpsys package app.argos.iptv", "versionName=1.14.0-beta\n");
        var inspector = new DeviceInspector(new AdbClient(runner, () => "adb.exe"));

        var info = await inspector.InspectAsync(Serial);

        Assert.Equal("AFTKRT", info.ModelCode);
        Assert.Equal("Fire TV Stick 4K Max (2.ª generación)", info.ModelName);
        Assert.Equal("Fire OS 8.1.0.3 (PS8130/4022)", info.SystemVersion);
        Assert.Equal(1102336L * 1024, info.RamAvailableBytes);
        Assert.Equal(9301760L * 1024, info.StorageAvailableBytes);
        Assert.Equal(new InstalledApp("app.argos.iptv", "1.14.0-beta"), info.ArgosTv);
        Assert.Equal(1, runner.Processes);
    }

    [Fact]
    public async Task Answers_cut_short_are_an_error_and_never_look_empty()
    {
        var client = new AdbClient(new CutRunner(), () => "adb.exe");

        Assert.Equal(["1", "2"], await client.ShellAllAsync(Serial, ["one", "two"]));
        await Assert.ThrowsAsync<TimeoutException>(() => client.ShellAllAsync(Serial, ["one", "two", "three"]));
    }

    /// <summary>Real adb output with Windows line endings that stops after the second command.</summary>
    private sealed class CutRunner : Processes.IProcessRunner
    {
        public Task<Processes.ProcessResult> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Task.FromResult(new Processes.ProcessResult(0, "1\r\n@@argos-home@@\r\n2", "", false));
    }

    [Fact]
    public async Task Inspect_reports_argos_tv_as_missing_and_keeps_unknown_model_codes()
    {
        var runner = BaseRunner("package:app.argos.home\n");
        var inspector = new DeviceInspector(new AdbClient(runner, () => "adb.exe"));

        var info = await inspector.InspectAsync(Serial);

        Assert.Null(info.ArgosTv);
        Assert.Equal("ZZZ1", FireTvModels.NameFor("ZZZ1"));
    }
}
