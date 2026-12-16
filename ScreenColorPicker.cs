using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace GrawlixUtility;

internal readonly record struct ScreenColor(byte R, byte G, byte B)
{
    internal string Hex => $"#{R:X2}{G:X2}{B:X2}";
    internal string Rgb => $"rgb({R}, {G}, {B})";
}

internal sealed class ScreenColorPicker : Form
{
    private const int Side = 11;
    private readonly Bitmap _pixels = new(Side, Side);
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 33 };
    private ScreenColor _sample;
    private bool _finished;
    internal ScreenColor? Selected { get; private set; }
    internal bool Failed { get; private set; }

    internal ScreenColorPicker()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(254, 134);
        BackColor = Color.FromArgb(25, 30, 38);
        ForeColor = Color.White;
        Cursor = Cursors.Cross;
        Text = Ui.Text("Color picker", "Výber farby");
        MovePreview();
        _timer.Tick += (_, _) => RefreshSample();
    }

    internal static Point Placement(Rectangle screen, Point cursor, Size size)
    {
        int x = cursor.X + 24;
        if (x + size.Width > screen.Right) x = cursor.X - size.Width - 24;
        return new Point(Math.Clamp(x, screen.Left, Math.Max(screen.Left, screen.Right - size.Width)),
            Math.Clamp(cursor.Y - size.Height / 2, screen.Top, Math.Max(screen.Top, screen.Bottom - size.Height)));
    }

    private void MovePreview()
    {
        var point = System.Windows.Forms.Cursor.Position;
        Location = Placement(Screen.FromPoint(point).Bounds, point, Size);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate();
        Capture = true;
        if (!Capture || !ContainsFocus) { Failed = true; Close(); return; }
        _timer.Start();
        RefreshSample();
    }

    private void RefreshSample()
    {
        if (_finished) return;
        try
        {
            MovePreview();
            // Screen DC coordinates are physical pixels, including on scaled displays.
            if (!GetPhysicalCursorPos(out var point)) throw new System.ComponentModel.Win32Exception();
            var previous = SetThreadDpiAwarenessContext(-4);
            try
            {
                using var graphics = Graphics.FromImage(_pixels);
                graphics.Clear(Color.Black);
                graphics.CopyFromScreen(point.X - Side / 2, point.Y - Side / 2, 0, 0, _pixels.Size);
            }
            finally { if (previous != 0) SetThreadDpiAwarenessContext(previous); }
            var pixel = _pixels.GetPixel(Side / 2, Side / 2);
            _sample = new(pixel.R, pixel.G, pixel.B);
            Invalidate();
        }
        catch (Exception ex)
        {
            Diagnostics.Log(ex);
            Failed = true;
            Close();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(_pixels, new Rectangle(12, 12, 110, 110), 0, 0, Side, Side, GraphicsUnit.Pixel);
        g.DrawRectangle(Pens.Black, 60, 60, 13, 13);
        g.DrawRectangle(Pens.White, 61, 61, 11, 11);
        using var brush = new SolidBrush(Color.FromArgb(_sample.R, _sample.G, _sample.B));
        g.FillRectangle(brush, 134, 12, 108, 36);
        TextRenderer.DrawText(g, _sample.Hex, Font, new Point(132, 54), ForeColor);
        TextRenderer.DrawText(g, _sample.Rgb, Font, new Point(132, 76), ForeColor);
        TextRenderer.DrawText(g, Ui.Text("Esc  Cancel", "Esc  Zrušiť"), Font, new Point(132, 104), Color.LightSteelBlue);
    }

    private void AcceptColor()
    {
        RefreshSample();
        if (_finished) return;
        Selected = _sample;
        Close();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left) AcceptColor();
        else if (e.Button == MouseButtons.Right) Close();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) Close();
        else if (e.KeyCode == Keys.Enter) AcceptColor();
        else base.OnKeyDown(e);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (!_finished && IsHandleCreated) BeginInvoke(() => { if (!_finished) Close(); });
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!_finished && !Capture && IsHandleCreated) BeginInvoke(() => { if (!_finished && !Capture) Close(); });
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _finished = true;
        _timer.Stop();
        Capture = false;
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _finished = true;
            _timer.Dispose();
            _pixels.Dispose();
        }
        base.Dispose(disposing);
    }

    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetPhysicalCursorPos(out Point point);
}
