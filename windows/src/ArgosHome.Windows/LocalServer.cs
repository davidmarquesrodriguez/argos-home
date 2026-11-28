using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArgosHome.Core.Adb;
using ArgosHome.Core.Apps;
using ArgosHome.Core.Benchmark;
using ArgosHome.Core.Backups;
using ArgosHome.Core.Cleanup;
using ArgosHome.Core.Device;
using ArgosHome.Core.Jobs;
using ArgosHome.Core.Launcher;
using ArgosHome.Core.Network;
using ArgosHome.Core.Processes;
using ArgosHome.Core.Settings;
using ArgosHome.Core.Tuning;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

namespace ArgosHome.Windows;

/// <summary>
/// Local web server, bound to 127.0.0.1 only. It serves the embedded React app and the /api the app uses.
/// </summary>
internal sealed class LocalServer : IDisposable
{
    public const int DevPort = 5180;
    private const string TokenHeader = "X-Argos-Token";

    private readonly WebApplication _app;

    private LocalServer(WebApplication app, string baseUrl)
    {
        _app = app;
        BaseUrl = baseUrl;
    }

    public string BaseUrl { get; }

    public static async Task<LocalServer> StartAsync(string token, int port)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, port));
        builder.Logging.ClearProviders();

        builder.Services.ConfigureHttpJsonOptions(o =>
            o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
        builder.Services.AddSingleton<IProcessRunner, ProcessRunner>();
        builder.Services.AddSingleton<AdbLocator>();
        builder.Services.AddSingleton<AdbClient>();
        builder.Services.AddSingleton<SettingsStore>();
        builder.Services.AddSingleton<ConnectionService>();
        builder.Services.AddSingleton<DeviceInspector>();
        builder.Services.AddSingleton<NetworkScanner>();
        builder.Services.AddSingleton<BackupStore>();
        builder.Services.AddSingleton<CleanupService>();
        builder.Services.AddSingleton<JobManager>();
        builder.Services.AddSingleton<IBundledLauncher, EmbeddedLauncher>();
        builder.Services.AddSingleton<LauncherService>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(new HttpClient { Timeout = TimeSpan.FromMinutes(5) });
        builder.Services.AddSingleton<QuickActions>();
        builder.Services.AddSingleton<ArgosTvService>();
        builder.Services.AddSingleton<AppsService>();
        builder.Services.AddSingleton<BenchmarkService>();

        var app = builder.Build();

        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/api") && !IsTrusted(context, token))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            await next();
        });

        app.Use(async (context, next) =>
        {
            try
            {
                await next();
            }
            catch (AdbNotFoundException)
            {
                await Problem(context, StatusCodes.Status503ServiceUnavailable, "adb-missing", "No se encuentra adb.exe en este PC.");
            }
            catch (TimeoutException ex)
            {
                await Problem(context, StatusCodes.Status504GatewayTimeout, "timeout", ex.Message);
            }
        });

        var files = new ManifestEmbeddedFileProvider(typeof(LocalServer).Assembly, "wwwroot");
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = files });

        Api.Map(app);

        app.MapFallback(async context =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            var index = files.GetFileInfo("index.html");
            if (!index.Exists)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                await context.Response.WriteAsync("Falta la interfaz: compila el proyecto web (npm run build).");
                return;
            }
            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.SendFileAsync(index);
        });

        await app.StartAsync();
        var actualPort = new Uri(app.Urls.First()).Port;
        return new LocalServer(app, $"http://127.0.0.1:{actualPort}/");
    }

    /// <summary>
    /// The request must carry the session token and target 127.0.0.1 by name, which also blocks DNS-rebinding tricks.
    /// </summary>
    private static bool IsTrusted(HttpContext context, string token)
    {
        var hostOk = context.Request.Host.Host is "127.0.0.1" or "localhost";
        var sent = context.Request.Headers[TokenHeader].ToString();
        var tokenOk = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(sent), Encoding.UTF8.GetBytes(token));
        return hostOk && tokenOk;
    }

    internal static Task Problem(HttpContext context, int status, string code, string message)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(new ApiError(code, message));
    }

    public void Dispose()
    {
        using var stopTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        _app.StopAsync(stopTimeout.Token).GetAwaiter().GetResult();
        ((IDisposable)_app).Dispose();
    }
}

internal sealed record ApiError(string Code, string Message);
