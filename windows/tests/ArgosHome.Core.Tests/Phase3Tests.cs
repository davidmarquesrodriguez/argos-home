using System.Net;
using ArgosHome.Core.Adb;
using ArgosHome.Core.Apps;
using ArgosHome.Core.Benchmark;
using ArgosHome.Core.Jobs;
using ArgosHome.Core.Tuning;

namespace ArgosHome.Core.Tests;

public class Phase3Tests
{
    private const string Serial = "192.168.1.131:5555";

    [Theory]
    [InlineData("1.14.0", "1.13.0", 1)]
    [InlineData("1.13.0", "1.13.0", 0)]
    [InlineData("1.13", "1.13.0", 0)]
    [InlineData("1.9.0", "1.13.0", -1)]
    [InlineData("1.14.0-beta+5", "1.13.2", 1)]
    public void Versions_compare_by_number(string a, string b, int sign) =>
        Assert.Equal(sign, Math.Sign(ArgosTvService.Compare(a, b)));

    private sealed class FakeHttp(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(answer(request));
    }

    private const string ReleaseJson = """
        { "tag_name": "v1.13.0", "assets": [
          { "name": "ARGOS-TV-android-arm64-v8a.apk", "size": 1, "browser_download_url": "https://github.com/davidmarquesrodriguez/argos-tv-releases/releases/download/v1.13.0/arm64.apk" },
          { "name": "ARGOS-TV-android-armeabi-v7a.apk", "size": 3, "browser_download_url": "https://github.com/davidmarquesrodriguez/argos-tv-releases/releases/download/v1.13.0/ARGOS-TV-android-armeabi-v7a.apk" } ] }
        """;

    [Fact]
    public async Task A_newer_test_build_of_argos_tv_is_left_alone()
    {
        var runner = new FakeProcessRunner()
            .On($"-s {Serial} shell pm list packages app.argos.iptv", "package:app.argos.iptv\n")
            .On($"-s {Serial} shell dumpsys package app.argos.iptv", "versionName=1.14.0\n");
        var http = new HttpClient(new FakeHttp(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(ReleaseJson) }));
        var service = new ArgosTvService(new AdbClient(runner, () => "adb.exe"), http, TimeProvider.System);

        var status = await service.GetStatusAsync(Serial);
        var job = new Job("t", "t", TimeProvider.System);
        await service.InstallAsync(Serial, job);

        Assert.Equal("1.14.0", status.Installed);
        Assert.Equal("1.13.0", status.Latest);
        Assert.True(status.InstalledIsNewer);
        Assert.False(status.CanInstall);
        Assert.Equal("Ya tienes ARGOS TV al día.", job.Snapshot(0).Summary);
        Assert.DoesNotContain(runner.Calls, c => c.Contains(" install "));
    }

    [Fact]
    public async Task Argos_tv_status_survives_no_internet()
    {
        var runner = new FakeProcessRunner().On($"-s {Serial} shell pm list packages app.argos.iptv", "");
        var http = new HttpClient(new FakeHttp(_ => throw new HttpRequestException("sin red")));
        var service = new ArgosTvService(new AdbClient(runner, () => "adb.exe"), http, TimeProvider.System);

        var status = await service.GetStatusAsync(Serial);

        Assert.Null(status.Installed);
        Assert.NotNull(status.Error);
        Assert.False(status.CanInstall);
    }

    [Fact]
    public void Tuning_is_read_back_from_the_settings_it_writes()
    {
        var choice = new TuningChoice("0", LimitAdTracking: true, NoUsageData: true, QuietNotifications: true);
        Assert.Equal(choice, TuningCatalog.Read(TuningCatalog.Desired(choice)));
        Assert.False(new TuningChoice("0.3; reboot", false, false, false).IsValid);
    }

    [Fact]
    public void Cpu_and_start_times_are_parsed()
    {
        Assert.Equal((Total: 1000L, Idle: 700L), BenchmarkService.ParseCpu("cpu  100 0 100 600 100 50 50 0 0 0"));
        Assert.Equal(1234, BenchmarkService.ParseTotalTime("Status: ok\nLaunchState: COLD\nActivity: x\nTotalTime: 1234\nWaitTime: 1250\nComplete\n"));
        Assert.Null(BenchmarkService.ParseTotalTime("Error: Activity not started"));
    }

    [Fact]
    public void Launcher_frames_are_parsed()
    {
        const string dump = "Stats since: 1ns\nTotal frames rendered: 200\nJanky frames: 25 (12.50%)\n50th percentile: 8ms\n90th percentile: 21ms\n95th percentile: 30ms\n";
        Assert.Equal(new NavigationFrames(200, 12.5, 21), BenchmarkService.ParseGfxInfo(dump));
        Assert.Null(BenchmarkService.ParseGfxInfo("Total frames rendered: 0\nJanky frames: 0 (0.00%)\n90th percentile: 4950ms\n"));
        Assert.Null(BenchmarkService.ParseGfxInfo("No process found for: app.argos.home"));
    }

    [Fact]
    public void Measurements_saved_before_navigation_existed_still_load()
    {
        const string old = """{"Id":"1","At":"2026-12-01T10:00:00+00:00","Label":"Antes","RamAvailableBytes":1,"RamTotalBytes":2,"Processes":3,"CpuBusyPercent":4.5,"AmazonRamBytes":5,"HomeScreen":"x","HomeScreenRamBytes":6,"AppStarts":[],"DisabledApps":0,"ArgosHomeActive":true}""";
        var result = System.Text.Json.JsonSerializer.Deserialize<BenchmarkResult>(old)!;
        Assert.Equal("Antes", result.Label);
        Assert.Null(result.Navigation);
    }

    [Fact]
    public void Settings_lists_keep_values_with_equals_signs()
    {
        var settings = AdbParsers.ParseSettingsList("a=1\nb=x=y\n\nbroken\n");
        Assert.Equal("x=y", settings["b"]);
        Assert.Equal(2, settings.Count);
    }
}
