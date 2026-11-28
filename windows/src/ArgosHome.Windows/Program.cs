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

        LocalServer server;
        try
        {
            server = LocalServer.StartAsync(token, port: devMode ? LocalServer.DevPort : 0).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"No se ha podido iniciar Argos Home.\n\n{ex.Message}", "Argos Home",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        using (server)
        {
            Application.Run(new MainForm(devMode ? devUrl! : server.BaseUrl, token, devMode));
        }
    }
}
