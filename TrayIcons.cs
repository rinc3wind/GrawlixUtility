using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using MicState = GrawlixUtility.AudioDeviceNames.MicState;

namespace GrawlixUtility;

internal sealed class TrayIcons(string path) : IDisposable
{
    private readonly Icon _original = new(path, 32, 32);
    private readonly Dictionary<MicState, Icon> _badges = [];

    public Icon For(MicState state)
    {
        if (state == MicState.Unavailable) return _original;
        if (_badges.TryGetValue(state, out var cached)) return cached;

        using var bitmap = _original.ToBitmap();
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var outline = new SolidBrush(Color.FromArgb(22, 26, 34));
            using var fill = new SolidBrush(state switch
            {
                MicState.Active => Color.FromArgb(53, 225, 137),
                MicState.Muted => Color.FromArgb(244, 61, 76),
                _ => Color.FromArgb(255, 190, 48)
            });
            graphics.FillEllipse(outline, 16, 16, 16, 16);
            graphics.FillEllipse(fill, 18, 18, 12, 12);
            if (state == MicState.Muted) graphics.FillRectangle(Brushes.White, 20, 23, 8, 2);
            if (state == MicState.Warning)
            {
                graphics.FillRectangle(outline, 23, 20, 2, 5);
                graphics.FillRectangle(outline, 23, 26, 2, 2);
            }
            if (state == MicState.Mixed) graphics.FillPie(outline, 20, 20, 8, 8, 90, 180);
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var borrowed = Icon.FromHandle(handle);
            return _badges[state] = (Icon)borrowed.Clone();
        }
        finally { DestroyIcon(handle); }
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    public void Dispose()
    {
        foreach (var icon in _badges.Values) icon.Dispose();
        _original.Dispose();
    }
}
