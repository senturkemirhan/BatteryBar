using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;
using BatteryBar.Models;

namespace BatteryBar.Services.Providers;

/// <summary>
/// Queries paired Bluetooth Low Energy (BLE) devices directly for GATT Battery Service (0x180F)
/// and Battery Level Characteristic (0x2A19), catching keyboards/mice/gamepads that Windows PnP hides.
/// </summary>
public sealed class BleGattBatteryProvider : IBatteryProvider
{
    private DateTimeOffset _lastPoll = DateTimeOffset.MinValue;
    private IReadOnlyList<DeviceBatteryInfo> _cached = [];

    public string Name => "BLE GATT (0x180F)";

    public async Task<IReadOnlyList<DeviceBatteryInfo>> PollAsync(CancellationToken ct)
    {
        // BLE GATT polling does not need to run every 2 seconds; throttle to 20s to save battery on peripherals.
        if (DateTimeOffset.UtcNow - _lastPoll < TimeSpan.FromSeconds(20))
        {
            return _cached;
        }

        var results = new List<DeviceBatteryInfo>();
        try
        {
            string selector = BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
            var devices = await DeviceInformation.FindAllAsync(selector).AsTask(ct);

            foreach (var devInfo in devices)
            {
                ct.ThrowIfCancellationRequested();

                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(2500);

                try
                {
                    using var bleDevice = await BluetoothLEDevice.FromIdAsync(devInfo.Id).AsTask(cts.Token);
                    if (bleDevice is null)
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
                                results.Add(new DeviceBatteryInfo
                                {
                                    DeviceId = $"BLE:{bleDevice.BluetoothAddress:X12}",
                                    DisplayName = string.IsNullOrWhiteSpace(bleDevice.Name) ? devInfo.Name : bleDevice.Name,
                                    Kind = WindowsPnpBatteryProvider.InferKind("", bleDevice.Name ?? devInfo.Name),
                                    Connection = ConnectionKind.Bluetooth,
                                    ProviderName = Name,
                                    Percentage = pct,
                                    StatusNote = "BLE GATT 0x180F",
                                    LastUpdated = DateTimeOffset.UtcNow
                                });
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
        }
        catch
        {
            // Bluetooth radio may be disabled.
        }

        _cached = results;
        _lastPoll = DateTimeOffset.UtcNow;
        return results;
    }
}
