using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArgosHome.Core.Adb;

namespace ArgosHome.Windows;

/// <summary>
/// Local web server, bound to 127.0.0.1 only. It serves the embedded React app and the /api the app uses.
/// It is the HttpListener that comes with .NET: a handful of routes for one window do not need ASP.NET Core,
/// which made the .exe a fifth bigger.
/// </summary>
internal sealed class LocalServer : IDisposable
{
    public const int DevPort = 5180;
    private const string TokenHeader = "X-Argos-Token";
    private const string WebPrefix = "wwwroot/";
    private static readonly Assembly Assembly = typeof(LocalServer).Assembly;

    /// <summary>The React build inside the .exe, by its path from the root of the site.</summary>
    private static readonly IReadOnlyDictionary<string, string> Files = Assembly.GetManifestResourceNames()
        .Select(name => (Name: name, Path: name.Replace('\\', '/')))
        .Where(f => f.Path.StartsWith(WebPrefix, StringComparison.Ordinal))
        .ToDictionary(f => f.Path[WebPrefix.Length..], f => f.Name, StringComparer.OrdinalIgnoreCase);

    private readonly HttpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly byte[] _token;
    private readonly Services _services;
    private readonly Api _api;

    private LocalServer(HttpListener listener, string baseUrl, string token)
    {
        _listener = listener;
        _token = Encoding.UTF8.GetBytes(token);
        _services = new Services();
        _api = new Api(_services);
        BaseUrl = baseUrl;
    }

    public string BaseUrl { get; }

    /// <summary>Port 0 takes any free one.</summary>
    public static LocalServer Start(string token, int port)
    {
        for (var attempt = 1; ; attempt++)
        {
            var url = $"http://127.0.0.1:{(port == 0 ? FreePort() : port)}/";
            var listener = new HttpListener();
            listener.Prefixes.Add(url);
            try
            {
                listener.Start();
            }
            catch (HttpListenerException) when (port == 0 && attempt < 5)
            {
                // Another program took the port in between: try with a different one.
                listener.Close();
                continue;
            }
            var server = new LocalServer(listener, url, token);
            _ = Task.Run(server.ListenAsync);
            return server;
        }
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private async Task ListenAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                if (_stop.IsCancellationRequested) return;
                continue;
            }
            _ = Task.Run(() => ServeAsync(context));
        }
    }

    private async Task ServeAsync(HttpListenerContext context)
    {
        var request = new ApiRequest(context, _stop.Token);
        try
        {
            if (request.Path == "/api" || request.Path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
            {
                if (IsTrusted(context.Request)) await ApiAsync(request);
                else context.Response.StatusCode = (int)HttpStatusCode.Forbidden;
            }
            else
            {
                await FileAsync(context);
            }
        }
        catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or OperationCanceledException or IOException)
        {
            // The window closed or gave up on the request: there is nobody to answer.
        }
        catch (Exception)
        {
            try { context.Response.StatusCode = (int)HttpStatusCode.InternalServerError; } catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { }
        }
        finally
        {
            try { context.Response.Close(); } catch (Exception ex) when (ex is HttpListenerException or InvalidOperationException) { context.Response.Abort(); }
        }
    }

    private async Task ApiAsync(ApiRequest request)
    {
        try
        {
            await _api.HandleAsync(request);
        }
        catch (AdbNotFoundException)
        {
            await request.ProblemAsync(HttpStatusCode.ServiceUnavailable, "adb-missing", "No se encuentra adb.exe en este PC.");
        }
        catch (TimeoutException ex)
        {
            await request.ProblemAsync(HttpStatusCode.GatewayTimeout, "timeout", ex.Message);
        }
        catch (JsonException)
        {
            await request.ProblemAsync(HttpStatusCode.BadRequest, "bad-request", "La petición no es válida.");
        }
    }

    /// <summary>
    /// The request must carry the session token and target 127.0.0.1 by name, which also blocks DNS-rebinding tricks.
    /// </summary>
    private bool IsTrusted(HttpListenerRequest request)
    {
        var hostOk = request.UserHostName?.Split(':')[0] is "127.0.0.1" or "localhost";
        var sent = Encoding.UTF8.GetBytes(request.Headers[TokenHeader] ?? string.Empty);
        return hostOk && CryptographicOperations.FixedTimeEquals(sent, _token);
    }

    private static async Task FileAsync(HttpListenerContext context)
    {
        var response = context.Response;
        if (context.Request.HttpMethod is not ("GET" or "HEAD"))
        {
            response.StatusCode = (int)HttpStatusCode.MethodNotAllowed;
            return;
        }

        // Only names embedded in the .exe are ever served; anything else shows the app.
        var path = context.Request.Url!.AbsolutePath.TrimStart('/');
        if (!Files.ContainsKey(path)) path = "index.html";
        if (!Files.TryGetValue(path, out var resource))
        {
            response.StatusCode = (int)HttpStatusCode.NotFound;
            response.ContentType = "text/plain; charset=utf-8";
            await response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes("Falta la interfaz: compila el proyecto web (npm run build)."));
            return;
        }

        await using var file = Assembly.GetManifestResourceStream(resource)!;
        response.ContentType = Path.GetExtension(path) switch
        {
            ".html" => "text/html; charset=utf-8",
            ".js" => "text/javascript; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            _ => "application/octet-stream",
        };
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.ContentLength64 = file.Length;
        if (context.Request.HttpMethod == "GET") await file.CopyToAsync(response.OutputStream);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Close();
        _services.Dispose();
    }
}
