using ArgosHome.Core.Adb;
using ArgosHome.Core.Apps;
using ArgosHome.Core.Benchmark;
using ArgosHome.Core.Backups;
using ArgosHome.Core.Cleanup;
using ArgosHome.Core.Device;
using ArgosHome.Core.Jobs;
using ArgosHome.Core.Launcher;
using ArgosHome.Core.Network;
using ArgosHome.Core.Settings;
using ArgosHome.Core.Tuning;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;

namespace ArgosHome.Windows;

internal sealed record ConnectRequest(string? Host);

internal sealed record ApplyRequest(IReadOnlyList<string>? Selected, TuningChoice? Tuning);

internal sealed record BenchmarkRequest(string? Label);

internal sealed record HomeButtonRequest(bool Enabled);

internal sealed record StatusResponse(bool AdbFound, string? AdbPath, string? AdbVersion, string? LastHost, string? ConnectedSerial, string AppVersion);

/// <summary>HTTP endpoints used by the React app: connection, device status, clean-up and backups.</summary>
internal static partial class Api
{
    private const long MaxApkBytes = 1024L * 1024 * 1024;

    public static void Map(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/status", async (AdbClient adb, SettingsStore settings, ConnectionService connection, CancellationToken ct) =>
        {
            var path = adb.AdbPath;
            var version = path is null ? null : await adb.GetVersionAsync(ct);
            var appVersion = typeof(Api).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
            return new StatusResponse(path is not null, path, version, settings.Load().LastHost, connection.CurrentSerial, appVersion);
        });

        api.MapPost("/scan", async (NetworkScanner scanner, CancellationToken ct) =>
            new { hosts = await scanner.FindAdbHostsAsync(ct: ct) });

        api.MapPost("/connect", (ConnectRequest request, ConnectionService connection, CancellationToken ct) =>
            connection.ConnectAsync(request.Host ?? string.Empty, ct));

        api.MapPost("/connect/check", (ConnectionService connection, CancellationToken ct) =>
            connection.CheckAsync(ct));

        api.MapPost("/disconnect", async (ConnectionService connection, CancellationToken ct) =>
        {
            await connection.DisconnectAsync(ct);
            return Results.NoContent();
        });

        api.MapGet("/device", (HttpContext context, ConnectionService connection, DeviceInspector inspector, CancellationToken ct) =>
            WithDevice(context, connection, serial => inspector.InspectAsync(serial, ct)));

        // Phase 2: clean-up, backups and the log of the change in progress.
        api.MapGet("/cleanup", (HttpContext context, ConnectionService connection, CleanupService cleanup, CancellationToken ct) =>
            WithDevice(context, connection, serial => cleanup.GetStateAsync(serial, ct)));

        api.MapPost("/cleanup/apply", (HttpContext context, ApplyRequest request, ConnectionService connection, CleanupService cleanup, JobManager jobs) =>
            StartJob(context, connection, jobs, "Aplicando cambios",
                (serial, job) => cleanup.ApplyAsync(serial, request.Selected ?? [], request.Tuning, job)));

        api.MapGet("/backups", (HttpContext context, ConnectionService connection, CleanupService cleanup, CancellationToken ct) =>
            WithDevice(context, connection, serial => cleanup.ListBackupsAsync(serial, ct)));

        api.MapPost("/backups/{id}/restore", (HttpContext context, string id, ConnectionService connection, CleanupService cleanup, JobManager jobs) =>
        {
            if (!BackupStore.IsValidId(id))
            {
                return LocalServer.Problem(context, StatusCodes.Status404NotFound, "backup-not-found", "No encuentro esa copia de seguridad.");
            }
            return StartJob(context, connection, jobs, "Deshaciendo cambios", (serial, job) => cleanup.RestoreAsync(serial, id, job));
        });

        // Phase 3: "Ahora mismo" actions, ARGOS TV and performance measurements.
        api.MapPost("/quick/close-apps", (HttpContext context, ConnectionService connection, QuickActions quick, JobManager jobs) =>
            StartJob(context, connection, jobs, "Cerrando apps", (serial, job) => quick.CloseBackgroundAppsAsync(serial, job)));

        api.MapPost("/quick/clear-caches", (HttpContext context, ConnectionService connection, QuickActions quick, JobManager jobs) =>
            StartJob(context, connection, jobs, "Vaciando cachés", (serial, job) => quick.ClearCachesAsync(serial, job)));

        api.MapGet("/argostv", (HttpContext context, ConnectionService connection, ArgosTvService argos, CancellationToken ct) =>
            WithDevice(context, connection, serial => argos.GetStatusAsync(serial, ct)));

        api.MapPost("/argostv/install", (HttpContext context, ConnectionService connection, ArgosTvService argos, JobManager jobs) =>
            StartJob(context, connection, jobs, "Instalando ARGOS TV", (serial, job) => argos.InstallAsync(serial, job)));

