using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GrawlixUtility;

internal static class KeyboardNative
{
    // INPUT carries a union whose largest member is MOUSEINPUT on both x86 and x64.
    [StructLayout(LayoutKind.Sequential)]
    internal struct Input(uint flags, ushort virtualKey, ushort scanCode)
    {
        public uint Type = 1;
        public Payload Data = new() { Key = new() { VirtualKey = virtualKey, ScanCode = scanCode, Flags = flags } };
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct Payload
    {
        [FieldOffset(0)] public KeyboardInput Key;
        [FieldOffset(0)] public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct KeyboardInput
    {
        public ushort VirtualKey, ScanCode;
        public uint Flags, Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public nuint ExtraInfo;
    }

    internal delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] internal static extern IntPtr SetWindowsHookEx(int type, HookProc callback, IntPtr module, uint thread);
    [DllImport("user32.dll")] internal static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] internal static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] internal static extern short GetKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)] internal static extern uint SendInput(uint count, Input[] inputs, int size);

    internal static bool IsAllowedTarget(nint focus, uint pid, ExpansionRules rules)
    {
        if (rules.HasExclusions)
        {
            using var process = Process.GetProcessById((int)pid);
            if (rules.Excludes(process.ProcessName)) return false;
        }
        var className = new System.Text.StringBuilder(128);
        GetClassName(focus, className, className.Capacity);
        if (className.ToString().Contains("Edit", StringComparison.OrdinalIgnoreCase) &&
            (GetWindowLong(focus, -16) & 0x20) != 0) return false; // ES_PASSWORD
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GuiInfo
    {
        public int Size, Flags;
        public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    [DllImport("user32.dll")] internal static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
    [DllImport("user32.dll")] internal static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern short VkKeyScanEx(char c, nint layout);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int ToUnicodeEx(int key, int scan, byte[] state, [Out] char[] buffer, int size, int flags, nint layout);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetClassName(nint window, System.Text.StringBuilder name, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetWindowLong(nint window, int index);
}
