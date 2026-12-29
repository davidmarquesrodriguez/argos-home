using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace ArgosHome.Windows;

/// <summary>The app window: just a WebView2 showing the local React app.</summary>
internal sealed class MainForm : Form
{
    private const string WebView2Download = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";

    private readonly WebView2 _webView = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(17, 18, 22) };
    private readonly Task<LocalServer> _server;
    private readonly string? _devUrl;
    private string _url = string.Empty;
    private readonly string _token;

    public MainForm(Task<LocalServer> server, string? devUrl, string token)
    {
        _server = server;
        _devUrl = devUrl;
        _token = token;

        Text = "Argos Home";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1180, 780);
        MinimumSize = new Size(900, 620);
        BackColor = Color.FromArgb(17, 18, 22);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Controls.Add(_webView);

        Load += async (_, _) => await InitializeWebViewAsync();
        HandleCreated += (_, _) => ApplyTitleBarTheme();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        FormClosed += (_, _) => SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            var userData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ArgosHome", "WebView2");
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: userData);
            await _webView.EnsureCoreWebView2Async(environment);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            var open = MessageBox.Show(
                "Argos Home necesita Microsoft Edge WebView2, que no está instalado en este PC.\n\n¿Abrir la página de descarga?",
                "Argos Home", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (open == DialogResult.Yes) OpenInBrowser(WebView2Download);
            Close();
            return;
        }

        try
        {
            _url = _devUrl ?? (await _server).BaseUrl;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"No se ha podido iniciar Argos Home.\n\n{ex.Message}", "Argos Home", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
            return;
        }

        var core = _webView.CoreWebView2;
        core.Settings.AreDevToolsEnabled = _devUrl is not null;
        core.Settings.AreDefaultContextMenusEnabled = _devUrl is not null;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;

        // The page reads the token from here and sends it with every /api call.
        await core.AddScriptToExecuteOnDocumentCreatedAsync($"window.__ARGOS_TOKEN = '{_token}';");

        // Links to other websites open in the user's browser, never inside the app.
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            OpenInBrowser(e.Uri);
        };
        core.NavigationStarting += (_, e) =>
        {
            if (!e.Uri.StartsWith(_url, StringComparison.OrdinalIgnoreCase))
            {
                e.Cancel = true;
                OpenInBrowser(e.Uri);
            }
        };

        core.Navigate(_url);
    }

    private static void OpenInBrowser(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            Process.Start(new ProcessStartInfo(uri.ToString()) { UseShellExecute = true });
        }
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle)
        {
            BeginInvoke(ApplyTitleBarTheme);
        }
    }

    /// <summary>Windows draws a white title bar unless asked otherwise; in dark mode it follows the app.</summary>
    private void ApplyTitleBarTheme()
    {
        if (!IsHandleCreated) return;
        var dark = IsWindowsInDarkMode() ? 1 : 0;
        _ = DwmSetWindowAttribute(Handle, DwmUseImmersiveDarkMode, ref dark, sizeof(int));
    }

    private static bool IsWindowsInDarkMode()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
    }

    private const int DwmUseImmersiveDarkMode = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
