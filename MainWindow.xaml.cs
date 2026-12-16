using Microsoft.Win32;
using MicState = GrawlixUtility.AudioDeviceNames.MicState;
using AudioFlow = GrawlixUtility.AudioDeviceNames.DataFlow;
using ComboBox = System.Windows.Controls.ComboBox;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DragEventArgs = System.Windows.DragEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using IDataObject = System.Windows.IDataObject;
using Brush = System.Windows.Media.Brush;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using Button = System.Windows.Controls.Button;
using DragDropEffects = System.Windows.DragDropEffects;
using DataFormats = System.Windows.DataFormats;

namespace GrawlixUtility;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private Profile? _activeProfile;
    private bool _loadingProfiles;
    private bool _initializingStartupSettings = true;
    private bool _exitingFromTray;
    private readonly System.Windows.Forms.NotifyIcon _trayIcon;
    private readonly TrayIcons _trayIcons = new(Path.Combine(AppContext.BaseDirectory, "favicon.ico"));
    private readonly SettingsStore _store = new(Path.Combine(SettingsStore.Local, "GrawlixUtility"));
    private readonly DispatcherTimer _selectionSave = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly AudioDeviceNames.Inputs _inputs;
    private readonly System.Windows.Forms.ToolStripItem _trayMute, _trayReconnect;
    private ScrollLockShortcut? _shortcut;
    private bool MicrophoneEnabled => _shortcut?.MicrophoneEnabled == true;
    private IDisposable? _audioSubscription;
    private bool _closing;
    private string? _micError;
    private string? _verificationWarning;
    private int _micGeneration;
    private bool _buttonMute = true;
    private HashSet<string> _displayedInputs = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _micHealth = new() { Interval = TimeSpan.FromSeconds(20) };

    private System.Windows.Forms.ToolStripItem AddTrayItem(string english, string slovak, EventHandler click)
    {
        var item = _trayIcon.ContextMenuStrip!.Items.Add(Ui.Text(english, slovak), null, click);
        item.Tag = (english, slovak);
        return item;
    }

    private void LanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializingStartupSettings || LanguageCombo.SelectedIndex < 0) return;
        var previous = _settings.UseSlovak;
        _settings.UseSlovak = LanguageCombo.SelectedIndex == 1;
        try { SaveSettings(); }
        catch (Exception ex)
        {
            _settings.UseSlovak = previous;
            ResetSetting(() => LanguageCombo.SelectedIndex = previous ? 1 : 0, ex);
            return;
        }
        Ui.Apply(_settings.UseSlovak);
        HotkeyRows.Items.Refresh();
        RefreshClipboardLanguage();
        UpdateHotkeyLabels();
        HotkeyStatus.Text = "";
        foreach (System.Windows.Forms.ToolStripItem item in _trayIcon.ContextMenuStrip!.Items)
            if (item.Tag is ValueTuple<string, string> labels)
                item.Text = Ui.Text(labels.Item1, labels.Item2);
        RefreshFolderLabels();
        ShowExpansionState();

        SetStatus((string)FindResource("UiReady"));
        SetWebStatus((string)FindResource("UiReady"));
        RefreshWebApps();
        DisplayMicrophone();
        if (MicrophonePanel.IsVisible) RefreshMicrophoneDeviceNames();
        StartupSettingsStatus.Text = "";
    }

    private void ResetSetting(Action reset, Exception error)
    {
        _initializingStartupSettings = true;
        try { reset(); }
        finally { _initializingStartupSettings = false; }
        StartupSettingsStatus.Text = Ui.Text("Could not save settings: ", "Nepodarilo sa uložiť nastavenia: ") + error.Message;
    }

    public MainWindow()
    {
        _settings = _store.Load(Path.Combine(SettingsStore.Local, "PersistentWindows", "profiles.json"));
        Ui.Apply(_settings.UseSlovak);
        InitializeComponent();
        LanguageCombo.SelectedIndex = Ui.Slovak ? 1 : 0;
        LanguageCombo.IsEnabled = !_store.SavingBlocked;
        AutoHeadphones.IsChecked = _settings.AutoHeadphones;
        AutoHeadphones.IsEnabled = !_store.SavingBlocked;
        ExportBackupButton.IsEnabled = !_store.SavingBlocked;
        InitializeExpander();
        InitializeClipboard();
        UpdateColorHotkey();
        InitializeHotkeys();
        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Text = "Grawlix Utility",
            Icon = _trayIcons.For(MicState.Unavailable),
            Visible = true,
            ContextMenuStrip = new System.Windows.Forms.ContextMenuStrip()
        };
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();
        AddTrayItem("Open Grawlix Utility", "Otvoriť Grawlix Utility", (_, _) => RestoreFromTray());
        AddTrayItem("Pick screen color", "Vybrať farbu z obrazovky", (_, _) => Dispatcher.InvokeAsync(StartColorPicker));
        _inputs = new(() => Dispatcher.InvokeAsync(() =>
        {
            if (!_closing && MicrophoneEnabled) DisplayMicrophone();
        }));
        _trayMute = AddTrayItem("Toggle microphone", "Prepnúť mikrofón", (_, _) => ToggleMicrophone(_buttonMute));
        _trayMute.Enabled = false;
        _micHealth.Tick += (_, _) => RecheckAudio();
        _trayReconnect = AddTrayItem("Reconnect microphone controls", "Obnoviť ovládanie mikrofónu", (_, _) =>
        {
            if (!MicrophoneEnabled) return;
            _verificationWarning = null;
            RecheckAudio(notify: true);
        });
        AddTrayItem("Save microphone diagnostics", "Uložiť diagnostiku mikrofónu", (_, _) => SaveMicDiagnostics());
        _trayReconnect.Enabled = false;
        AddTrayItem("Restart application", "Reštartovať aplikáciu", (_, _) => RestartFromTray());
        AddTrayItem("Exit", "Ukončiť", (_, _) => { _exitingFromTray = true; Close(); });
        _selectionSave.Tick += (_, _) => Persist(announce: false);
        if (_store.Warning is { } warning) SetStatus(warning);
        RestoreMainWindowBounds();
        Closing += MainWindow_Closing;
        ProfileCombo.ItemsSource = _settings.Profiles;
        ProfileCombo.SelectedItem = _settings.Profiles.FirstOrDefault(p => p.Name == _settings.SelectedProfile) ?? _settings.Profiles[0];
        RefreshList();
        RefreshWebApps();
        MicrophonePanel.IsVisibleChanged += (_, _) => RefreshMicrophones();
        StartWithWindowsCheckBox.IsChecked = _settings.StartAutomaticallyOnWindowsBoot;
        FastStartupCheckBox.IsChecked = _settings.ScheduledStartupPath != null;
        StartMicrophoneToggleCheckBox.IsChecked = _settings.StartMicrophoneToggleAutomatically;
        MinimizeToTrayCheckBox.IsChecked = _settings.MinimizeToTrayOnExit;
        _initializingStartupSettings = false;
        if (_store.SavingBlocked) return;
        if (_settings.StartMicrophoneToggleAutomatically) EnableShortcut();
        else
        {
            try { EnsureScrollLock(); }
            catch (Exception ex) { _micError = ex.Message; }
        }
        Dispatcher.InvokeAsync(() =>
        {
            if (_closing) return;
            try
            {
                if (_settings.ScheduledStartupPath is null)
                    SyncWindowsStartupRegistration(_settings.StartAutomaticallyOnWindowsBoot);
                else if (!string.Equals(_settings.ScheduledStartupPath, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
                    ApplyStartupSettings();
            }
            catch (Exception ex) { StartupSettingsStatus.Text = (Ui.Slovak ? $"Nepodarilo sa zmeniť nastavenie spúšťania: {ex.Message}" : $"Could not update startup setting: {ex.Message}"); }
        }, DispatcherPriority.Background);
    }

    private void RestoreMainWindowBounds()
    {
        var bounds = _settings.MainWindowBounds;
        if (bounds is null || bounds.Width < MinWidth || bounds.Height < MinHeight) return;

        Width = bounds.Width;
        Height = bounds.Height;
        var minLeft = SystemParameters.VirtualScreenLeft - Width + 120;
        var maxLeft = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 120;
        var minTop = SystemParameters.VirtualScreenTop;
        var maxTop = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100;
        Left = Math.Clamp(bounds.X, Math.Min(minLeft, maxLeft), Math.Max(minLeft, maxLeft));
        Top = Math.Clamp(bounds.Y, Math.Min(minTop, maxTop), Math.Max(minTop, maxTop));
        WindowStartupLocation = WindowStartupLocation.Manual;
        if (bounds.Maximized) WindowState = WindowState.Maximized;
    }

    private void RestartFromTray()
    {
        if (_closing || _exitingFromTray) return;
        try { App.StartReplacement(); }
        catch (Exception ex)
        {
            Diagnostics.Log(ex);
            System.Windows.MessageBox.Show(ex.Message, Ui.Text("Could not restart application", "Aplikáciu sa nepodarilo reštartovať"));
            return;
        }
        _exitingFromTray = true;
        Close();
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_settings.MinimizeToTrayOnExit && !_exitingFromTray)
        {
            e.Cancel = true;
            Hide();
            Persist(announce: false);
            return;
        }

        _closing = true;
        _colorPicker?.Close();
        StopClipboard();
        _hotkeys?.Dispose();
        _picker?.Close();
        _selectionSave.Stop();
        _expansionHook?.Dispose();
        _micHealth.Stop();
        _shortcut?.Dispose();
        _shortcut = null;
        _audioSubscription?.Dispose();
        _inputs.Dispose();
        _trayIcon.Visible = false;
        _trayIcon.ContextMenuStrip?.Dispose();
        _trayIcon.Dispose();
        _trayIcons.Dispose();
        if (_importInstalled) return;
        CaptureMainWindowBounds();
        try { SaveSettings(); }
        catch (Exception ex) { Diagnostics.Log(ex); System.Windows.MessageBox.Show(ex.Message, Ui.Text("Could not save settings", "Nepodarilo sa uložiť nastavenia")); }
    }

    private void CaptureMainWindowBounds()
    {
        var normalBounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        _settings.MainWindowBounds = new WindowRect
        {
            X = (int)Math.Round(normalBounds.Left),
            Y = (int)Math.Round(normalBounds.Top),
            Width = (int)Math.Round(normalBounds.Width),
            Height = (int)Math.Round(normalBounds.Height),
            Maximized = WindowState == WindowState.Maximized
        };
    }

    internal void RestoreFromTray()
    {
        if (_closing) return;
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void TabHeaderButton_Click(object sender, RoutedEventArgs e)
    {
        var element = sender as DependencyObject;
        while (element is not null && element is not TabItem)
            element = VisualTreeHelper.GetParent(element);
        if (element is TabItem tabItem) tabItem.IsSelected = true;
    }

    private ScrollLockShortcut EnsureScrollLock() =>
        _shortcut ??= new(Dispatcher, ExecuteHotkey);

    private void SwitchToSpeakers()
    {
        if (_closing) return;
        string message;
        var icon = System.Windows.Forms.ToolTipIcon.Warning;
        try
        {
            var speakers = AudioDeviceNames.SwitchToSpeakers();
            if (speakers != null)
            {
                icon = System.Windows.Forms.ToolTipIcon.Info;
                message = speakers.Name;
            }
            else message = Ui.Text("No active speakers found. Audio output unchanged.",
                "Nenašli sa aktívne reproduktory. Zvukový výstup zostal nezmenený.");
        }
        catch (Exception ex)
        {
            Diagnostics.Log(ex);
            message = Ui.Text("Could not switch to speakers. Check Sound settings.",
                "Nepodarilo sa prepnúť na reproduktory. Skontrolujte nastavenia zvuku.");
        }
        try { _trayIcon.ShowBalloonTip(3000, (string)FindResource("UiAudioOutput"), message, icon); }
        catch (Exception ex) { Diagnostics.Log(ex); }
    }

    private void EnableShortcut()
    {
        if (MicrophoneEnabled) return;
        try
        {
            // Older releases may still own Scroll Lock and react to LED changes.
            var legacy = Process.GetProcessesByName("MicToggle");
            foreach (var process in legacy) process.Dispose();
            if (legacy.Length > 0)
                throw new InvalidOperationException(Ui.Text("Exit the old MicToggle tray app before enabling Scroll Lock.", "Pred zapnutím skratky Scroll Lock ukončite starú aplikáciu MicToggle v oblasti oznámení."));
            EnsureScrollLock().SetMicrophoneEnabled(true);
            RefreshBindings();
            _micHealth.Start();
            _micError = null;
        }
        catch (Exception ex) { _micError = ex.Message; }
        RefreshMicrophones();
    }

    private int _audioRefreshPending;

    private void QueueAudioRefresh()
    {
        // Windows reports each changed role separately. Read all roles once per burst.
        if (Interlocked.Exchange(ref _audioRefreshPending, 1) != 0) return;
        Dispatcher.InvokeAsync(() =>
        {
            Interlocked.Exchange(ref _audioRefreshPending, 0);
            RefreshMicrophones();
        });
    }

    private void RefreshMicrophones(bool notify = false)
    {
        if (_closing) return;
        if (!MicrophoneEnabled && !MicrophonePanel.IsVisible)
        {
            _audioSubscription?.Dispose();
            _audioSubscription = null;
            _inputs.Dispose();
            DisplayMicrophone();
            return;
        }
        _audioSubscription ??= AudioDeviceNames.Subscribe(QueueAudioRefresh);
        if (MicrophonePanel.IsVisible) RefreshMicrophoneDeviceNames();
        if (MicrophoneEnabled)
        {
            try
            {
                _inputs.Reconnect();
                _micError = null;
            }
            catch (Exception ex) { _micError = ex.Message; }
        }
        DisplayMicrophone(notify);
    }

    private void SaveMicDiagnostics()
    {
        if (_closing) return;
        var displayed = MicStatusText.Text;
        string details;
        try
        {
            using var fresh = new AudioDeviceNames.Inputs(() => { });
            fresh.Reconnect();
            var primary = AudioDeviceNames.GetDefaultCaptureDevice(AudioDeviceNames.AudioDeviceRole.Multimedia);
            var calls = AudioDeviceNames.GetDefaultCaptureDevice(AudioDeviceNames.AudioDeviceRole.Communications);
            var inputs = fresh.Devices.ToList();
            var same = _displayedInputs.SetEquals(inputs.Select(d => d.Id));
            details = $"same endpoints={same}, notifications={fresh.NotificationsAvailable}, " +
                MicDiagnostics.Describe(inputs, primary?.Id, calls?.Id);
        }
        catch (Exception ex) { details = $"Read failed: {ex.GetType().Name} 0x{ex.HResult:X}"; }
        bool saved = MicDiagnostics.Write($"Snapshot: displayed={displayed}, {details}");
        var result = saved ? Path.Combine(SettingsStore.Local, "GrawlixUtility", "microphone.log") :
            Ui.Text("Could not write microphone.log", "Nepodarilo sa zapísať do súboru microphone.log");
        _trayIcon.ShowBalloonTip(5000, Ui.Text("Microphone diagnostics", "Diagnostika mikrofónu"), result, System.Windows.Forms.ToolTipIcon.Info);
    }

    private void RecheckAudio(bool notify = false)
    {
        if (_closing || !MicrophoneEnabled) return;
        // The Windows Audio service can restart without delivering a final device event.
        _audioSubscription?.Dispose();
        _audioSubscription = null;
        RefreshMicrophones(notify);
    }

    private async void ToggleMicrophone(bool? desiredMute = null)
    {
        if (_closing || !MicrophoneEnabled) return;
        int generation = ++_micGeneration;
        _verificationWarning = null;
        _micError = null;
        AudioDeviceNames.Request request;
        try
        {
            _inputs.Reconnect();
            var devices = _inputs.Devices.ToList();
            request = AudioDeviceNames.Request.Create(devices, desiredMute, _displayedInputs);
            string? outputWarning = null;
            if (!request.Mute && _settings.AutoHeadphones)
            {
                outputWarning = AudioDeviceNames.EnsureHeadphones();
                // A headset profile switch can replace the default capture endpoint.
                // Apply checks these fresh IDs against the original request before writing.
                _inputs.Reconnect();
                devices = _inputs.Devices.ToList();
            }
            request.Apply(devices);
            if (outputWarning is not null) WarnMicrophone(outputWarning);
        }
        catch (Exception ex)
        {
            RecheckAudio();
            WarnMicrophone((Ui.Slovak ? $"Zmena sa nepotvrdila. {ex.GetBaseException().Message}" : $"Change not confirmed. {ex.GetBaseException().Message}"));
            return;
        }

        DisplayMicrophone();
        // Re-open by role, not by the old COM reference. Never replay a write:
        // a later mute may be intentional, and a replacement device is not the original target.
        int[] delays = [150, 500, 1350];
        for (int check = 0; check < delays.Length; check++)
        {
            await Task.Delay(delays[check]);
            if (_closing || !MicrophoneEnabled || generation != _micGeneration) return;
            try
            {
                _inputs.Reconnect();
                var devices = _inputs.Devices.ToList();
                var warning = request.Verify(devices);
                if (warning is not null)
                {
                    WarnMicrophone(warning);
                    return;
                }
                _micError = null;
                DisplayMicrophone();
            }
            catch (Exception ex)
            {
                Diagnostics.Log(ex);
                if (check == delays.Length - 1)
                    WarnMicrophone((Ui.Slovak ? $"Nemožno overiť stav mikrofónu. {ex.GetBaseException().Message}" : $"Cannot verify microphone state. {ex.GetBaseException().Message}"));
                else DisplayMicrophone();
            }
        }
    }

    private void WarnMicrophone(string warning)
    {
        _verificationWarning = warning;
        DisplayMicrophone();
        MicDiagnostics.Write(warning);
        try { _trayIcon.ShowBalloonTip(5000, Ui.Text("Check microphone", "Skontrolujte mikrofón"), warning, System.Windows.Forms.ToolTipIcon.Warning); }
        catch (Exception ex) { Diagnostics.Log(ex); }
    }

    private void DisplayMicrophone(bool notify = false)
    {
        var enabled = MicrophoneEnabled;
        var state = MicState.Unavailable;
        bool zeroLevel = false;
        try
        {
            state = AudioDeviceNames.ReadState(_inputs.Devices);
            zeroLevel = state == MicState.Active && _inputs.Devices.Any(d => d.Level == 0);
        }
        catch (Exception ex) { _micError = ex.Message; }

        try { if (enabled) _shortcut?.SetLight(state is MicState.Active or MicState.Mixed); }
        catch (Exception ex) { _micError = ex.Message; }

        var label = !enabled ? Ui.Text("Microphone controls off", "Ovládanie mikrofónu je vypnuté") : state switch
        {
            MicState.Muted => Ui.Text("Microphone muted", "Mikrofón je stlmený"),
            MicState.Active => Ui.Text("Microphone unmuted", "Mikrofón je zapnutý"),
            MicState.Mixed => Ui.Text("Some microphones unmuted", "Niektoré mikrofóny sú zapnuté"),
            _ => Ui.Text("Microphone unavailable", "Mikrofón nie je dostupný")
        };
        var warning = _verificationWarning ?? _micError ??
            (zeroLevel ? Ui.Text("Unmuted with zero input level. Check Sound settings.", "Mikrofón je zapnutý, ale vstupná úroveň je nulová. Skontrolujte nastavenia zvuku.") : null);
        if (enabled && warning is not null) label = Ui.Text("Check mic - ", "Skontrolujte mikrofón – ") + label;
        MicStatusText.Text = label;
        _trayIcon.Text = "Grawlix Utility - " + label;
        _trayIcon.Icon = _trayIcons.For(!enabled ? MicState.Unavailable : warning is not null ? MicState.Warning : state);
        MicStatusDot.Fill = (Brush)FindResource(state is MicState.Active or MicState.Mixed ? "Accent" : "TextMuted");
        EnableShortcutButton.IsEnabled = !enabled;
        DisableShortcutButton.IsEnabled = enabled;
        _trayReconnect.Enabled = enabled;
        _buttonMute = state != MicState.Muted;
        _displayedInputs = _inputs.Devices.Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _trayMute.Enabled = ToggleMuteButton.IsEnabled = enabled && state != MicState.Unavailable;
        _trayMute.Text = !_trayMute.Enabled ? label : state == MicState.Muted ? Ui.Text("Unmute microphone", "Zapnúť mikrofón") : Ui.Text("Mute microphone", "Stlmiť mikrofón");
        ToggleMuteButton.Content = state == MicState.Muted ? Ui.Text("Unmute", "Zapnúť zvuk") : Ui.Text("Mute", "Stlmiť");
        MicStatusDetailText.Text = warning ?? (!enabled ? Ui.Text("Enable microphone controls to use the hotkey and tray menu.", "Ak chcete použiť skratku a ponuku pri hodinách, zapnite ovládanie mikrofónu.") :
            _audioSubscription is null || !_inputs.NotificationsAvailable ? Ui.Text("Notifications unavailable. Checking every 20 seconds.", "Oznámenia nie sú dostupné. Stav sa kontroluje každých 20 sekúnd.") :
            Ui.Text("You can also toggle mute in the Grawlix tray menu.", "Stlmenie prepnete aj v ponuke Grawlix pri hodinách."));

        if (!notify) return;
        var result = ReconnectNotice(state, warning, _audioSubscription is not null && _inputs.NotificationsAvailable);
        try
        {
            _trayIcon.ShowBalloonTip(3500, result.Title, result.Message,
                result.Success ? System.Windows.Forms.ToolTipIcon.Info : System.Windows.Forms.ToolTipIcon.Warning);
        }
        catch (Exception ex) { Diagnostics.Log(ex); }
    }

    internal static (bool Success, string Title, string Message) ReconnectNotice(
        MicState state, string? warning, bool notificationsAvailable)
    {
        if (warning is not null) return (false, Ui.Text("Check microphone controls", "Skontrolujte ovládanie mikrofónu"), warning);
        if (state is MicState.Unavailable or MicState.Warning)
            return (false, Ui.Text("Could not reconnect", "Pripojenie sa nepodarilo obnoviť"), Ui.Text("No default microphone is available.", "Predvolený mikrofón nie je dostupný."));
        if (!notificationsAvailable)
            return (false, Ui.Text("Microphone controls partially restored", "Ovládanie mikrofónu sa obnovilo čiastočne"), Ui.Text("Live updates are unavailable. Checking every 20 seconds.", "Priebežné aktualizácie nie sú dostupné. Stav sa kontroluje každých 20 sekúnd."));
        return (true, Ui.Text("Microphone controls reconnected", "Ovládanie mikrofónu sa obnovilo"), state switch
        {
            MicState.Muted => Ui.Text("Microphone is muted.", "Mikrofón je stlmený."),
            MicState.Active => Ui.Text("Microphone is unmuted.", "Mikrofón je zapnutý."),
            _ => Ui.Text("Some microphones are muted and others are unmuted.", "Niektoré mikrofóny sú stlmené a iné zapnuté.")
        });
    }

    private bool _refreshingAudio;

    private void AutoHeadphones_Click(object sender, RoutedEventArgs e)
    {
        var previous = _settings.AutoHeadphones;
        _settings.AutoHeadphones = AutoHeadphones.IsChecked == true;
        try
        {
            SaveSettings();
            AudioSelectionError.Text = "";
        }
        catch (Exception ex)
        {
            _settings.AutoHeadphones = previous;
            AutoHeadphones.IsChecked = previous;
            Diagnostics.Log(ex);
            AudioSelectionError.Text = Ui.Text("Could not save settings.", "Nastavenia sa nepodarilo uložiť.");
        }
    }

    private void AudioSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshingAudio || sender is not ComboBox { SelectedItem: AudioDeviceInfo device }) return;
        var flow = sender == AudioInput ? AudioFlow.Capture : AudioFlow.Render;
        AudioSelectionError.Text = "";
        try
        {
            AudioDeviceNames.SetDefaultDevice(flow, device.Id);
            if (flow == AudioFlow.Capture)
            {
                ++_micGeneration;
                _verificationWarning = null;
            }
        }
        catch (Exception ex)
        {
            Diagnostics.Log(ex);
            AudioSelectionError.Text = Ui.Text("Could not switch audio device.", "Zvukové zariadenie sa nepodarilo prepnúť.");
        }
        RefreshMicrophones();
    }

    private void RefreshDeviceList(ComboBox combo, AudioFlow flow)
    {
        try
        {
            var (devices, selected) = AudioDeviceNames.GetDevices(flow);
            if (combo.ItemsSource is not List<AudioDeviceInfo> old || !old.SequenceEqual(devices))
                combo.ItemsSource = devices;
            combo.SelectedValue = selected;
            combo.IsEnabled = devices.Count > 0;
        }
        catch (Exception ex)
        {
            Diagnostics.Log(ex);
            combo.ItemsSource = null;
            combo.IsEnabled = false;
            AudioSelectionError.Text = Ui.Text("Cannot load audio devices.", "Zvukové zariadenia sa nedajú načítať.");
        }
    }

    private void RefreshMicrophoneDeviceNames()
    {
        _refreshingAudio = true;
        try
        {
            RefreshDeviceList(AudioInput, AudioFlow.Capture);
            RefreshDeviceList(AudioOutput, AudioFlow.Render);
        }
        finally { _refreshingAudio = false; }

        var defaultDevice = AudioDeviceNames.GetDefaultCaptureDevice(AudioDeviceNames.AudioDeviceRole.Multimedia);
        var communicationsDevice = AudioDeviceNames.GetDefaultCaptureDevice(AudioDeviceNames.AudioDeviceRole.Communications);

        MicDeviceNamesText.Text = (defaultDevice, communicationsDevice) switch
        {
            ({ } primary, { } communications) when primary.Id == communications.Id =>
                (Ui.Slovak ? $"Predvolený aj komunikačný: {primary.Name}" : $"Default and communications: {primary.Name}"),
            ({ } primary, { } communications) =>
                (Ui.Slovak ? $"Predvolený: {primary.Name}\nKomunikačný: {communications.Name}" : $"Default: {primary.Name}\nCommunications: {communications.Name}"),
            ({ } primary, null) => (Ui.Slovak ? $"Predvolený: {primary.Name}\nKomunikačný: nenastavený" : $"Default: {primary.Name}\nCommunications: not set"),
            (null, { } communications) => (Ui.Slovak ? $"Predvolený: nenastavený\nKomunikačný: {communications.Name}" : $"Default: not set\nCommunications: {communications.Name}"),
            _ => Ui.Text("No default microphone detected.", "Predvolený mikrofón sa nenašiel.")
        };
    }

    private void EnableShortcut_Click(object sender, RoutedEventArgs e) => EnableShortcut();
    private void ToggleMute_Click(object sender, RoutedEventArgs e) => ToggleMicrophone(_buttonMute);

    private void DisableShortcut_Click(object sender, RoutedEventArgs e)
    {
        ++_micGeneration;
        _micHealth.Stop();
        _verificationWarning = null;
        _shortcut?.SetMicrophoneEnabled(false);
        RefreshBindings();
        _inputs.Dispose();
        _micError = null;
        RefreshMicrophones();
    }

    private void StartWithWindows_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializingStartupSettings) return;
        try
        {
            ApplyStartupSettings();
            StartupSettingsStatus.Text = _settings.StartAutomaticallyOnWindowsBoot ? Ui.Text("Startup registration enabled.", "Automatické spúšťanie je zapnuté.") : Ui.Text("Startup registration disabled.", "Automatické spúšťanie je vypnuté.");
        }
        catch (Exception ex)
        {
            StartupSettingsStatus.Text = (Ui.Slovak ? $"Nepodarilo sa zmeniť nastavenie spúšťania: {ex.Message}" : $"Could not update startup setting: {ex.Message}");
        }
        finally
        {
            _initializingStartupSettings = true;
            StartWithWindowsCheckBox.IsChecked = _settings.StartAutomaticallyOnWindowsBoot;
            FastStartupCheckBox.IsChecked = _settings.ScheduledStartupPath != null;
            _initializingStartupSettings = false;
        }
    }

    private void ApplyStartupSettings()
    {
        if (_store.SavingBlocked) throw new InvalidOperationException(Ui.Text("Settings are read-only.", "Nastavenia sú len na čítanie."));
        var enabled = StartWithWindowsCheckBox.IsChecked == true;
        var scheduled = enabled && FastStartupCheckBox.IsChecked == true;
        _settings.ScheduledStartupPath = ConfigureStartup(enabled, scheduled, _settings.ScheduledStartupPath);
        _settings.StartAutomaticallyOnWindowsBoot = enabled;
        SaveSettings();
    }

    private static string? ConfigureStartup(bool enabled, bool scheduled, string? previous)
    {
        if (scheduled)
        {
            var path = Environment.ProcessPath ?? throw new InvalidOperationException(Ui.Text("Missing executable path.", "Chýba cesta k spustiteľnému súboru."));
            SignInTask.Register(path);
            try { SyncWindowsStartupRegistration(false); }
            catch
            {
                if (previous is null) SignInTask.Remove();
                throw;
            }
            return path;
        }
        else
        {
            SyncWindowsStartupRegistration(enabled);
            if (previous != null)
            {
                try { SignInTask.Remove(); }
                catch
                {
                    SyncWindowsStartupRegistration(false);
                    throw;
                }
            }
            return null;
        }
    }

    private void StartMicrophoneToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializingStartupSettings) return;
        var previous = _settings.StartMicrophoneToggleAutomatically;
        _settings.StartMicrophoneToggleAutomatically = StartMicrophoneToggleCheckBox.IsChecked == true;
        try
        {
            SaveSettings();
            StartupSettingsStatus.Text = _settings.StartMicrophoneToggleAutomatically
                ? Ui.Text("Microphone controls will be enabled on startup.", "Ovládanie mikrofónu sa zapne pri spustení.")
                : Ui.Text("Microphone controls will be disabled on startup.", "Ovládanie mikrofónu bude pri spustení vypnuté.");
        }
        catch (Exception ex)
        {
            _settings.StartMicrophoneToggleAutomatically = previous;
            ResetSetting(() => StartMicrophoneToggleCheckBox.IsChecked = previous, ex);
        }
    }

    private void MinimizeToTray_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializingStartupSettings) return;
        var previous = _settings.MinimizeToTrayOnExit;
        _settings.MinimizeToTrayOnExit = MinimizeToTrayCheckBox.IsChecked == true;
        try
        {
            SaveSettings();
            StartupSettingsStatus.Text = _settings.MinimizeToTrayOnExit
                ? Ui.Text("Closing the window will keep Grawlix Utility running in the system tray.", "Po zatvorení okna zostane Grawlix Utility spustený v oblasti oznámení.")
                : Ui.Text("Closing the window will exit Grawlix Utility.", "Zatvorením okna sa Grawlix Utility ukončí.");
        }
        catch (Exception ex)
        {
            _settings.MinimizeToTrayOnExit = previous;
            ResetSetting(() => MinimizeToTrayCheckBox.IsChecked = previous, ex);
        }
    }

    private static void SyncWindowsStartupRegistration(bool enabled)
    {
        using var runKey = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
        if (runKey is null) throw new InvalidOperationException(Ui.Text("Could not access the current user's startup settings.", "Nastavenia spúšťania aktuálneho používateľa nie sú dostupné."));

        if (enabled)
        {
            var executablePath = Environment.ProcessPath
                ?? throw new InvalidOperationException(Ui.Text("Could not determine the application executable path.", "Nepodarilo sa zistiť cestu k aplikácii."));
            runKey.SetValue("GrawlixUtility", $"\"{executablePath}\"");
        }
        else
        {
            runKey.DeleteValue("GrawlixUtility", throwOnMissingValue: false);
        }
        runKey.DeleteValue("PersistentWindows", throwOnMissingValue: false);
    }

    private void OpenSoundSettings_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "mmsys.cpl")) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { MicStatusDetailText.Text = (Ui.Slovak ? $"Nepodarilo sa otvoriť nastavenia zvuku: {ex.Message}" : $"Could not open Sound settings: {ex.Message}"); }
    }

    private void ProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingProfiles || ProfileCombo.SelectedItem is not Profile profile) return;
        _activeProfile = profile;
        _settings.SelectedProfile = profile.Name;
        RefreshList();
        if (_initializingStartupSettings) return;
        _selectionSave.Stop();
        _selectionSave.Start();
    }

    private void SaveSettings()
    {
        _selectionSave.Stop();
        _store.Save(_settings);
    }

    private void RefreshList()
    {
        _activeProfile ??= ProfileCombo.SelectedItem as Profile ?? _settings.Profiles[0];
        ApplicationsList.ItemsSource = _activeProfile.Applications;
        EmptyHint.Visibility = _activeProfile.Applications.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool Persist(bool announce = true)
    {
        try
        {
            SaveSettings();
            if (announce) SetStatus(Ui.Text("Profile saved", "Profil bol uložený"));
            return true;
        }
        catch (Exception ex) { SetStatus((Ui.Slovak ? $"Nepodarilo sa uložiť nastavenia: {ex.Message}" : $"Could not save settings: {ex.Message}")); return false; }
    }

    private void SetStatus(string message) => StatusText.Text = message;

    private void SelectProfile(Profile profile)
    {
        _loadingProfiles = true;
        try { ProfileCombo.SelectedItem = profile; }
        finally { _loadingProfiles = false; }
        _activeProfile = profile;
        _settings.SelectedProfile = profile.Name;
        RefreshList();
    }

    private void NewProfile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ProfileNameDialog { Owner = this, Title = Ui.Text("New profile", "Nový profil") };
        if (dialog.ShowDialog() != true) return;
        var name = dialog.ProfileName.Trim();
        if (_settings.Profiles.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) { SetStatus(Ui.Text("That profile already exists", "Tento profil už existuje")); return; }
        var profile = new Profile { Name = name };
        var previous = _activeProfile ?? _settings.Profiles[0];
        _settings.Profiles.Add(profile);
        SelectProfile(profile);
        if (!Persist())
        {
            SelectProfile(previous);
            _settings.Profiles.Remove(profile);
        }
    }

    private void RenameProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_activeProfile is null) return;
        var dialog = new ProfileNameDialog { Owner = this, Title = Ui.Text("Rename profile", "Premenovať profil"), ProfileName = _activeProfile.Name };
        if (dialog.ShowDialog() != true) return;
        var name = dialog.ProfileName.Trim();
        if (_settings.Profiles.Any(p => !ReferenceEquals(p, _activeProfile) && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            SetStatus(Ui.Text("That profile name is already in use", "Tento názov profilu sa už používa"));
            return;
        }

        var original = _activeProfile.Name;
        _activeProfile.Name = name;
        _settings.SelectedProfile = name;
        if (!Persist()) _activeProfile.Name = _settings.SelectedProfile = original;
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_activeProfile is null) return;
        if (_settings.Profiles.Count <= 1)
        {
            SetStatus(Ui.Text("Keep at least one profile", "Ponechajte aspoň jeden profil"));
            return;
        }

        var confirmation = new DeleteProfileDialog(_activeProfile.Name) { Owner = this };
        if (confirmation.ShowDialog() != true) return;

        var removed = _activeProfile;
        var index = _settings.Profiles.IndexOf(removed);
        var deletedName = removed.Name;
        var replacement = _settings.Profiles.First(p => !ReferenceEquals(p, _activeProfile));
        SelectProfile(replacement);
        _settings.Profiles.RemoveAt(index);
        if (Persist()) SetStatus((Ui.Slovak ? $"Profil „{deletedName}“ bol odstránený" : $"Deleted profile “{deletedName}”"));
        else
        {
            _settings.Profiles.Insert(index, removed);
            SelectProfile(removed);
        }
    }

    private void AddExecutable_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = Ui.Text("Select an application", "Vyberte aplikáciu"), Filter = Ui.Text("Applications (*.exe;*.bat;*.cmd;*.lnk)|*.exe;*.bat;*.cmd;*.lnk|All files (*.*)|*.*", "Aplikácie (*.exe;*.bat;*.cmd;*.lnk)|*.exe;*.bat;*.cmd;*.lnk|Všetky súbory (*.*)|*.*"), Multiselect = true };
        if (dialog.ShowDialog(this) == true) AddPaths(dialog.FileNames);
    }

    private void AddPaths(IEnumerable<string> paths)
    {
        var profile = _activeProfile;
        if (profile is null) return;
        int originalCount = profile.Applications.Count;
        var existing = profile.Applications.Select(a => Path.GetFullPath(a.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            if (!File.Exists(path) || !IsSupportedApplication(path)) continue;
            var full = Path.GetFullPath(path);
            if (!existing.Add(full)) continue;
            profile.Applications.Add(new ExecutableEntry { Path = full });
        }
        if (profile.Applications.Count == originalCount)
            SetStatus(Ui.Text("No new executable files were added", "Nepridali sa žiadne nové spustiteľné súbory"));
        else if (!Persist())
            while (profile.Applications.Count > originalCount) profile.Applications.RemoveAt(profile.Applications.Count - 1);
        RefreshList();
    }

    private void RemoveExecutable_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ExecutableEntry entry } && _activeProfile is not null)
        {
            var applications = _activeProfile.Applications;
            var index = applications.IndexOf(entry);
            if (index < 0) return;
            applications.RemoveAt(index);
            if (!Persist()) applications.Insert(index, entry);
            RefreshList();
        }
    }

    private void RunExecutable_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ExecutableEntry entry }) return;
        try
        {
            if (!IsSupportedApplication(entry.Path))
            {
                SetStatus(Ui.Text("Unsupported application type.", "Nepodporovaný typ aplikácie."));
                return;
            }
            Process.Start(new ProcessStartInfo(entry.Path) { UseShellExecute = true })?.Dispose();
            SetStatus((Ui.Slovak ? $"Spustené: {entry.Name}" : $"Started {entry.Name}"));
        }
        catch (Exception ex)
        {
            SetStatus((Ui.Slovak ? $"Nepodarilo sa spustiť {entry.Name}: {ex.Message}" : $"Could not start {entry.Name}: {ex.Message}"));
        }
    }

    private void SaveLayout_Click(object sender, RoutedEventArgs e)
    {
        if (_activeProfile is null) return;
        var captured = WindowManager.Capture(_activeProfile.Applications.Select(a => a.Path));
        var previous = new Dictionary<ExecutableEntry, List<WindowRect>>();
        foreach (var app in _activeProfile.Applications)
        {
            if (!captured.TryGetValue(Path.GetFullPath(app.Path), out var windows) || windows.Count == 0) continue;
            previous.Add(app, app.Windows);
            app.Windows = windows;
        }
        int updated = previous.Count;
        if (Persist()) SetStatus((Ui.Slovak ? $"Aktualizované aplikácie: {updated}. Aplikácie s pôvodnou polohou: {_activeProfile.Applications.Count - updated}." : $"Updated {updated} applications. Kept previous positions for {_activeProfile.Applications.Count - updated} unmatched applications."));
        else foreach (var (app, windows) in previous) app.Windows = windows;
    }

    private async void RestoreLayout_Click(object sender, RoutedEventArgs e)
    {
        if (_activeProfile is null || !RestoreLayoutButton.IsEnabled) return;
        var profile = _activeProfile.Snapshot();
        if (profile.Applications.Count == 0)
        {
            SetStatus(Ui.Text("Add an application before restoring a layout.", "Pred obnovením rozloženia pridajte aplikáciu."));
            return;
        }
        if (profile.Applications.Any(a => !IsSupportedApplication(a.Path)))
        {
            SetStatus(Ui.Text("Unsupported application type.", "Nepodporovaný typ aplikácie."));
            return;
        }
        SaveLayoutButton.IsEnabled = RestoreLayoutButton.IsEnabled = false;
        try
        {
            if (CloseAllCheckBox.IsChecked == true)
            {
                if (profile.Applications.Any(a => !File.Exists(a.Path)))
                {
                    SetStatus(Ui.Text("Close all cancelled. One or more application files are missing.", "Zatvorenie všetkých okien sa zrušilo. Chýbajú súbory aplikácií."));
                    return;
                }
                await WindowManager.CloseAllOtherWindowsAsync((uint)Environment.ProcessId, SetStatus);
            }
            await WindowManager.RestoreAsync(profile, SetStatus);
        }
        catch (Exception ex) { SetStatus((Ui.Slovak ? $"Obnovenie zlyhalo: {ex.Message}" : $"Restore failed: {ex.Message}")); }
        finally { SaveLayoutButton.IsEnabled = RestoreLayoutButton.IsEnabled = true; }
    }

    private void Window_DragOver(object sender, DragEventArgs e) => e.Effects = IsExeDrop(e) ? DragDropEffects.Copy : DragDropEffects.None;
    private void List_DragOver(object sender, DragEventArgs e) => e.Effects = IsExeDrop(e) ? DragDropEffects.Copy : DragDropEffects.None;
    internal static bool IsSupportedApplication(string path) => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) &&
        Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".bat" or ".cmd" or ".lnk";
    private static bool IsExeDrop(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop) &&
        e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Any(IsSupportedApplication);
    private void Window_Drop(object sender, DragEventArgs e) => HandleDrop(e);
    private void List_Drop(object sender, DragEventArgs e) => HandleDrop(e);
    private void HandleDrop(DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
            AddPaths(files);
        e.Handled = true;
    }

    private void RefreshWebApps()
    {
        var hasChrome = !string.IsNullOrWhiteSpace(_settings.ChromePath);
        ChromePathText.Text = hasChrome ? _settings.ChromePath : Ui.Text("No Chrome executable selected", "Nie je vybratý spustiteľný súbor prehliadača Chrome");
        ChromePathText.Foreground = (Brush)FindResource(hasChrome ? "TextMain" : "TextMuted");

        WebAppsList.ItemsSource = _settings.WebApps;
        WebEmptyHint.Visibility = _settings.WebApps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetWebStatus(string message) => WebStatusText.Text = message;

    private bool PersistWeb(string statusMessage)
    {
        try { SaveSettings(); SetWebStatus(statusMessage); return true; }
        catch (Exception ex) { SetWebStatus((Ui.Slovak ? $"Nepodarilo sa uložiť nastavenia: {ex.Message}" : $"Could not save settings: {ex.Message}")); return false; }
    }

    private void SelectChrome_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = Ui.Text("Select Google Chrome executable", "Vyberte spustiteľný súbor prehliadača Google Chrome"),
            Filter = Ui.Text("Executables (*.exe)|*.exe|All files (*.*)|*.*", "Spustiteľné súbory (*.exe)|*.exe|Všetky súbory (*.*)|*.*")
        };

        var currentDirectory = !string.IsNullOrWhiteSpace(_settings.ChromePath) ? Path.GetDirectoryName(_settings.ChromePath) : null;
        if (!string.IsNullOrEmpty(currentDirectory) && Directory.Exists(currentDirectory))
        {
            dialog.InitialDirectory = currentDirectory;
        }
        else
        {
            var defaultChromeDirectory = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Google", "Chrome", "Application"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "Application")
            }.FirstOrDefault(Directory.Exists);
            if (defaultChromeDirectory is not null) dialog.InitialDirectory = defaultChromeDirectory;
        }

        if (dialog.ShowDialog(this) != true) return;
        var previous = _settings.ChromePath;
        _settings.ChromePath = Path.GetFullPath(dialog.FileName);
        if (!PersistWeb(Ui.Slovak ? $"Vybratý súbor prehliadača Chrome: {Path.GetFileName(_settings.ChromePath)}" : $"Chrome set to {Path.GetFileName(_settings.ChromePath)}"))
            _settings.ChromePath = previous;
        RefreshWebApps();
    }

    private void WebLinkInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        AddWebLinkFromInput();
    }

    private void AddWebLink_Click(object sender, RoutedEventArgs e) => AddWebLinkFromInput();

    private void AddWebLinkFromInput()
    {
        if (AddWebLinks([WebLinkInput.Text]) > 0) WebLinkInput.Clear();
    }

    private int AddWebLinks(IEnumerable<string> rawLinks)
    {
        var added = 0;
        var existing = _settings.WebApps.Select(w => w.Url).ToHashSet(StringComparer.Ordinal);
        var invalid = false;
        foreach (var raw in rawLinks)
        {
            if (!TryNormalizeWebUrl(raw, out var url))
            {
                if (!string.IsNullOrWhiteSpace(raw)) invalid = true;
                continue;
            }
            if (!existing.Add(url)) continue;
            _settings.WebApps.Add(new WebAppEntry { Url = url });
            added++;
        }

        if (added > 0)
        {
            if (!PersistWeb(Ui.Slovak ? $"Počet pridaných odkazov: {added}" : $"Added {added} webpage link{(added == 1 ? "" : "s")}"))
            {
                for (int i = 0; i < added; i++) _settings.WebApps.RemoveAt(_settings.WebApps.Count - 1);
                return 0;
            }
            RefreshWebApps();
        }
        else if (invalid) SetWebStatus(Ui.Text("Enter a valid http or https webpage link", "Zadajte platný odkaz s protokolom http alebo https"));
        else SetWebStatus(Ui.Text("No new webpage links were added", "Nepridali sa žiadne nové odkazy"));
        return added;
    }

    private void RemoveWebLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: WebAppEntry entry }) return;
        var index = _settings.WebApps.IndexOf(entry);
        if (index < 0) return;
        _settings.WebApps.RemoveAt(index);
        if (!PersistWeb(Ui.Slovak ? $"Odstránené: {entry.DisplayTitle}" : $"Removed {entry.DisplayTitle}"))
            _settings.WebApps.Insert(index, entry);
        RefreshWebApps();
    }

    private void RunWebLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: WebAppEntry entry }) return;
        if (!WebAppEntry.IsWebAddress(entry.Url))
        {
            SetWebStatus(Ui.Text("Enter a valid http or https webpage link", "Zadajte platný odkaz s protokolom http alebo https"));
            return;
        }
        if (string.IsNullOrWhiteSpace(_settings.ChromePath) || !File.Exists(_settings.ChromePath))
        {
            SetWebStatus(Ui.Text("Select your Google Chrome executable first", "Najprv vyberte spustiteľný súbor prehliadača Google Chrome"));
            return;
        }

        try
        {
            var startInfo = new ProcessStartInfo(_settings.ChromePath)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(_settings.ChromePath) ?? ""
            };
            startInfo.ArgumentList.Add($"--app={entry.Url}");
            Process.Start(startInfo)?.Dispose();
            SetWebStatus((Ui.Slovak ? $"V prehliadači Chrome sa otvorí {entry.DisplayTitle}" : $"Opened {entry.DisplayTitle} in Chrome"));
        }
        catch (Exception ex)
        {
            SetWebStatus((Ui.Slovak ? $"Nepodarilo sa spustiť Chrome: {ex.Message}" : $"Could not launch Chrome: {ex.Message}"));
        }
    }

    private void WebAppsList_DragOver(object sender, DragEventArgs e)
    {
        // DragOver fires continuously. Only open shortcut files once the user drops them.
        bool supported = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? e.Data.GetData(DataFormats.FileDrop) is string[] files &&
              files.Any(file => string.Equals(Path.GetExtension(file), ".url", StringComparison.OrdinalIgnoreCase))
            : e.Data.GetDataPresent(DataFormats.UnicodeText) || e.Data.GetDataPresent(DataFormats.Text);
        e.Effects = supported ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void WebAppsList_Drop(object sender, DragEventArgs e)
    {
        AddWebLinks(ExtractDroppedWebLinks(e.Data));
        e.Handled = true;
    }

    private static IEnumerable<string> ExtractDroppedWebLinks(IDataObject data)
    {
        if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files)
        {
            foreach (var file in files)
            {
                if (!string.Equals(Path.GetExtension(file), ".url", StringComparison.OrdinalIgnoreCase)) continue;
                string? url = null;
                try
                {
                    using var stream = File.OpenRead(file);
                    if (stream.Length > 128 * 1024) continue;
                    using var reader = new StreamReader(stream);
                    while (reader.ReadLine() is { } line)
                    {
                        if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                        {
                            url = line[4..].Trim();
                            break;
                        }
                    }
                }
                catch (Exception ex) { Diagnostics.Log(ex); }
                if (!string.IsNullOrWhiteSpace(url)) yield return url;
            }
            yield break;
        }

        var text = data.GetDataPresent(DataFormats.UnicodeText)
            ? data.GetData(DataFormats.UnicodeText) as string
            : data.GetDataPresent(DataFormats.Text)
                ? data.GetData(DataFormats.Text) as string
                : null;
        if (string.IsNullOrWhiteSpace(text)) yield break;

        foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            yield return line;
    }

    internal static bool TryNormalizeWebUrl(string raw, out string normalized)
    {
        normalized = "";
        var trimmed = raw.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return false;
        var candidate = trimmed.Contains("://", StringComparison.Ordinal) ? trimmed : $"https://{trimmed}";
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(uri.Host)) return false;
        normalized = uri.AbsoluteUri;
        return true;
    }
}
