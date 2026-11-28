using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace ArgosHome.Core.Network;

/// <summary>
/// Looks for devices with ADB over Wi-Fi enabled (TCP port 5555 open) on the PC's local networks.
/// Only scans private /24 networks of active adapters that have a gateway.
/// </summary>
public sealed class NetworkScanner
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromMilliseconds(400);
    private const int MaxParallel = 64;

    public async Task<IReadOnlyList<string>> FindAdbHostsAsync(int port = 5555, CancellationToken ct = default)
    {
        var candidates = LocalSubnetHosts().ToList();
        var found = new List<string>();
        using var gate = new SemaphoreSlim(MaxParallel);

        var probes = candidates.Select(async ip =>
        {
            await gate.WaitAsync(ct);
            try
            {
                if (await IsPortOpenAsync(ip, port, ct))
                {
                    lock (found) found.Add(ip.ToString());
                }
            }
            finally
            {
                gate.Release();
            }
        });
        await Task.WhenAll(probes);

        return found.OrderBy(ip => IPAddress.Parse(ip).GetAddressBytes()[3]).ToList();
    }

    /// <summary>All addresses .1-.254 of each local private /24 network, excluding the PC's own address.</summary>
    public static IEnumerable<IPAddress> LocalSubnetHosts()
    {
        var seen = new HashSet<string>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up
                || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            var props = nic.GetIPProperties();
            if (!props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
            {
                continue;
            }

            foreach (var unicast in props.UnicastAddresses)
            {
                var address = unicast.Address;
                if (address.AddressFamily != AddressFamily.InterNetwork || !IsPrivate(address)) continue;

                var bytes = address.GetAddressBytes();
                var prefix = $"{bytes[0]}.{bytes[1]}.{bytes[2]}";
                if (!seen.Add(prefix)) continue;

                for (var last = 1; last <= 254; last++)
                {
                    if (last == bytes[3]) continue;
                    yield return IPAddress.Parse($"{prefix}.{last}");
                }
            }
        }
    }

    public static bool IsPrivate(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return b[0] == 10
            || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
            || (b[0] == 192 && b[1] == 168);
    }

    private static async Task<bool> IsPortOpenAsync(IPAddress ip, int port, CancellationToken ct)
    {
        using var client = new TcpClient();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ProbeTimeout);
        try
        {
            await client.ConnectAsync(ip, port, timeout.Token);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return false;
        }
    }
}
