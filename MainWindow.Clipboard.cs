using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using MessageBox = System.Windows.MessageBox;

namespace GrawlixUtility;

public partial class MainWindow
{
    private static readonly int[] ExpiryChoices = [15, 60, 1440, 0];
    private readonly ClipboardHistory _clips = new();
    private readonly DispatcherTimer _expiry = new() { Interval = TimeSpan.FromSeconds(30) };
    private ClipboardListener? _clipboardListener;

    private void InitializeClipboard()
    {
        var options = _settings.ClipboardHistory;
        if (!ExpiryChoices.Contains(options.ExpiryMinutes)) options = options with { ExpiryMinutes = 60 };
        _settings.ClipboardHistory = options;
        EnableHistory.IsChecked = options.Enabled;
        EnableClipboardPopup.IsChecked = _settings.Hotkeys.BindClipboard;
        ClipExclusions.Text = options.Exclusions;
        SaveClipboardButton.IsEnabled = !_store.SavingBlocked;
        RefreshClipboardLanguage();
        _expiry.Tick += (_, _) => ExpireClips();
        SourceInitialized += (_, _) =>
        {
            if (!options.Enabled) return;
            try { StartClipboard(ClipExclusions.Text); RefreshClips(); }
            catch (Exception ex) { ClipboardError(ex); }
        };
    }

    private void RefreshClipboardLanguage()
    {
        int index = ClipExpiry.SelectedIndex;
        if (index < 0) index = Array.IndexOf(ExpiryChoices, _settings.ClipboardHistory.ExpiryMinutes);
        ClipExpiry.ItemsSource = new[] { "15 min", "1 h", "24 h", Ui.Text("Until exit", "Do ukončenia") };
        ClipExpiry.SelectedIndex = index < 0 ? 1 : index;
        UpdateClipboardHotkey();
        RefreshClips();
    }

    private void UpdateClipboardHotkey() => ClipShortcut.Content = _settings.Hotkeys.Clipboard;

    private void StartClipboard(string exclusions)
    {
        _clipboardListener ??= new ClipboardListener(new WindowInteropHelper(this).Handle, exclusions, item =>
        {
            if (!_closing && _clipboardListener != null && _clips.Add(item, DateTime.UtcNow)) RefreshClips();
        });
        if (_settings.ClipboardHistory.ExpiryMinutes > 0) _expiry.Start();
    }

    private void StopClipboard()
    {
        _expiry.Stop();
        _clipboardListener?.Dispose();
        _clipboardListener = null;
        _clips.Clear();
        ClipQuery.Clear();
        RefreshClips();
    }

    private void ExpireClips()
    {
        if (_clips.Expire(DateTime.UtcNow, _settings.ClipboardHistory.ExpiryMinutes))
        {
            _picker?.CloseIfClipboard();
            RefreshClips();
        }
    }

    private void ApplyClipboard(object sender, RoutedEventArgs e)
    {
        var previous = _settings.ClipboardHistory;
        var keys = _settings.Hotkeys;
        bool active = _clipboardListener != null;
        bool enabled = EnableHistory.IsChecked == true;
        bool popup = EnableClipboardPopup.IsChecked == true;
        try
        {
            if (enabled) StartClipboard(ClipExclusions.Text);
            else StopClipboard();
            _settings.ClipboardHistory = new ClipboardOptions
            {
                Enabled = enabled, Exclusions = ClipExclusions.Text,
                ExpiryMinutes = ExpiryChoices[ClipExpiry.SelectedIndex]
            };
            if (popup != keys.BindClipboard)
            {
                _settings.Hotkeys = keys with { BindClipboard = popup };
                ApplyBindings(SaveSettings);
                LoadHotkeyRows();
            }
            else SaveSettings();
            _clipboardListener?.UpdateExclusions(ClipExclusions.Text);
            _expiry.IsEnabled = enabled && _settings.ClipboardHistory.ExpiryMinutes > 0;
            ExpireClips();
            RefreshClips();
        }
        catch (Exception ex)
        {
            if (!active) StopClipboard();
            _settings.ClipboardHistory = previous with { Enabled = enabled && active };
            _settings.Hotkeys = keys;
            ClipboardError(ex);
        }
    }

    private void ClipboardError(Exception ex)
    {
        Diagnostics.Log(ex);
        ClipStatus.Text = Ui.Text("Could not apply clipboard settings. Check the hotkey and try again. ",
            "Nastavenia schránky sa nepodarilo použiť. Skontrolujte skratku a skúste znova. ") + ex.Message;
    }

    private void ClipQueryChanged(object sender, RoutedEventArgs e) => RefreshClips();

    private void RefreshClips()
    {
        if (ClipList == null || ClipStatus == null) return;
        var selected = ClipList.SelectedItem as Clip;
        var items = _clips.Search(ClipQuery.Text);
        ClipList.ItemsSource = items;
        ClipList.SelectedItem = selected != null && items.Contains(selected) ? selected : items.FirstOrDefault();
        ClipEmpty.Text = items.Count > 0 ? "" : _clips.Items.Count > 0 ? (string)FindResource("UiNoClips") :
            _clipboardListener == null ? Ui.Text("History is off", "História je vypnutá") :
            Ui.Text("Copy text or an image to get started.", "Skopírujte text alebo obrázok.");
        ClipStatus.Text = _clipboardListener == null ? Ui.Text("Off", "Vypnuté") :
            Ui.Text("Active", "Zapnuté") + $" · {_clips.Items.Count} / {ClipboardHistory.Limit}";
        UpdateClipActions();
    }

