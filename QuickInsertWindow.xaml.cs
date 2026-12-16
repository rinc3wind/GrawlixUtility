using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace GrawlixUtility;

internal partial class QuickInsertWindow : Window
{
    private readonly List<InsertResult> _rows;
    private readonly ClipboardHistory? _history;
    private readonly Rectangle _anchor;
    private bool _done;
    internal event Action<Snippet?>? Finished;
    internal event Action<Clip?>? ClipChosen;
    internal void CloseIfClipboard()
    {
        if (_history != null && !_done) Finish(null);
    }

    internal QuickInsertWindow(ClipboardHistory history, Rectangle anchor) : this(new List<InsertResult>(), anchor)
    {
        _history = history;
        Title = (string)FindResource("UiClipboard");
        Query.SetResourceReference(System.Windows.Automation.AutomationProperties.NameProperty, "UiSearchClips");
        Placeholder.SetResourceReference(System.Windows.Controls.TextBlock.TextProperty, "UiSearchClips");
        Results.ItemTemplate = (DataTemplate)FindResource("ClipTemplate");
        Filter();
    }

    internal QuickInsertWindow(List<InsertResult> rows, Rectangle anchor)
    {
        _rows = rows;
        _anchor = anchor;
        InitializeComponent();
        Filter();
        SourceInitialized += (_, _) => Place();
        Loaded += (_, _) =>
        {
            Place();
            Activate();
            Query.Focus();
        };
    }

    internal static Point Position(Rectangle area, Rectangle anchor, int width, int height)
    {
        int x = Math.Clamp(anchor.Left, area.Left, Math.Max(area.Left, area.Right - width));
        int y = anchor.Bottom + 6;
        if (y + height > area.Bottom) y = anchor.Top - height - 6;
        return new(x, Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - height)));
    }

    private void Place()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var area = System.Windows.Forms.Screen.FromPoint(_anchor.Location).WorkingArea;
        if (!GetWindowRect(handle, out var rect)) return;
        int width = Math.Min(rect.Right - rect.Left, area.Width);
        int height = Math.Min(rect.Bottom - rect.Top, area.Height);
        if (width <= 0 || height <= 0) return;
        var p = Position(area, _anchor, width, height);
        SetWindowPos(handle, 0, p.X, p.Y, width, height, 0x14); // Keep z-order and activation.
    }

    private void SearchChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => Filter();

    private void Filter()
    {
        Placeholder.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Results.ItemsSource = _history != null ? _history.Search(Query.Text) : InsertResult.Search(_rows, Query.Text);
        CountLabel.Text = $"{Results.Items.Count} / {_history?.Items.Count ?? _rows.Count}";
        Empty.SetResourceReference(System.Windows.Controls.TextBlock.TextProperty, _history != null ? "UiNoClips" :
            _rows.Count == 0 ? "UiQuickAdd" : "UiQuickEmpty");
        Empty.Visibility = Results.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (Results.Items.Count > 0) Select(0);
    }

    private void Select(int index)
    {
        if (Results.Items.Count == 0) return;
        Results.SelectedIndex = Math.Clamp(index, 0, Results.Items.Count - 1);
        Results.ScrollIntoView(Results.SelectedItem);
    }

    private void Navigate(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Finish(null); break;
            case Key.Up: Select(Results.SelectedIndex - 1); break;
            case Key.Down: Select(Results.SelectedIndex + 1); break;
            case Key.Tab:
            case Key.Enter:
                if (Results.SelectedItem != null) Finish(Results.SelectedItem);
                break;
            default: return;
        }
        e.Handled = true;
    }

    private void ChooseRow(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: InsertResult or GrawlixUtility.Clip } row)
        {
            e.Handled = true;
            Finish(row.DataContext);
        }
    }

    private void Finish(object? selected)
    {
        if (_done) return;
        _done = true;
        if (_history != null) ClipChosen?.Invoke(selected as Clip);
        else Finished?.Invoke((selected as InsertResult)?.Item);
        Close();
    }

    private void OnDeactivated(object sender, EventArgs e)
    {
        if (_done) return;
        _done = true;
        Dispatcher.InvokeAsync(() => { if (IsVisible) Close(); });
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint handle, out Rect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint handle, nint after, int x, int y, int width, int height, uint flags);
}
