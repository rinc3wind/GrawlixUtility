using Microsoft.Win32;
using MicState = GrawlixUtility.AudioDeviceNames.MicState;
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
    private IDisposable? _audioSubscription;
    private bool _closing;
    private string? _micError;
    private string? _verificationWarning;
    private int _micGeneration;
    private bool _buttonMute = true;
    private HashSet<string> _displayedInputs = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _micHealth = new() { Interval = TimeSpan.FromSeconds(20) };

    public MainWindow()
    {
        InitializeComponent();
        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Text = "Grawlix Utility",
            Icon = _trayIcons.For(MicState.Unavailable),
            Visible = true,
            ContextMenuStrip = new System.Windows.Forms.ContextMenuStrip()
        };
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();
        _trayIcon.ContextMenuStrip.Items.Add("Open Grawlix Utility", null, (_, _) => RestoreFromTray());
        _inputs = new(() => Dispatcher.InvokeAsync(() =>
        {
            if (!_closing && _shortcut is not null) DisplayMicrophone();
        }));
        _trayMute = _trayIcon.ContextMenuStrip.Items.Add("Toggle microphone", null, (_, _) => ToggleMicrophone(_buttonMute));
        _trayMute.Enabled = false;
        _micHealth.Tick += (_, _) => RecheckAudio();
        _trayReconnect = _trayIcon.ContextMenuStrip.Items.Add("Reconnect microphone controls", null, (_, _) =>
        {
            if (_shortcut is null) return;
            _verificationWarning = null;
            RecheckAudio(notify: true);
        });
        _trayIcon.ContextMenuStrip.Items.Add("Save microphone diagnostics", null, (_, _) => SaveMicDiagnostics());
        _trayReconnect.Enabled = false;
        _trayIcon.ContextMenuStrip.Items.Add("Exit", null, (_, _) => { _exitingFromTray = true; Close(); });
        _settings = _store.Load(Path.Combine(SettingsStore.Local, "PersistentWindows", "profiles.json"));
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
            catch (Exception ex) { StartupSettingsStatus.Text = $"Could not update startup setting: {ex.Message}"; }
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
        _micHealth.Stop();
        _shortcut?.Dispose();
        _shortcut = null;
        _audioSubscription?.Dispose();
        _inputs.Dispose();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _trayIcons.Dispose();
        var normalBounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        _settings.MainWindowBounds = new WindowRect
        {
            X = (int)Math.Round(normalBounds.Left),
            Y = (int)Math.Round(normalBounds.Top),
            Width = (int)Math.Round(normalBounds.Width),
            Height = (int)Math.Round(normalBounds.Height),
            Maximized = WindowState == WindowState.Maximized
        };
        try { SaveSettings(); }
        catch (Exception ex) { Diagnostics.Log(ex); System.Windows.MessageBox.Show(ex.Message, "Could not save settings"); }
    }

    private void RestoreFromTray()
    {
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

    private void EnableShortcut()
    {
        if (_shortcut is not null) return;
        try
        {
            // Older releases may still own Scroll Lock and react to LED changes.
            var legacy = Process.GetProcessesByName("MicToggle");
            foreach (var process in legacy) process.Dispose();
            if (legacy.Length > 0)
                throw new InvalidOperationException("Exit the old MicToggle tray app before enabling Scroll Lock.");
            _shortcut = new(Dispatcher, () => ToggleMicrophone());
            _micHealth.Start();
            _micError = null;
        }
        catch (Exception ex) { _micError = ex.Message; }
        RefreshMicrophones();
    }

    private void RefreshMicrophones(bool notify = false)
    {
        if (_closing) return;
        if (_shortcut is null && !MicrophonePanel.IsVisible)
        {
            _audioSubscription?.Dispose();
            _audioSubscription = null;
            _inputs.Dispose();
            DisplayMicrophone();
            return;
        }
        _audioSubscription ??= AudioDeviceNames.Subscribe(() => Dispatcher.InvokeAsync(() => RefreshMicrophones()));
        if (MicrophonePanel.IsVisible) RefreshMicrophoneDeviceNames();
        if (_shortcut is not null)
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
            "Could not write microphone.log";
        _trayIcon.ShowBalloonTip(5000, "Microphone diagnostics", result, System.Windows.Forms.ToolTipIcon.Info);
    }

    private void RecheckAudio(bool notify = false)
    {
        if (_closing || _shortcut is null) return;
        // The Windows Audio service can restart without delivering a final device event.
        _audioSubscription?.Dispose();
        _audioSubscription = null;
        RefreshMicrophones(notify);
    }

    private async void ToggleMicrophone(bool? desiredMute = null)
    {
        if (_closing || _shortcut is null) return;
        int generation = ++_micGeneration;
        _verificationWarning = null;
        _micError = null;
        AudioDeviceNames.Request request;
        try
        {
            _inputs.Reconnect();
            var devices = _inputs.Devices.ToList();
            request = AudioDeviceNames.Request.Create(devices, desiredMute, _displayedInputs);
            request.Apply(devices);
        }
        catch (Exception ex)
        {
            RecheckAudio();
            WarnMicrophone($"Change not confirmed. {ex.GetBaseException().Message}");
            return;
        }

        DisplayMicrophone();
        // Re-open by role, not by the old COM reference. Never replay a write:
        // a later mute may be intentional, and a replacement device is not the original target.
        int[] delays = [150, 500, 1350];
        for (int check = 0; check < delays.Length; check++)
        {
            await Task.Delay(delays[check]);
            if (_closing || _shortcut is null || generation != _micGeneration) return;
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
                    WarnMicrophone($"Cannot verify microphone state. {ex.GetBaseException().Message}");
                else DisplayMicrophone();
            }
        }
    }

    private void WarnMicrophone(string warning)
    {
        _verificationWarning = warning;
        DisplayMicrophone();
        MicDiagnostics.Write(warning);
        try { _trayIcon.ShowBalloonTip(5000, "Check microphone", warning, System.Windows.Forms.ToolTipIcon.Warning); }
        catch (Exception ex) { Diagnostics.Log(ex); }
    }

    private void DisplayMicrophone(bool notify = false)
    {
        var enabled = _shortcut is not null;
        var state = MicState.Unavailable;
        bool zeroLevel = false;
        try
        {
            state = AudioDeviceNames.ReadState(_inputs.Devices);
            zeroLevel = state == MicState.Active && _inputs.Devices.Any(d => d.Level == 0);
        }
        catch (Exception ex) { _micError = ex.Message; }

        try { _shortcut?.SetLight(state is MicState.Active or MicState.Mixed); }
        catch (Exception ex) { _micError = ex.Message; }

        var label = !enabled ? "Shortcut disabled" : state switch
        {
            MicState.Muted => "Microphone muted",
            MicState.Active => "Microphone unmuted",
            MicState.Mixed => "Some microphones unmuted",
            _ => "Microphone unavailable"
        };
        var warning = _verificationWarning ?? _micError ??
            (zeroLevel ? "Unmuted with zero input level. Check Sound settings." : null);
        if (enabled && warning is not null) label = "Check mic - " + label;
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
        _trayMute.Text = !_trayMute.Enabled ? label : state == MicState.Muted ? "Unmute microphone" : "Mute microphone";
        ToggleMuteButton.Content = state == MicState.Muted ? "Unmute" : "Mute";
        MicStatusDetailText.Text = warning ?? (!enabled ? "Enable the shortcut to control your microphone." :
            _audioSubscription is null || !_inputs.NotificationsAvailable ? "Notifications unavailable. Checking every 20 seconds." :
            "Use Scroll Lock or the Grawlix tray menu to toggle mute.");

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
        if (warning is not null) return (false, "Check microphone controls", warning);
        if (state is MicState.Unavailable or MicState.Warning)
            return (false, "Could not reconnect", "No default microphone is available.");
        if (!notificationsAvailable)
            return (false, "Microphone controls partially restored", "Live updates are unavailable. Checking every 20 seconds.");
        return (true, "Microphone controls reconnected", state switch
        {
            MicState.Muted => "Microphone is muted.",
            MicState.Active => "Microphone is unmuted.",
            _ => "Some microphones are muted and others are unmuted."
        });
    }

    private void RefreshMicrophoneDeviceNames()
    {
        var defaultDevice = AudioDeviceNames.GetDefaultCaptureDevice(AudioDeviceNames.AudioDeviceRole.Multimedia);
        var communicationsDevice = AudioDeviceNames.GetDefaultCaptureDevice(AudioDeviceNames.AudioDeviceRole.Communications);

        MicDeviceNamesText.Text = (defaultDevice, communicationsDevice) switch
        {
            ({ } primary, { } communications) when primary.Id == communications.Id =>
                $"Default and communications: {primary.Name}",
            ({ } primary, { } communications) =>
                $"Default: {primary.Name}\nCommunications: {communications.Name}",
            ({ } primary, null) => $"Default: {primary.Name}\nCommunications: not set",
            (null, { } communications) => $"Default: not set\nCommunications: {communications.Name}",
            _ => "No default microphone detected."
        };
    }

    private void EnableShortcut_Click(object sender, RoutedEventArgs e) => EnableShortcut();
    private void ToggleMute_Click(object sender, RoutedEventArgs e) => ToggleMicrophone(_buttonMute);

    private void DisableShortcut_Click(object sender, RoutedEventArgs e)
    {
        ++_micGeneration;
        _micHealth.Stop();
        _verificationWarning = null;
        _shortcut?.Dispose();
        _shortcut = null;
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
            StartupSettingsStatus.Text = _settings.StartAutomaticallyOnWindowsBoot ? "Startup registration enabled." : "Startup registration disabled.";
        }
        catch (Exception ex)
        {
            StartupSettingsStatus.Text = $"Could not update startup setting: {ex.Message}";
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
        if (_store.SavingBlocked) throw new InvalidOperationException("Settings are read-only.");
        var enabled = StartWithWindowsCheckBox.IsChecked == true;
        var scheduled = enabled && FastStartupCheckBox.IsChecked == true;
        var previous = _settings.ScheduledStartupPath;
        if (scheduled)
        {
            var path = Environment.ProcessPath ?? throw new InvalidOperationException("Missing executable path.");
            SignInTask.Register(path);
            try { SyncWindowsStartupRegistration(false); }
            catch
            {
                if (previous is null) SignInTask.Remove();
                throw;
            }
            _settings.ScheduledStartupPath = path;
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
            _settings.ScheduledStartupPath = null;
        }
        _settings.StartAutomaticallyOnWindowsBoot = enabled;
        SaveSettings();
    }

    private void StartMicrophoneToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializingStartupSettings) return;
        _settings.StartMicrophoneToggleAutomatically = StartMicrophoneToggleCheckBox.IsChecked == true;
        try
        {
            SaveSettings();
            StartupSettingsStatus.Text = _settings.StartMicrophoneToggleAutomatically
                ? "Scroll Lock will be enabled when Grawlix Utility opens."
                : "Scroll Lock will be disabled on startup.";
        }
        catch (Exception ex)
        {
            StartupSettingsStatus.Text = $"Could not save setting: {ex.Message}";
        }
    }

    private void MinimizeToTray_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializingStartupSettings) return;
        _settings.MinimizeToTrayOnExit = MinimizeToTrayCheckBox.IsChecked == true;
        try
        {
            SaveSettings();
            StartupSettingsStatus.Text = _settings.MinimizeToTrayOnExit
                ? "Closing the window will keep Grawlix Utility running in the system tray."
                : "Closing the window will exit Grawlix Utility.";
        }
        catch (Exception ex) { StartupSettingsStatus.Text = $"Could not save setting: {ex.Message}"; }
    }

    private static void SyncWindowsStartupRegistration(bool enabled)
    {
        using var runKey = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
        if (runKey is null) throw new InvalidOperationException("Could not access the current user's startup settings.");

        if (enabled)
        {
            var executablePath = Environment.ProcessPath
                ?? throw new InvalidOperationException("Could not determine the application executable path.");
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
        try { Process.Start(new ProcessStartInfo("mmsys.cpl") { UseShellExecute = true }); }
        catch (Exception ex) { MicStatusDetailText.Text = $"Could not open Sound settings: {ex.Message}"; }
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
            if (announce) SetStatus("Profile saved");
            return true;
        }
        catch (Exception ex) { SetStatus($"Could not save settings: {ex.Message}"); return false; }
    }

    private void SetStatus(string message) => StatusText.Text = message;

    private void NewProfile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ProfileNameDialog { Owner = this, Title = "New profile" };
        if (dialog.ShowDialog() != true) return;
        var name = dialog.ProfileName.Trim();
        if (_settings.Profiles.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) { SetStatus("That profile already exists"); return; }
        var profile = new Profile { Name = name };
        _settings.Profiles.Add(profile);
        _loadingProfiles = true;
        ProfileCombo.SelectedItem = profile;
        _loadingProfiles = false;
        _activeProfile = profile;
        _settings.SelectedProfile = profile.Name;
        RefreshList();
        Persist();
    }

    private void RenameProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_activeProfile is null) return;
        var dialog = new ProfileNameDialog { Owner = this, Title = "Rename profile", ProfileName = _activeProfile.Name };
        if (dialog.ShowDialog() != true) return;
        var name = dialog.ProfileName.Trim();
        if (_settings.Profiles.Any(p => !ReferenceEquals(p, _activeProfile) && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            SetStatus("That profile name is already in use");
            return;
        }

        _activeProfile.Name = name;
        _settings.SelectedProfile = name;
        Persist();
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_activeProfile is null) return;
        if (_settings.Profiles.Count <= 1)
        {
            SetStatus("Keep at least one profile");
            return;
        }

        var confirmation = new DeleteProfileDialog(_activeProfile.Name) { Owner = this };
        if (confirmation.ShowDialog() != true) return;

        var deletedName = _activeProfile.Name;
        var replacement = _settings.Profiles.First(p => !ReferenceEquals(p, _activeProfile));
        _loadingProfiles = true;
        _settings.Profiles.Remove(_activeProfile);
        _activeProfile = replacement;
        _settings.SelectedProfile = replacement.Name;

        ProfileCombo.SelectedItem = replacement;
        _loadingProfiles = false;

        RefreshList();
        if (Persist()) SetStatus($"Deleted profile “{deletedName}”");
    }

    private void AddExecutable_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Select an application", Filter = "Applications (*.exe;*.bat;*.cmd;*.lnk)|*.exe;*.bat;*.cmd;*.lnk|All files (*.*)|*.*", Multiselect = true };
        if (dialog.ShowDialog(this) == true) AddPaths(dialog.FileNames);
    }

    private void AddPaths(IEnumerable<string> paths)
    {
        var profile = _activeProfile;
        if (profile is null) return;
        var added = 0;
        foreach (var path in paths)
        {
            if (!File.Exists(path) || !IsSupportedApplication(path)) continue;
            var full = Path.GetFullPath(path);
            if (profile.Applications.Any(a => a.Path.Equals(full, StringComparison.OrdinalIgnoreCase))) continue;
            profile.Applications.Add(new ExecutableEntry { Path = full });
            added++;
        }
        RefreshList();
        if (added > 0) Persist(); else SetStatus("No new executable files were added");
    }

    private void RemoveExecutable_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ExecutableEntry entry } && _activeProfile is not null)
        {
            _activeProfile.Applications.Remove(entry);
            RefreshList();
            Persist();
        }
    }

    private void RunExecutable_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ExecutableEntry entry }) return;
        try
        {
            Process.Start(new ProcessStartInfo(entry.Path) { UseShellExecute = true })?.Dispose();
            SetStatus($"Started {entry.Name}");
        }
        catch (Exception ex)
        {
            SetStatus($"Could not start {entry.Name}: {ex.Message}");
        }
    }

    private void SaveLayout_Click(object sender, RoutedEventArgs e)
    {
        if (_activeProfile is null) return;
        var captured = WindowManager.Capture(_activeProfile.Applications.Select(a => a.Path));
        var updated = 0;
        foreach (var app in _activeProfile.Applications)
        {
            if (!captured.TryGetValue(Path.GetFullPath(app.Path), out var windows) || windows.Count == 0) continue;
            app.Windows = windows;
            updated++;
        }
        if (Persist()) SetStatus($"Updated {updated} applications. Kept previous positions for {_activeProfile.Applications.Count - updated} unmatched applications.");
    }

    private async void RestoreLayout_Click(object sender, RoutedEventArgs e)
    {
        if (_activeProfile is null || !RestoreLayoutButton.IsEnabled) return;
        var profile = _activeProfile.Snapshot();
        if (profile.Applications.Count == 0)
        {
            SetStatus("Add an application before restoring a layout.");
            return;
        }
        SaveLayoutButton.IsEnabled = RestoreLayoutButton.IsEnabled = false;
        try
        {
            if (CloseAllCheckBox.IsChecked == true)
            {
                if (profile.Applications.Any(a => !File.Exists(a.Path)))
                {
                    SetStatus("Close all cancelled. One or more application files are missing.");
                    return;
                }
                await WindowManager.CloseAllOtherWindowsAsync((uint)Environment.ProcessId, SetStatus);
            }
            await WindowManager.RestoreAsync(profile, SetStatus);
        }
        catch (Exception ex) { SetStatus($"Restore failed: {ex.Message}"); }
        finally { SaveLayoutButton.IsEnabled = RestoreLayoutButton.IsEnabled = true; }
    }

    private void Window_DragOver(object sender, DragEventArgs e) => e.Effects = IsExeDrop(e) ? DragDropEffects.Copy : DragDropEffects.None;
    private void List_DragOver(object sender, DragEventArgs e) => e.Effects = IsExeDrop(e) ? DragDropEffects.Copy : DragDropEffects.None;
    private static bool IsSupportedApplication(string path) => Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".bat" or ".cmd" or ".lnk";
    private static bool IsExeDrop(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop) && ((string[])e.Data.GetData(DataFormats.FileDrop)!).Any(IsSupportedApplication);
    private void Window_Drop(object sender, DragEventArgs e) => HandleDrop(e);
    private void List_Drop(object sender, DragEventArgs e) => HandleDrop(e);
    private void HandleDrop(DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop)) AddPaths((string[])e.Data.GetData(DataFormats.FileDrop)!);
        e.Handled = true;
    }

    private void RefreshWebApps()
    {
        var hasChrome = !string.IsNullOrWhiteSpace(_settings.ChromePath);
        ChromePathText.Text = hasChrome ? _settings.ChromePath : "No Chrome executable selected";
        ChromePathText.Foreground = (Brush)FindResource(hasChrome ? "TextMain" : "TextMuted");

        WebAppsList.ItemsSource = _settings.WebApps;
        WebEmptyHint.Visibility = _settings.WebApps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetWebStatus(string message) => WebStatusText.Text = message;

    private void PersistWeb(string statusMessage = "Saved")
    {
        try { SaveSettings(); SetWebStatus(statusMessage); }
        catch (Exception ex) { SetWebStatus($"Could not save settings: {ex.Message}"); }
    }

    private void SelectChrome_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Google Chrome executable",
            Filter = "Executables (*.exe)|*.exe|All files (*.*)|*.*"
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
        _settings.ChromePath = Path.GetFullPath(dialog.FileName);
        RefreshWebApps();
        PersistWeb($"Chrome set to {Path.GetFileName(_settings.ChromePath)}");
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
        var invalid = false;
        foreach (var raw in rawLinks)
        {
            if (!TryNormalizeWebUrl(raw, out var url))
            {
                if (!string.IsNullOrWhiteSpace(raw)) invalid = true;
                continue;
            }
            if (_settings.WebApps.Any(w => w.Url.Equals(url, StringComparison.Ordinal))) continue;
            _settings.WebApps.Add(new WebAppEntry { Url = url });
            added++;
        }

        RefreshWebApps();
        if (added > 0) PersistWeb($"Added {added} webpage link{(added == 1 ? "" : "s")}");
        else if (invalid) SetWebStatus("Enter a valid http or https webpage link");
        else SetWebStatus("No new webpage links were added");
        return added;
    }

    private void RemoveWebLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: WebAppEntry entry }) return;
        _settings.WebApps.Remove(entry);
        RefreshWebApps();
        PersistWeb($"Removed {entry.DisplayTitle}");
    }

    private void RunWebLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: WebAppEntry entry }) return;
        if (string.IsNullOrWhiteSpace(_settings.ChromePath) || !File.Exists(_settings.ChromePath))
        {
            SetWebStatus("Select your Google Chrome executable first");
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
            SetWebStatus($"Opened {entry.DisplayTitle} in Chrome");
        }
        catch (Exception ex)
        {
            SetWebStatus($"Could not launch Chrome: {ex.Message}");
        }
    }

    private void WebAppsList_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = ExtractDroppedWebLinks(e.Data).Any() ? DragDropEffects.Copy : DragDropEffects.None;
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
                if (!Path.GetExtension(file).Equals(".url", StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) continue;
                string? url = null;
                try
                {
                    foreach (var line in File.ReadLines(file))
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
