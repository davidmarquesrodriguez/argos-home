using ArgosHome.Core.Adb;
using ArgosHome.Core.Device;
using ArgosHome.Core.Settings;

namespace ArgosHome.Core.Tests;

public sealed class ConnectionServiceTests : IDisposable
{
    private const string Ip = "192.168.1.47";
    private const string Serial = "192.168.1.47:5555";
    private readonly string _settingsPath = Path.Combine(Path.GetTempPath(), $"argoshome-test-{Guid.NewGuid():N}.json");

    private (ConnectionService Service, FakeProcessRunner Runner, SettingsStore Settings) Create(Func<string?>? findAdb = null)
    {
        var runner = new FakeProcessRunner();
        var settings = new SettingsStore(_settingsPath);
        var adb = new AdbClient(runner, findAdb ?? (() => "adb.exe"));
        return (new ConnectionService(adb, settings), runner, settings);
    }

    [Fact]
    public async Task Connect_succeeds_and_remembers_the_ip()
    {
        var (service, runner, settings) = Create();
        runner.On($"connect {Serial}", $"connected to {Serial}")
              .On($"-s {Serial} get-state", "device");

        var result = await service.ConnectAsync(Ip);

        Assert.Equal(ConnectionStatus.Connected, result.Status);
        Assert.Equal(Serial, service.CurrentSerial);
        Assert.Equal(Ip, settings.Load().LastHost);
    }

    [Fact]
    public async Task Connect_waits_while_the_tv_prompt_is_not_accepted_then_connects()
    {
        var (service, runner, _) = Create();
        runner.On($"connect {Serial}", $"connected to {Serial}")
              .OnSequence($"-s {Serial} get-state", "error: device unauthorized.", "error: device unauthorized.", "device");

        var first = await service.ConnectAsync(Ip);
        Assert.Equal(ConnectionStatus.WaitingForApproval, first.Status);
        Assert.Null(service.CurrentSerial);

        var second = await service.CheckAsync();
        Assert.Equal(ConnectionStatus.WaitingForApproval, second.Status);

        var third = await service.CheckAsync();
        Assert.Equal(ConnectionStatus.Connected, third.Status);
        Assert.Equal(Serial, service.CurrentSerial);
    }

    [Fact]
    public async Task Connect_reports_unreachable_ip()
    {
        var (service, runner, settings) = Create();
        runner.On($"connect {Serial}", $"cannot connect to {Serial}: (10061)");

        var result = await service.ConnectAsync(Ip);

        Assert.Equal(ConnectionStatus.Unreachable, result.Status);
        Assert.Null(service.CurrentSerial);
        Assert.Null(settings.Load().LastHost);
    }

    [Fact]
    public async Task Connect_rejects_text_that_is_not_an_ip_without_calling_adb()
    {
        var (service, runner, _) = Create();

        var result = await service.ConnectAsync("salon-tv");

        Assert.Equal(ConnectionStatus.InvalidAddress, result.Status);
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task Connect_reports_missing_adb()
    {
        var (service, _, _) = Create(findAdb: () => null);
        var result = await service.ConnectAsync(Ip);
        Assert.Equal(ConnectionStatus.AdbMissing, result.Status);
    }

    [Fact]
    public async Task Check_reconnects_when_the_device_went_offline()
    {
        var (service, runner, _) = Create();
        runner.On($"connect {Serial}", $"already connected to {Serial}")
              .OnSequence($"-s {Serial} get-state", "error: device unauthorized.", "error: device offline", "device");

        await service.ConnectAsync(Ip);
        var result = await service.CheckAsync();

        Assert.Equal(ConnectionStatus.Connected, result.Status);
        Assert.Equal(2, runner.Calls.Count(c => c == $"connect {Serial}"));
    }

    [Fact]
    public async Task Disconnect_forgets_the_device()
    {
        var (service, runner, _) = Create();
        runner.On($"connect {Serial}", $"connected to {Serial}")
              .On($"-s {Serial} get-state", "device")
              .On($"disconnect {Serial}", $"disconnected {Serial}");

        await service.ConnectAsync(Ip);
        await service.DisconnectAsync();

        Assert.Null(service.CurrentSerial);
        Assert.Equal(ConnectionStatus.Disconnected, (await service.CheckAsync()).Status);
    }

    [Theory]
    [InlineData("192.168.1.47", true, "192.168.1.47")]
    [InlineData(" 192.168.1.47 ", true, "192.168.1.47")]
    [InlineData("192.168.1.47:5555", true, "192.168.1.47")]
    [InlineData("192.168.1", false, "")]
    [InlineData("300.1.1.1", false, "")]
    [InlineData("fe80::1", false, "")]
    [InlineData("", false, "")]
    public void TryParseIPv4_accepts_only_ipv4(string text, bool ok, string expected)
    {
        Assert.Equal(ok, ConnectionService.TryParseIPv4(text, out var host));
        Assert.Equal(expected, host);
    }

    public void Dispose()
    {
        if (File.Exists(_settingsPath)) File.Delete(_settingsPath);
    }
}
