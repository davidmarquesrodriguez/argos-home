using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArgosHome.Windows;

internal sealed record ApiError(string Code, string Message);

/// <summary>One call to the /api, with the few things its routes need: JSON in, JSON out.</summary>
internal sealed class ApiRequest(HttpListenerContext context, CancellationToken stop)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>Cancelled when the app closes.</summary>
    public CancellationToken Stop => stop;
    public string Method => context.Request.HttpMethod;
    public string Path { get; } = context.Request.Url!.AbsolutePath;
    public Stream Body => context.Request.InputStream;

    /// <summary>-1 when the request does not say.</summary>
    public long Length => context.Request.ContentLength64;

    public string? Query(string name) => System.Web.HttpUtility.ParseQueryString(context.Request.Url!.Query)[name];

    public async Task<T> ReadAsync<T>() =>
        await JsonSerializer.DeserializeAsync<T>(Body, Json, stop) ?? throw new JsonException();

    public async Task ReplyAsync<T>(T value, HttpStatusCode status = HttpStatusCode.OK)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, Json);
        context.Response.StatusCode = (int)status;
        context.Response.ContentType = "application/json; charset=utf-8";
        context.Response.ContentLength64 = bytes.Length;
        await context.Response.OutputStream.WriteAsync(bytes, stop);
    }

    public void Reply(HttpStatusCode status) => context.Response.StatusCode = (int)status;

    public Task ProblemAsync(HttpStatusCode status, string code, string message) => ReplyAsync(new ApiError(code, message), status);
}
