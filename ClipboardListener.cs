using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GrawlixUtility;

// Listen for changes only while enabled. Read native text and bitmap formats
// directly, without deserializing arbitrary objects supplied by another app.
internal sealed class ClipboardListener : IDisposable
{
    private readonly HwndSource _source;
    private readonly Action<Clip> _receive;
    private readonly DispatcherTimer _retry = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(65) };
    private HashSet<string> _excluded;
    internal void UpdateExclusions(string names)
    {
        IgnoreCurrent();
        _excluded = ParseExclusions(names);
    }
    private readonly uint _exclude = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    private readonly uint _history = RegisterClipboardFormat("CanIncludeInClipboardHistory");
    private readonly uint _ignore = RegisterClipboardFormat("Clipboard Viewer Ignore");
    private uint _last;
    private int _attempts;

    internal ClipboardListener(nint window, string exclusions, Action<Clip> receive)
    {
        _source = HwndSource.FromHwnd(window) ?? throw new InvalidOperationException();
        _receive = receive;
        _excluded = ParseExclusions(exclusions);
        _last = Sequence;
        if (_exclude == 0 || _history == 0 || _ignore == 0 || !AddClipboardFormatListener(window))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        _source.AddHook(OnMessage);
        _retry.Tick += Read;
    }

    internal static HashSet<string> ParseExclusions(string names) =>
        names.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(name => name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    internal static uint Sequence => GetClipboardSequenceNumber();
    internal void IgnoreCurrent()
    {
        _retry.Stop();
        _last = Sequence;
    }

    private nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x031D && Sequence != _last)
        {
            _attempts = 0;
            _retry.Start();
        }
        return 0;
    }

    private void Read(object? sender, EventArgs e)
    {
        _retry.Stop();
        if (Sequence == _last) return;
        if (!OpenClipboard(_source.Handle))
        {
            if (++_attempts < 5) _retry.Start();
            return;
        }
        Clip? item = null;
        try
        {
            if (IsClipboardFormatAvailable(_exclude) || IsClipboardFormatAvailable(_ignore) ||
                (IsClipboardFormatAvailable(_history) && !HistoryAllowed())) return;
            if (_excluded.Count > 0)
            {
                var owner = GetClipboardOwner();
                if (owner == 0 || KeyboardNative.GetWindowThreadProcessId(owner, out var pid) == 0) return;
                using var process = Process.GetProcessById((int)pid);
                if (_excluded.Contains(process.ProcessName)) return;
            }
            if (IsClipboardFormatAvailable(13)) item = ReadText(); // CF_UNICODETEXT
            else if (IsClipboardFormatAvailable(2)) item = ReadImage(); // CF_BITMAP
        }
        catch (Exception ex) { Diagnostics.Log(ex); }
        finally
        {
            _last = Sequence;
            CloseClipboard();
        }
        if (item != null) _receive(item);
    }

    private bool HistoryAllowed()
    {
        var data = GetClipboardData(_history);
        if (data == 0 || GlobalSize(data) < 4) return false;
        var pointer = GlobalLock(data);
        if (pointer == 0) return false;
        try { return Marshal.ReadInt32(pointer) == 1; }
        finally { GlobalUnlock(data); }
    }

    private static Clip? ReadText()
    {
        var data = GetClipboardData(13);
        if (data == 0) return null;
        var size = GlobalSize(data);
        if (size < 2 || size > (ClipboardHistory.MaxText + 1) * 2) return null;
        var pointer = GlobalLock(data);
        if (pointer == 0) return null;
        try
        {
            var value = Marshal.PtrToStringUni(pointer, (int)size / 2);
            int end = value.IndexOf('\0');
            return end <= 0 ? null : new Clip(value[..end]);
        }
        finally { GlobalUnlock(data); }
    }

    private static Clip? ReadImage()
    {
        var bitmap = GetClipboardData(2);
        if (bitmap == 0 || GetObject(bitmap, Marshal.SizeOf<BitmapInfo>(), out var info) == 0 ||
            info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > ClipboardHistory.MaxBytes / 4) return null;
        var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        var image = new WriteableBitmap(source);
        image.Freeze();
        return new Clip(image);
    }

    public void Dispose()
    {
        _retry.Stop();
        _retry.Tick -= Read;
        _source.RemoveHook(OnMessage);
        RemoveClipboardFormatListener(_source.Handle);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int Type, Width, Height, WidthBytes;
        public ushort Planes, BitsPerPixel;
        public nint Bits;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool AddClipboardFormatListener(nint window);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern bool OpenClipboard(nint window);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern nint GetClipboardOwner();
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint memory);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint memory);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern int GetObject(nint handle, int size, out BitmapInfo bitmap);
}
