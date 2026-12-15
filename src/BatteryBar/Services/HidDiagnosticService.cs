using System.Text;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace BatteryBar.Services;

public static class HidDiagnosticService
{
    public static string BuildHardwareReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== BatteryBar Donanım & HID Tanılama Raporu ===");
        sb.AppendLine($"Tarih: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine();

        var devices = HidNative.EnumerateDevices()
            .OrderBy(d => d.VendorId)
            .ThenBy(d => d.ProductId)
            .ThenBy(d => d.UsagePage)
            .ToList();

        sb.AppendLine($"Toplam HID Arayüzü: {devices.Count}");
        sb.AppendLine("--- Satıcı Tanımlı (Vendor UsagePage >= 0xFF00) Arayüzler ---");
        foreach (var d in devices.Where(x => x.UsagePage >= 0xFF00))
        {
            sb.AppendLine($"VID={d.VendorId:X4} PID={d.ProductId:X4} UP=0x{d.UsagePage:X4} U=0x{d.Usage:X4} In={d.InputReportLength} Out={d.OutputReportLength} Feat={d.FeatureReportLength}");
            sb.AppendLine($"  Üretici: '{d.Manufacturer}' | Ürün: '{d.Product}'");
            sb.AppendLine($"  Yol: {d.DevicePath}");
        }

        sb.AppendLine();
        sb.AppendLine("--- Diğer Tüm HID Arayüzleri (Özet) ---");
        foreach (var g in devices.Where(x => x.UsagePage < 0xFF00).GroupBy(x => (x.VendorId, x.ProductId)))
        {
            var first = g.First();
            var pages = string.Join(", ", g.Select(x => $"0x{x.UsagePage:X4}:0x{x.Usage:X4}").Distinct());
            sb.AppendLine($"VID={g.Key.VendorId:X4} PID={g.Key.ProductId:X4} '{first.Manufacturer} {first.Product}' -> [{pages}]");
        }

        return sb.ToString();
    }

    public static async Task<string> SniffPassiveHidAsync(HidDeviceDescriptor dev, int durationMs, CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Dinleniyor: VID={dev.VendorId:X4} PID={dev.ProductId:X4} UP=0x{dev.UsagePage:X4} (In={dev.InputReportLength}B)");
            if (dev.InputReportLength == 0)
            {
                sb.AppendLine("Bu arayüzün Input raporu uzunluğu 0.");
                return sb.ToString();
            }

            using var handle = HidNative.OpenOverlapped(dev.DevicePath, writeAccess: false);
            if (handle.IsInvalid)
            {
                sb.AppendLine("Aygıt okuma için açılamadı (başka sürücü tarafından kilitli olabilir).");
                return sb.ToString();
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            int count = 0;
            while (sw.ElapsedMilliseconds < durationMs && !ct.IsCancellationRequested)
            {
                var pkt = HidNative.ReadOverlapped(handle, dev.InputReportLength, 250);
                if (pkt is not null)
                {
                    count++;
                    sb.AppendLine($"[{sw.ElapsedMilliseconds,4} ms] #{count}: {BitConverter.ToString(pkt)}");
                    if (count >= 40)
                    {
                        sb.AppendLine("(Maksimum 40 paket sınırına ulaşıldı)");
                        break;
                    }
                }
            }

            if (count == 0)
            {
                sb.AppendLine("Süre boyunca hiçbir pasif HID paketi gelmedi.");
            }
            return sb.ToString();
        }, ct);
    }

    public static async Task<string> ProbeOnMicroB5Async(CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            var sb = new StringBuilder();
            var dev = HidNative.EnumerateDevices().FirstOrDefault(d => d.VendorId == 0x32C2 && d.UsagePage == 0xFFB5);
            if (dev is null)
            {
                return "32C2:xxxx (UP=0xFFB5) OnMicro/HS6209 alıcı bulunamadı.";
            }

            using var handle = HidNative.OpenOverlapped(dev.DevicePath, writeAccess: true);
            if (handle.IsInvalid)
            {
                return "32C2 arayüzü okuma/yazma için açılamadı.";
            }

            HidNative.DrainInput(handle, 8, maxPackets: 8);
            var cmd = new byte[8];
            cmd[0] = 0xB5;
            cmd[1] = 0x01;

            if (!HidNative.WriteOverlapped(handle, cmd, timeoutMs: 400))
            {
                return "B5-01 komutu gönderilemedi.";
            }

            var resp = HidNative.ReadOverlapped(handle, 8, timeoutMs: 400);
            if (resp is null)
            {
                return "B5-01 yanıt vermedi (zaman aşımı).";
            }

            sb.AppendLine($"Cihaz: {dev.VendorId:X4}:{dev.ProductId:X4} ({dev.Manufacturer} {dev.Product})");
            sb.AppendLine($"B5-01 Yanıt: {BitConverter.ToString(resp)}");
            if (resp.Length >= 4)
            {
                sb.AppendLine($"byte[3] = 0x{resp[3]:X2} ({resp[3]}%)");
                sb.AppendLine(resp[3] == 0x38
                    ? "Not: byte[3] hâlâ 0x38 (56%). Klavye şarjı %70+ olduğunda tekrar basarak değişip değişmediğini kontrol edebilirsin."
                    : "Not: byte[3] 0x38'den farklı! Bu firmware 2.4 GHz üzerinden canlı pil bildiriyor olabilir.");
            }
            return sb.ToString();
        }, ct);
    }

    public static async Task<string> DumpBleGattAsync(CancellationToken ct)
    {
        var sb = new StringBuilder();
        try
        {
            string sel = BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
            var devs = await DeviceInformation.FindAllAsync(sel).AsTask(ct);
            foreach (var d in devs)
            {
                using var ble = await BluetoothLEDevice.FromIdAsync(d.Id).AsTask(ct);
                if (ble is null) continue;
                sb.AppendLine($"BLE DEV: '{ble.Name}' addr={ble.BluetoothAddress:X12}");
                var svcs = await ble.GetGattServicesAsync(BluetoothCacheMode.Uncached).AsTask(ct);
                sb.AppendLine($"  ServicesStatus={svcs.Status} count={svcs.Services.Count}");
                foreach (var s in svcs.Services)
                {
                    using (s)
                    {
                        sb.AppendLine($"  SVC: {s.Uuid}");
                        var chars = await s.GetCharacteristicsAsync(BluetoothCacheMode.Uncached).AsTask(ct);
                        if (chars.Status != GattCommunicationStatus.Success)
                        {
                            sb.AppendLine($"    CharsStatus={chars.Status}");
                            continue;
                        }
                        foreach (var c in chars.Characteristics)
                        {
                            string valHex = "";
                            if (c.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Read))
                            {
                                try
                                {
                                    var rr = await c.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(ct);
                                    if (rr.Status == GattCommunicationStatus.Success && rr.Value is not null)
                                    {
                                        byte[] buf = new byte[rr.Value.Length];
                                        DataReader.FromBuffer(rr.Value).ReadBytes(buf);
                                        valHex = $" VAL={BitConverter.ToString(buf)}" + (buf.Length == 1 ? $" (dec={buf[0]})" : "");
                                    }
                                    else
                                    {
                                        valHex = $" ReadErr={rr.Status}";
                                    }
                                }
                                catch (Exception ex)
                                {
                                    valHex = $" ReadEx={ex.Message}";
                                }
                            }
                            sb.AppendLine($"    CHAR: {c.Uuid} Props={c.CharacteristicProperties}{valHex}");
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine("BLE Dump Hatası: " + ex.Message);
        }
        return sb.ToString();
    }
}
