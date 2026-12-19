using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using PowerMeter.Core;
using PowerMeter.Host;
using PowerMeter.Core.Measurement;

namespace PowerMeter.App;

/// <summary>Small always-on-top readout for the desktop: current watts, how sure we are, and the last few minutes.</summary>
internal sealed class Widget : Form
{
    private const int History = 150;
    private const string PositionKey = "widget.position";

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private readonly Engine _engine;
    private readonly List<double> _history = new();
    private Snapshot? _last;
    private Point _grab;

    public event Action? OpenRequested;
    public event Action? HideRequested;

    public Widget(Engine engine)
    {
        _engine = engine;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(232, 108);
        DoubleBuffered = true;
        Cursor = Cursors.SizeAll;
        Text = "عدّاد الكهرباء · ثمرة";
        Location = SavedPosition();

        var menu = new ContextMenuStrip { RightToLeft = RightToLeft.Yes };
        menu.Items.Add("افتح التطبيق", null, (_, _) => OpenRequested?.Invoke());
        menu.Items.Add("خبّي الويدجت", null, (_, _) => HideRequested?.Invoke());
        ContextMenuStrip = menu;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x00000080 | 0x08000000; // tool window (kept out of Alt+Tab), never takes focus
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int rounded = 2;
        DwmSetWindowAttribute(Handle, 33, ref rounded, sizeof(int)); // rounded corners on Windows 11, ignored elsewhere
    }

    public void Push(Snapshot s)
    {
        _last = s;
        _history.Add(s.Reading.Watts);
        if (_history.Count > History) _history.RemoveAt(0);
        if (Visible) Invalidate();
    }

    private Point SavedPosition()
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        var fallback = new Point(area.Right - Width - 24, area.Bottom - Height - 24);
        var parts = _engine.Database.GetState(PositionKey)?.Split(',');
        if (parts is { Length: 2 } && int.TryParse(parts[0], out int x) && int.TryParse(parts[1], out int y))
        {
            var spot = new Rectangle(x, y, Width, Height);
            if (Screen.AllScreens.Any(sc => sc.WorkingArea.Contains(spot))) return new Point(x, y);
        }
        return fallback;
    }

    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) _grab = e.Location; base.OnMouseDown(e); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) Location = new Point(Left + e.X - _grab.X, Top + e.Y - _grab.Y);
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) _engine.Database.SetState(PositionKey, $"{Left},{Top}");
        base.OnMouseUp(e);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        OpenRequested?.Invoke();
        base.OnMouseDoubleClick(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var p = Theme.For(_engine.Settings);
        g.Clear(p.Panel);
        using (var border = new Pen(p.Line)) g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);

        const TextFormatFlags plain = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        string number = _last is null ? "--" : _last.Reading.Watts.ToString("0.0");
        using var big = new Font("Segoe UI Semibold", 25f, FontStyle.Regular, GraphicsUnit.Point);
        using var small = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        TextRenderer.DrawText(g, number, big, new Point(12, 6), p.Ink, plain);
        var width = TextRenderer.MeasureText(g, number, big, Size.Empty, plain).Width;
        TextRenderer.DrawText(g, "W", small, new Point(14 + width, 21), p.Muted, plain);

        if (_last is { } s)
        {
            var (label, colour) = s.Reading.Source switch
            {
                PowerSource.Battery => ("مقاس من البطارية", p.Measured),
                PowerSource.CpuCounter => ($"تقدير ± {s.Reading.ErrorWatts:0.0}", p.Accent),
                _ => ($"تقدير ± {s.Reading.ErrorWatts:0.0}", p.Estimated),
            };
            using var dot = new SolidBrush(colour);
            g.FillEllipse(dot, Width - 20, 17, 8, 8);
            TextRenderer.DrawText(g, label, small, new Rectangle(Width - 150, 14, 124, 16), p.Muted,
                                  plain | TextFormatFlags.Right | TextFormatFlags.RightToLeft);
        }
        DrawSparkline(g, p, new RectangleF(12, 54, Width - 24, 40));
    }

    private void DrawSparkline(Graphics g, Palette p, RectangleF area)
    {
        using var baseline = new Pen(p.Line);
        g.DrawLine(baseline, area.Left, area.Bottom, area.Right, area.Bottom);
        if (_history.Count < 2) return;

        double max = Math.Max(10, _history.Max() * 1.1), min = Math.Max(0, _history.Min() * 0.9);
        double span = Math.Max(5, max - min);
        var points = _history.Select((w, i) => new PointF(
            area.Left + area.Width * i / (History - 1f) + area.Width * (History - _history.Count) / (History - 1f),
            area.Bottom - (float)((w - min) / span) * area.Height)).ToArray();
        using var pen = new Pen(p.Accent, 1.75f) { LineJoin = LineJoin.Round };
        g.DrawLines(pen, points);
    }
}
