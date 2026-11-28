using System.Globalization;
using System.Text.RegularExpressions;

namespace ArgosHome.Core.Adb;

public enum ConnectOutcome
{
    /// <summary>adb reports the connection; the device may still need the user to accept it on the TV.</summary>
    Connected,
    /// <summary>The TV refused the key: the user has to accept the prompt on the TV.</summary>
    Unauthorized,
    /// <summary>Nothing answers on that address and port (wrong IP, TV off, or ADB debugging off).</summary>
    Unreachable,
    /// <summary>Any other error.</summary>
    Failed,
}

public enum DeviceState
{
    Device,
    Unauthorized,
    Offline,
    NotFound,
    Unknown,
}

public sealed record MemoryInfo(long TotalBytes, long AvailableBytes);

public sealed record StorageInfo(long TotalBytes, long AvailableBytes);

/// <summary>Pure functions that turn adb output into data. Kept separate so they can be unit tested.</summary>
public static partial class AdbParsers
{
    public static ConnectOutcome ParseConnect(string output)
    {
        var text = output.Trim().ToLowerInvariant();
        if (text.Contains("failed to authenticate") || text.Contains("unauthorized"))
        {
            return ConnectOutcome.Unauthorized;
        }
        if (text.Contains("connected to"))
        {
            // Covers "connected to x" and "already connected to x".
            return ConnectOutcome.Connected;
        }
        if (text.Contains("cannot connect") || text.Contains("no route to host") || text.Contains("timed out")
            || text.Contains("connection refused") || text.Contains("actively refused") || text.Contains("10061")
            || text.Contains("10060") || text.Contains("unable to connect"))
        {
            return ConnectOutcome.Unreachable;
        }
        return ConnectOutcome.Failed;
    }

    /// <summary>Parses <c>adb get-state</c> output, or the error it prints when the device is missing.</summary>
    public static DeviceState ParseState(string output)
    {
        var text = output.Trim().ToLowerInvariant();
        if (text.Contains("unauthorized")) return DeviceState.Unauthorized;
        if (text.Contains("offline")) return DeviceState.Offline;
        if (text.Contains("not found")) return DeviceState.NotFound;
        if (text == "device" || text.EndsWith("\ndevice", StringComparison.Ordinal)) return DeviceState.Device;
        return DeviceState.Unknown;
    }

