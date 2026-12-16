using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace GrawlixUtility;

public partial class MainWindow
{
    private ExpansionHook? _expansionHook;
    private QuickHotkeyRegistration? _quickRegistration;
    private QuickInsertWindow? _picker;
    private readonly List<string> _recentInserts = [];

    private QuickHotkeyRegistration RegisterQuickInsert(ExpansionOptions options) =>
        new(new WindowInteropHelper(this).Handle, options.QuickInsertHotkey, OpenQuickInsert);

    private void UpdateQuickStatus()
    {
        QuickStatus.Text = _quickRegistration != null
            ? Ui.Text("Active", "Zapnuté") + " · " + _settings.Expander.QuickInsertHotkey
            : _settings.Expander.QuickInsertEnabled ? Ui.Text("Hotkey unavailable", "Skratka nie je dostupná") : "";
    }

    private void OpenQuickInsert()
    {
        if (_closing || _picker != null || _quickRegistration == null) return;
        try
        {
            var options = _settings.Expander;
            var rules = new ExpansionRules(options);
            var target = InsertTarget.Capture(rules);
            if (target == null) return;
            var popup = new QuickInsertWindow(InsertResult.Create(options, _recentInserts, DateTime.Now), target.Anchor);
            _picker = popup;
            popup.Closed += (_, _) => _picker = null;
            popup.Finished += snippet => FinishQuickInsert(popup, target, rules, snippet);
            popup.Show();
        }
        catch (Exception ex)
        {
            _picker = null;
            Diagnostics.Log(ex);
            NotifyInsertFailure();
        }
    }

    private async void FinishQuickInsert(QuickInsertWindow popup, InsertTarget target, ExpansionRules rules, Snippet? snippet)
    {
        try
        {
            bool restored = target.Restore(new WindowInteropHelper(popup).Handle);
            if (snippet == null) return;
            // Let the picker close and Windows finish transferring keyboard focus.
            await Task.Delay(35);
            for (int i = 0; i < 20 && InsertTarget.ModifiersDown; i++) await Task.Delay(20);
            if (_closing || _picker != null || _quickRegistration == null) return;
            if (!restored || !target.Insert(snippet.Expand(DateTime.Now), rules))
            {
                NotifyInsertFailure();
                return;
            }
            _recentInserts.Remove(snippet.Key);
            _recentInserts.Insert(0, snippet.Key);
            if (_recentInserts.Count > 10) _recentInserts.RemoveAt(10);
        }
        catch (Exception ex)
        {
            Diagnostics.Log(ex);
            NotifyInsertFailure();
        }
    }

    private void NotifyInsertFailure()
    {
        if (_closing) return;
        try
        {
            _trayIcon.ShowBalloonTip(3000, (string)FindResource("UiQuickTitle"),
                Ui.Text("Could not insert text. Focus the original editor and try again.",
                    "Text sa nepodarilo vložiť. Kliknite do pôvodného editora a skúste znova."),
                System.Windows.Forms.ToolTipIcon.Warning);
        }
        catch (Exception ex) { Diagnostics.Log(ex); }
    }

    private void InitializeExpander()
    {
        var options = _settings.Expander;
        ExpansionSettings.IsEnabled = SnippetEditor.IsEnabled = !_store.SavingBlocked;
        ExpansionEnabled.IsChecked = options.Enabled;
        EnableQuickInsert.IsChecked = options.QuickInsertEnabled;
        QuickHotkey.ItemsSource = QuickHotkeyRegistration.Names;
        QuickHotkey.SelectedItem = options.QuickInsertHotkey;
        if (QuickHotkey.SelectedIndex < 0) QuickHotkey.SelectedIndex = 0;
        AfterSpace.IsChecked = options.AfterSpace;
        ExpansionPrefix.Text = options.Prefix;
        ExpansionExclusions.Text = options.Exclusions;
        ReloadFolders(null, null);
        if (_store.SavingBlocked) return;
        if (options.QuickInsertEnabled)
            SourceInitialized += (_, _) =>
            {
                try { _quickRegistration = RegisterQuickInsert(options); }
                catch (Exception ex) { ExpansionError(ex); }
                UpdateQuickStatus();
            };
        try
        {
            if (options.Enabled && options.Snippets.Count > 0)
                _expansionHook = new ExpansionHook(new ExpansionRules(options));
            ShowExpansionState();
        }
        catch (Exception ex) { ExpansionError(ex); }
    }