    private void ClipSelected(object sender, RoutedEventArgs e) => UpdateClipActions();

    private void UpdateClipActions()
    {
        if (ClipToSnippet == null) return;
        var item = ClipList.SelectedItem as Clip;
        ClipActions.IsEnabled = item != null;
        PinClipButton.Content = item?.Pinned == true ? Ui.Text("Unpin", "Odopnúť") : Ui.Text("Pin", "Pripnúť");
        ClipToSnippet.IsEnabled = item?.Text is { Length: <= 4096 } && !_store.SavingBlocked;
    }

    private void TogglePin(object sender, RoutedEventArgs e)
    {
        if (ClipList.SelectedItem is not Clip item) return;
        item.Pinned = !item.Pinned;
        ExpireClips();
        RefreshClips();
        if (item.Pinned) ClipList.ScrollIntoView(item);
    }

    private void RemoveClip(object sender, RoutedEventArgs e)
    {
        if (ClipList.SelectedItem is Clip item) _clips.Remove(item);
        RefreshClips();
    }

    private void ClearClips(object sender, RoutedEventArgs e)
    {
        if (_clips.Items.Count == 0 || MessageBox.Show(this,
            Ui.Text("Clear history including pinned items?", "Vymazať históriu vrátane pripnutých položiek?"),
            (string)FindResource("UiClipboard"), MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        _clipboardListener?.IgnoreCurrent();
        _clips.Clear();
        ClipQuery.Clear();
        RefreshClips();
    }

    private void CreateClipSnippet(object sender, RoutedEventArgs e)
    {
        if (ClipList.SelectedItem is not Clip { Text: { Length: <= 4096 } text }) return;
        if ((SnippetKey.Text != (SelectedSnippet?.Key ?? "") || SnippetText.Text != (SelectedSnippet?.Text ?? "")) &&
            MessageBox.Show(this, Ui.Text("Replace unsaved shortcut edits?", "Nahradiť neuložené zmeny skratky?"),
                "Text Expander", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        ExpanderTab.IsSelected = true;
        NewSnippet(sender, e);
        SnippetText.Text = text;
    }

    private uint WriteClip(Clip item)
    {
        if (item.Text != null) System.Windows.Clipboard.SetText(item.Text);
        else System.Windows.Clipboard.SetImage(item.Image!);
        _clipboardListener?.IgnoreCurrent();
        return ClipboardListener.Sequence;
    }

    private void CopySelectedClip(object sender, RoutedEventArgs e)
    {
        if (e is System.Windows.Input.MouseButtonEventArgs mouse &&
            mouse.ChangedButton != System.Windows.Input.MouseButton.Left) return;
        if (ClipList.SelectedItem is not Clip item) return;
        try
        {
            WriteClip(item);
            ClipStatus.Text = Ui.Text("Copied", "Skopírované");
        }
        catch (Exception ex)
        {
            Diagnostics.Log(ex);
            ClipStatus.Text = Ui.Text("Could not copy. Try again.", "Kopírovanie zlyhalo. Skúste znova.");
        }
    }

    private void OpenClipboardPicker()
    {
        if (_closing || _picker != null) return;
        if (_clipboardListener == null)
        {
            RestoreFromTray();
            ClipboardTab.IsSelected = true;
            return;
        }
        try
        {
            ExpireClips();
            var rules = new ExpansionRules(new ExpansionOptions { Exclusions = _settings.ClipboardHistory.Exclusions });
            var target = InsertTarget.Capture(rules);
            if (target == null) return;
            var popup = new QuickInsertWindow(_clips, target.Anchor);
            _picker = popup;
            popup.Closed += (_, _) => _picker = null;
            popup.ClipChosen += item => FinishPaste(popup, target, rules, item);
            popup.Show();
        }
        catch (Exception ex)
        {
            _picker = null;
            Diagnostics.Log(ex);
            NotifyPasteFailure();
        }
    }

    private async void FinishPaste(QuickInsertWindow popup, InsertTarget target, ExpansionRules rules, Clip? item)
    {
        try
        {
            bool restored = target.Restore(new WindowInteropHelper(popup).Handle);
            if (item == null) return;
            await Task.Delay(35);
            for (int i = 0; i < 20 && InsertTarget.ModifiersDown; i++) await Task.Delay(20);
            if (_closing || _picker != null || _hotkeys?.IsActive(HotkeyAction.Clipboard) != true) return;
            if (!restored || !_clips.Items.Contains(item) || !target.CanInsert(rules) || !target.Paste(WriteClip(item), rules))
                NotifyPasteFailure();
        }
        catch (Exception ex)
        {
            Diagnostics.Log(ex);
            NotifyPasteFailure();
        }
    }

    private void NotifyPasteFailure()
    {
        if (_closing) return;
        try
        {
            _trayIcon.ShowBalloonTip(3000, (string)FindResource("UiClipboard"),
                Ui.Text("Could not paste. Focus the editor and try again.", "Vloženie zlyhalo. Kliknite do editora a skúste znova."),
                System.Windows.Forms.ToolTipIcon.Warning);
        }
        catch (Exception ex) { Diagnostics.Log(ex); }
    }
}
