using System.Windows;
using BatteryBar.Services;
using Clipboard = System.Windows.Clipboard;

namespace BatteryBar.UI;

public partial class DiagnosticWindow : Window
{
    private sealed record InterfaceItem(string Label, HidDeviceDescriptor Descriptor)
    {
        public override string ToString() => Label;
    }

    private CancellationTokenSource? _sniffCts;

    public DiagnosticWindow()
    {
        InitializeComponent();
        Icon = TrayIconManager.LoadWpfIcon();
        LoadReportAndInterfaces();
        Closed += (_, _) => _sniffCts?.Cancel();
    }

    private void LoadReportAndInterfaces()
    {
        OutputBox.Text = HidDiagnosticService.BuildHardwareReport();
        var allDevices = HidNative.EnumerateDevices();
        bool hasOnMicro = allDevices.Any(d => d.VendorId == 0x32C2 && d.UsagePage == 0xFFB5);
        OnMicroButton.Visibility = hasOnMicro ? Visibility.Visible : Visibility.Collapsed;

        var items = allDevices
            .Where(d => d.UsagePage >= 0xFF00 || d.InputReportLength > 0)
            .OrderByDescending(d => d.UsagePage >= 0xFF00)
            .ThenBy(d => d.VendorId)
            .Select(d => new InterfaceItem(
                $"{d.VendorId:X4}:{d.ProductId:X4} | UP=0x{d.UsagePage:X4} In={d.InputReportLength}B | {d.Manufacturer} {d.Product}".Trim(),
                d))
            .ToList();

        InterfaceCombo.ItemsSource = items;
        if (items.Count > 0)
        {
            InterfaceCombo.SelectedIndex = 0;
        }
    }

    private void RefreshList_Click(object sender, RoutedEventArgs e) => LoadReportAndInterfaces();

    private async void SniffButton_Click(object sender, RoutedEventArgs e)
    {
        if (InterfaceCombo.SelectedItem is not InterfaceItem item)
        {
            return;
        }

        _sniffCts?.Cancel();
        _sniffCts = new CancellationTokenSource();
        SniffButton.IsEnabled = false;
        OutputBox.AppendText($"\r\n\r\n--- Pasif Dinleme Başladı (5 sn): {item.Label} ---\r\n");
        OutputBox.AppendText("İpucu: Dinleme sırasında klavyede tuşlara basabilir veya kabloyu takıp çıkarabilirsiniz.\r\n");

        try
        {
            string log = await HidDiagnosticService.SniffPassiveHidAsync(item.Descriptor, 5000, _sniffCts.Token);
            OutputBox.AppendText(log + "\r\n");
            OutputBox.ScrollToEnd();
        }
        finally
        {
            SniffButton.IsEnabled = true;
        }
    }

    private async void BleButton_Click(object sender, RoutedEventArgs e)
    {
        BleButton.IsEnabled = false;
        OutputBox.AppendText("\r\n\r\n--- BLE GATT Taraması ---\r\n");
        try
        {
            string res = await HidDiagnosticService.DumpBleGattAsync(CancellationToken.None);
            OutputBox.AppendText(string.IsNullOrWhiteSpace(res) ? "Bağlı BLE aygıt bulunamadı.\r\n" : res + "\r\n");
            OutputBox.ScrollToEnd();
        }
        finally
        {
            BleButton.IsEnabled = true;
        }
    }

    private async void OnMicroButton_Click(object sender, RoutedEventArgs e)
    {
        OnMicroButton.IsEnabled = false;
        OutputBox.AppendText("\r\n\r\n--- OnMicro 32C2 (0xFFB5) B5-01 Sorgusu ---\r\n");
        try
        {
            string res = await HidDiagnosticService.ProbeOnMicroB5Async(CancellationToken.None);
            OutputBox.AppendText(res + "\r\n");
            OutputBox.ScrollToEnd();
        }
        finally
        {
            OnMicroButton.IsEnabled = true;
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e) => Clipboard.SetText(OutputBox.Text);
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
