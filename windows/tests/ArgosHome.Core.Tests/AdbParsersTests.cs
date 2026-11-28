using ArgosHome.Core.Adb;

namespace ArgosHome.Core.Tests;

public class AdbParsersTests
{
    [Theory]
    [InlineData("    mDeviceInfo: CEC: logical_address: 0x04 device_type: 4 physical_address: 0x4000 port_id: 0", 4)]
    [InlineData("physical_address: 0x1000", 1)]
    [InlineData("physical_address: 0x0000", null)]
    [InlineData("HDMI-CEC is not supported", null)]
    public void Hdmi_port_comes_from_the_cec_physical_address(string output, int? port) =>
        Assert.Equal(port, AdbParsers.ParseHdmiPort(output));

    [Theory]
    [InlineData("connected to 192.168.1.47:5555", ConnectOutcome.Connected)]
    [InlineData("already connected to 192.168.1.47:5555", ConnectOutcome.Connected)]
    [InlineData("failed to authenticate to 192.168.1.47:5555", ConnectOutcome.Unauthorized)]
    [InlineData("cannot connect to 192.168.1.47:5555: No se puede establecer una conexión ya que el equipo de destino denegó expresamente dicha conexión. (10061)", ConnectOutcome.Unreachable)]
    [InlineData("cannot connect to 192.168.1.99:5555: A connection attempt failed (10060)", ConnectOutcome.Unreachable)]
    [InlineData("failed to connect to '192.168.1.47:5555': Connection refused", ConnectOutcome.Unreachable)]
    [InlineData("something unexpected", ConnectOutcome.Failed)]
    public void ParseConnect_recognises_adb_messages(string output, ConnectOutcome expected) =>
        Assert.Equal(expected, AdbParsers.ParseConnect(output));

    [Theory]
    [InlineData("device\n", DeviceState.Device)]
    [InlineData("error: device unauthorized.\nThis adb server's $ADB_VENDOR_KEYS is not set", DeviceState.Unauthorized)]
    [InlineData("error: device offline", DeviceState.Offline)]
    [InlineData("error: device '192.168.1.47:5555' not found", DeviceState.NotFound)]
    [InlineData("", DeviceState.Unknown)]
    public void ParseState_maps_get_state_output(string output, DeviceState expected) =>
        Assert.Equal(expected, AdbParsers.ParseState(output));

    [Fact]
    public void ParseGetprop_reads_keys_and_values_including_empty_ones()
    {
        const string output = """
            [ro.build.version.name]: [Fire OS 8.1.0.3 (PS8130/4022)]
            [ro.build.version.release]: [11]
            [ro.product.model]: [AFTKRT]
            [ro.product.manufacturer]: [Amazon]
            [persist.empty]: []
            """;

        var props = AdbParsers.ParseGetprop(output);

        Assert.Equal("Fire OS 8.1.0.3 (PS8130/4022)", props["ro.build.version.name"]);
        Assert.Equal("AFTKRT", props["ro.product.model"]);
        Assert.Equal("", props["persist.empty"]);
        Assert.Equal(5, props.Count);
    }

    [Fact]
    public void ParseGetprop_handles_windows_line_endings()
    {
        var props = AdbParsers.ParseGetprop("[a]: [1]\r\n[b]: [2]\r\n");
        Assert.Equal("1", props["a"]);
        Assert.Equal("2", props["b"]);
    }

    [Fact]
    public void ParseMemInfo_uses_total_and_available_in_bytes()
    {
        const string output = """
            MemTotal:        1974676 kB
            MemFree:          212044 kB
            MemAvailable:    1102336 kB
            Buffers:            4396 kB
            """;

        var info = AdbParsers.ParseMemInfo(output);

        Assert.NotNull(info);
        Assert.Equal(1974676L * 1024, info.TotalBytes);
        Assert.Equal(1102336L * 1024, info.AvailableBytes);
    }

    [Fact]
    public void ParseMemInfo_returns_null_when_fields_are_missing() =>
        Assert.Null(AdbParsers.ParseMemInfo("MemTotal: 100 kB"));

    [Fact]
    public void ParseDf_reads_data_partition()
    {
        const string output = """
            Filesystem                                   1K-blocks    Used Available Use% Mounted on
            /dev/block/by-name/userdata                   10645216 1325504   9301760  13% /data
            """;

        var info = AdbParsers.ParseDf(output);

        Assert.NotNull(info);
        Assert.Equal(10645216L * 1024, info.TotalBytes);
        Assert.Equal(9301760L * 1024, info.AvailableBytes);
    }

    [Fact]
    public void ParseDf_returns_null_for_unexpected_output() =>
        Assert.Null(AdbParsers.ParseDf("df: /data: Permission denied"));

    [Fact]
    public void ParsePackages_strips_prefix_and_ignores_noise()
    {
        var packages = AdbParsers.ParsePackages("package:com.amazon.avod\r\npackage:es.argostv.app\n\nWARNING: x\n");
        Assert.Equal(["com.amazon.avod", "es.argostv.app"], packages);
    }

    [Fact]
    public void ParseVersionName_reads_first_version()
    {
        const string dump = """
            Packages:
              Package [es.argostv.app] (a1b2c3):
                versionCode=11400 minSdk=24 targetSdk=34
                versionName=1.14.0-beta
            """;
        Assert.Equal("1.14.0-beta", AdbParsers.ParseVersionName(dump));
    }

    [Fact]
    public void ParseVersionName_returns_null_when_absent() =>
        Assert.Null(AdbParsers.ParseVersionName("Unable to find package"));
}
