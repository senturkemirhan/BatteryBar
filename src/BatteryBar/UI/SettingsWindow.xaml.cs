using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using BatteryBar.Services;

namespace BatteryBar.UI;

public partial class SettingsWindow : Window
{
    private AppSettings _originalSettings;
    private readonly AppSettings _workingSettings;
    private readonly Action<AppSettings> _onPreview;
    private readonly Action<AppSettings> _onSaved;
    private bool _isInitializing = true;

    public SettingsWindow(
        AppSettings currentSettings,
        Action<AppSettings> onPreview,
        Action<AppSettings> onSaved)
    {
        InitializeComponent();
        Icon = TrayIconManager.LoadWpfIcon();
        _originalSettings = currentSettings.Clone();
        _workingSettings = currentSettings.Clone();
        _onPreview = onPreview;
        _onSaved = onSaved;

        LoadControlsFrom(_workingSettings);
        _isInitializing = false;
    }

    private void LoadControlsFrom(AppSettings s)
    {
        _isInitializing = true;

        foreach (ComboBoxItem item in ThemeCombo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), s.BoxColorPreset, StringComparison.OrdinalIgnoreCase))
            {
                ThemeCombo.SelectedItem = item;
                break;
            }
        }
        if (ThemeCombo.SelectedItem is null) ThemeCombo.SelectedIndex = 0;

        BgOpacitySlider.Value = Math.Clamp(s.BoxBackgroundOpacityPercent, 0, 100);
        BorderOpacitySlider.Value = Math.Clamp(s.BoxBorderOpacityPercent, 0, 100);
        RadiusSlider.Value = Math.Clamp(s.BoxCornerRadius, 0, 14);
        SpacingSlider.Value = Math.Clamp(s.BoxSpacingPx, 0, 20);
        PaddingXSlider.Value = Math.Clamp(s.BoxPaddingHorizontal, 2, 16);
        FontSizeSlider.Value = Math.Clamp(s.OverlayFontSize, 10, 16);

        ShowOverlayCheck.IsChecked = s.ShowTaskbarOverlay;
        ShowTrayCheck.IsChecked = s.ShowTrayIcon;
        Use1PctCheck.IsChecked = s.Use1PercentVoltageEstimation;
        ShowUnsupportedCheck.IsChecked = s.ShowUnsupportedOnTaskbar;
        NotifyLowCheck.IsChecked = s.NotifyLowBattery;
        AutoStartCheck.IsChecked = SettingsService.IsAutoStartEnabled();

        ThresholdBox.Text = s.LowBatteryThreshold.ToString();
        IntervalBox.Text = s.PollIntervalSeconds.ToString();
        OffsetXBox.Text = s.OverlayManualOffsetX.ToString();

        UpdateLabels();
        _isInitializing = false;
    }

    private void UpdateLabels()
    {
        BgOpacityLabel.Text = $"{(int)BgOpacitySlider.Value}%";
        BorderOpacityLabel.Text = $"{(int)BorderOpacitySlider.Value}%";
        RadiusLabel.Text = $"{(int)RadiusSlider.Value} px";
        SpacingLabel.Text = $"{(int)SpacingSlider.Value} px";
        PaddingXLabel.Text = $"{(int)PaddingXSlider.Value} px";
        FontSizeLabel.Text = $"{FontSizeSlider.Value:0.#} px";
    }

    private void SyncWorkingFromControls()
    {
        if (ThemeCombo.SelectedItem is ComboBoxItem cbi && cbi.Tag is string tag)
        {
            _workingSettings.BoxColorPreset = tag;
        }

        _workingSettings.BoxBackgroundOpacityPercent = (int)BgOpacitySlider.Value;
        _workingSettings.BoxBorderOpacityPercent = (int)BorderOpacitySlider.Value;
        _workingSettings.BoxCornerRadius = (int)RadiusSlider.Value;
        _workingSettings.BoxSpacingPx = (int)SpacingSlider.Value;
        _workingSettings.BoxPaddingHorizontal = (int)PaddingXSlider.Value;
        _workingSettings.OverlayFontSize = FontSizeSlider.Value;

        _workingSettings.ShowTaskbarOverlay = ShowOverlayCheck.IsChecked == true;
        _workingSettings.ShowTrayIcon = ShowTrayCheck.IsChecked == true;
        _workingSettings.Use1PercentVoltageEstimation = Use1PctCheck.IsChecked == true;
        _workingSettings.ShowUnsupportedOnTaskbar = ShowUnsupportedCheck.IsChecked == true;
        _workingSettings.NotifyLowBattery = NotifyLowCheck.IsChecked == true;

        if (int.TryParse(ThresholdBox.Text, out int thr))
            _workingSettings.LowBatteryThreshold = Math.Clamp(thr, 5, 50);

        if (int.TryParse(IntervalBox.Text, out int iv))
            _workingSettings.PollIntervalSeconds = Math.Clamp(iv, 5, 300);

        if (int.TryParse(OffsetXBox.Text, out int ox))
            _workingSettings.OverlayManualOffsetX = Math.Clamp(ox, -1500, 1500);
    }

    private void AnyVisualControl_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        SaveStatusText.Text = "";
        UpdateLabels();
        SyncWorkingFromControls();
        _onPreview(_workingSettings.Clone());
    }

    private void OffsetXBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitializing) return;
        if (int.TryParse(OffsetXBox.Text, out int ox))
        {
            SaveStatusText.Text = "";
            _workingSettings.OverlayManualOffsetX = Math.Clamp(ox, -1500, 1500);
            _onPreview(_workingSettings.Clone());
        }
    }

    private void ResetDefaults_Click(object sender, RoutedEventArgs e)
    {
        var defaults = new AppSettings();
        _workingSettings.BoxColorPreset = defaults.BoxColorPreset;
        _workingSettings.BoxBackgroundOpacityPercent = defaults.BoxBackgroundOpacityPercent;
        _workingSettings.BoxBorderOpacityPercent = defaults.BoxBorderOpacityPercent;
        _workingSettings.BoxCornerRadius = defaults.BoxCornerRadius;
        _workingSettings.BoxSpacingPx = defaults.BoxSpacingPx;
        _workingSettings.BoxPaddingHorizontal = defaults.BoxPaddingHorizontal;
        _workingSettings.BoxPaddingVertical = defaults.BoxPaddingVertical;
        _workingSettings.OverlayFontSize = defaults.OverlayFontSize;
        _workingSettings.OverlayManualOffsetX = defaults.OverlayManualOffsetX;

        SaveStatusText.Text = "";
        LoadControlsFrom(_workingSettings);
        _onPreview(_workingSettings.Clone());
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        SyncWorkingFromControls();
        SettingsService.Save(_workingSettings);
        SettingsService.SetAutoStart(AutoStartCheck.IsChecked == true);
        _originalSettings = _workingSettings.Clone();
        _onSaved(_workingSettings.Clone());
        SaveStatusText.Text = "Kaydedildi ✓";
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _onPreview(_originalSettings.Clone());
    }
}
