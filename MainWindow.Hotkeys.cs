using System.Windows;
using System.Windows.Interop;

namespace GrawlixUtility;

public partial class MainWindow
{
    private HotkeyManager? _hotkeys;

    internal sealed class HotkeyRow(HotkeyAction action, string shortcut, bool enabled)
    {
        public string Label => action switch
        {
            HotkeyAction.Microphone => Ui.Text("Toggle microphone", "Prepnúť mikrofón"),
            HotkeyAction.Speakers => Ui.Text("Switch to speakers", "Prepnúť na reproduktory"),
            HotkeyAction.QuickInsert => Ui.Text("Quick Insert", "Rýchle vkladanie"),
            HotkeyAction.ColorPicker => Ui.Text("Color picker", "Výber farby"),
            HotkeyAction.Clipboard => Ui.Text("Clipboard history", "História schránky"),
            _ => Ui.Text("Show Grawlix", "Zobraziť Grawlix")
        };
        public IEnumerable<string> Modifiers => HotkeyChord.ModifiersByName.Keys;
        public IEnumerable<string> Keys => HotkeyChord.KeysByName.Keys;
        public bool Enabled { get; set; } = enabled;
        public string Modifier { get; set; } = shortcut.LastIndexOf(" + ", StringComparison.Ordinal) is var split && split >= 0
            ? shortcut[..split] : "—";
        public string Key { get; set; } = shortcut.Split(" + ")[^1];
        public string Shortcut => HotkeyChord.Format(Modifier, Key);
        public HotkeyAction Action => action;
    }

    private void LoadHotkeyRows(bool defaults = false)
    {
        var saved = _settings.Hotkeys;
        var keys = defaults ? new HotkeyOptions() : saved;
        var options = _settings.Expander;
        HotkeyRows.ItemsSource = new HotkeyRow[]
        {
            new(HotkeyAction.Microphone, keys.Microphone, saved.BindMicrophone),
            new(HotkeyAction.Speakers, keys.Speakers, saved.BindSpeakers),
            new(HotkeyAction.QuickInsert, defaults ? new ExpansionOptions().QuickInsertHotkey : options.QuickInsertHotkey, options.QuickInsertEnabled),
            new(HotkeyAction.Clipboard, keys.Clipboard, saved.BindClipboard),
            new(HotkeyAction.ColorPicker, keys.ColorPicker, saved.BindColorPicker),
            new(HotkeyAction.ShowWindow, keys.ShowWindow, saved.BindShowWindow)
        };
    }

    private void InitializeHotkeys()
    {
        LoadHotkeyRows();
        HotkeyPanel.IsEnabled = !_store.SavingBlocked;
        if (_store.SavingBlocked) return;
        SourceInitialized += (_, _) =>
        {
            _hotkeys = new HotkeyManager(new WindowInteropHelper(this).Handle, ExecuteHotkey);
            RefreshBindings();
        };
    }

    private void ExecuteHotkey(HotkeyAction action)
    {
        if (_closing || _hotkeys?.IsActive(action) != true) return;
        if (_colorPicker != null && action is HotkeyAction.QuickInsert or HotkeyAction.Clipboard or HotkeyAction.ShowWindow) return;
        switch (action)
        {
            case HotkeyAction.Microphone: ToggleMicrophone(); break;
            case HotkeyAction.Speakers: SwitchToSpeakers(); break;
            case HotkeyAction.QuickInsert: OpenQuickInsert(); break;
            case HotkeyAction.Clipboard: OpenClipboardPicker(); break;
            case HotkeyAction.ColorPicker: StartColorPicker(); break;
            case HotkeyAction.ShowWindow: RestoreFromTray(); break;
        }
    }

    private void RefreshBindings()
    {
        if (_hotkeys == null) return;
        try { ApplyBindings(); }
        catch (Exception ex) { HotkeyStatus.Text = ex.Message; }
    }

    private void ApplyBindings(Action? save = null)
    {
        if (_hotkeys == null) throw new InvalidOperationException();
        var bindings = HotkeyChord.Bindings(_settings.Hotkeys, _settings.Expander);
        if (!MicrophoneEnabled && _settings.Hotkeys.BindMicrophone)
            bindings.Remove(HotkeyChord.Parse(_settings.Hotkeys.Microphone));
        if (_shortcut == null && bindings.Keys.Any(c => c.Key == HotkeyChord.Scroll))
            EnsureScrollLock();
        var warning = _hotkeys.Apply(bindings, save);
        _shortcut?.UpdateBindings(bindings);
        HotkeyStatus.Text = warning.Length > 0 ? warning :
            save == null ? "" : Ui.Text("Hotkeys saved.", "Skratky boli uložené.");
        UpdateQuickStatus();
        UpdateHotkeyLabels();
    }

    private void UpdateHotkeyLabels()
    {
        UpdateClipboardHotkey();
        UpdateColorHotkey();
        var keys = _settings.Hotkeys;
        string off = Ui.Text("Off", "Vypnuté");
        MicHotkeyTitle.Text = (string)FindResource("UiMicTitle") + " · " +
            (_hotkeys?.IsActive(HotkeyAction.Microphone) == true ? keys.Microphone : off);
        SpeakerHotkeyHint.Text = (string)FindResource("UiShortcutHint") + " · " +
            (_hotkeys?.IsActive(HotkeyAction.Speakers) == true ? keys.Speakers : off);
    }

    private void OpenHotkeys(object sender, RoutedEventArgs e) => HotkeysTab.IsSelected = true;

    private void ResetHotkeys(object sender, RoutedEventArgs e)
    {
        LoadHotkeyRows(defaults: true);
        HotkeyStatus.Text = Ui.Text("Click Apply to restore the default keys.", "Predvolené klávesy obnovíte kliknutím na Použiť.");
    }

    private void SaveHotkeys(object sender, RoutedEventArgs e)
    {
        var rows = HotkeyRows.Items.Cast<HotkeyRow>().ToDictionary(row => row.Action);
        var mic = rows[HotkeyAction.Microphone];
        var speakers = rows[HotkeyAction.Speakers];
        var quick = rows[HotkeyAction.QuickInsert];
        var show = rows[HotkeyAction.ShowWindow];
        var clipboard = rows[HotkeyAction.Clipboard];
        var color = rows[HotkeyAction.ColorPicker];
        var previous = _settings.Hotkeys;
        var expander = _settings.Expander;
        _settings.Hotkeys = previous with
        {
            Microphone = mic.Shortcut, BindMicrophone = mic.Enabled,
            Speakers = speakers.Shortcut, BindSpeakers = speakers.Enabled,
            Clipboard = clipboard.Shortcut, BindClipboard = clipboard.Enabled,
            ColorPicker = color.Shortcut, BindColorPicker = color.Enabled,
            ShowWindow = show.Shortcut, BindShowWindow = show.Enabled
        };
        _settings.Expander = expander with { QuickInsertEnabled = quick.Enabled, QuickInsertHotkey = quick.Shortcut };
        try { ApplyBindings(SaveSettings); }
        catch (Exception ex)
        {
            _settings.Hotkeys = previous;
            _settings.Expander = expander;
            HotkeyStatus.Text = ex.Message;
            return;
        }
        EnableQuickInsert.IsChecked = quick.Enabled;
        EnableClipboardPopup.IsChecked = clipboard.Enabled;
        DisplayMicrophone();
    }
}
