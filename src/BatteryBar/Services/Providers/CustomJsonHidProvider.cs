using BatteryBar.Models;

namespace BatteryBar.Services.Providers;

/// <summary>
/// Reads battery from devices configured in devices.json (e.g. GameSir Nova 2 Lite FF7A)
/// and surfaces known passive/unsupported devices in diagnostics with helpful status notes.
/// Also supports Sony DualShock 4 / DualSense HID battery reports when connected via USB/BT.
/// </summary>
public sealed class CustomJsonHidProvider : IBatteryProvider
{
    private readonly DeviceDatabaseConfig _config;
    private readonly Dictionary<string, DeviceBatteryInfo> _cache = new(StringComparer.OrdinalIgnoreCase);

    public string Name => "Custom HID / Gamepad";

    public CustomJsonHidProvider(DeviceDatabaseConfig config)
    {
        _config = config;
    }

    public Task<IReadOnlyList<DeviceBatteryInfo>> PollAsync(CancellationToken ct)
    {
        return Task.Run<IReadOnlyList<DeviceBatteryInfo>>(() =>
        {
            var results = new List<DeviceBatteryInfo>();
            var matchedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var hidDevices = HidNative.EnumerateDevices();

            // 1. Custom JSON HID polling rules (e.g. GameSir Nova 2 Lite / T4N2, contributor devices)
            foreach (var rule in _config.CustomHidRules)
            {
                ct.ThrowIfCancellationRequested();

                var dev = hidDevices.FirstOrDefault(d =>
                    d.VendorId == rule.Vid &&
                    d.ProductId == rule.Pid &&
                    (rule.UsagePageValue == 0 || d.UsagePage == rule.UsagePageValue) &&
                    d.InputReportLength >= rule.ReportLength);

                if (dev is null)
                {
                    continue;
                }

                string key = $"CUSTOM:{rule.Vid:X4}:{rule.Pid:X4}";
                matchedKeys.Add(key);

                var info = PollCustomRule(key, rule, dev);
                if (info is not null)
                {
                    _cache[key] = info;
                    results.Add(info);
                }
                else if (_cache.TryGetValue(key, out var cached))
                {
                    results.Add(cached with { IsSleepingOrCached = true });
                }
            }

            // 2. Sony DualShock 4 / DualSense over USB or Bluetooth (also works if controller uses DS4 emulation)
            foreach (var dev in hidDevices.Where(d => d.VendorId == 0x054C && d.UsagePage == 0x0001 && d.Usage == 0x0005))
            {
                ct.ThrowIfCancellationRequested();
                var sony = TryReadSonyGamepad(dev);
                if (sony is not null)
                {
                    matchedKeys.Add(sony.DeviceId);
                    results.Add(sony);
                }
            }

            // 3. Known detected hardware that does not currently expose battery over 2.4G HID
            foreach (var known in _config.KnownUnsupportedOrPassive)
            {
                bool present = hidDevices.Any(d =>
                    d.VendorId == known.Vid &&
                    d.ProductId == known.Pid &&
                    (known.UsagePageValue == 0 || d.UsagePage == known.UsagePageValue));

                if (!present)
                {
                    continue;
                }

                string key = $"KNOWN:{known.Vid:X4}:{known.Pid:X4}";
                if (matchedKeys.Any(k => k.EndsWith($":{known.Vid:X4}:{known.Pid:X4}", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                var kind = Enum.TryParse<DeviceKind>(known.Kind, ignoreCase: true, out var parsedKind)
                    ? parsedKind
                    : DeviceKind.Other;

                results.Add(new DeviceBatteryInfo
                {
                    DeviceId = key,
                    DisplayName = known.Name,
                    Kind = kind,
                    Connection = ConnectionKind.Dongle24G,
                    ProviderName = Name,
                    Percentage = null,
                    IsBatterySupported = false,
                    VendorId = known.Vid,
                    ProductId = known.Pid,
                    StatusNote = known.Note,
                    LastUpdated = DateTimeOffset.UtcNow
                });
            }

            return results;
        }, ct);
    }

    private DeviceBatteryInfo? PollCustomRule(string key, CustomHidRuleEntry rule, HidDeviceDescriptor dev)
    {
        using var handle = HidNative.OpenOverlapped(dev.DevicePath, writeAccess: true);
        if (handle.IsInvalid)
        {
            return null;
        }

        HidNative.DrainInput(handle, rule.ReportLength, maxPackets: 6);
        var query = rule.ParseBytes(rule.QueryHex, rule.ReportLength);
        if (!HidNative.WriteOverlapped(handle, query, timeoutMs: 400))
        {
            return null;
        }

        var prefix = rule.ParsePrefix();
        for (int i = 0; i < 6; i++)
        {
            var resp = HidNative.ReadOverlapped(handle, rule.ReportLength, timeoutMs: 300);
            if (resp is null || resp.Length <= rule.BatteryByteIndex)
            {
                break;
            }

            if (prefix.Length > 0 && !resp.AsSpan(0, Math.Min(prefix.Length, resp.Length)).SequenceEqual(prefix))
            {
                continue;
            }

            int rawVal = resp[rule.BatteryByteIndex];
            bool isCharging = rule.ChargingSentinelValue.HasValue && rawVal == rule.ChargingSentinelValue.Value;
            if (!isCharging && rule.ChargingByteIndex.HasValue && rule.ChargingByteIndex.Value < resp.Length)
            {
                isCharging = resp[rule.ChargingByteIndex.Value] != 0;
            }

            int? pct = isCharging && rawVal == rule.ChargingSentinelValue
                ? (_cache.TryGetValue(key, out var prev) ? prev.Percentage : 100)
                : Math.Clamp(rawVal, 0, 100);

            var kind = Enum.TryParse<DeviceKind>(rule.Kind, ignoreCase: true, out var parsedKind)
                ? parsedKind
                : DeviceKind.Other;

            return new DeviceBatteryInfo
            {
                DeviceId = key,
                DisplayName = rule.Name,
                Kind = kind,
                Connection = ConnectionKind.Dongle24G,
                ProviderName = Name,
                Percentage = pct,
                IsCharging = isCharging,
                VendorId = dev.VendorId,
                ProductId = dev.ProductId,
                StatusNote = isCharging ? "Şarj oluyor" : "HID JSON Kuralı",
                LastUpdated = DateTimeOffset.UtcNow
            };
        }

        return null;
    }

    private DeviceBatteryInfo? TryReadSonyGamepad(HidDeviceDescriptor dev)
    {
        // DualShock 4 (0x05C4, 0x09CC) / DualSense (0x0CE6, 0x0DF2)
        if (dev.ProductId is not (0x05C4 or 0x09CC or 0x0CE6 or 0x0DF2))
        {
            return null;
        }

        using var handle = HidNative.OpenOverlapped(dev.DevicePath, writeAccess: false);
        if (handle.IsInvalid)
        {
            return null;
        }

        var packet = HidNative.ReadOverlapped(handle, Math.Max((int)dev.InputReportLength, 64), timeoutMs: 150);
        if (packet is null || packet.Length < 55)
        {
            return null;
        }

        bool isDualSense = dev.ProductId is 0x0CE6 or 0x0DF2;
        bool isBt = packet.Length > 64;
        int pct;
        bool charging;

        if (isDualSense)
        {
            int idx = isBt ? 54 : 53;
            byte b = packet[idx];
            int level = b & 0x0F;
            int status = (b >> 4) & 0x0F;
            charging = status == 1;
            pct = status == 2 ? 100 : Math.Clamp(level * 10 + 5, 0, 100);
        }
        else
        {
            int idx = isBt ? 32 : 30;
            byte b = packet[idx];
            charging = (b & 0x10) != 0;
            int raw = b & 0x0F;
            pct = charging ? Math.Clamp(raw * 10, 0, 100) : Math.Clamp(raw * 10 + 5, 0, 100);
        }

        return new DeviceBatteryInfo
        {
            DeviceId = $"SONY:{dev.ProductId:X4}",
            DisplayName = string.IsNullOrWhiteSpace(dev.Product) ? "PlayStation Controller" : dev.Product,
            Kind = DeviceKind.Gamepad,
            Connection = isBt ? ConnectionKind.Bluetooth : ConnectionKind.Wired,
            ProviderName = Name,
            Percentage = pct,
            IsCharging = charging,
            VendorId = dev.VendorId,
            ProductId = dev.ProductId,
            StatusNote = isBt ? "Bluetooth HID" : "USB HID",
            LastUpdated = DateTimeOffset.UtcNow
        };
    }
}
