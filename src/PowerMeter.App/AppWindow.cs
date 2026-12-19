using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace PowerMeter.App;

/// <summary>The main window: the interface served by <see cref="Server"/> shown through WebView2, or the default browser if WebView2 is missing.</summary>
internal sealed class AppWindow : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(0xF3, 0xF0, 0xE8) };
    private readonly string _url;
    private readonly string _dataDir;
    private bool _starting;

    public AppWindow(string url, string dataDir, Icon icon)
    {
        _url = url;
        _dataDir = dataDir;
        Text = "عدّاد الكهرباء · ثمرة";
        Icon = icon;
        ClientSize = new Size(1240, 800);
        MinimumSize = new Size(960, 640);
        StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(_web);
    }

    public bool QuitRequested { get; set; }

    public async void Bring()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        await StartAsync();
    }

    private async Task StartAsync()
    {
        if (_starting) return;
        _starting = true;
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(_dataDir, "webview"));
            await _web.EnsureCoreWebView2Async(environment);
            var core = _web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.NavigationStarting += (_, e) =>
            {
                if (e.Uri.StartsWith(_url, StringComparison.Ordinal)) return;
                e.Cancel = true;
                OpenExternal(e.Uri);
            };
            core.NewWindowRequested += (_, e) => { e.Handled = true; OpenExternal(e.Uri); };
            _web.Source = new Uri(_url);
        }
        catch (Exception e) when (e is WebView2RuntimeNotFoundException or COMException or InvalidOperationException or ArgumentException)
        {
            Trace.WriteLine("WebView2 unavailable: " + e.Message);
            OpenExternal(_url);
            Hide();
        }
    }

    public static void OpenExternal(string uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed) || parsed.Scheme is not ("http" or "https")) return;
        try { Process.Start(new ProcessStartInfo(parsed.AbsoluteUri) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!QuitRequested && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }

    protected override async void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        var core = _web.CoreWebView2;
        if (core is null) return;
        try
        {
            if (Visible) core.Resume();
            else await core.TrySuspendAsync();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException) { }
    }
}
