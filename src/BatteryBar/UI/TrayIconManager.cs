using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BatteryBar.Models;

namespace BatteryBar.UI;

public sealed class TrayIconManager : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _toggleOverlayItem;
    private readonly Icon _trayIcon;

    public event Action? LeftClicked;
    public event Action? RefreshRequested;
    public event Action? ToggleOverlayRequested;
    public event Action? OpenSettingsRequested;
    public event Action? OpenDiagnosticsRequested;
    public event Action? ExitRequested;

    public TrayIconManager()
    {
        _toggleOverlayItem = new ToolStripMenuItem("Görev Çubuğu Çubuğunu Göster")
        {
            CheckOnClick = false
        };
        _toggleOverlayItem.Click += (_, _) => ToggleOverlayRequested?.Invoke();

        var menu = new ContextMenuStrip();
        var refreshItem = new ToolStripMenuItem("Şimdi Yenile");
        refreshItem.Click += (_, _) => RefreshRequested?.Invoke();

        var diagItem = new ToolStripMenuItem("Aygıt & HID Tanılama...");
        diagItem.Click += (_, _) => OpenDiagnosticsRequested?.Invoke();

        var settingsItem = new ToolStripMenuItem("Ayarlar...");
        settingsItem.Click += (_, _) => OpenSettingsRequested?.Invoke();

        var exitItem = new ToolStripMenuItem("Çıkış");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(refreshItem);
        menu.Items.Add(_toggleOverlayItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(diagItem);
        menu.Items.Add(settingsItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        _trayIcon = LoadTrayIcon();
        _notifyIcon = new NotifyIcon
        {
            Visible = false,
            Icon = _trayIcon,
            ContextMenuStrip = menu,
            Text = "BatteryBar — Taranıyor..."
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                LeftClicked?.Invoke();
            }
        };
    }

    public static ImageSource? LoadWpfIcon()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            string? res = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("BatteryBar.ico", StringComparison.OrdinalIgnoreCase));
            if (res is null) return null;

            using var stream = asm.GetManifestResourceStream(res);
            if (stream is null) return null;

            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            return decoder.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    private static Icon LoadTrayIcon()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            string? res = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("BatteryBar.ico", StringComparison.OrdinalIgnoreCase));
            if (res is not null)
            {
                using var stream = asm.GetManifestResourceStream(res);
                if (stream is not null)
                {
                    return new Icon(stream, 32, 32);
                }
            }
        }
        catch
        {
            // Fall back to system icon if resource fails.
        }
        return (Icon)SystemIcons.Application.Clone();
    }

    public void SetVisible(bool visible, bool overlayVisible)
    {
        _notifyIcon.Visible = visible;
        _toggleOverlayItem.Checked = overlayVisible;
    }

    public void UpdateDevices(IReadOnlyList<DeviceBatteryInfo> devices, bool overlayVisible)
    {
        _toggleOverlayItem.Checked = overlayVisible;

        // NotifyIcon.Text strictly caps at 127 characters in WinForms.
        var lines = devices
            .Where(d => d.IsBatterySupported && d.Percentage.HasValue)
            .Select(d => $"{ShortLabel(d.Kind)}: %{d.Percentage}{(d.IsCharging ? " ⚡" : "")}")
            .ToList();

        string tooltip = lines.Count > 0
            ? $"BatteryBar\n{string.Join("\n", lines)}"
            : "BatteryBar — Pil verisi bekleniyor";

        if (tooltip.Length > 127)
        {
            tooltip = tooltip[..124] + "...";
        }
        _notifyIcon.Text = tooltip;
    }

    public void ShowLowBatteryBalloon(DeviceBatteryInfo dev)
    {
        if (!_notifyIcon.Visible)
        {
            return;
        }

        _notifyIcon.ShowBalloonTip(
            5000,
            "Düşük Pil Uyarısı",
            $"{dev.DisplayName} şarjı %{dev.Percentage} seviyesine düştü.",
            ToolTipIcon.Warning);
    }

    private static string ShortLabel(DeviceKind kind) => kind switch
    {
        DeviceKind.Mouse => "Fare",
        DeviceKind.Keyboard => "Klavye",
        DeviceKind.Gamepad => "Gamepad",
        DeviceKind.Headset => "Kulaklık",
        _ => "Aygıt"
    };

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _trayIcon.Dispose();
    }
}
