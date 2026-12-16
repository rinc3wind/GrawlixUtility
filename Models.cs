using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GrawlixUtility;

public sealed record WindowRect
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Maximized { get; set; }
}

public sealed class ExecutableEntry
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileInfo
    {
        public IntPtr IconHandle;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint fileAttributes, out ShellFileInfo info, uint infoSize, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr handle);
    private const uint ShgfiIcon = 0x100;

    public string Path { get; set; } = "";
    public List<WindowRect> Windows { get; set; } = [];
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);

    [JsonIgnore]
    public ImageSource? Icon => field ??= LoadIcon();

    private ImageSource? LoadIcon()
    {
        IntPtr iconHandle = IntPtr.Zero;
        try
        {
            var info = new ShellFileInfo();
            if (SHGetFileInfo(Path, 0, out info, (uint)Marshal.SizeOf<ShellFileInfo>(), ShgfiIcon) == IntPtr.Zero) return null;
            iconHandle = info.IconHandle;
            var source = Imaging.CreateBitmapSourceFromHIcon(iconHandle, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(32, 32));
            source.Freeze();
            return source;
        }
        catch (Exception ex) { Diagnostics.Log(ex); return null; }
        finally { if (iconHandle != IntPtr.Zero) DestroyIcon(iconHandle); }
    }
}

public sealed class WebAppEntry : System.ComponentModel.INotifyPropertyChanged
{
    private ImageSource? _icon;
    private bool _iconLoaded;
    private string? _pageTitle;
    private bool _titleLoaded;

    public string Url { get; set; } = "";

    internal static bool IsWebAddress(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) &&
        uri.Scheme is "http" or "https" && !string.IsNullOrWhiteSpace(uri.Host);

    [JsonIgnore]
    public ImageSource? Icon
    {
        get
        {
            if (_iconLoaded) return _icon;
            _iconLoaded = true;
            _ = LoadAsync(true);
            return _icon;
        }
    }

    [JsonIgnore]
    public string DisplayTitle
    {
        get
        {
            if (!_titleLoaded)
            {
                _titleLoaded = true;
                _ = LoadAsync(false);
            }
            return string.IsNullOrWhiteSpace(_pageTitle) ? GetFallbackTitle() : _pageTitle;
        }
    }

    private async Task LoadAsync(bool icon)
    {
        if (!IsWebAddress(Url)) return;
        try
        {
            if (icon) _icon = await WebMetadata.IconAsync(new Uri(Url));
            else _pageTitle = await WebMetadata.TitleAsync(new Uri(Url));
            PropertyChanged?.Invoke(this, new(icon ? nameof(Icon) : nameof(DisplayTitle)));
        }
        catch (Exception ex) { Diagnostics.Log(ex); }
    }

    private string GetFallbackTitle()
    {
        if (!Uri.TryCreate(Url, UriKind.Absolute, out var uri)) return Url;
        var path = uri.AbsolutePath.Trim('/');
        return string.IsNullOrEmpty(path) ? uri.Host : $"{uri.Host}/{path}";
    }

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}

public sealed class Profile : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    public string Name
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(Name)));
        }
    } = "Default";

    public Profile Snapshot() => new()
    {
        Name = Name,
        Applications = new(Applications.Select(a => new ExecutableEntry
        {
            Path = a.Path, Windows = a.Windows.Select(w => w with { }).ToList()
        }))
    };
    public ObservableCollection<ExecutableEntry> Applications { get; set; } = [];
}

public sealed class AppSettings
{
    public ClipboardOptions ClipboardHistory { get; set; } = new();
    public HotkeyOptions Hotkeys { get; set; } = new();
    public ExpansionOptions Expander { get; set; } = new();
    public bool AutoHeadphones { get; set; } = true;
    public bool UseSlovak { get; set; }
    public string SelectedProfile { get; set; } = "Default";
    public WindowRect? MainWindowBounds { get; set; }
    public ObservableCollection<Profile> Profiles { get; set; } = [new Profile()];
    public string ChromePath { get; set; } = "";
    public ObservableCollection<WebAppEntry> WebApps { get; set; } = [];
    public bool StartAutomaticallyOnWindowsBoot { get; set; }
    public string? ScheduledStartupPath { get; set; }
    public bool StartMicrophoneToggleAutomatically { get; set; } = true;
    public bool MinimizeToTrayOnExit { get; set; }
}
