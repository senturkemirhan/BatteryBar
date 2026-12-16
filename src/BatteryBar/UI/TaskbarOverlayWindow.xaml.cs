using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BatteryBar.Models;
using BatteryBar.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace BatteryBar.UI;

public partial class TaskbarOverlayWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private enum QUERY_USER_NOTIFICATION_STATE
    {
        QUNS_NOT_PRESENT = 1,
        QUNS_BUSY = 2,
        QUNS_RUNNING_D3D_FULL_SCREEN = 3,
        QUNS_PRESENTATION_MODE = 4,
        QUNS_ACCEPTS_NOTIFICATIONS = 5,
        QUNS_QUIET_TIME = 6,
        QUNS_APP = 7
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out QUERY_USER_NOTIFICATION_STATE pquns);

    private readonly DispatcherTimer _anchorTimer;
    private Func<AppSettings> _getSettings = () => new AppSettings();
    private IReadOnlyList<DeviceBatteryInfo> _lastDevices = [];
    private int _visibleDeviceCount;
    private bool _userEnabled = true;

    public event Action? Clicked;
    public event Action? RefreshRequested;
    public event Action? DiagnosticsRequested;
    public event Action? SettingsRequested;
    public event Action? HideRequested;
    public event Action? ExitRequested;

    public sealed record OverlayItemVm(
        string Label,
        Visibility LabelVisibility,
        Thickness IconMargin,
        Geometry IconData,
        Brush AccentBrush,
        Brush TextBrush,
        string Tooltip,
        Brush BoxBackground,
        Brush BoxBorderBrush,
        Thickness BoxBorderThickness,
        CornerRadius BoxCornerRadius,
        Thickness BoxPadding,
        Thickness BoxMargin,
        double FontSize,
        double IconSize);

    private static readonly Geometry MouseGeom = Geometry.Parse("M12,2C8.14,2 5,5.14 5,9V15C5,18.86 8.14,22 12,22C15.86,22 19,18.86 19,15V9C19,5.14 15.86,2 12,2M11,4.08V9H7V9C7,6.54 8.76,4.5 11,4.08M13,4.08C15.24,4.5 17,6.54 17,9H13V4.08M17,15C17,17.76 14.76,20 12,20C9.24,20 7,17.76 7,15V11H17V15Z");
    private static readonly Geometry KeyboardGeom = Geometry.Parse("M19,10H17V8H19M19,13H17V11H19M16,10H14V8H16M16,13H14V11H16M16,17H8V15H16M7,10H5V8H7M7,13H5V11H7M8,11H10V13H8M8,8H10V10H8M11,11H13V13H11M11,8H13V10H11M20,5H4A2,2 0 0,0 2,7V17A2,2 0 0,0 4,19H20A2,2 0 0,0 22,17V7A2,2 0 0,0 20,5Z");
    private static readonly Geometry GamepadGeom = Geometry.Parse("M7,6H17A6,6 0 0,1 23,12A6,6 0 0,1 17,18C15.22,18 13.63,17.23 12.53,16H11.47C10.37,17.23 8.78,18 7,18A6,6 0 0,1 1,12A6,6 0 0,1 7,6M6,9V11H4V13H6V15H8V13H10V11H8V9H6M15.5,12A1.5,1.5 0 0,0 14,13.5A1.5,1.5 0 0,0 15.5,15A1.5,1.5 0 0,0 17,13.5A1.5,1.5 0 0,0 15.5,12M18.5,9A1.5,1.5 0 0,0 17,10.5A1.5,1.5 0 0,0 18.5,12A1.5,1.5 0 0,0 20,10.5A1.5,1.5 0 0,0 18.5,9Z");
    private static readonly Geometry HeadsetGeom = Geometry.Parse("M12,1C7,1 3,5 3,10V17A3,3 0 0,0 6,20H9V12H5V10A7,7 0 0,1 12,3A7,7 0 0,1 19,10V12H15V20H18A3,3 0 0,0 21,17V10C21,5 17,1 12,1Z");
    private static readonly Geometry GenericGeom = Geometry.Parse("M16,20H8V6H16M16.67,4H15V2H9V4H7.33A1.33,1.33 0 0,0 6,5.33V20.67C6,21.4 6.6,22 7.33,22H16.67A1.34,1.34 0 0,0 18,20.67V5.33C18,4.6 17.4,4 16.67,4Z");

    public TaskbarOverlayWindow()
    {
        InitializeComponent();
        _anchorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _anchorTimer.Tick += (_, _) => RepositionOverTaskbar();
        SourceInitialized += OnSourceInitialized;
    }

    public void Configure(Func<AppSettings> getSettings) => _getSettings = getSettings;

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        _anchorTimer.Start();
        RepositionOverTaskbar();
    }

    public void SetOverlayEnabled(bool enabled)
    {
        _userEnabled = enabled;
        if (!enabled)
        {
            Hide();
        }
        else
        {
            RepositionOverTaskbar();
        }
    }

    public void RefreshAppearance(AppSettings settings) => UpdateDevices(_lastDevices, settings);

    public void UpdateDevices(IReadOnlyList<DeviceBatteryInfo> devices, AppSettings settings)
    {
        _lastDevices = devices;

        var visibleDevices = FilterVisibleDevices(devices, settings);
        _visibleDeviceCount = visibleDevices.Count;

        if (visibleDevices.Count == 0)
        {
            DeviceItems.ItemsSource = null;
            if (IsVisible) Hide();
            return;
        }

        int bgPct = Math.Clamp(settings.BoxBackgroundOpacityPercent, 0, 100);
        int borderPct = Math.Clamp(settings.BoxBorderOpacityPercent, 0, 100);
        byte bgAlpha = bgPct == 0 ? (byte)1 : (byte)Math.Round(bgPct * 2.55); // Keep 1/255 alpha so transparent boxes remain clickable
        byte borderAlpha = (byte)Math.Round(borderPct * 2.55);

        bool isLight = string.Equals(settings.BoxColorPreset, "Light", StringComparison.OrdinalIgnoreCase);
        bool isBlack = string.Equals(settings.BoxColorPreset, "Black", StringComparison.OrdinalIgnoreCase);

        Color baseBgColor = isLight
            ? Color.FromArgb(bgAlpha, 244, 246, 250)
            : isBlack
                ? Color.FromArgb(bgAlpha, 0, 0, 0)
                : Color.FromArgb(bgAlpha, 18, 18, 22);

        Color baseBorderColor = isLight
            ? Color.FromArgb(borderAlpha, 0, 0, 0)
            : Color.FromArgb(borderAlpha, 255, 255, 255);

        var boxBg = new SolidColorBrush(baseBgColor);
        var boxBorder = new SolidColorBrush(baseBorderColor);
        var borderThickness = new Thickness(borderPct > 0 ? 1 : 0);
        var cornerRadius = new CornerRadius(Math.Clamp(settings.BoxCornerRadius, 0, 16));
        var padding = new Thickness(
            Math.Clamp(settings.BoxPaddingHorizontal, 2, 18),
            Math.Clamp(settings.BoxPaddingVertical, 1, 12),
            Math.Clamp(settings.BoxPaddingHorizontal, 2, 18),
            Math.Clamp(settings.BoxPaddingVertical, 1, 12));
        int spacing = Math.Clamp(settings.BoxSpacingPx, 0, 24);
        double fontSize = Math.Clamp(settings.OverlayFontSize, 9.5, 18.0);
        double iconSize = Math.Round(fontSize + 1.5, 1);

        var list = new List<OverlayItemVm>(visibleDevices.Count);
        for (int i = 0; i < visibleDevices.Count; i++)
        {
            var dev = visibleDevices[i];
            bool iconOnly = !dev.IsBatterySupported;
            string pctText = iconOnly
                ? ""
                : dev.IsCharging ? $"{dev.Percentage}% ⚡" : $"{dev.Percentage}%";
            var labelVis = iconOnly ? Visibility.Collapsed : Visibility.Visible;
            var iconMargin = iconOnly ? new Thickness(0) : new Thickness(0, 0, 5, 0);

            Brush accent = dev.IsCharging
                ? new SolidColorBrush(Color.FromRgb(56, 189, 248))
                : dev.Percentage switch
                {
                    null => isLight
                        ? new SolidColorBrush(Color.FromRgb(75, 85, 99))
                        : new SolidColorBrush(Color.FromRgb(185, 194, 208)),
                    <= 15 => new SolidColorBrush(Color.FromRgb(248, 113, 113)),
                    <= 35 => new SolidColorBrush(Color.FromRgb(245, 158, 11)),
                    _ => isLight
                        ? new SolidColorBrush(Color.FromRgb(30, 34, 42))
                        : new SolidColorBrush(Color.FromRgb(235, 238, 245))
                };

            Brush textBrush = isLight
                ? (dev.IsSleepingOrCached ? new SolidColorBrush(Color.FromRgb(75, 85, 99)) : new SolidColorBrush(Color.FromRgb(17, 24, 39)))
                : (dev.IsSleepingOrCached ? new SolidColorBrush(Color.FromRgb(185, 192, 205)) : Brushes.White);

            string tooltip = dev.VoltageMv.HasValue
                ? $"{dev.DisplayName}: %{dev.Percentage} ({dev.VoltageMv} mV, FW: %{dev.FirmwarePercentage})"
                : $"{dev.DisplayName}: {(dev.Percentage.HasValue ? $"%{dev.Percentage}" : dev.StatusNote ?? "Pil bilgisi yok")}";

            var margin = i < visibleDevices.Count - 1
                ? new Thickness(0, 0, spacing, 0)
                : new Thickness(0);

            list.Add(new OverlayItemVm(
                pctText,
                labelVis,
                iconMargin,
                GetGeometry(dev.Kind),
                accent,
                textBrush,
                tooltip,
                boxBg,
                boxBorder,
                borderThickness,
                cornerRadius,
                padding,
                margin,
                fontSize,
                iconSize));
        }

        DeviceItems.ItemsSource = list;
        InvalidateMeasure();
        UpdateLayout();
        Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        RepositionOverTaskbar(settings);
    }

    internal static List<DeviceBatteryInfo> FilterVisibleDevices(IReadOnlyList<DeviceBatteryInfo> devices, AppSettings settings) =>
        devices
            .Where(d => (d.IsBatterySupported && d.Percentage.HasValue) || (!d.IsBatterySupported && settings.ShowUnsupportedOnTaskbar))
            .ToList();

    public void RepositionOverTaskbar(AppSettings? overrideSettings = null)
    {
        if (!_userEnabled || _visibleDeviceCount == 0)
        {
            if (IsVisible) Hide();
            return;
        }

        if (SHQueryUserNotificationState(out var qstate) == 0 &&
            qstate is QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN or QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE)
        {
            if (IsVisible) Hide();
            return;
        }

        IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero || !GetWindowRect(taskbar, out RECT tbRect))
        {
            return;
        }

        if (IsFullscreenCoveringTaskbar(taskbar))
        {
            if (IsVisible) Hide();
            return;
        }

        IntPtr trayNotify = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        RECT anchorRect = tbRect;
        if (trayNotify != IntPtr.Zero && GetWindowRect(trayNotify, out RECT tnRect) && tnRect.Right > tnRect.Left)
        {
            anchorRect = tnRect;
        }

        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is null)
        {
            if (!IsVisible) Show();
            source = PresentationSource.FromVisual(this);
            if (source?.CompositionTarget is null) return;
        }

        var fromDevice = source.CompositionTarget.TransformFromDevice;
        var tbTopLeft = fromDevice.Transform(new Point(tbRect.Left, tbRect.Top));
        var tbBottomRight = fromDevice.Transform(new Point(tbRect.Right, tbRect.Bottom));
        var anchorTopLeft = fromDevice.Transform(new Point(anchorRect.Left, anchorRect.Top));

        double tbHeight = tbBottomRight.Y - tbTopLeft.Y;
        var settings = overrideSettings ?? _getSettings();

        double w = DesiredSize.Width > 1 ? DesiredSize.Width : (ActualWidth > 1 ? ActualWidth : 120);
        double h = DesiredSize.Height > 1 ? DesiredSize.Height : (ActualHeight > 1 ? ActualHeight : 28);

        double targetLeft = anchorTopLeft.X - w - settings.OverlayGapPx + settings.OverlayManualOffsetX;
        double targetTop = tbTopLeft.Y + Math.Max(2, (tbHeight - h) / 2.0);

        if (targetLeft < tbTopLeft.X + 4) targetLeft = tbTopLeft.X + 4;

        Left = targetLeft;
        Top = targetTop;

        if (!IsVisible)
        {
            Show();
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private static bool IsFullscreenCoveringTaskbar(IntPtr taskbar)
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == taskbar || !IsWindowVisible(fg) || IsIconic(fg))
        {
            return false;
        }

        GetWindowThreadProcessId(fg, out uint fgPid);
        if (fgPid == (uint)Environment.ProcessId)
        {
            return false;
        }

        var cls = new StringBuilder(128);
        GetClassName(fg, cls, cls.Capacity);
        string className = cls.ToString();
        if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
        {
            return false;
        }

        IntPtr tbMonitor = MonitorFromWindow(taskbar, MONITOR_DEFAULTTONEAREST);
        IntPtr fgMonitor = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
        if (tbMonitor == IntPtr.Zero || fgMonitor != tbMonitor)
        {
            return false;
        }

        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(tbMonitor, ref mi))
        {
            return false;
        }

        if (DwmGetWindowAttribute(fg, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT fgRect, Marshal.SizeOf<RECT>()) != 0 &&
            !GetWindowRect(fg, out fgRect))
        {
            return false;
        }

        return IsWindowCoveringMonitor(fgRect, mi.rcMonitor);
    }

    internal static bool IsWindowCoveringMonitor(RECT winRect, RECT monitorRect) =>
        winRect.Left <= monitorRect.Left + 2 &&
        winRect.Top <= monitorRect.Top + 2 &&
        winRect.Right >= monitorRect.Right - 2 &&
        winRect.Bottom >= monitorRect.Bottom - 2;

    private static Geometry GetGeometry(DeviceKind kind) => kind switch
    {
        DeviceKind.Keyboard => KeyboardGeom,
        DeviceKind.Gamepad => GamepadGeom,
        DeviceKind.Headset => HeadsetGeom,
        DeviceKind.Mouse => MouseGeom,
        _ => GenericGeom
    };

    private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => Clicked?.Invoke();
    private void RefreshMenu_Click(object sender, RoutedEventArgs e) => RefreshRequested?.Invoke();
    private void DiagnosticsMenu_Click(object sender, RoutedEventArgs e) => DiagnosticsRequested?.Invoke();
    private void SettingsMenu_Click(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke();
    private void HideMenu_Click(object sender, RoutedEventArgs e) => HideRequested?.Invoke();
    private void ExitMenu_Click(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();
}
