using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;

namespace BatteryBar.Models;

public sealed class DeviceDatabaseConfig
{
    public List<CompxDeviceEntry> CompxDevices { get; set; } = [];
    public List<RealtekMchoseEntry> RealtekMchoseDevices { get; set; } = [];
    public List<CustomHidRuleEntry> CustomHidRules { get; set; } = [];
    public Dictionary<string, string> BluetoothAliases { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<KnownHardwareEntry> KnownUnsupportedOrPassive { get; set; } = [];

    public static DeviceDatabaseConfig LoadDefault()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip
        };

        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "devices.json");
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<DeviceDatabaseConfig>(json, options) ?? new DeviceDatabaseConfig();
            }

            var asm = Assembly.GetExecutingAssembly();
            string? resName = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("devices.json", StringComparison.OrdinalIgnoreCase));
            if (resName is not null)
            {
                using var stream = asm.GetManifestResourceStream(resName);
                if (stream is not null)
                {
                    return JsonSerializer.Deserialize<DeviceDatabaseConfig>(stream, options) ?? new DeviceDatabaseConfig();
                }
            }
        }
        catch
        {
            // Fall through to empty config on invalid JSON.
        }

        return new DeviceDatabaseConfig();
    }
}

public sealed class CompxDeviceEntry
{
    public string VendorId { get; set; } = "";
    public string ProductId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "Mouse";
    public string UsagePage { get; set; } = "FF02";
    public int ReportLength { get; set; } = 17;
    public string ReportId { get; set; } = "08";
    public bool UseVoltageFor1Percent { get; set; } = true;

    public ushort Vid => ParseHex(VendorId);
    public ushort Pid => ParseHex(ProductId);
    public ushort UsagePageValue => ParseHex(UsagePage);
    public byte ReportIdValue => (byte)ParseHex(ReportId);

    internal static ushort ParseHex(string hex) =>
        ushort.TryParse(hex.Replace("0x", "", StringComparison.OrdinalIgnoreCase), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var val) ? val : (ushort)0;
}

public sealed class CustomHidRuleEntry
{
    public string VendorId { get; set; } = "";
    public string ProductId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "Other";
    public string UsagePage { get; set; } = "";
    public int ReportLength { get; set; } = 65;
    public string QueryHex { get; set; } = "";
    public string ExpectedPrefixHex { get; set; } = "";
    public int BatteryByteIndex { get; set; } = 0;
    public int? ChargingByteIndex { get; set; }
    public int? ChargingSentinelValue { get; set; }

    public ushort Vid => CompxDeviceEntry.ParseHex(VendorId);
    public ushort Pid => CompxDeviceEntry.ParseHex(ProductId);
    public ushort UsagePageValue => CompxDeviceEntry.ParseHex(UsagePage);

    public byte[] ParseBytes(string hexStr, int length)
    {
        var buf = new byte[length];
        var parts = hexStr.Split([' ', '-', ','], StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length && i < length; i++)
        {
            if (byte.TryParse(parts[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            {
                buf[i] = b;
            }
        }
        return buf;
    }

    public byte[] ParsePrefix()
    {
        var parts = ExpectedPrefixHex.Split([' ', '-', ','], StringSplitOptions.RemoveEmptyEntries);
        var list = new List<byte>(parts.Length);
        foreach (var p in parts)
        {
            if (byte.TryParse(p, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            {
                list.Add(b);
            }
        }
        return [.. list];
    }
}

public sealed class RealtekMchoseEntry
{
    public string VendorId { get; set; } = "";
    public string ProductId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "Mouse";
    public string UsagePage { get; set; } = "FF01";

    public ushort Vid => CompxDeviceEntry.ParseHex(VendorId);
    public ushort Pid => CompxDeviceEntry.ParseHex(ProductId);
    public ushort UsagePageValue => CompxDeviceEntry.ParseHex(UsagePage);
}

public sealed class KnownHardwareEntry
{
    public string VendorId { get; set; } = "";
    public string ProductId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "Other";
    public string UsagePage { get; set; } = "";
    public string Note { get; set; } = "";

    public ushort Vid => CompxDeviceEntry.ParseHex(VendorId);
    public ushort Pid => CompxDeviceEntry.ParseHex(ProductId);
    public ushort UsagePageValue => CompxDeviceEntry.ParseHex(UsagePage);
}
