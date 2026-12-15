using BatteryBar.Models;

namespace BatteryBar.Services.Providers;

/// <summary>
/// Reads battery percentage, charging flag, and raw millivolt cell voltage
/// from CompX / Nordic wireless mouse receivers (e.g. VXE Dragonfly R1, ATK, VGN).
/// Uses raw millivolts via LiPoVoltageEstimator to provide 1% precision instead of 5% steps.
/// </summary>
public sealed class CompxHidProvider : IBatteryProvider
{
    private readonly DeviceDatabaseConfig _config;
    private readonly LiPoVoltageEstimator _estimator;
    private readonly Func<AppSettings> _getSettings;
    private readonly Dictionary<string, DeviceBatteryInfo> _cache = new(StringComparer.OrdinalIgnoreCase);

    public string Name => "CompX HID";

    public CompxHidProvider(DeviceDatabaseConfig config, LiPoVoltageEstimator estimator, Func<AppSettings> getSettings)
    {
        _config = config;
        _estimator = estimator;
        _getSettings = getSettings;
    }

    public Task<IReadOnlyList<DeviceBatteryInfo>> PollAsync(CancellationToken ct)
    {
        return Task.Run<IReadOnlyList<DeviceBatteryInfo>>(() =>
        {
            var results = new List<DeviceBatteryInfo>();
            var activeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var hidDevices = HidNative.EnumerateDevices();

            foreach (var entry in _config.CompxDevices)
            {
                ct.ThrowIfCancellationRequested();

                var dev = hidDevices.FirstOrDefault(d =>
                    d.VendorId == entry.Vid &&
                    d.ProductId == entry.Pid &&
                    d.UsagePage == entry.UsagePageValue &&
                    d.InputReportLength >= entry.ReportLength &&
                    d.OutputReportLength >= entry.ReportLength);

                if (dev is null)
                {
                    continue;
                }

                string key = $"COMPX:{entry.Vid:X4}:{entry.Pid:X4}";
                activeKeys.Add(key);

                var info = QuerySingleDevice(key, entry, dev);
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
                        StatusNote = cached.VoltageMv.HasValue
                            ? $"{cached.VoltageMv} mV (FW: %{cached.FirmwarePercentage}) • Uyku"
                            : "Uyku modunda (son okunan değer)"
                    });
                }
                else
                {
                    var kind = Enum.TryParse<DeviceKind>(entry.Kind, ignoreCase: true, out var parsedKind)
                        ? parsedKind
                        : DeviceKind.Mouse;
                    results.Add(new DeviceBatteryInfo
                    {
                        DeviceId = key,
                        DisplayName = !string.IsNullOrWhiteSpace(entry.Name) ? entry.Name : dev.Product,
                        Kind = kind,
                        Connection = ConnectionKind.Dongle24G,
                        ProviderName = Name,
                        Percentage = null,
                        IsSleepingOrCached = true,
                        IsBatterySupported = true,
                        VendorId = dev.VendorId,
                        ProductId = dev.ProductId,
                        StatusNote = "Alıcı bağlı — fare uyku modunda",
                        LastUpdated = DateTimeOffset.UtcNow
                    });
                }
            }

            foreach (var staleKey in _cache.Keys.Where(k => !activeKeys.Contains(k)).ToList())
            {
                _cache.Remove(staleKey);
                _estimator.ResetDevice(staleKey);
            }

            return results;
        }, ct);
    }

    private DeviceBatteryInfo? QuerySingleDevice(string key, CompxDeviceEntry entry, HidDeviceDescriptor dev)
    {
        using var handle = HidNative.OpenOverlapped(dev.DevicePath, writeAccess: true);
        if (handle.IsInvalid)
        {
            return null;
        }

        HidNative.DrainInput(handle, entry.ReportLength, maxPackets: 8);

        var cmd = BuildCommand(entry.ReportIdValue, command: 0x04, length: entry.ReportLength);
        if (!HidNative.WriteOverlapped(handle, cmd, timeoutMs: 400))
        {
            return null;
        }

        for (int attempt = 0; attempt < 5; attempt++)
        {
            var resp = HidNative.ReadOverlapped(handle, entry.ReportLength, timeoutMs: 350);
            if (resp is null)
            {
                break;
            }

            if (resp.Length < 10 || resp[0] != entry.ReportIdValue || resp[1] != 0x04)
            {
                continue;
            }

            if (!VerifyChecksum(resp))
            {
                continue;
            }

            // resp[2] == 0x01 means the dongle could not reach the sleeping mouse.
            if (resp[2] != 0x00)
            {
                return null;
            }

            int fwPct = Math.Clamp((int)resp[6], 0, 100);
            bool isCharging = resp[7] != 0;
            int voltageMv = (resp[8] << 8) | resp[9];

            bool use1Pct = _getSettings().Use1PercentVoltageEstimation && entry.UseVoltageFor1Percent;
            int finalPct = use1Pct && voltageMv is >= 2800 and <= 4450
                ? _estimator.EstimatePercentage(key, voltageMv, isCharging, fwPct)
                : fwPct;

            var kind = Enum.TryParse<DeviceKind>(entry.Kind, ignoreCase: true, out var parsedKind)
                ? parsedKind
                : DeviceKind.Mouse;

            string displayName = !string.IsNullOrWhiteSpace(entry.Name)
                ? entry.Name
                : (!string.IsNullOrWhiteSpace(dev.Product) ? dev.Product : $"CompX {entry.Vid:X4}:{entry.Pid:X4}");

            return new DeviceBatteryInfo
            {
                DeviceId = key,
                DisplayName = displayName,
                Kind = kind,
                Connection = ConnectionKind.Dongle24G,
                ProviderName = Name,
                Percentage = finalPct,
                FirmwarePercentage = fwPct,
                VoltageMv = voltageMv > 0 ? voltageMv : null,
                IsCharging = isCharging,
                IsSleepingOrCached = false,
                VendorId = dev.VendorId,
                ProductId = dev.ProductId,
                StatusNote = voltageMv > 0 ? $"{voltageMv} mV (FW: {fwPct}%)" : $"FW: {fwPct}%",
                LastUpdated = DateTimeOffset.UtcNow
            };
        }

        return null;
    }

    private static byte[] BuildCommand(byte reportId, byte command, int length)
    {
        var buf = new byte[length];
        buf[0] = reportId;
        buf[1] = command;
        int sum = 0;
        for (int i = 0; i < length - 1; i++)
        {
            sum += buf[i];
        }
        buf[length - 1] = (byte)((0x55 - (sum & 0xFF)) & 0xFF);
        return buf;
    }

    private static bool VerifyChecksum(byte[] packet)
    {
        int sum = 0;
        for (int i = 0; i < packet.Length; i++)
        {
            sum += packet[i];
        }
        return (sum & 0xFF) == 0x55;
    }
}
