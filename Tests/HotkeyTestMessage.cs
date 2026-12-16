using System.Runtime.InteropServices;
using GrawlixUtility;

internal static class HotkeyTestMessage
{
    // Send only to the hidden test window. No actual keyboard or audio action is performed.
    internal static void Dispatch(nint handle, HotkeyChord chord) =>
        SendMessage(handle, 0x0312, 0x4700 + (chord.Modifiers << 8) + chord.Key, (chord.Key << 16) | chord.Modifiers);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint handle, int message, nint wParam, nint lParam);
}
