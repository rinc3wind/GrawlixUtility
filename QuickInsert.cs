using System.Runtime.InteropServices;
using System.Windows.Interop;
using static GrawlixUtility.KeyboardNative;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;

namespace GrawlixUtility;

internal sealed class QuickHotkeyRegistration : IDisposable
{
    private static readonly Dictionary<string, (uint Modifiers, uint Key)> Choices = new()
    {
        ["Ctrl + Space"] = (2, 0x20),
        ["Ctrl + Shift + Space"] = (6, 0x20),
        ["Alt + Shift + Space"] = (5, 0x20),
        ["Ctrl + Shift + V"] = (6, 0x56),
        ["Ctrl + Alt + Q"] = (3, 0x51)
    };

    internal static IEnumerable<string> Names => Choices.Keys;
    private readonly HwndSource _source;
    private readonly int _id;
    private readonly Action _open;

    internal QuickHotkeyRegistration(nint handle, string name, Action open)
    {
        _source = HwndSource.FromHwnd(handle) ?? throw new InvalidOperationException();
        _open = open;
        _id = 0x4700 + Choices.Keys.ToList().IndexOf(name);
        if (!Choices.TryGetValue(name, out var gesture) ||
            !RegisterHotKey(handle, _id, gesture.Modifiers | 0x4000, gesture.Key)) // MOD_NOREPEAT
            throw new ArgumentException(Ui.Text($"{name} is unavailable. Choose another hotkey.",
                $"Skratka {name} nie je dostupná. Vyberte inú."));
        _source.AddHook(Receive);
    }

    private nint Receive(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0312 && wParam == _id)
        {
            handled = true;
            _open();
        }
        return 0;
    }

    public void Dispose()
    {
        _source.RemoveHook(Receive);
        UnregisterHotKey(_source.Handle, _id);
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint handle, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint handle, int id);
}

internal sealed record InsertTarget(nint Window, nint Focus, uint ThreadId, uint ProcessId, Rectangle Anchor)
{
    internal static bool ModifiersDown => GetAsyncKeyState(0x10) < 0 || GetAsyncKeyState(0x11) < 0 ||
        GetAsyncKeyState(0x12) < 0 || GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0;

    internal static InsertTarget? Capture(ExpansionRules rules)
    {
        var window = GetForegroundWindow();
        uint thread = GetWindowThreadProcessId(window, out var pid);
        var info = new GuiInfo { Size = Marshal.SizeOf<GuiInfo>() };
        if (thread == 0 || pid == Environment.ProcessId || !GetGUIThreadInfo(thread, ref info) ||
            info.Focus == 0 || !IsAllowedTarget(info.Focus, pid, rules)) return null;
        var point = new Point(info.Left, info.Top);
        var anchor = info.Caret != 0 && info.Bottom > info.Top && ClientToScreen(info.Caret, ref point)
            ? new Rectangle(point.X, point.Y, 1, info.Bottom - info.Top)
            : new Rectangle(System.Windows.Forms.Cursor.Position, new System.Drawing.Size(1, 16));
        return new(window, info.Focus, thread, pid, anchor);
    }

    internal bool Restore(nint popup)
    {
        var foreground = GetForegroundWindow();
        if (foreground != popup && foreground != Window) return false;
        if (GetWindowThreadProcessId(Window, out var pid) != ThreadId || pid != ProcessId) return false;
        return foreground == Window || SetForegroundWindow(Window);
    }

    internal bool Insert(string text, ExpansionRules rules)
    {
        var keys = ExpansionHook.BuildInput(0, text);
        var info = new GuiInfo { Size = Marshal.SizeOf<GuiInfo>() };
        if (GetWindowThreadProcessId(Window, out var pid) != ThreadId || pid != ProcessId ||
            !IsAllowedTarget(Focus, pid, rules) || !GetGUIThreadInfo(ThreadId, ref info) ||
            info.Focus != Focus || ModifiersDown || GetForegroundWindow() != Window) return false;
        return SendInput((uint)keys.Length, keys, Marshal.SizeOf<Input>()) == keys.Length;
    }

    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window, ref Point point);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
}

internal sealed record InsertResult(Snippet Item, string Label, string Preview)
{
    internal static List<InsertResult> Create(ExpansionOptions options, IEnumerable<string> recent, DateTime now)
    {
        var order = recent.Select((key, index) => (key, index)).ToDictionary(x => x.key, x => x.index);
        return options.Snippets.OrderBy(s => order.GetValueOrDefault(s.Key, int.MaxValue))
            .Select(s => new InsertResult(s, options.Prefix + s.Key, s.Expand(now).Replace('\r', ' '))).ToList();
    }

    internal static List<InsertResult> Search(List<InsertResult> rows, string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return rows;
        var terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var matches = new List<(InsertResult Row, int Rank)>();
        foreach (var row in rows)
        {
            int total = 0;
            foreach (var term in terms)
            {
                int rank = row.Rank(term);
                if (rank < 0) { total = -1; break; }
                total += rank;
            }
            if (total >= 0) matches.Add((row, total));
        }
        return matches.OrderBy(m => m.Rank).Select(m => m.Row).ToList();
    }

    private int Rank(string term)
    {
        const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
        if (Item.Key.Equals(term, comparison) || Label.Equals(term, comparison)) return 0;
        if (Item.Key.StartsWith(term, comparison) || Label.StartsWith(term, comparison)) return 1;
        if (Label.Contains(term, comparison)) return 2;
        if (Item.Folder.Contains(term, comparison) || Preview.Contains(term, comparison)) return 3;
        if (Fuzzy(Label, term)) return 4;
        return Fuzzy(Item.Folder, term) || Fuzzy(Preview, term) ? 5 : -1;
    }

    private static bool Fuzzy(ReadOnlySpan<char> value, string term)
    {
        for (int i = 0; i < term.Length; i++)
        {
            int index = value.IndexOf(term.AsSpan(i, 1), StringComparison.OrdinalIgnoreCase);
            if (index < 0) return false;
            value = value[(index + 1)..];
        }
        return true;
    }
}
