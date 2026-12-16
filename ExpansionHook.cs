using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using static GrawlixUtility.KeyboardNative;

namespace GrawlixUtility;

internal sealed class ExpansionHook : IDisposable
{
    private readonly HookProc _keyboard, _mouse;
    private readonly Dispatcher _dispatcher;
    private readonly byte[] _state = new byte[256];
    private readonly char[] _chars = new char[4];
    private ExpansionRules _rules;
    private volatile bool _disposed;
    private nint _focus;
    private long _lastKey;
    private nint _layout;
    private short _prefixKey;

    internal ExpansionHook(ExpansionRules rules)
    {
        _rules = rules;
        _keyboard = OnKey;
        _mouse = OnMouse;
        var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => Run(ready)) { Name = "Text Expander", IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        _dispatcher = ready.Task.GetAwaiter().GetResult();
    }

    private void Run(TaskCompletionSource<Dispatcher> ready)
    {
        nint keyboard = 0, mouse = 0;
        try
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            keyboard = SetWindowsHookEx(13, _keyboard, GetModuleHandle(null), 0);
            if (keyboard == 0) throw new Win32Exception();
            mouse = SetWindowsHookEx(14, _mouse, GetModuleHandle(null), 0);
            if (mouse == 0) throw new Win32Exception();
            ready.SetResult(dispatcher);
            Dispatcher.Run();
        }
        catch (Exception ex) { if (!ready.TrySetException(ex)) Diagnostics.Log(ex); }
        finally
        {
            if (keyboard != 0) UnhookWindowsHookEx(keyboard);
            if (mouse != 0) UnhookWindowsHookEx(mouse);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
    }

    internal void UpdateRules(ExpansionRules rules)
    {
        // Keep the matcher and layout cache confined to the hook thread.
        _dispatcher.InvokeAsync(() =>
        {
            _rules = rules;
            _layout = 0;
        }, DispatcherPriority.Send);
    }

    private nint OnMouse(int code, nint message, nint data)
    {
        if (code >= 0 && (int)message is 0x201 or 0x204 or 0x207 or 0x20B) _rules.Reset();
        return CallNextHookEx(0, code, message, data);
    }

    private nint OnKey(int code, nint message, nint data)
    {
        if (!_disposed && code >= 0 && (int)message is 0x100 or 0x104)
        {
            try
            {
                if ((Marshal.ReadInt32(data, 8) & 0x10) != 0) _rules.Reset();
                else if (Handle(Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4))) return 1;
            }
            catch (Exception ex) { _rules.Reset(); Diagnostics.Log(ex); }
        }
        return CallNextHookEx(0, code, message, data);
    }

    private static bool Down(int key) => GetAsyncKeyState(key) < 0;

    private bool Handle(int key, int scan)
    {
        if (key is 0xA0 or 0xA1 or 0x10) return false; // Shift
        bool altGr = Down(0xA5) && Down(0x11);
        if (Down(0x5B) || Down(0x5C) || (!altGr && (Down(0x11) || Down(0x12))) || key < 0x20 || key is >= 0x21 and <= 0x2F)
        {
            _rules.Reset();
            return false;
        }
        var window = GetForegroundWindow();
        uint thread = GetWindowThreadProcessId(window, out var pid);
        var layout = GetKeyboardLayout(thread);
        if (layout != _layout)
        {
            _rules.Reset();
            _layout = layout;
            _prefixKey = VkKeyScanEx(_rules.PrefixStart, layout);
        }
        // Outside a shortcut, skip unrelated keys before translating any text.
        if (!_rules.Pending && _prefixKey != -1 && key != (_prefixKey & 255)) return false;
        var info = new GuiInfo { Size = Marshal.SizeOf<GuiInfo>() };
        if (thread == 0 || pid == Environment.ProcessId || !GetGUIThreadInfo(thread, ref info) || info.Focus == 0)
        {
            _rules.Reset();
            return false;
        }
        long now = Environment.TickCount64;
        if (_focus != info.Focus || now - _lastKey > 10000) _rules.Reset();
        _lastKey = now;
        _focus = info.Focus;
        _state[0x10] = Down(0x10) ? (byte)128 : (byte)0;
        _state[0x11] = _state[0x12] = _state[0xA5] = altGr ? (byte)128 : (byte)0;
        _state[0x14] = (byte)(GetKeyState(0x14) & 1);
        // Flag 4 prevents changes to Windows' dead-key state.
        int count = ToUnicodeEx(key, scan, _state, _chars, _chars.Length, 4, layout);
        char c = _chars[0];
        Array.Clear(_chars);
        if (count != 1 || char.IsControl(c)) { _rules.Reset(); return false; }
        var result = _rules.Feed(c, DateTime.Now);
        if (result == null) return false;
        if (_rules.HasExclusions)
        {
            using var process = Process.GetProcessById((int)pid);
            if (_rules.Excludes(process.ProcessName)) return false;
        }
        var className = new System.Text.StringBuilder(128);
        GetClassName(_focus, className, className.Capacity);
        if (className.ToString().Contains("Edit", StringComparison.OrdinalIgnoreCase) &&
            (GetWindowLong(_focus, -16) & 0x20) != 0) return false; // ES_PASSWORD
        var keys = BuildInput(result.Value.Erase, result.Value.Text);
        if (_disposed || window != GetForegroundWindow() || !GetGUIThreadInfo(thread, ref info) || info.Focus != _focus)
            return false;
        return SendInput((uint)keys.Length, keys, Marshal.SizeOf<Input>()) > 0;
    }

    internal static Input[] BuildInput(int erase, string text)
    {
        var keys = new Input[2 * (erase + text.Length)];
        int i = 0;
        for (int j = 0; j < erase; j++)
        {
            keys[i++] = new(0, 8, 0x0E);
            keys[i++] = new(2, 8, 0x0E);
        }
        foreach (char c in text)
        {
            keys[i++] = new(4, 0, c);
            keys[i++] = new(6, 0, c);
        }
        return keys;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiInfo
    {
        public int Size, Flags;
        public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
    [DllImport("user32.dll")] private static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern short VkKeyScanEx(char c, nint layout);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ToUnicodeEx(int key, int scan, byte[] state, [Out] char[] buffer, int size, int flags, nint layout);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, System.Text.StringBuilder name, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowLong(nint window, int index);
}
