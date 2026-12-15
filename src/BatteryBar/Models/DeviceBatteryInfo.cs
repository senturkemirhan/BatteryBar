namespace BatteryBar.Models;

public enum DeviceKind
{
    Mouse,
    Keyboard,
    Gamepad,
    Headset,
    Other
}

public enum ConnectionKind
{
    Dongle24G,
    Bluetooth,
    Wired,
    XInput,
    Unknown
}

public sealed record DeviceBatteryInfo
{
    public required string DeviceId { get; init; }
    public required string DisplayName { get; init; }
    public required DeviceKind Kind { get; init; }
    public required ConnectionKind Connection { get; init; }
    public required string ProviderName { get; init; }

    /// <summary>
    /// Estimated or exact battery percentage (0-100), or null if unsupported/unavailable.
    /// </summary>
    public int? Percentage { get; init; }

    /// <summary>
    /// Raw firmware-reported percentage (e.g. 5%-stepped value on CompX mice), if separate from Percentage.
    /// </summary>
    public int? FirmwarePercentage { get; init; }

    /// <summary>
    /// Raw battery cell voltage in millivolts (mV), when provided by hardware.
    /// </summary>
    public int? VoltageMv { get; init; }

    public bool IsCharging { get; init; }
    public bool IsSleepingOrCached { get; init; }
    public bool IsBatterySupported { get; init; } = true;

    public ushort VendorId { get; init; }
    public ushort ProductId { get; init; }
    public string? StatusNote { get; init; }
    public DateTimeOffset LastUpdated { get; init; } = DateTimeOffset.UtcNow;
}