    private void ShowExpansionState()
    {
        UpdateQuickStatus();
        ExpansionStatus.Text = !_settings.Expander.Enabled
            ? Ui.Text("Off. Enable Text Expander and click Apply.", "Vypnuté. Zapnite Text Expander a kliknite na Použiť.")
            : _settings.Expander.Snippets.Count == 0
                ? Ui.Text("Add your first shortcut.", "Pridajte prvú skratku.")
                : _expansionHook == null
                    ? Ui.Text("Text Expander could not start.", "Text Expander sa nepodarilo spustiť.")
                    : Ui.Text("Active", "Zapnuté") + " · " + _settings.Expander.Prefix + _settings.Expander.Snippets[0].Key +
                      (_settings.Expander.AfterSpace ? Ui.Text(" + Space", " + medzera") : "");
    }

    private void ExpansionError(Exception ex)
    {
        Diagnostics.Log(ex);
        ExpansionStatus.Text = ex is ArgumentException ? ex.Message :
            Ui.Text("Could not apply Text Expander settings: ", "Nastavenia Text Expandera sa nepodarilo použiť: ") + ex.Message;
    }

    private bool CommitExpander(ExpansionOptions next, bool applyHotkey = false)
    {
        var previous = _settings.Expander;
        ExpansionHook? replacement = null;
        QuickHotkeyRegistration? registration = null;
        ExpansionRules rules;
        bool active = next.Enabled && next.Snippets.Count > 0;
        try
        {
            rules = new ExpansionRules(next);
            if (applyHotkey && next.QuickInsertEnabled &&
                (_quickRegistration == null || next.QuickInsertHotkey != previous.QuickInsertHotkey))
                registration = RegisterQuickInsert(next);
            if (active && _expansionHook == null) replacement = new ExpansionHook(rules);
            _settings.Expander = next;
            SaveSettings();
        }
        catch (Exception ex)
        {
            _settings.Expander = previous;
            replacement?.Dispose();
            registration?.Dispose();
            ExpansionError(ex);
            return false;
        }
        if (!next.QuickInsertEnabled || registration != null)
        {
            _quickRegistration?.Dispose();
            _quickRegistration = registration;
        }
        if (active && _expansionHook != null)
            _expansionHook.UpdateRules(rules);
        else
        {
            _expansionHook?.Dispose();
            _expansionHook = replacement;
        }
        ShowExpansionState();
        return true;
    }

    private void ApplyExpansionSettings(object sender, RoutedEventArgs e)
    {
        var next = _settings.Expander with
        {
            Enabled = ExpansionEnabled.IsChecked == true,
            QuickInsertEnabled = EnableQuickInsert.IsChecked == true,
            QuickInsertHotkey = (string)QuickHotkey.SelectedItem,
            AfterSpace = AfterSpace.IsChecked == true,
            Prefix = ExpansionPrefix.Text,
            Exclusions = ExpansionExclusions.Text
        };
        if (!CommitExpander(next, applyHotkey: true))
        {
            ExpansionStatus.BringIntoView();
            return;
        }
        RefreshFolderLabels();
    }

    private sealed record FolderChoice(string? Name, string Label);
    private sealed record SnippetRow(Snippet Item, string Label);
    private string? Filter => (FolderFilter.SelectedItem as FolderChoice)?.Name;
    private string Destination => (SnippetFolder.SelectedItem as FolderChoice)?.Name ?? "";
    private Snippet? SelectedSnippet => (SnippetList.SelectedItem as SnippetRow)?.Item;
    private bool _loadingFolders;

    private void RefreshFolderLabels() => ReloadFolders(Filter, SelectedSnippet?.Key, Destination);

