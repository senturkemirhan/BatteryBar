using BatteryBar.Models;

namespace BatteryBar.Services.Providers;

/// <summary>
/// Reads battery percentage and charging status from Realtek / MCHOSE wireless mice
/// (e.g. MCHOSE A5 Ultra / G3 8K, VID 0x0BDA PID 0x4762) using 65-byte HID Feature Report 0x11.
/// </summary>
public sealed class RealtekMchoseProvider : IBatteryProvider
{
    private readonly DeviceDatabaseConfig _config;
    private readonly Dictionary<string, DeviceBatteryInfo> _cache = new(StringComparer.OrdinalIgnoreCase);

    public string Name => "Realtek / MCHOSE HID";

    public RealtekMchoseProvider(DeviceDatabaseConfig config)
    {
        _config = config;
    }

    public async Task<IReadOnlyList<DeviceBatteryInfo>> PollAsync(CancellationToken ct)
    {
        var results = new List<DeviceBatteryInfo>();
        var activeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hidDevices = await Task.Run(HidNative.EnumerateDevices, ct);

        foreach (var entry in _config.RealtekMchoseDevices)
        {
            ct.ThrowIfCancellationRequested();

            var dev = hidDevices.FirstOrDefault(d =>
                d.VendorId == entry.Vid &&
                d.ProductId == entry.Pid &&
                (entry.UsagePageValue == 0 || d.UsagePage == entry.UsagePageValue) &&
                d.FeatureReportLength >= 20);

            if (dev is null)
            {
                continue;
            }

            string key = $"REALTEK:{entry.Vid:X4}:{entry.Pid:X4}";
            activeKeys.Add(key);

            var info = await QueryDeviceAsync(key, entry, dev, ct);
            if (info is not null)
            {
                _cache[key] = info;
                results.Add(info);
            }
            else if (_cache.TryGetValue(key, out var cached))
            {
                results.Add(cached with
                {
                    IsSleepingOrCached = true,
                    StatusNote = "Uyku modunda (son okunan değer)"
                });
            }
        }

        foreach (var staleKey in _cache.Keys.Where(k => !activeKeys.Contains(k)).ToList())
        {
            _cache.Remove(staleKey);
        }

        return results;
    }

    private async Task<DeviceBatteryInfo?> QueryDeviceAsync(
        string key,
        RealtekMchoseEntry entry,
        HidDeviceDescriptor dev,
        CancellationToken ct)
    {
        using var handle = OpenFeatureHandle(dev.DevicePath);
        if (handle.IsInvalid)
        {
            return null;
        }

        int reportLen = Math.Max((int)dev.FeatureReportLength, 20);
        var query = BuildFeatureQuery(reportLen);

        if (!HidNative.TrySetFeatureReport(handle, query))
        {
            return null;
        }

        await Task.Delay(120, ct);

        if (!HidNative.TryGetFeatureReport(handle, reportId: 0x11, reportLen, out var raw))
        {
            return null;
        }

        var parsed = ParseFeatureResponse(raw);
        if (parsed is null)
        {
            return null;
        }

        var (pct, isCharging) = parsed.Value;
        var kind = Enum.TryParse<DeviceKind>(entry.Kind, ignoreCase: true, out var parsedKind)
            ? parsedKind
            : DeviceKind.Mouse;

        string displayName = !string.IsNullOrWhiteSpace(dev.Product) && !dev.Product.StartsWith("RealTek", StringComparison.OrdinalIgnoreCase)
            ? dev.Product
            : (!string.IsNullOrWhiteSpace(entry.Name) ? entry.Name : $"MCHOSE {entry.Vid:X4}:{entry.Pid:X4}");

        if (dev.Product.Contains("A5 ultra", StringComparison.OrdinalIgnoreCase))
        {
            displayName = "MCHOSE A5 Ultra";
        }

        return new DeviceBatteryInfo
        {
            DeviceId = key,
            DisplayName = displayName,
            Kind = kind,
            Connection = ConnectionKind.Dongle24G,
            ProviderName = Name,
            Percentage = pct,
            IsCharging = isCharging,
            VendorId = dev.VendorId,
            ProductId = dev.ProductId,
            StatusNote = isCharging ? "Realtek 0xFF01 • Şarj oluyor" : "Realtek 0xFF01",
            LastUpdated = DateTimeOffset.UtcNow
        };
    }

    internal static byte[] BuildFeatureQuery(int length)
    {
        var buf = new byte[length];
        buf[0] = 0x11;
        buf[1] = 0xF9; // 0x06 ^ 0xFF
        for (int i = 2; i < length; i++)
        {
            buf[i] = 0xFF; // 0x00 ^ 0xFF
        }
        return buf;
    }

    internal static (int Percentage, bool IsCharging)? ParseFeatureResponse(byte[] raw)
    {
        if (raw.Length < 12 || raw[0] != 0x11)
        {
            return null;
        }

        // Standard MCHOSE/Realtek feature payload is XOR 0xFF obfuscated starting at byte 1.
        bool isInverted = (raw[8] ^ 0xFF) == 0x06;
        bool isPlain = !isInverted && raw[8] == 0x06;
        if (!isInverted && !isPlain)
        {
            return null;
        }

        byte GetByte(int idx) => isInverted ? (byte)(raw[idx] ^ 0xFF) : raw[idx];

        byte flags = GetByte(9);
        int pct = GetByte(10);
        byte chg = GetByte(11);

        if (pct == 0 && flags == 0)
        {
            return null;
        }

        if (pct < 0 || pct > 100)
        {
            return null;
        }

        bool isCharging = chg is 1 or 2;
        return (pct, isCharging);
    }

    private static Microsoft.Win32.SafeHandles.SafeFileHandle OpenFeatureHandle(string path)
    {
        var rw = HidNative.OpenOverlapped(path, writeAccess: true);
        return !rw.IsInvalid ? rw : HidNative.OpenOverlapped(path, writeAccess: false);
    }
}
