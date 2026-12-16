using System.Windows;
using Button = System.Windows.Controls.Button;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using MediaColor = System.Windows.Media.Color;

namespace GrawlixUtility;

public partial class MainWindow
{
    private ScreenColorPicker? _colorPicker;
    private readonly List<ScreenColor> _recentColors = [];

    private void UpdateColorHotkey()
    {
        ColorShortcut.Content = _hotkeys?.IsActive(HotkeyAction.ColorPicker) == true
            ? _settings.Hotkeys.ColorPicker : FindResource("UiManageHotkeys");
        ColorStatus.Text = "";
    }

    private void PickColor(object sender, RoutedEventArgs e) => StartColorPicker();

    private void StartColorPicker()
    {
        if (_closing || _picker != null || _colorPicker != null) return;
        try
        {
            var picker = new ScreenColorPicker();
            _colorPicker = picker;
            picker.FormClosed += (_, _) =>
            {
                _colorPicker = null;
                if (_closing) return;
                if (picker.Failed)
                    ColorFailure(Ui.Text("Could not sample the screen.", "Farbu z obrazovky sa nepodarilo načítať."));
                else if (picker.Selected is { } color)
                    SelectColor(color);
            };
            picker.Show();
        }
        catch (Exception ex)
        {
            _colorPicker?.Dispose();
            _colorPicker = null;
            Diagnostics.Log(ex);
            ColorFailure(Ui.Text("Could not start the color picker.", "Výber farby sa nepodarilo spustiť."));
        }
    }

    private static SolidColorBrush Swatch(ScreenColor color) => new(MediaColor.FromRgb(color.R, color.G, color.B));

    private void SelectColor(ScreenColor color)
    {
        ColorEmpty.Visibility = Visibility.Collapsed;
        ColorValues.Visibility = Visibility.Visible;
        ColorPreview.Background = Swatch(color);
        ColorHex.Content = color.Hex;
        ColorRgb.Content = color.Rgb;
        _recentColors.Remove(color);
        _recentColors.Insert(0, color);
        if (_recentColors.Count > 12) _recentColors.RemoveAt(12);
        RecentColors.Children.Clear();
        foreach (var value in _recentColors)
        {
            var button = new Button
            {
                Background = Swatch(value), Width = 42, Height = 42, Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 8, 8), ToolTip = value.Hex
            };
            System.Windows.Automation.AutomationProperties.SetName(button, value.Hex);
            button.Click += (_, _) => SelectColor(value);
            RecentColors.Children.Add(button);
        }
        CopyColor(color.Hex);
    }

    private void CopyColorValue(object sender, RoutedEventArgs e) => CopyColor((string)((Button)sender).Content);

    private void CopyColor(string value)
    {
        try
        {
            System.Windows.Clipboard.SetText(value);
            ColorStatus.Text = Ui.Text("Copied ", "Skopírované ") + value;
        }
        catch (Exception ex)
        {
            Diagnostics.Log(ex);
            ColorFailure(Ui.Text("Could not copy the color. Try again.", "Farbu sa nepodarilo skopírovať. Skúste znova."));
        }
    }

    private void ColorFailure(string message)
    {
        ColorStatus.Text = message;
        if (IsActive || _closing) return;
        try { _trayIcon.ShowBalloonTip(3000, (string)FindResource("UiColors"), message, System.Windows.Forms.ToolTipIcon.Warning); }
        catch (Exception ex) { Diagnostics.Log(ex); }
    }
}
