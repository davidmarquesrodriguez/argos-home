using System.Net;
using System.Text.RegularExpressions;
using ArgosHome.Core.Apps;
using ArgosHome.Core.Backups;
using ArgosHome.Core.Jobs;
using ArgosHome.Core.Tuning;

namespace ArgosHome.Windows;

internal sealed record ConnectRequest(string? Host);

internal sealed record ApplyRequest(IReadOnlyList<string>? Selected, TuningChoice? Tuning);

internal sealed record BenchmarkRequest(string? Label);

internal sealed record HomeButtonRequest(bool Enabled);

internal sealed record StatusResponse(bool AdbFound, string? AdbPath, string? LastHost, string? ConnectedSerial, string AppVersion);

/// <summary>HTTP endpoints used by the React app: connection, device status, clean-up and backups.</summary>
internal sealed partial class Api(Services services)
{
    private const long MaxApkBytes = 1024L * 1024 * 1024;

    public Task HandleAsync(ApiRequest request)
    {
        var ct = request.Stop;
        // "/api/backups/123/restore" → ["backups", "123", "restore"]
        var path = request.Path.Split('/', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(Uri.UnescapeDataString).ToArray();
        return (request.Method, path) switch
        {
            ("GET", ["status"]) => StatusAsync(request),
            ("POST", ["scan"]) => ScanAsync(request),
            ("POST", ["connect"]) => ConnectAsync(request),
            ("POST", ["connect", "check"]) => CheckAsync(request),
            ("POST", ["disconnect"]) => DisconnectAsync(request),
            ("GET", ["device"]) => WithDevice(request, serial => services.Inspector.InspectAsync(serial, ct)),

            // Clean-up, backups and the log of the change in progress.
            ("GET", ["cleanup"]) => WithDevice(request, serial => services.Cleanup.GetStateAsync(serial, ct)),
            ("POST", ["cleanup", "apply"]) => ApplyAsync(request),
            ("GET", ["backups"]) => WithDevice(request, serial => services.Cleanup.ListBackupsAsync(serial, ct)),
            ("POST", ["backups", var id, "restore"]) => BackupStore.IsValidId(id)
                ? StartJob(request, "Deshaciendo cambios", (serial, job) => services.Cleanup.RestoreAsync(serial, id, job))
                : request.ProblemAsync(HttpStatusCode.NotFound, "backup-not-found", "No encuentro esa copia de seguridad."),
            ("GET", ["jobs", var id]) => JobAsync(request, id),

            // "Ahora mismo" actions, ARGOS TV and performance measurements.
            ("POST", ["quick", "close-apps"]) => StartJob(request, "Cerrando apps", (serial, job) => services.Quick.CloseBackgroundAppsAsync(serial, job)),
            ("POST", ["quick", "clear-caches"]) => StartJob(request, "Vaciando cachés", (serial, job) => services.Quick.ClearCachesAsync(serial, job)),
            ("GET", ["argostv"]) => WithDevice(request, serial => services.ArgosTv.GetStatusAsync(serial, ct)),
            ("POST", ["argostv", "install"]) => StartJob(request, "Instalando ARGOS TV", (serial, job) => services.ArgosTv.InstallAsync(serial, job)),
            ("GET", ["benchmarks"]) => WithDevice(request, serial => services.Benchmark.ListAsync(serial, ct)),
            ("POST", ["benchmarks", "run"]) => BenchmarkAsync(request),

            // Aplicaciones: the user's own apps, uninstalling them and installing an APK from the PC.
            ("GET", ["apps"]) => WithDevice(request, serial => services.Apps.ListAsync(serial, ct)),
            ("POST", ["apps", "apk"]) => CheckApkAsync(request),
            ("POST", ["apps", "apk", var token, "install"]) => StartJob(request, "Instalando el APK", (serial, job) => services.Apps.InstallUploadAsync(serial, token, job)),
            ("POST", ["apps", var package, "uninstall"]) => PackageName().IsMatch(package)
                ? StartJob(request, $"Desinstalando {AppLabels.For(package)}", (serial, job) => services.Apps.UninstallAsync(serial, package, job))
                : request.ProblemAsync(HttpStatusCode.BadRequest, "bad-package", "Ese nombre de app no es válido."),

            // The Android launcher.
            ("GET", ["launcher"]) => WithDevice(request, serial => services.Launcher.GetStatusAsync(serial, ct)),
            ("POST", ["launcher", "install"]) => StartJob(request, "Instalando el launcher", (serial, job) => services.Launcher.InstallAsync(serial, job)),
            ("POST", ["launcher", "home-button"]) => HomeButtonAsync(request),

            _ => NotFound(request),
        };
    }

    private Task StatusAsync(ApiRequest request)
    {
        var adb = services.Adb.AdbPath;
        var version = typeof(Api).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        return request.ReplyAsync(new StatusResponse(adb is not null, adb, services.Settings.Load().LastHost, services.Connection.CurrentSerial, version));
    }

    private async Task ScanAsync(ApiRequest request) =>
        await request.ReplyAsync(new { hosts = await services.Scanner.FindAdbHostsAsync(ct: request.Stop) });

    private async Task ConnectAsync(ApiRequest request)
    {
        var body = await request.ReadAsync<ConnectRequest>();
        await request.ReplyAsync(await services.Connection.ConnectAsync(body.Host ?? string.Empty, request.Stop));
    }

    private async Task CheckAsync(ApiRequest request) => await request.ReplyAsync(await services.Connection.CheckAsync(request.Stop));

    private async Task DisconnectAsync(ApiRequest request)
    {
        await services.Connection.DisconnectAsync(request.Stop);
        request.Reply(HttpStatusCode.NoContent);
    }

    private async Task ApplyAsync(ApiRequest request)
    {
        var body = await request.ReadAsync<ApplyRequest>();
        await StartJob(request, "Aplicando cambios", (serial, job) => services.Cleanup.ApplyAsync(serial, body.Selected ?? [], body.Tuning, job));
    }

    private async Task BenchmarkAsync(ApiRequest request)
    {
        var body = await request.ReadAsync<BenchmarkRequest>();
        await StartJob(request, "Midiendo el rendimiento", (serial, job) => services.Benchmark.RunAsync(serial, body.Label, job));
    }

    private async Task HomeButtonAsync(ApiRequest request)
    {
        var body = await request.ReadAsync<HomeButtonRequest>();
        await WithDevice(request, async serial =>
        {
            await services.Launcher.SetHomeButtonAsync(serial, body.Enabled, request.Stop);
            return await services.Launcher.GetStatusAsync(serial, request.Stop);
        });
    }

    /// <summary>The page sends the .apk file as the raw request body; the answer says what installing it would do.</summary>
    private async Task CheckApkAsync(ApiRequest request)
    {
        if (request.Length < 0)
        {
            await request.ProblemAsync(HttpStatusCode.LengthRequired, "no-length", "No se sabe cuánto ocupa el archivo.");
            return;
        }
        if (request.Length > MaxApkBytes)
        {
            await request.ProblemAsync(HttpStatusCode.RequestEntityTooLarge, "too-large", "El archivo es demasiado grande para ser un APK.");
            return;
        }
        try
        {
            await WithDevice(request, serial => services.Apps.CheckUploadAsync(serial, request.Body, request.Query("name") ?? "app.apk", request.Stop));
        }
        catch (InvalidApkException ex)
        {
            await request.ProblemAsync(HttpStatusCode.UnprocessableEntity, "invalid-apk", ex.Message);
        }
    }

    private Task JobAsync(ApiRequest request, string id) => services.Jobs.Get(id) is { } job
        ? request.ReplyAsync(job.Snapshot(int.TryParse(request.Query("from"), out var from) ? from : 0))
        : request.ProblemAsync(HttpStatusCode.NotFound, "job-not-found", "Esa operación ya no existe.");

    private async Task WithDevice<T>(ApiRequest request, Func<string, Task<T>> read)
    {
        if (services.Connection.CurrentSerial is { } serial) await request.ReplyAsync(await read(serial));
        else await NotConnected(request);
    }

    /// <summary>Starts a change in the background and returns its id; the page then follows its log.</summary>
    private Task StartJob(ApiRequest request, string title, Func<string, Job, Task> work)
    {
        if (services.Connection.CurrentSerial is not { } serial) return NotConnected(request);
        return services.Jobs.TryStart(title, job => work(serial, job)) is { } started
            ? request.ReplyAsync(new { jobId = started.Id }, HttpStatusCode.Accepted)
            : request.ProblemAsync(HttpStatusCode.Conflict, "busy", "Ya hay otro cambio en marcha. Espera a que termine.");
    }

    private static Task NotConnected(ApiRequest request) =>
        request.ProblemAsync(HttpStatusCode.Conflict, "not-connected", "No hay ningún Fire Stick conectado.");

    private static Task NotFound(ApiRequest request)
    {
        request.Reply(HttpStatusCode.NotFound);
        return Task.CompletedTask;
    }

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z0-9_]+)+$")]
    private static partial Regex PackageName();
}
