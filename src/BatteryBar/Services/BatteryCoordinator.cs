using BatteryBar.Models;

namespace BatteryBar.Services;

public sealed class BatteryCoordinator : IDisposable
{
    private readonly IReadOnlyList<IBatteryProvider> _providers;
    private readonly DeviceDatabaseConfig? _config;
    private readonly SemaphoreSlim _pollLock = new(1, 1);
    private readonly HashSet<string> _notifiedLowIds = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _loopCts;

    public IReadOnlyList<DeviceBatteryInfo> CurrentDevices { get; private set; } = [];
    public event Action<IReadOnlyList<DeviceBatteryInfo>>? DevicesUpdated;
    public event Action<DeviceBatteryInfo>? LowBatteryReached;

    public BatteryCoordinator(IEnumerable<IBatteryProvider> providers, DeviceDatabaseConfig? config = null)
    {
        _providers = providers.ToList();
        _config = config;
    }

    public void Start(Func<AppSettings> getSettings)
    {
        Stop();
        _loopCts = new CancellationTokenSource();
        var ct = _loopCts.Token;

        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                var settings = getSettings();
                await RefreshNowAsync(settings, ct);

                // While waiting for a sleeping wireless mouse's first reading, poll every 3s.
                bool awaitingFirstReading = CurrentDevices.Any(d => d.IsBatterySupported && d.Percentage is null);
                int delaySec = awaitingFirstReading ? 3 : Math.Clamp(settings.PollIntervalSeconds, 5, 300);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(delaySec), ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }, ct);
    }

    public void Stop()
    {
        _loopCts?.Cancel();
        _loopCts?.Dispose();
        _loopCts = null;
    }

    public async Task RefreshNowAsync(AppSettings settings, CancellationToken ct = default)
    {
        if (!await _pollLock.WaitAsync(0, ct))
        {
            return;
        }

        try
        {
            var tasks = _providers.Select(async p =>
            {
                try
                {
                    return await p.PollAsync(ct);
                }
                catch
                {
                    return Array.Empty<DeviceBatteryInfo>();
                }
            });

            var allBatches = await Task.WhenAll(tasks);
            var merged = DeduplicateDevices(allBatches.SelectMany(x => x), _config)
                .OrderByDescending(d => d.IsBatterySupported)
                .ThenBy(d => d.Kind)
                .ThenBy(d => d.DisplayName)
                .ToList();

            CurrentDevices = merged;
            DevicesUpdated?.Invoke(merged);

            if (settings.NotifyLowBattery)
            {
                foreach (var dev in merged)
                {
                    if (!dev.IsBatterySupported || dev.Percentage is null || dev.IsCharging)
                    {
                        continue;
                    }

                    if (dev.Percentage <= settings.LowBatteryThreshold)
                    {
                        if (_notifiedLowIds.Add(dev.DeviceId))
                        {
                            LowBatteryReached?.Invoke(dev);
                        }
                    }
                    else if (dev.Percentage > settings.LowBatteryThreshold + 5)
                    {
                        _notifiedLowIds.Remove(dev.DeviceId);
                    }
                }
            }
        }
        finally
        {
            _pollLock.Release();
        }
    }

    internal static IReadOnlyList<DeviceBatteryInfo> DeduplicateDevices(
        IEnumerable<DeviceBatteryInfo> raw,
        DeviceDatabaseConfig? config = null)
    {
        var byKey = new Dictionary<string, DeviceBatteryInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in raw)
        {
            var item = entry;
            if (item.Connection == ConnectionKind.Bluetooth &&
                config?.BluetoothAliases.TryGetValue(item.DisplayName.Trim(), out var alias) == true &&
                !string.IsNullOrWhiteSpace(alias))
            {
                item = item with { DisplayName = alias };
            }

            string dedupeKey = item.Connection == ConnectionKind.Bluetooth
                ? $"BT:{item.DisplayName.Trim().ToLowerInvariant()}"
                : item.DeviceId;

            if (!byKey.TryGetValue(dedupeKey, out var existing))
            {
                byKey[dedupeKey] = item;
                continue;
            }

            // Prefer direct BLE GATT reading or whichever has percentage + charging info.
            bool replace =
                (!existing.Percentage.HasValue && item.Percentage.HasValue) ||
                (item.ProviderName.Contains("BLE", StringComparison.OrdinalIgnoreCase) && item.Percentage.HasValue);

            if (replace)
            {
                byKey[dedupeKey] = item with { IsCharging = item.IsCharging || existing.IsCharging };
            }
        }

        // If a working keyboard is active via Bluetooth, suppress redundant N/A 2.4G dongle notices for that same keyboard.
        var list = byKey.Values.ToList();
        bool hasWorkingKeyboard = list.Any(d => d.Kind == DeviceKind.Keyboard && d.IsBatterySupported && d.Percentage.HasValue);
        if (hasWorkingKeyboard)
        {
            list.RemoveAll(d => d.Kind == DeviceKind.Keyboard && !d.IsBatterySupported);
        }

        return list;
    }

    public void Dispose()
    {
        Stop();
        _pollLock.Dispose();
    }
}
