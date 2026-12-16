using System.IO;
using System.Windows;
using MessageBox = System.Windows.MessageBox;

namespace GrawlixUtility;

public partial class MainWindow
{
    private bool _importInstalled;
    private static string BackupFilter => Ui.Text("Grawlix backup (*.json)|*.json", "Záloha Grawlix (*.json)|*.json");

    private void ExportBackup(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = (string)FindResource("UiExport"),
            Filter = BackupFilter,
            DefaultExt = ".json",
            FileName = $"Grawlix-{DateTime.Now:yyyy-MM-dd-HHmmss}.json",
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            CaptureMainWindowBounds();
            _store.Export(dialog.FileName, _settings);
            BackupStatus.Text = Ui.Text("Backup saved to ", "Záloha uložená do ") + dialog.FileName;
        }
        catch (Exception ex) { ShowBackupError(ex); }
    }

    private void ImportBackup(object sender, RoutedEventArgs e)
    {
        if (!RestoreLayoutButton.IsEnabled)
        {
            BackupStatus.Text = Ui.Text("Wait for layout restoration to finish.", "Počkajte na dokončenie obnovy rozloženia.");
            return;
        }
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = (string)FindResource("UiImport"),
            Filter = BackupFilter,
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var next = _store.ReadImport(dialog.FileName);
            var summary = Ui.Slovak
                ? $"Profily: {next.Profiles.Count}   Webové odkazy: {next.WebApps.Count}   Skratky: {next.Expander.Snippets.Count}"
                : $"Profiles: {next.Profiles.Count}   Web links: {next.WebApps.Count}   Shortcuts: {next.Expander.Snippets.Count}";
            summary += "\n" + (next.StartAutomaticallyOnWindowsBoot
                ? Ui.Text("Start with Windows enabled", "Spúšťanie so systémom Windows zapnuté")
                : Ui.Text("Start with Windows disabled", "Spúšťanie so systémom Windows vypnuté"));
            var backup = _store.SavingBlocked
                ? Ui.Text("Damaged settings files will be preserved.", "Poškodené súbory nastavení zostanú zachované.")
                : Ui.Text("A copy of your current settings will be saved in ", "Kópia aktuálnych nastavení sa uloží do ") +
                    Path.Combine(SettingsStore.Local, "GrawlixUtility", "before-import-*.json");
            var question = Ui.Text(
                "Only import trusted files. Replace all settings, layouts and shortcuts and restart Grawlix? Unsaved edits will be lost.",
                "Importujte iba dôveryhodné súbory. Nahradiť všetky nastavenia, rozloženia a skratky a reštartovať Grawlix? Neuložené zmeny sa stratia.");
            if (MessageBox.Show(this, $"{Path.GetFileName(dialog.FileName)}\n{summary}\n\n{backup}\n\n{question}",
                (string)FindResource("UiImport"), MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No) != MessageBoxResult.Yes) return;

            CaptureMainWindowBounds();
            InstallBackup(next);
            _selectionSave.Stop();
            _importInstalled = _exitingFromTray = true;
        }
        catch (Exception ex) { ShowBackupError(ex); return; }

        try { App.StartReplacement(); }
        catch (Exception ex)
        {
            Diagnostics.Log(ex);
            MessageBox.Show(this, Ui.Text("Backup imported. Reopen Grawlix manually.",
                "Záloha bola importovaná. Spustite Grawlix znova manuálne."), (string)FindResource("UiBackup"));
        }
        Close();
    }

    private void InstallBackup(AppSettings next)
    {
        var changeStartup = _settings.StartAutomaticallyOnWindowsBoot != next.StartAutomaticallyOnWindowsBoot ||
            _settings.ScheduledStartupPath != next.ScheduledStartupPath;
        if (changeStartup)
            ConfigureStartup(next.StartAutomaticallyOnWindowsBoot, next.ScheduledStartupPath != null, _settings.ScheduledStartupPath);
        try { _store.InstallImport(_settings, next); }
        catch
        {
            if (changeStartup)
                ConfigureStartup(_settings.StartAutomaticallyOnWindowsBoot, _settings.ScheduledStartupPath != null, next.ScheduledStartupPath);
            throw;
        }
    }

    private void ShowBackupError(Exception error)
    {
        Diagnostics.Log(error);
        BackupStatus.Text = Ui.Text("Backup operation failed. ", "Operácia so zálohou zlyhala. ") + error.Message;
        BackupStatus.BringIntoView();
    }
}