        // Aplicaciones: the user's own apps, uninstalling them and installing an APK from the PC.
        api.MapGet("/apps", (HttpContext context, ConnectionService connection, AppsService apps, CancellationToken ct) =>
            WithDevice(context, connection, serial => apps.ListAsync(serial, ct)));

        api.MapPost("/apps/{package}/uninstall", (HttpContext context, string package, ConnectionService connection, AppsService apps, JobManager jobs) =>
        {
            if (!PackageName().IsMatch(package))
            {
                return LocalServer.Problem(context, StatusCodes.Status400BadRequest, "bad-package", "Ese nombre de app no es válido.");
            }
            return StartJob(context, connection, jobs, $"Desinstalando {AppLabels.For(package)}", (serial, job) => apps.UninstallAsync(serial, package, job));
        });

        // The page sends the .apk file as the raw request body; the answer says what installing it would do.
        api.MapPost("/apps/apk", async (HttpContext context, string? name, ConnectionService connection, AppsService apps, CancellationToken ct) =>
        {
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            {
                limit.MaxRequestBodySize = MaxApkBytes;
            }
            if (context.Request.ContentLength is > MaxApkBytes)
            {
                await LocalServer.Problem(context, StatusCodes.Status413PayloadTooLarge, "too-large", "El archivo es demasiado grande para ser un APK.");
                return;
            }
            try
            {
                await WithDevice(context, connection, serial => apps.CheckUploadAsync(serial, context.Request.Body, name ?? "app.apk", ct));
            }
            catch (InvalidApkException ex)
            {
                await LocalServer.Problem(context, StatusCodes.Status422UnprocessableEntity, "invalid-apk", ex.Message);
            }
        });

        api.MapPost("/apps/apk/{token}/install", (HttpContext context, string token, ConnectionService connection, AppsService apps, JobManager jobs) =>
            StartJob(context, connection, jobs, "Instalando el APK", (serial, job) => apps.InstallUploadAsync(serial, token, job)));

        api.MapGet("/benchmarks", (HttpContext context, ConnectionService connection, BenchmarkService bench, CancellationToken ct) =>
            WithDevice(context, connection, serial => bench.ListAsync(serial, ct)));

        api.MapPost("/benchmarks/run", (HttpContext context, BenchmarkRequest request, ConnectionService connection, BenchmarkService bench, JobManager jobs) =>
            StartJob(context, connection, jobs, "Midiendo el rendimiento", (serial, job) => bench.RunAsync(serial, request.Label, job)));

        // Phase 4: the Android launcher.
        api.MapGet("/launcher", (HttpContext context, ConnectionService connection, LauncherService launcher, CancellationToken ct) =>
            WithDevice(context, connection, serial => launcher.GetStatusAsync(serial, ct)));

        api.MapPost("/launcher/install", (HttpContext context, ConnectionService connection, LauncherService launcher, JobManager jobs) =>
            StartJob(context, connection, jobs, "Instalando el launcher", (serial, job) => launcher.InstallAsync(serial, job)));

        api.MapPost("/launcher/home-button", (HttpContext context, HomeButtonRequest request, ConnectionService connection, LauncherService launcher, CancellationToken ct) =>
            WithDevice(context, connection, async serial =>
            {
                await launcher.SetHomeButtonAsync(serial, request.Enabled, ct);
                return await launcher.GetStatusAsync(serial, ct);
            }));

        api.MapGet("/jobs/{id}", async (HttpContext context, string id, int? from, JobManager jobs) =>
        {
            if (jobs.Get(id) is not { } job)
            {
                await LocalServer.Problem(context, StatusCodes.Status404NotFound, "job-not-found", "Esa operación ya no existe.");
                return;
            }
            await context.Response.WriteAsJsonAsync(job.Snapshot(from ?? 0));
        });
    }

    private static async Task WithDevice<T>(HttpContext context, ConnectionService connection, Func<string, Task<T>> read)
    {
        if (connection.CurrentSerial is not { } serial)
        {
            await NotConnected(context);
            return;
        }
        await context.Response.WriteAsJsonAsync(await read(serial));
    }

    /// <summary>Starts a change in the background and returns its id; the page then follows its log.</summary>
    private static async Task StartJob(HttpContext context, ConnectionService connection, JobManager jobs, string title, Func<string, Job, Task> work)
    {
        if (connection.CurrentSerial is not { } serial)
        {
            await NotConnected(context);
            return;
        }
        var job = jobs.TryStart(title, j => work(serial, j));
        if (job is null)
        {
            await LocalServer.Problem(context, StatusCodes.Status409Conflict, "busy", "Ya hay otro cambio en marcha. Espera a que termine.");
            return;
        }
        context.Response.StatusCode = StatusCodes.Status202Accepted;
        await context.Response.WriteAsJsonAsync(new { jobId = job.Id });
    }

    private static Task NotConnected(HttpContext context) =>
        LocalServer.Problem(context, StatusCodes.Status409Conflict, "not-connected", "No hay ningún Fire Stick conectado.");

    [System.Text.RegularExpressions.GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z0-9_]+)+$")]
    private static partial System.Text.RegularExpressions.Regex PackageName();
}
