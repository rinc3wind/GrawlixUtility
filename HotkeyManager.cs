using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace GrawlixUtility;

public sealed record HotkeyOptions
{
    public string Microphone { get; init; } = "Scroll Lock";
    public string Speakers { get; init; } = "Ctrl + Scroll Lock";
    public string ShowWindow { get; init; } = "Ctrl + Alt + G";
    public string Clipboard { get; init; } = "Ctrl + Alt + V";
    public string ColorPicker { get; init; } = "Ctrl + Alt + C";
    public bool BindColorPicker { get; init; }
    public bool BindMicrophone { get; init; } = true;
    public bool BindSpeakers { get; init; } = true;
    public bool BindShowWindow { get; init; }
    public bool BindClipboard { get; init; }
}

internal enum HotkeyAction { Microphone, Speakers, QuickInsert, ShowWindow, Clipboard, ColorPicker }

internal readonly record struct HotkeyChord(int Modifiers, int Key)
{
    internal const int Scroll = 0x91;
    internal static readonly Dictionary<string, int> ModifiersByName = new()
    {
        ["—"] = 0, ["Ctrl"] = 2, ["Alt"] = 1, ["Shift"] = 4,
        ["Ctrl + Shift"] = 6, ["Ctrl + Alt"] = 3, ["Alt + Shift"] = 5, ["Ctrl + Alt + Shift"] = 7
    };
    internal static readonly Dictionary<string, int> KeysByName = CreateKeys();

    private static Dictionary<string, int> CreateKeys()
    {
        Dictionary<string, int> keys = new() { ["Scroll Lock"] = Scroll, ["Space"] = 32 };
        for (char c = 'A'; c <= 'Z'; c++) keys.Add(c.ToString(), c);
        for (char c = '0'; c <= '9'; c++) keys.Add(c.ToString(), c);
        for (int i = 1; i <= 11; i++) keys.Add($"F{i}", 0x6F + i);
        return keys;
    }

    internal static string Format(string modifier, string key) => modifier == "—" ? key : $"{modifier} + {key}";

    internal static HotkeyChord Parse(string name)
    {
        int split = name.LastIndexOf(" + ", StringComparison.Ordinal);
        if (!ModifiersByName.TryGetValue(split < 0 ? "—" : name[..split], out int modifiers) ||
            !KeysByName.TryGetValue(split < 0 ? name : name[(split + 3)..], out int key) ||
            (key < 0x70 && (modifiers & 3) == 0))
            throw new ArgumentException(Ui.Text($"Invalid shortcut: {name}. Add Ctrl or Alt to letters, digits and Space.",
                $"Neplatná skratka: {name}. K písmenám, číslam a medzerníku pridajte Ctrl alebo Alt."));
        return new(modifiers, key);
    }

    internal static Dictionary<HotkeyChord, HotkeyAction> Bindings(HotkeyOptions options, ExpansionOptions expander)
    {
        Dictionary<HotkeyChord, HotkeyAction> bindings = [];
        void Add(string name, bool enabled, HotkeyAction action)
        {
            var chord = Parse(name);
            if (enabled && !bindings.TryAdd(chord, action))
                throw new ArgumentException(Ui.Text($"Two actions use {name}. Choose a different shortcut.",
                    $"Dve akcie používajú {name}. Vyberte inú skratku."));
        }
        Add(options.Microphone, options.BindMicrophone, HotkeyAction.Microphone);
        Add(options.Speakers, options.BindSpeakers, HotkeyAction.Speakers);
        Add(expander.QuickInsertHotkey, expander.QuickInsertEnabled, HotkeyAction.QuickInsert);
        Add(options.ShowWindow, options.BindShowWindow, HotkeyAction.ShowWindow);
        Add(options.Clipboard, options.BindClipboard, HotkeyAction.Clipboard);
        Add(options.ColorPicker, options.BindColorPicker, HotkeyAction.ColorPicker);
        return bindings;
    }

    public override string ToString()
    {
        var (modifiers, key) = this;
        return Format(ModifiersByName.First(p => p.Value == modifiers).Key, KeysByName.First(p => p.Value == key).Key);
    }
}

internal sealed class HotkeyManager : IDisposable
{
    private readonly HwndSource _source;
    private readonly Action<HotkeyAction> _execute;
    private Dictionary<HotkeyChord, HotkeyAction> _active = [];

    internal HotkeyManager(nint handle, Action<HotkeyAction> execute)
    {
        _source = HwndSource.FromHwnd(handle) ?? throw new InvalidOperationException();
        _execute = execute;
        _source.AddHook(Receive);
    }

    internal bool IsActive(HotkeyAction action) => _active.ContainsValue(action);
    private static int Id(HotkeyChord chord) => 0x4700 + (chord.Modifiers << 8) + chord.Key;

    // Reserve new combinations before saving. Keep existing registrations alive
    // until the entire change succeeds, including when swapping two actions.
    internal string Apply(Dictionary<HotkeyChord, HotkeyAction> requested, Action? save = null)
    {
        List<HotkeyChord> reserved = [], unavailable = [];
        var next = new Dictionary<HotkeyChord, HotkeyAction>(requested);
        try
        {
            foreach (var chord in requested.Keys)
            {
                if (chord.Key == HotkeyChord.Scroll || _active.ContainsKey(chord)) continue;
                if (RegisterHotKey(_source.Handle, Id(chord), chord.Modifiers | 0x4000, chord.Key))
                    reserved.Add(chord);
                else
                {
                    if (save != null) throw new ArgumentException(Ui.Text(
                        $"{chord} is unavailable. Choose another shortcut.", $"Skratka {chord} nie je dostupná. Vyberte inú."));
                    unavailable.Add(chord);
                    next.Remove(chord);
                }
            }
            save?.Invoke();
        }
        catch
        {
            foreach (var chord in reserved) UnregisterHotKey(_source.Handle, Id(chord));
            throw;
        }
        foreach (var chord in _active.Keys)
            if (chord.Key != HotkeyChord.Scroll && !next.ContainsKey(chord))
                UnregisterHotKey(_source.Handle, Id(chord));
        _active = next;
        return unavailable.Count == 0 ? "" : Ui.Text("Unavailable: ", "Nedostupné: ") + string.Join(", ", unavailable);
    }

    private nint Receive(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != 0x0312) return 0;
        var chord = new HotkeyChord((int)(lParam & 0xF), (int)((lParam >> 16) & 0xFFFF));
        if (wParam == Id(chord) && chord.Key != HotkeyChord.Scroll && _active.TryGetValue(chord, out var action))
        {
            handled = true;
            _execute(action);
        }
        return 0;
    }

    public void Dispose()
    {
        _source.RemoveHook(Receive);
        foreach (var chord in _active.Keys)
            if (chord.Key != HotkeyChord.Scroll) UnregisterHotKey(_source.Handle, Id(chord));
        _active.Clear();
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint handle, int id, int modifiers, int key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint handle, int id);
}
