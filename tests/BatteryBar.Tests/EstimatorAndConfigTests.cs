using BatteryBar.Models;
using BatteryBar.Services;
using BatteryBar.Services.Providers;
using BatteryBar.UI;
using Xunit;

namespace BatteryBar.Tests;

public class EstimatorAndConfigTests
{
    [Fact]
    public void LiPoEstimator_ProducesIntermediateOnePercentSteps()
    {
        var est = new LiPoVoltageEstimator();

        int pct4034 = est.EstimatePercentage("mouse_a", 4034, isCharging: false, firmwarePct: 80);
        est.ResetDevice("mouse_a");
        int pct4026 = est.EstimatePercentage("mouse_a", 4026, isCharging: false, firmwarePct: 80);
        est.ResetDevice("mouse_a");
        int pct4018 = est.EstimatePercentage("mouse_a", 4018, isCharging: false, firmwarePct: 80);

        Assert.InRange(pct4034, 80, 84);
        Assert.Equal(pct4034 - 1, pct4026);
        Assert.Equal(pct4026 - 1, pct4018);
    }

    [Fact]
    public void LiPoEstimator_ClampsBoundsAndHandlesFullCharge()
    {
        var est = new LiPoVoltageEstimator();
        Assert.Equal(100, est.EstimatePercentage("m1", 4250, isCharging: false, firmwarePct: 100));
        Assert.Equal(0, est.EstimatePercentage("m2", 3100, isCharging: false, firmwarePct: 0));
    }

    [Fact]
    public void CustomHidRule_ParsesQueryBytesCorrectly()
    {
        var rule = new CustomHidRuleEntry
        {
            QueryHex = "00 01 01",
            ExpectedPrefixHex = "00 01"
        };

        var bytes = rule.ParseBytes(rule.QueryHex, 65);
        Assert.Equal(65, bytes.Length);
        Assert.Equal(0x00, bytes[0]);
        Assert.Equal(0x01, bytes[1]);
        Assert.Equal(0x01, bytes[2]);
        Assert.Equal(new byte[] { 0x00, 0x01 }, rule.ParsePrefix());
    }

    [Fact]
    public void InferKind_RecognizesShortKeyboardNames()
    {
        Assert.Equal(DeviceKind.Keyboard, WindowsPnpBatteryProvider.InferKind("", "BT5.0 KB"));
        Assert.Equal(DeviceKind.Mouse, WindowsPnpBatteryProvider.InferKind("", "VXE Dragonfly R1"));
        Assert.Equal(DeviceKind.Gamepad, WindowsPnpBatteryProvider.InferKind("", "GameSir Nova Lite"));
    }

    [Fact]
    public void DeduplicateDevices_MergesPnpAndBleEntriesWithAlias()
    {
        var config = new DeviceDatabaseConfig
        {
            BluetoothAliases = new(StringComparer.OrdinalIgnoreCase) { ["BT5.0 KB"] = "Hawk H255 (BT5.0 KB)" }
        };

        var raw = new[]
        {
            new DeviceBatteryInfo
            {
                DeviceId = "PNP:1", DisplayName = "BT5.0 KB", Kind = DeviceKind.Keyboard,
                Connection = ConnectionKind.Bluetooth, ProviderName = "Windows PnP / Bluetooth", Percentage = 60
            },
            new DeviceBatteryInfo
            {
                DeviceId = "BLE:1", DisplayName = "BT5.0 KB", Kind = DeviceKind.Keyboard,
                Connection = ConnectionKind.Bluetooth, ProviderName = "BLE GATT (0x180F)", Percentage = 60
            }
        };

        var merged = BatteryCoordinator.DeduplicateDevices(raw, config);
        Assert.Single(merged);
        Assert.Equal("Hawk H255 (BT5.0 KB)", merged[0].DisplayName);
        Assert.Equal("BLE GATT (0x180F)", merged[0].ProviderName);
    }

