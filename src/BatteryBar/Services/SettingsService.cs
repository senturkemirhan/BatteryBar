using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace BatteryBar.Services;

public sealed class AppSettings
{
    public bool ShowTaskbarOverlay { get; set; } = true;
    public bool ShowTrayIcon { get; set; } = true;
    public bool Use1PercentVoltageEstimation { get; set; } = true;
    public int PollIntervalSeconds { get; set; } = 15;
    public int LowBatteryThreshold { get; set; } = 15;
    public bool NotifyLowBattery { get; set; } = true;
    public int OverlayGapPx { get; set; } = 10;
    public int OverlayManualOffsetX { get; set; } = 0;
    public bool ShowUnsupportedOnTaskbar { get; set; } = false;

    // Per-device taskbar box appearance
    public string BoxColorPreset { get; set; } = "Dark"; // Dark, Black, Light
    public int BoxBackgroundOpacityPercent { get; set; } = 52;
    public int BoxBorderOpacityPercent { get; set; } = 16;
    public int BoxCornerRadius { get; set; } = 6;
    public int BoxSpacingPx { get; set; } = 6;
    public int BoxPaddingHorizontal { get; set; } = 8;
    public int BoxPaddingVertical { get; set; } = 4;
    public double OverlayFontSize { get; set; } = 12.5;

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}

public static class SettingsService
{
    private const string RunRegistryKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "BatteryBar";

    private static string SettingsDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName);

    private static string SettingsPath => Path.Combine(SettingsDir, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            }
        }
        catch
        {
            // Fall back to defaults on corrupted file.
        }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        Directory.CreateDirectory(SettingsDir);
        var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(SettingsPath, json);
    }

    public static bool IsAutoStartEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, writable: false);
        return key?.GetValue(AppName) is string val && !string.IsNullOrWhiteSpace(val);
    }

    public static void SetAutoStart(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, writable: true);
        if (key is null)
        {
            return;
        }

        if (enabled)
        {
            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath))
            {
                key.SetValue(AppName, $"\"{exePath}\"");
            }
        }
        else
        {
            key.DeleteValue(AppName, throwOnMissingValue: false);
        }
    }
}
