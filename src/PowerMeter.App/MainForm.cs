using PowerMeter.Core.Measurement;

namespace PowerMeter.App;

/// <summary>Plain status window for this early build. The designed interface replaces it.</summary>
public sealed class MainForm : Form
{
    private readonly Engine _engine;
    private readonly Label _watts = new() { Font = new Font("Segoe UI", 44, FontStyle.Bold), AutoSize = true };
    private readonly Label _detail = new() { Font = new Font("Segoe UI", 10.5f), AutoSize = true };
    private readonly Button _session = new() { Text = "ابدأ جلسة", AutoSize = true };
    private readonly Button _report = new() { Text = "احفظ تقرير الحساسات", AutoSize = true };

    public MainForm(Engine engine)
    {
        _engine = engine;
        Text = "Power Meter";
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = true;
        ClientSize = new Size(520, 360);
        StartPosition = FormStartPosition.CenterScreen;

        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, Padding = new Padding(20) };
        panel.Controls.AddRange(new Control[] { _watts, _detail, _session, _report });
        Controls.Add(panel);

        _session.Click += (_, _) => ToggleSession();
        _report.Click += (_, _) => SaveReport();
        _engine.Updated += s => { if (IsHandleCreated) BeginInvoke(() => Show(s)); };
        _watts.Text = "--";
    }

    private void ToggleSession()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (_engine.Database.ActiveSessionId is null)
            _engine.Database.StartSession("جلسة " + DateTime.Now.ToString("HH:mm"), now);
        else
            _engine.Database.StopSession(now);
    }

    private void SaveReport()
    {
        string path = Path.Combine(Program.DataDir, "sensors-report.txt");
        File.WriteAllText(path, _engine.Diagnostics());
        MessageBox.Show("انحفظ التقرير هون:\n" + path, "Power Meter");
    }

    private void Show(Snapshot s)
    {
        _watts.Text = $"{s.Reading.Watts:0.0} W";
        string source = s.Reading.Source switch
        {
            PowerSource.Battery => "مقاس من البطارية",
            PowerSource.CpuCounter => "من عدّاد المعالج + تقدير الباقي",
            _ => "تقدير من حمل المعالج",
        };
        _detail.Text = string.Join(Environment.NewLine,
            $"المصدر: {source}  (± {s.Reading.ErrorWatts:0.0} W)",
            $"المعالج: {s.CpuUtilPct:0}% ({s.CpuW:0.0} W)    الكرت: {s.GpuW:0.0} W",
            $"باقي الجهاز المتعلَّم: {(s.BaseW is double b ? b.ToString("0.0") + " W" : "لسا ما اتعلّم — افصل الشاحن شوي")}",
            $"اليوم: {s.TodayWh:0.00} Wh",
            $"الدرايفر: {_engine.HardwareStatus}",
            s.Session is { } ss ? $"الجلسة: {ss.Name} — {ss.Wh:0.00} Wh، {ss.AverageW:0.0} W متوسط" : "ما في جلسة شغّالة");
        _session.Text = s.Session is null ? "ابدأ جلسة" : "أوقف الجلسة";
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _engine.Dispose();
        base.OnFormClosed(e);
    }
}
