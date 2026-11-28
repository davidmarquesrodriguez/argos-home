using System.Net;
using System.Net.Sockets;
using ArgosHome.Core.Adb;
using ArgosHome.Core.Settings;

namespace ArgosHome.Core.Device;

public enum ConnectionStatus
{
    /// <summary>Connected and authorized: the app can talk to the Fire Stick.</summary>
    Connected,
    /// <summary>The TV is showing the "Allow USB debugging?" prompt and the user has not accepted yet.</summary>
    WaitingForApproval,
    /// <summary>Nothing answers on that IP.</summary>
    Unreachable,
    /// <summary>The text typed is not an IPv4 address.</summary>
    InvalidAddress,
    /// <summary>adb.exe is not installed or could not be found.</summary>
    AdbMissing,
    Disconnected,
    Failed,
}

public sealed record ConnectionResult(ConnectionStatus Status, string? Serial, string? Detail = null);

/// <summary>Keeps track of the Fire Stick the app is working with. One device at a time.</summary>
public sealed class ConnectionService(AdbClient adb, SettingsStore settings)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _host;

    public string? CurrentSerial { get; private set; }

    public async Task<ConnectionResult> ConnectAsync(string hostText, CancellationToken ct = default)
    {
        if (!TryParseIPv4(hostText, out var host))
        {
            return new ConnectionResult(ConnectionStatus.InvalidAddress, null);
        }
        if (adb.AdbPath is null)
        {
            return new ConnectionResult(ConnectionStatus.AdbMissing, null);
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (CurrentSerial is { } previous && previous != AdbClient.SerialFor(host))
            {
                await adb.DisconnectAsync(previous, ct);
                CurrentSerial = null;
            }

            _host = host;
            return await ConnectAndCheckAsync(host, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Re-checks the device the user is connecting to. The page calls this every few seconds
    /// while it waits for the user to accept the prompt on the TV.
    /// </summary>
    public async Task<ConnectionResult> CheckAsync(CancellationToken ct = default)
    {
        if (_host is null)
        {
            return new ConnectionResult(ConnectionStatus.Disconnected, null);
        }

        await _gate.WaitAsync(ct);
        try
        {
            var serial = AdbClient.SerialFor(_host);
            var state = await adb.GetStateAsync(serial, ct);
            return state switch
            {
                DeviceState.Device => MarkConnected(_host),
                DeviceState.Unauthorized => new ConnectionResult(ConnectionStatus.WaitingForApproval, serial),
                // After the user accepts, adb sometimes leaves the device offline until it reconnects.
                _ => await ConnectAndCheckAsync(_host, ct),
            };
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_host is not null)
            {
                await adb.DisconnectAsync(AdbClient.SerialFor(_host), ct);
            }
            _host = null;
            CurrentSerial = null;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<ConnectionResult> ConnectAndCheckAsync(string host, CancellationToken ct)
    {
        var serial = AdbClient.SerialFor(host);
        var (outcome, output) = await adb.ConnectAsync(host, ct: ct);

        switch (outcome)
        {
            case ConnectOutcome.Unreachable:
                CurrentSerial = null;
                return new ConnectionResult(ConnectionStatus.Unreachable, null, output);
            case ConnectOutcome.Unauthorized:
                CurrentSerial = null;
                return new ConnectionResult(ConnectionStatus.WaitingForApproval, serial, output);
            case ConnectOutcome.Failed:
                CurrentSerial = null;
                return new ConnectionResult(ConnectionStatus.Failed, null, output);
        }

        var state = await adb.GetStateAsync(serial, ct);
        return state == DeviceState.Device
            ? MarkConnected(host)
            : new ConnectionResult(ConnectionStatus.WaitingForApproval, serial, state.ToString());
    }

    private ConnectionResult MarkConnected(string host)
    {
        CurrentSerial = AdbClient.SerialFor(host);
        settings.Save(settings.Load() with { LastHost = host });
        return new ConnectionResult(ConnectionStatus.Connected, CurrentSerial);
    }

    public static bool TryParseIPv4(string? text, out string host)
    {
        host = string.Empty;
        var trimmed = text?.Trim() ?? string.Empty;
        // Accept "192.168.1.47" and also "192.168.1.47:5555" pasted from elsewhere.
        if (trimmed.EndsWith($":{AdbClient.DefaultPort}", StringComparison.Ordinal))
        {
            trimmed = trimmed[..^($":{AdbClient.DefaultPort}".Length)];
        }
        if (trimmed.Count(c => c == '.') != 3
            || !IPAddress.TryParse(trimmed, out var ip)
            || ip.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }
        host = ip.ToString();
        return true;
    }
}
