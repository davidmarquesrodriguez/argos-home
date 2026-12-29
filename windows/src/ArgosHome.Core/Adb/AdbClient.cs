using ArgosHome.Core.Processes;

namespace ArgosHome.Core.Adb;

public sealed class AdbNotFoundException() : Exception("No se encuentra adb.exe.");

/// <summary>Thin wrapper over adb.exe. Every call has a timeout so a stuck TV never freezes the app.</summary>
public sealed class AdbClient
{
    public const int DefaultPort = 5555;

    private static readonly TimeSpan ShortTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);

    private readonly IProcessRunner _runner;
    private readonly Func<string?> _findAdb;

    public AdbClient(IProcessRunner runner, AdbLocator locator)
        : this(runner, locator.Find)
    {
    }

    public AdbClient(IProcessRunner runner, Func<string?> findAdb)
    {
        _runner = runner;
        _findAdb = findAdb;
    }

    public string? AdbPath => _findAdb();

    public static string SerialFor(string host, int port = DefaultPort) => $"{host}:{port}";

    public async Task<(ConnectOutcome Outcome, string Output)> ConnectAsync(string host, int port = DefaultPort, CancellationToken ct = default)
    {
        var result = await RunAsync(["connect", SerialFor(host, port)], ConnectTimeout, ct);
        if (result.TimedOut)
        {
            return (ConnectOutcome.Unreachable, "Tiempo de espera agotado.");
        }
        var output = result.AllOutput.Trim();
        return (AdbParsers.ParseConnect(output), output);
    }

    public async Task DisconnectAsync(string serial, CancellationToken ct = default) =>
        await RunAsync(["disconnect", serial], ShortTimeout, ct);

    public async Task<DeviceState> GetStateAsync(string serial, CancellationToken ct = default)
    {
        var result = await RunAsync(["-s", serial, "get-state"], ShortTimeout, ct);
        return result.TimedOut ? DeviceState.Unknown : AdbParsers.ParseState(result.AllOutput);
    }

    /// <summary>Runs a shell command on the device and returns its standard output.</summary>
    public async Task<string> ShellAsync(string serial, string command, CancellationToken ct = default, TimeSpan? timeout = null) =>
        (await ShellResultAsync(serial, command, ct, timeout)).StdOut;

    /// <summary>Printed between the answers of <see cref="ShellAllAsync"/>.</summary>
    internal const string Separator = "; echo; echo @@argos-home@@; ";

    /// <summary>
    /// Runs several read commands in a single adb process and returns the output of each, in order. Starting
    /// adb.exe and opening the connection costs more than most of these commands.
    /// </summary>
    public async Task<IReadOnlyList<string>> ShellAllAsync(string serial, IReadOnlyList<string> commands, CancellationToken ct = default, TimeSpan? timeout = null)
    {
        var output = (await ShellAsync(serial, string.Join(Separator, commands), ct, timeout ?? BatchTimeout)).ReplaceLineEndings("\n");
        var parts = output.Split("\n@@argos-home@@\n");
        // Fewer answers means the connection dropped halfway. An empty one could pass for "nothing is disabled" and end up in a backup.
        return parts.Length == commands.Count ? parts : throw new TimeoutException("Se ha cortado la conexión con el Fire Stick. Prueba otra vez.");
    }

    private static readonly TimeSpan BatchTimeout = TimeSpan.FromSeconds(20);

    /// <summary>Runs a shell command and returns everything it printed, for commands that report errors on stderr.</summary>
    public async Task<ProcessResult> ShellResultAsync(string serial, string command, CancellationToken ct = default, TimeSpan? timeout = null)
    {
        var result = await RunAsync(["-s", serial, "shell", command], timeout ?? ShortTimeout, ct);
        if (result.TimedOut)
        {
            throw new TimeoutException($"El Fire Stick no respondió a «{command}».");
        }
        return result;
    }

    /// <summary>
    /// Installs or updates an APK. <c>-r</c> keeps the app's data; without <c>-d</c> Android refuses
    /// to install an older version over a newer one.
    /// </summary>
    public async Task<ProcessResult> InstallAsync(string serial, string apkPath, CancellationToken ct = default)
    {
        var result = await RunAsync(["-s", serial, "install", "-r", apkPath], InstallTimeout, ct);
        if (result.TimedOut)
        {
            throw new TimeoutException("La instalación ha tardado demasiado. Comprueba la conexión con el Fire Stick.");
        }
        return result;
    }

    private static readonly TimeSpan InstallTimeout = TimeSpan.FromMinutes(3);

    private Task<ProcessResult> RunAsync(IReadOnlyList<string> args, TimeSpan timeout, CancellationToken ct)
    {
        var adb = AdbPath ?? throw new AdbNotFoundException();
        return _runner.RunAsync(adb, args, timeout, ct);
    }
}
