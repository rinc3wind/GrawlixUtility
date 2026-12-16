using static GrawlixUtility.KeyboardNative;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace GrawlixUtility;

internal sealed class ScrollLockShortcut : IDisposable
{
    private const int ScrollLock = 0x91, KeyboardHook = 13;
    private const int KeyDown = 0x100, SysKeyDown = 0x104;
    private const uint Injected = 0x10, KeyUp = 2;
    private readonly HookProc _callback;
    private readonly Dispatcher _dispatcher;
    private readonly Action _toggle;
    private readonly bool _original;
    private readonly EventWaitHandle _ownership;
    private readonly Dispatcher _hookDispatcher;
    private volatile bool _disposed;
    private bool _held;

    public ScrollLockShortcut(Dispatcher dispatcher, Action toggle)
    {
        _dispatcher = dispatcher;
        _toggle = toggle;
        _callback = Handle;
        _ownership = new(false, EventResetMode.ManualReset, @"Local\Grawlix.ScrollLock", out var created);
        if (!created)
        {
            _ownership.Dispose();
            throw new InvalidOperationException(Ui.Text("Scroll Lock is already enabled in another Grawlix window.", "Skratka Scroll Lock je už zapnutá v inom okne aplikácie Grawlix."));
        }
        _original = LightOn;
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
        // Only consume physical Scroll Lock. Let LED updates pass through without toggling audio.
        if (_disposed || code < 0 || Marshal.ReadInt32(data) != ScrollLock || (Marshal.ReadInt32(data, 8) & Injected) != 0)
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        bool down = (int)message is KeyDown or SysKeyDown;
        if (PressedOnce(ref _held, down))
            _dispatcher.InvokeAsync(() => { if (!_disposed) _toggle(); });
        return 1;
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
        try { SetLight(_original); }
        catch (Exception ex) { Diagnostics.Log(ex); }
        _hookDispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
        _ownership.Dispose();
    }
}
