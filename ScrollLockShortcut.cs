using static GrawlixUtility.KeyboardNative;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace GrawlixUtility;

internal sealed class ScrollLockShortcut : IDisposable
{
    private const int ScrollLock = 0x91, Cancel = 0x03, KeyboardHook = 13;
    private const int KeyDown = 0x100, SysKeyDown = 0x104;
    private const uint Injected = 0x10, KeyUp = 2;
    private readonly HookProc _callback;
    private readonly Dispatcher _dispatcher;
    private readonly Action _toggle, _speakers;
    private bool _original;
    private volatile bool _microphoneEnabled;
    public bool MicrophoneEnabled => _microphoneEnabled;
    private readonly EventWaitHandle _ownership;
    private readonly Dispatcher _hookDispatcher;
    private volatile bool _disposed;
    private bool _held;
    private bool _consume;

    public ScrollLockShortcut(Dispatcher dispatcher, Action toggle, Action speakers)
    {
        _dispatcher = dispatcher;
        _toggle = toggle;
        _speakers = speakers;
        _callback = Handle;
        _ownership = new(false, EventResetMode.ManualReset, @"Local\Grawlix.ScrollLock", out var created);
        if (!created)
        {
            _ownership.Dispose();
            throw new InvalidOperationException(Ui.Text("Scroll Lock is already enabled in another Grawlix window.", "Skratka Scroll Lock je už zapnutá v inom okne aplikácie Grawlix."));
        }
        // Windows silently removes a low-level hook if its message thread stalls.
        // Never run window enumeration, Core Audio calls or UI work on that thread.
        var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => RunHook(ready)) { IsBackground = true, Name = "Scroll Lock shortcut" };
        try
        {
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            _hookDispatcher = ready.Task.GetAwaiter().GetResult();
        }
        catch
        {
            _ownership.Dispose();
            throw;
        }
    }

    private void RunHook(TaskCompletionSource<Dispatcher> ready)
    {
        IntPtr hook = IntPtr.Zero;
        try
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            hook = SetWindowsHookEx(KeyboardHook, _callback, GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero) throw new Win32Exception();
            ready.SetResult(dispatcher);
            Dispatcher.Run();
        }
        catch (Exception ex)
        {
            if (!ready.TrySetException(ex)) Diagnostics.Log(ex);
        }
        finally
        {
            if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
        }
    }

    private IntPtr Handle(int code, IntPtr message, IntPtr data)
    {
        if (_disposed || code < 0)
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        int key = Marshal.ReadInt32(data);
        if (key is not (ScrollLock or Cancel) ||
            !IsScrollEvent(key, Marshal.ReadInt32(data, 4), Marshal.ReadInt32(data, 8)))
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        bool down = (int)message is KeyDown or SysKeyDown;
        if (PressedOnce(ref _held, down))
        {
            // Choose once on physical key-down, before Ctrl can be released.
            var action = Resolve(_microphoneEnabled, key == Cancel || GetAsyncKeyState(0x11) < 0,
                GetAsyncKeyState(0x10) < 0 || GetAsyncKeyState(0x12) < 0 ||
                GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0);
            _consume = action != ShortcutAction.Pass;
            if (_consume)
                _dispatcher.InvokeAsync(() =>
                {
                    if (_disposed) return;
                    if (action == ShortcutAction.Speakers) _speakers();
                    else if (_microphoneEnabled) _toggle();
                });
        }
        bool consume = _consume;
        if (!down) _consume = false;
        return consume ? 1 : CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    internal enum ShortcutAction { Pass, Microphone, Speakers }

    // Ctrl + Scroll Lock may become VK_CANCEL with scan 46. Ctrl + Pause
    // uses the extended E0 46 variant. Never respond to our injected LED events.
    internal static bool IsScrollEvent(int key, int scan, int flags) =>
        (flags & Injected) == 0 && (key == ScrollLock ||
            (key == Cancel && scan == 0x46 && (flags & 1) == 0));

    internal static ShortcutAction Resolve(bool microphoneEnabled, bool ctrl, bool otherModifier) =>
        ctrl && !otherModifier ? ShortcutAction.Speakers :
        microphoneEnabled && !ctrl ? ShortcutAction.Microphone : ShortcutAction.Pass;

    public void SetMicrophoneEnabled(bool enabled)
    {
        if (_microphoneEnabled == enabled) return;
        if (enabled) _original = LightOn;
        _microphoneEnabled = enabled;
        if (!enabled)
        {
            try { SetLight(_original); }
            catch (Exception ex) { Diagnostics.Log(ex); }
        }
    }

    internal static bool PressedOnce(ref bool held, bool down)
    {
        bool pressed = down && !held;
        held = down;
        return pressed;
    }

    private static bool LightOn => (GetKeyState(ScrollLock) & 1) != 0;

    public void SetLight(bool on)
    {
        if (LightOn == on) return;
        Input[] keys = [new(0, ScrollLock, 0x46), new(KeyUp, ScrollLock, 0x46)];
        if (SendInput(2, keys, Marshal.SizeOf<Input>()) != 2)
            throw new Win32Exception(Marshal.GetLastWin32Error(), Ui.Text("Could not synchronize the Scroll Lock LED.", "Nepodarilo sa synchronizovať kontrolku Scroll Lock."));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SetMicrophoneEnabled(false);
        _hookDispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
        _ownership.Dispose();
    }
}
