using System.Windows;
using System.Windows.Media;
using BatteryBar.Models;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;

namespace BatteryBar.UI;

public partial class FlyoutPopupWindow : Window
{
    public sealed record FlyoutDeviceVm(string Name, string Subline, string PercentDisplay, Brush PercentBrush);

    public event Action? RefreshRequested;
    public event Action? DiagnosticsRequested;
    public event Action? SettingsRequested;

    public FlyoutPopupWindow()
    {
        InitializeComponent();
    }

    public void UpdateDevices(IReadOnlyList<DeviceBatteryInfo> devices)
    {
        var items = devices.Select(d =>
        {
            string conn = d.Connection switch
            {
                ConnectionKind.Dongle24G => "2.4 GHz",
                ConnectionKind.Bluetooth => "Bluetooth",
                ConnectionKind.Wired => "Kablolu",
                _ => "USB/HID"
            };

            string subline = !string.IsNullOrWhiteSpace(d.StatusNote)
                ? $"{conn} • {d.StatusNote}"
                : conn;

            string pct = d.Percentage.HasValue
                ? (d.IsCharging ? $"%{d.Percentage} ⚡" : $"%{d.Percentage}")
                : "Yok";

            Brush brush = !d.IsBatterySupported || d.Percentage is null
                ? new SolidColorBrush(Color.FromRgb(148, 163, 184))
                : d.IsCharging
                    ? new SolidColorBrush(Color.FromRgb(56, 189, 248))
                    : d.Percentage <= 15
                        ? new SolidColorBrush(Color.FromRgb(248, 113, 113))
                        : d.Percentage <= 35
                            ? new SolidColorBrush(Color.FromRgb(251, 191, 36))
                            : new SolidColorBrush(Color.FromRgb(74, 222, 128));

            return new FlyoutDeviceVm(d.DisplayName, subline, pct, brush);
        }).ToList();

        DeviceList.ItemsSource = items;
        EmptyStateText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ShowNearBottomRight()
    {
        var workArea = SystemParameters.WorkArea;
        UpdateLayout();
        Left = workArea.Right - Width - 12;
        Top = workArea.Bottom - ActualHeight - 12;
        Show();
        Activate();
    }

    private void Window_Deactivated(object? sender, EventArgs e) => Hide();
    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshRequested?.Invoke();

    private void Diagnostics_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        DiagnosticsRequested?.Invoke();
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        SettingsRequested?.Invoke();
    }
}
