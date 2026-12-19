using System.Diagnostics;
using System.Text.Json.Nodes;
using PowerMeter.Core;
using PowerMeter.Host;

namespace PowerMeter.App;

/// <summary>Owns the tray icon, the main window and the desktop widget, and wires them to the engine.</summary>
internal sealed class Shell : ApplicationContext
{
    private readonly Engine _engine;
    private readonly Server _server;
    private readonly NotifyIcon _tray;
    private readonly AppWindow _window;
    private readonly SynchronizationContext _ui = SynchronizationContext.Current ?? new SynchronizationContext();
    private readonly ToolStripMenuItem _widgetItem = new("الويدجت عالسطح");
    private readonly ToolStripMenuItem _sessionItem = new("ابدأ جلسة");
    private Widget? _widget;
    private bool _closing;

    public Shell(Engine engine, Server server, EventWaitHandle showSignal, bool background)
    {
        _engine = engine;
        _server = server;
        var icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application;
        _window = new AppWindow(server.BaseUrl, Program.DataDir, icon);

        var menu = new ContextMenuStrip { RightToLeft = RightToLeft.Yes };
        menu.Items.Add("افتح عدّاد الكهرباء", null, (_, _) => ShowWindow());
        menu.Items.Add(_sessionItem);
        menu.Items.Add(_widgetItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("احفظ تقرير الحساسات عالديسكتوب", null, (_, _) => SaveReport());
        menu.Items.Add("طلّع", null, (_, _) => Quit());
        menu.Opening += (_, _) =>
        {
            _sessionItem.Text = _engine.Database.ActiveSessionId is null ? "ابدأ جلسة" : "وقّف الجلسة";
            _widgetItem.Text = _engine.Settings.Widget ? "خبّي الويدجت" : "اعرض الويدجت عالسطح";
        };
        _sessionItem.Click += (_, _) => ToggleSession();
        _widgetItem.Click += (_, _) => _engine.UpdateSettings(new JsonObject { ["widget"] = !_engine.Settings.Widget });

        _tray = new NotifyIcon { Icon = icon, Text = "عدّاد الكهرباء · ثمرة", ContextMenuStrip = menu, Visible = true };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };

        _engine.Updated += OnUpdated;
        _engine.AlertRaised += alert => _ui.Post(_ => _tray.ShowBalloonTip(8000, alert.Title,
            alert.Why is null ? alert.Text : alert.Text + "\n" + alert.Why, ToolTipIcon.Info), null);
        _tray.BalloonTipClicked += (_, _) => ShowWindow();
        _engine.SettingsChanged += (before, after) => _ui.Post(_ => Apply(before, after), null);

        ThreadPool.RegisterWaitForSingleObject(showSignal, (_, _) => _ui.Post(_ => ShowWindow(), null), null, Timeout.Infinite, false);

        SetWidget(_engine.Settings.Widget);
        if (!background) ShowWindow();
    }

    private void ShowWindow() { if (!_closing) _window.Bring(); }

    private void OnUpdated(Snapshot s)
    {
        _ui.Post(_ =>
        {
            if (_closing) return;
            _tray.Text = $"عدّاد الكهرباء · {s.Reading.Watts:0} واط";
            _widget?.Push(s);
        }, null);
    }

    private void Apply(Settings before, Settings after)
    {
        if (after.Widget != before.Widget) SetWidget(after.Widget);
        else _widget?.Invalidate();
        if (after.Theme != before.Theme) _widget?.Invalidate();
        if (after.Autostart != before.Autostart && !Autostart.Set(after.Autostart))
            _tray.ShowBalloonTip(6000, "التشغيل مع ويندوز", "ما قدرت أغيّر التشغيل التلقائي. جرّب تفتح البرنامج كمسؤول.", ToolTipIcon.Warning);
    }

    private void SetWidget(bool on)
    {
        if (on)
        {
            if (_widget is null)
            {
                _widget = new Widget(_engine);
                _widget.OpenRequested += ShowWindow;
                _widget.HideRequested += () => _engine.UpdateSettings(new JsonObject { ["widget"] = false });
                if (_engine.Latest is { } s) _widget.Push(s);
            }
            _widget.Show();
        }
        else _widget?.Hide();
    }

    private void ToggleSession()
    {
        if (_engine.Database.ActiveSessionId is null) _engine.StartSession("جلسة " + DateTime.Now.ToString("HH:mm"));
        else _engine.StopSession();
    }

    private async void SaveReport()
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "powermeter-sensors-report.txt");
        try
        {
            string text = await Task.Run(_engine.Diagnostics);
            await File.WriteAllTextAsync(path, text);
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _tray.ShowBalloonTip(6000, "التقرير", "ما قدرت أحفظ التقرير: " + e.Message, ToolTipIcon.Warning);
        }
    }

    private void Quit()
    {
        _closing = true;
        _window.QuitRequested = true;
        _tray.Visible = false;
        _widget?.Close();
        _window.Close();
        _server.Dispose();
        _engine.Dispose();
        ExitThread();
    }
}
