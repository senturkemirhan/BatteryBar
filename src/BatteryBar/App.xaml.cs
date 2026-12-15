using System.IO;
using System.Windows;
using BatteryBar.Models;
using BatteryBar.Services;
using BatteryBar.Services.Providers;
using BatteryBar.UI;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;

namespace BatteryBar;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private AppSettings _settings = new();
    private BatteryCoordinator? _coordinator;
    private TrayIconManager? _trayManager;
    private TaskbarOverlayWindow? _overlayWindow;
    private FlyoutPopupWindow? _flyoutWindow;
    private DiagnosticWindow? _diagnosticWindow;
    private SettingsWindow? _settingsWindow;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            LogCrash(args.Exception);
            MessageBox.Show($"BatteryBar bir hatayla karşılaştı:\n{args.Exception.Message}", "BatteryBar", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
            Shutdown(1);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                LogCrash(ex);
            }
        };

        _settings = SettingsService.Load();
        var deviceDb = DeviceDatabaseConfig.LoadDefault();
        var estimator = new LiPoVoltageEstimator();

        IBatteryProvider[] providers =
        [
            new CompxHidProvider(deviceDb, estimator, () => _settings),
            new RealtekMchoseProvider(deviceDb),
            new WindowsPnpBatteryProvider(),
            new BleGattBatteryProvider(),
            new CustomJsonHidProvider(deviceDb)
        ];

        _coordinator = new BatteryCoordinator(providers, deviceDb);

        if (e.Args.Any(a => a.Equals("--ble-dump", StringComparison.OrdinalIgnoreCase)))
        {
            try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { }
            Console.WriteLine(await HidDiagnosticService.DumpBleGattAsync(CancellationToken.None));
            Shutdown(0);
            return;
        }

        if (e.Args.Any(a => a.Equals("--probe", StringComparison.OrdinalIgnoreCase)))
        {
            try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { }
            await _coordinator.RefreshNowAsync(_settings);
            foreach (var d in _coordinator.CurrentDevices)
            {
                Console.WriteLine($"{d.Kind,-8} | {d.Connection,-9} | {d.DisplayName,-30} | {(d.Percentage.HasValue ? d.Percentage + "%" : "N/A"),-5} | {d.StatusNote}");
            }
            Shutdown(0);
            return;
        }

        _singleInstanceMutex = new Mutex(true, "BatteryBar_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        _trayManager = new TrayIconManager();
        _overlayWindow = new TaskbarOverlayWindow();
        _overlayWindow.Configure(() => _settings);
        _flyoutWindow = new FlyoutPopupWindow();

        WireEvents();
        ApplyUiVisibility();

        _coordinator.Start(() => _settings);
    }

    private void WireEvents()
    {
        if (_coordinator is null || _trayManager is null || _overlayWindow is null || _flyoutWindow is null)
        {
            return;
        }

        _coordinator.DevicesUpdated += devices =>
        {
            Dispatcher.Invoke(() =>
            {
                _trayManager.UpdateDevices(devices, _settings.ShowTaskbarOverlay);
                _overlayWindow.UpdateDevices(devices, _settings);
                _flyoutWindow.UpdateDevices(devices);
            });
        };

        _coordinator.LowBatteryReached += dev =>
        {
            Dispatcher.Invoke(() => _trayManager.ShowLowBatteryBalloon(dev));
        };

        _trayManager.LeftClicked += ToggleFlyout;
        _overlayWindow.Clicked += ToggleFlyout;

        _trayManager.RefreshRequested += TriggerManualRefresh;
        _overlayWindow.RefreshRequested += TriggerManualRefresh;
        _flyoutWindow.RefreshRequested += TriggerManualRefresh;

        _trayManager.ToggleOverlayRequested += () =>
        {
            _settings.ShowTaskbarOverlay = !_settings.ShowTaskbarOverlay;
            if (!_settings.ShowTaskbarOverlay && !_settings.ShowTrayIcon)
            {
                _settings.ShowTrayIcon = true;
            }
            SettingsService.Save(_settings);
            ApplyUiVisibility();
        };

        _overlayWindow.HideRequested += () =>
        {
            _settings.ShowTaskbarOverlay = false;
            _settings.ShowTrayIcon = true;
            SettingsService.Save(_settings);
            ApplyUiVisibility();
        };

        _trayManager.OpenDiagnosticsRequested += ShowDiagnostics;
        _overlayWindow.DiagnosticsRequested += ShowDiagnostics;
        _flyoutWindow.DiagnosticsRequested += ShowDiagnostics;

        _trayManager.OpenSettingsRequested += ShowSettings;
        _overlayWindow.SettingsRequested += ShowSettings;
        _flyoutWindow.SettingsRequested += ShowSettings;

        _trayManager.ExitRequested += ShutdownApp;
        _overlayWindow.ExitRequested += ShutdownApp;
    }

    private void ToggleFlyout()
    {
        if (_flyoutWindow is null || _coordinator is null) return;
        if (_flyoutWindow.IsVisible)
        {
            _flyoutWindow.Hide();
            return;
        }
        _flyoutWindow.UpdateDevices(_coordinator.CurrentDevices);
        _flyoutWindow.ShowNearBottomRight();
    }

    private void TriggerManualRefresh()
    {
        if (_coordinator is null) return;
        _ = _coordinator.RefreshNowAsync(_settings);
    }

    private void ShowDiagnostics()
    {
        if (_diagnosticWindow is { IsVisible: true })
        {
            _diagnosticWindow.Activate();
            return;
        }
        _diagnosticWindow = new DiagnosticWindow();
        _diagnosticWindow.Show();
    }

    private void ShowSettings()
    {
        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(
            _settings,
            preview =>
            {
                _settings = preview;
                _overlayWindow?.SetOverlayEnabled(preview.ShowTaskbarOverlay);
                if (_coordinator is not null)
                {
                    _overlayWindow?.UpdateDevices(_coordinator.CurrentDevices, preview);
                }
            },
            updated =>
            {
                _settings = updated;
                if (!_settings.ShowTaskbarOverlay && !_settings.ShowTrayIcon)
                {
                    _settings.ShowTrayIcon = true;
                    SettingsService.Save(_settings);
                }
                ApplyUiVisibility();
                if (_coordinator is not null)
                {
                    _overlayWindow?.UpdateDevices(_coordinator.CurrentDevices, _settings);
                }
                TriggerManualRefresh();
            });
        _settingsWindow.Show();
    }

    private void ApplyUiVisibility()
    {
        _trayManager?.SetVisible(_settings.ShowTrayIcon, _settings.ShowTaskbarOverlay);
        _overlayWindow?.SetOverlayEnabled(_settings.ShowTaskbarOverlay);
    }

    private static void LogCrash(Exception ex)
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BatteryBar");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "crash.log"), $"[{DateTimeOffset.Now:O}] {ex}\r\n\r\n");
        }
        catch
        {
            // Ignore logging failures.
        }
    }

    private void ShutdownApp()
    {
        _coordinator?.Dispose();
        _trayManager?.Dispose();
        _overlayWindow?.Close();
        _flyoutWindow?.Close();
        _diagnosticWindow?.Close();
        _settingsWindow?.Close();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }
}
