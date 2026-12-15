using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;
using BatteryBar.Models;

namespace BatteryBar.Services.Providers;

/// <summary>
/// Queries connected Bluetooth Low Energy (BLE) devices directly for GATT Battery Service (0x180F)
/// and Battery Level Characteristic (0x2A19). Checks connection state on every poll and throttles
/// GATT reads per device to avoid draining peripheral batteries.
/// </summary>
public sealed class BleGattBatteryProvider : IBatteryProvider
{
    private readonly Dictionary<string, (DateTimeOffset LastRead, DeviceBatteryInfo Info)> _perDeviceCache =
        new(StringComparer.OrdinalIgnoreCase);

    public string Name => "BLE GATT (0x180F)";

    public async Task<IReadOnlyList<DeviceBatteryInfo>> PollAsync(CancellationToken ct)
    {
        var results = new List<DeviceBatteryInfo>();
        var connectedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            string selector = BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
            var devices = await DeviceInformation.FindAllAsync(selector).AsTask(ct);

            foreach (var devInfo in devices)
            {
                ct.ThrowIfCancellationRequested();
                connectedIds.Add(devInfo.Id);

                if (_perDeviceCache.TryGetValue(devInfo.Id, out var cached) &&
                    DateTimeOffset.UtcNow - cached.LastRead < TimeSpan.FromSeconds(20))
                {
                    results.Add(cached.Info);
                    continue;
                }

                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(2500);

                try
                {
                    using var bleDevice = await BluetoothLEDevice.FromIdAsync(devInfo.Id).AsTask(cts.Token);
                    if (bleDevice is null || bleDevice.ConnectionStatus != BluetoothConnectionStatus.Connected)
                    {
                        continue;
                    }

                    var gattResult = await bleDevice.GetGattServicesForUuidAsync(GattServiceUuids.Battery, BluetoothCacheMode.Uncached).AsTask(cts.Token);
                    if (gattResult.Status != GattCommunicationStatus.Success || gattResult.Services.Count == 0)
                    {
                        continue;
                    }

                    foreach (var service in gattResult.Services)
                    {
                        using (service)
                        {
                            var charResult = await service.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel, BluetoothCacheMode.Uncached).AsTask(cts.Token);
                            if (charResult.Status != GattCommunicationStatus.Success || charResult.Characteristics.Count == 0)
                            {
                                continue;
                            }

                            var readResult = await charResult.Characteristics[0].ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(cts.Token);
                            if (readResult.Status == GattCommunicationStatus.Success && readResult.Value.Length >= 1)
                            {
                                using var reader = DataReader.FromBuffer(readResult.Value);
                                int pct = Math.Clamp((int)reader.ReadByte(), 0, 100);
                                var info = new DeviceBatteryInfo
                                {
                                    DeviceId = $"BLE:{bleDevice.BluetoothAddress:X12}",
                                    DisplayName = string.IsNullOrWhiteSpace(bleDevice.Name) ? devInfo.Name : bleDevice.Name,
                                    Kind = WindowsPnpBatteryProvider.InferKind("", bleDevice.Name ?? devInfo.Name),
                                    Connection = ConnectionKind.Bluetooth,
                                    ProviderName = Name,
                                    Percentage = pct,
                                    StatusNote = "BLE GATT 0x180F",
                                    LastUpdated = DateTimeOffset.UtcNow
                                };
                                _perDeviceCache[devInfo.Id] = (DateTimeOffset.UtcNow, info);
                                results.Add(info);
                                break;
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    // Skip timed-out BLE device.
                }
                catch
                {
                    // Device may be momentarily unreachable.
                }
            }

            foreach (var staleId in _perDeviceCache.Keys.Where(k => !connectedIds.Contains(k)).ToList())
            {
                _perDeviceCache.Remove(staleId);
            }
        }
        catch
        {
            // Bluetooth radio may be disabled.
        }

        return results;
    }
}