    private void ReloadFolders(string? filter, string? selectedKey, string? draftFolder = null)
    {
        var options = _settings.Expander;
        var key = SnippetKey.Text;
        var text = SnippetText.Text;
        var choices = options.Folders.OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase)
            .Select(f => new FolderChoice(f, f)).ToList();
        choices.Insert(0, new("", Ui.Text("Unfiled", "Bez prie?inka")));
        _loadingFolders = true;
        try
        {
            SnippetFolder.ItemsSource = choices;
            var filters = choices.Prepend(new FolderChoice(null, Ui.Text("All shortcuts", "V?etky skratky"))).ToList();
            FolderFilter.ItemsSource = filters;
            FolderFilter.SelectedItem = filters.FirstOrDefault(f => f.Name == filter) ?? filters[0];
        }
        finally { _loadingFolders = false; }
        ReloadSnippets(selectedKey);
        if (draftFolder != null)
        {
            SnippetKey.Text = key;
            SnippetText.Text = text;
            SelectDestination(draftFolder);
        }
    }

    private void SelectDestination(string folder)
    {
        SnippetFolder.SelectedItem = SnippetFolder.Items.Cast<FolderChoice>().FirstOrDefault(f => f.Name == folder);
        if (SnippetFolder.SelectedIndex < 0) SnippetFolder.SelectedIndex = 0;
    }

    private void FilterSnippets(object sender, SelectionChangedEventArgs e)
    {
        if (!_loadingFolders) ReloadSnippets(null);
    }

    private void ReloadSnippets(string? selectedKey)
    {
        var options = _settings.Expander;
        PrefixPreview.Text = options.Prefix;
        RenameFolderButton.IsEnabled = DeleteFolderButton.IsEnabled = !string.IsNullOrEmpty(Filter);
        var rows = options.InFolder(Filter).Select(s => new SnippetRow(s, options.Prefix + s.Key)).ToList();
        SnippetList.ItemsSource = rows;
        SnippetList.SelectedItem = rows.FirstOrDefault(r => r.Item.Key == selectedKey);
        LoadSnippet();
    }

    private void LoadSnippet()
    {
        var snippet = SelectedSnippet;
        SnippetKey.Text = snippet?.Key ?? "";
        SnippetText.Text = snippet?.Text ?? "";
        SelectDestination(snippet?.Folder ?? Filter ?? "");
        DeleteSnippetButton.IsEnabled = snippet != null;
    }

    private void SelectSnippet(object sender, SelectionChangedEventArgs e) => LoadSnippet();

    private void NewFolder(object sender, RoutedEventArgs e) => EditFolder(null);
    private void RenameFolder(object sender, RoutedEventArgs e) => EditFolder(Filter);

    private void EditFolder(string? oldName)
    {
        var dialog = new ProfileNameDialog
        {
            Owner = this, ProfileName = oldName ?? "",
            Title = (string)FindResource(oldName == null ? "UiNewFolder" : "UiRenameFolder")
        };
        dialog.NameLabel.Text = Ui.Text("Folder name", "N?zov prie?inka");
        dialog.NameInput.MaxLength = 60;
        dialog.ErrorText.Text = Ui.Text("Enter a folder name.", "Zadajte n?zov prie?inka.");
        if (dialog.ShowDialog() != true) return;
        var name = dialog.ProfileName.Trim();
        var hasDraft = SelectedSnippet != null || SnippetKey.Text.Length > 0 || SnippetText.Text.Length > 0;
        var destination = oldName == null || Destination == oldName ? name : Destination;
        try
        {
            if (!CommitExpander(_settings.Expander.ChangeFolder(oldName, name))) return;
            ReloadFolders(oldName == null && hasDraft ? Filter : name, SelectedSnippet?.Key, hasDraft ? destination : null);
        }
        catch (ArgumentException ex) { ExpansionError(ex); }
    }

    private void DeleteFolder(object sender, RoutedEventArgs e)
    {
        var folder = Filter;
        if (string.IsNullOrEmpty(folder)) return;
        var message = Ui.Text($"Delete ?{folder}?? Its shortcuts will move to Unfiled.",
            $"Odstr?ni? prie?inok ?{folder}?? Skratky sa presun? do skupiny Bez prie?inka.");
        if (System.Windows.MessageBox.Show(this, message, "Text Expander", MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (CommitExpander(_settings.Expander.ChangeFolder(folder, null)))
            ReloadFolders("", SelectedSnippet?.Key, Destination == folder ? "" : Destination);
    }

    private void NewSnippet(object sender, RoutedEventArgs e)
    {
        SnippetList.SelectedIndex = -1;
        LoadSnippet();
        SnippetKey.Focus();
    }

    private void SaveSnippet(object sender, RoutedEventArgs e)
    {
        var options = _settings.Expander;
        var key = SnippetKey.Text.Trim();
        if (key.StartsWith(options.Prefix, StringComparison.Ordinal)) key = key[options.Prefix.Length..];
        var snippet = new Snippet(key, SnippetText.Text, Destination);
        var items = options.Snippets.ToList();
        int index = SelectedSnippet is { } selected ? items.IndexOf(selected) : -1;
        if (index < 0) { index = items.Count; items.Add(snippet); }
        else items[index] = snippet;
        if (!CommitExpander(options with { Snippets = items })) return;
        ReloadFolders(Filter == null ? null : snippet.Folder, key);
        SnippetList.ScrollIntoView(SnippetList.SelectedItem);
        ExpansionStatus.Text = Ui.Text("Saved ", "Uložené: ") + options.Prefix + key + " · " + ExpansionStatus.Text;
    }

    private void DeleteSnippet(object sender, RoutedEventArgs e)
    {
        var items = _settings.Expander.Snippets.ToList();
        int index = SelectedSnippet is { } selected ? items.IndexOf(selected) : -1;
        if (index < 0) return;
        if (System.Windows.MessageBox.Show(this, Ui.Text("Remove ", "Odstrániť ") + _settings.Expander.Prefix +
            items[index].Key + "?", "Text Expander", MessageBoxButton.YesNo, MessageBoxImage.Question,
            MessageBoxResult.No) != MessageBoxResult.Yes) return;
        items.RemoveAt(index);
        if (CommitExpander(_settings.Expander with { Snippets = items })) ReloadSnippets(null);
    }
}