    /// <summary>Parses the full <c>getprop</c> listing: lines like <c>[ro.product.model]: [AFTKRT]</c>.</summary>
    public static IReadOnlyDictionary<string, string> ParseGetprop(string output)
    {
        var props = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match match in GetpropLine().Matches(output))
        {
            props[match.Groups["key"].Value] = match.Groups["value"].Value;
        }
        return props;
    }

    /// <summary>Parses <c>/proc/meminfo</c>. Uses MemAvailable, which is what Android itself reports as free.</summary>
    public static MemoryInfo? ParseMemInfo(string output)
    {
        long? total = null, available = null;
        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("MemTotal:", StringComparison.Ordinal)) total = ReadKilobytes(line);
            else if (line.StartsWith("MemAvailable:", StringComparison.Ordinal)) available = ReadKilobytes(line);
        }
        return total is { } t && available is { } a ? new MemoryInfo(t, a) : null;
    }

    /// <summary>
    /// Parses <c>df -k /data</c>. Toybox prints: Filesystem 1K-blocks Used Available Use% Mounted on.
    /// The device column can be long, so the numbers are read from the end of the line.
    /// </summary>
    public static StorageInfo? ParseDf(string output)
    {
        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("Filesystem", StringComparison.OrdinalIgnoreCase)) continue;

            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 6) continue;

            // ... <1K-blocks> <Used> <Available> <Use%> <Mounted on>
            var totalText = parts[^5];
            var availableText = parts[^3];
            if (long.TryParse(totalText, NumberStyles.None, CultureInfo.InvariantCulture, out var totalKb)
                && long.TryParse(availableText, NumberStyles.None, CultureInfo.InvariantCulture, out var availableKb))
            {
                return new StorageInfo(totalKb * 1024, availableKb * 1024);
            }
        }
        return null;
    }

    /// <summary>Parses <c>pm list packages</c>: lines like <c>package:com.example.app</c>.</summary>
    public static IReadOnlyList<string> ParsePackages(string output) =>
        output.Split('\n')
              .Select(l => l.Trim())
              .Where(l => l.StartsWith("package:", StringComparison.Ordinal))
              .Select(l => l["package:".Length..])
              .Where(p => p.Length > 0)
              .ToList();

    /// <summary>Parses <c>settings list &lt;namespace&gt;</c>: one "name=value" per line. Values may contain "=".</summary>
    public static IReadOnlyDictionary<string, string> ParseSettingsList(string output)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            var eq = line.IndexOf('=');
            if (eq > 0) result[line[..eq]] = line[(eq + 1)..];
        }
        return result;
    }

    /// <summary>
    /// The TV's HDMI input the Fire Stick is plugged into, from its CEC physical address in
    /// <c>dumpsys hdmi_control</c> ("physical_address: 0x4000" is HDMI 4). Null when unknown.
    /// </summary>
    public static int? ParseHdmiPort(string output)
    {
        var match = PhysicalAddress().Match(output);
        if (!match.Success) return null;
        var port = Convert.ToInt32(match.Groups["p"].Value, 16);
        return port is >= 1 and <= 9 ? port : null;
    }

    [GeneratedRegex(@"physical_address:\s*0x(?<p>[0-9a-fA-F])[0-9a-fA-F]{3}\b")]
    private static partial Regex PhysicalAddress();

    /// <summary>Reads <c>versionCode=</c> from <c>dumpsys package &lt;name&gt;</c> (a line like "versionCode=3 minSdk=25 targetSdk=35").</summary>
    public static long? ParseVersionCode(string dumpsysOutput)
    {
        var match = VersionCodeLine().Match(dumpsysOutput);
        return match.Success && long.TryParse(match.Groups["v"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var code) ? code : null;
    }

    /// <summary>Reads <c>versionName=</c> from <c>dumpsys package &lt;name&gt;</c>.</summary>
    public static string? ParseVersionName(string dumpsysOutput)
    {
        var match = VersionNameLine().Match(dumpsysOutput);
        return match.Success ? match.Groups["v"].Value.Trim() : null;
    }

    /// <summary>
    /// Reads the "Total PSS by process" block of <c>dumpsys meminfo</c>:
    /// lines like <c>    26,734K: com.amazon.bueller.photos (pid 8088)</c>. Returns bytes per process name.
    /// </summary>
    public static IReadOnlyDictionary<string, long> ParseProcessMemory(string output)
    {
        var result = new Dictionary<string, long>(StringComparer.Ordinal);
        var inBlock = false;
        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (!inBlock)
            {
                inBlock = line.TrimStart().StartsWith("Total PSS by process", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (line.Trim().Length == 0) break;

            var match = ProcessPssLine().Match(line);
            if (!match.Success) continue;
            var digits = match.Groups["kb"].Value.Replace(",", "").Replace(".", "");
            if (!long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var kb)) continue;

            var name = match.Groups["name"].Value;
            result[name] = result.GetValueOrDefault(name) + kb * 1024;
        }
        return result;
    }

    /// <summary>
    /// <c>pm disable-user</c> and <c>pm enable</c> print "Package x new state: …" when they work,
    /// and an exception or "Error:" when Amazon protects the package.
    /// </summary>
    public static bool ParsePackageStateChanged(string output) =>
        output.Contains("new state:", StringComparison.OrdinalIgnoreCase)
        && !output.Contains("Exception", StringComparison.Ordinal);

    private static long? ReadKilobytes(string line)
    {
        var match = KilobytesValue().Match(line);
        return match.Success && long.TryParse(match.Groups["kb"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var kb)
            ? kb * 1024
            : null;
    }

    [GeneratedRegex(@"^\[(?<key>[^\]]+)\]:\s*\[(?<value>.*)\]\s*$", RegexOptions.Multiline)]
    private static partial Regex GetpropLine();

    [GeneratedRegex(@"(?<kb>\d+)\s*kB", RegexOptions.IgnoreCase)]
    private static partial Regex KilobytesValue();

    [GeneratedRegex(@"^\s*(?<kb>[\d,\.]+)K:\s+(?<name>\S+)\s+\(pid")]
    private static partial Regex ProcessPssLine();

    [GeneratedRegex(@"versionCode=(?<v>\d+)")]
    private static partial Regex VersionCodeLine();

    [GeneratedRegex(@"versionName=(?<v>[^\r\n]+)")]
    private static partial Regex VersionNameLine();
}
