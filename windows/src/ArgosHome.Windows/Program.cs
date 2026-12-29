using System.Security.Cryptography;

namespace ArgosHome.Windows;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        // ARGOSHOME_DEV_URL=http://localhost:5173 shows the Vite dev server instead of the embedded build.
        var devUrl = Environment.GetEnvironmentVariable("ARGOSHOME_DEV_URL");
        var devMode = !string.IsNullOrWhiteSpace(devUrl);

        // Only the app's own window knows this token, so other programs or web pages cannot call the local API.
        var token = devMode ? "dev" : Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

        // The server and WebView2 start at the same time; the window waits for both and reports a failure.
        var server = Task.Run(() => LocalServer.StartAsync(token, port: devMode ? LocalServer.DevPort : 0));
        Application.Run(new MainForm(server, devMode ? devUrl : null, token));

        try
        {
            server.GetAwaiter().GetResult().Dispose();
        }
        catch (Exception)
        {
            // It never started: the window has already said so.
        }
    }
}