    [Fact]
    public void AppSettings_ClonePreservesVisualSettings()
    {
        var original = new AppSettings
        {
            BoxBackgroundOpacityPercent = 0,
            BoxBorderOpacityPercent = 25,
            BoxCornerRadius = 10,
            BoxSpacingPx = 12,
            BoxColorPreset = "Light"
        };

        var copy = original.Clone();
        copy.BoxBackgroundOpacityPercent = 80;

        Assert.Equal(0, original.BoxBackgroundOpacityPercent);
        Assert.Equal(25, copy.BoxBorderOpacityPercent);
        Assert.Equal(10, copy.BoxCornerRadius);
        Assert.Equal(12, copy.BoxSpacingPx);
        Assert.Equal("Light", copy.BoxColorPreset);
    }

    [Fact]
    public void EmbeddedBatteryIcon_LoadsCleanly()
    {
        var img = TrayIconManager.LoadWpfIcon();
        Assert.NotNull(img);
    }

    [Fact]
    public void FilterVisibleDevices_HidesDisconnectedOrNullSupportedDevices()
    {
        var devices = new[]
        {
            new DeviceBatteryInfo
            {
                DeviceId = "M1", DisplayName = "VXE", Kind = DeviceKind.Mouse,
                Connection = ConnectionKind.Dongle24G, ProviderName = "CompX",
                IsBatterySupported = true, Percentage = null
            },
            new DeviceBatteryInfo
            {
                DeviceId = "K1", DisplayName = "Hawk", Kind = DeviceKind.Keyboard,
                Connection = ConnectionKind.Dongle24G, ProviderName = "Custom",
                IsBatterySupported = false, Percentage = null
            }
        };

        var hiddenAll = TaskbarOverlayWindow.FilterVisibleDevices(devices, new AppSettings { ShowUnsupportedOnTaskbar = false });
        Assert.Empty(hiddenAll);

        var showUnsupportedOnly = TaskbarOverlayWindow.FilterVisibleDevices(devices, new AppSettings { ShowUnsupportedOnTaskbar = true });
        Assert.Single(showUnsupportedOnly);
        Assert.Equal("K1", showUnsupportedOnly[0].DeviceId);
    }

    [Fact]
    public void RealtekMchose_BuildsQueryAndDecodesInvertedFeatureReport()
    {
        var query = RealtekMchoseProvider.BuildFeatureQuery(65);
        Assert.Equal(65, query.Length);
        Assert.Equal(0x11, query[0]);
        Assert.Equal(0xF9, query[1]);
        Assert.All(query.Skip(2), b => Assert.Equal(0xFF, b));

        // Decoded bytes 1..11: 01 00 62 47 00 00 00 06 09 50 01 (80%, charging)
        var raw = new byte[65];
        raw[0] = 0x11;
        byte[] plain = [0x01, 0x00, 0x62, 0x47, 0x00, 0x00, 0x00, 0x06, 0x09, 0x50, 0x01];
        for (int i = 0; i < plain.Length; i++)
        {
            raw[i + 1] = (byte)(plain[i] ^ 0xFF);
        }

        var parsed = RealtekMchoseProvider.ParseFeatureResponse(raw);
        Assert.NotNull(parsed);
        Assert.Equal(80, parsed!.Value.Percentage);
        Assert.True(parsed.Value.IsCharging);

        // Zeroed sleep response returns null
        var sleeping = new byte[65];
        sleeping[0] = 0x11;
        sleeping[8] = 0x06 ^ 0xFF;
        sleeping[9] = 0x00 ^ 0xFF;
        sleeping[10] = 0x00 ^ 0xFF;
        Assert.Null(RealtekMchoseProvider.ParseFeatureResponse(sleeping));
    }

    [Fact]
    public void FullscreenDetection_DistinguishesMaximizedFromBorderlessFullscreen()
    {
        var monitor = new TaskbarOverlayWindow.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
        var normalMaximized = new TaskbarOverlayWindow.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1020 };
        var borderlessGame = new TaskbarOverlayWindow.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
        var windowed = new TaskbarOverlayWindow.RECT { Left = 100, Top = 80, Right = 1380, Bottom = 800 };

        Assert.False(TaskbarOverlayWindow.IsWindowCoveringMonitor(normalMaximized, monitor));
        Assert.False(TaskbarOverlayWindow.IsWindowCoveringMonitor(windowed, monitor));
        Assert.True(TaskbarOverlayWindow.IsWindowCoveringMonitor(borderlessGame, monitor));
    }
}
