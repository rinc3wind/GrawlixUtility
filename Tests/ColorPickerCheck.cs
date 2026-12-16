using GrawlixUtility;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class ColorPickerCheck
{
    internal static bool Run()
    {
        var point = Cursor.Position;
        using var sample = new Form
        {
            BackColor = Color.FromArgb(29, 151, 87),
            FormBorderStyle = FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual,
            Bounds = new Rectangle(point.X - 16, point.Y - 16, 32, 32),
            ShowInTaskbar = false, TopMost = true
        };
        sample.Show();
        sample.Refresh();
        Application.DoEvents();
        DwmFlush();
        using var picker = new ScreenColorPicker();
        picker.Show();
        Application.DoEvents();
        // Keep the synthetic swatch above other topmost windows without taking focus.
        SetWindowPos(sample.Handle, -1, point.X - 16, point.Y - 16, 32, 32, 0x10);
        Thread.Sleep(350);
        Application.DoEvents();
        DwmFlush();
        if (picker.IsDisposed || !picker.Capture || picker.Bounds.Contains(Cursor.Position)) return false;
        if (WindowFromPoint(Cursor.Position) != sample.Handle)
            throw new InvalidOperationException("The pointer moved or the test swatch is obscured.");
        SendMessage(picker.Handle, 0x0201, 1, 0);
        SendMessage(picker.Handle, 0x0202, 0, 0);
        Application.DoEvents();
        if (picker.Selected != new ScreenColor(29, 151, 87) || !picker.IsDisposed) return false;
        using var cancel = new ScreenColorPicker();
        cancel.Show();
        Application.DoEvents();
        if (cancel.IsDisposed || !cancel.Capture) return false;
        SendMessage(cancel.Handle, 0x0100, 27, 0);
        Application.DoEvents();
        return cancel.IsDisposed && !cancel.Failed && cancel.Selected == null;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, int flags);
    [DllImport("user32.dll")] private static extern nint SendMessage(nint hwnd, int message, int wParam, int lParam);
}
