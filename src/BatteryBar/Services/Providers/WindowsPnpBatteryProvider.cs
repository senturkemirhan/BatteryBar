using System.Runtime.InteropServices;
using System.Text;
using BatteryBar.Models;

namespace BatteryBar.Services.Providers;

/// <summary>
/// Reads standard Windows PnP Bluetooth / HID battery level properties
/// (DEVPKEY_Device_BatteryPlusCharging: {104EA319-6EE2-4701-BD47-8DDBF425BBE5}, pid 2).
/// </summary>
public sealed class WindowsPnpBatteryProvider : IBatteryProvider
{
    private const uint DIGCF_PRESENT = 0x02;
    private const uint DIGCF_ALLCLASSES = 0x04;
    private const uint DEVPROP_TYPE_BYTE = 0x00000003;
    private const uint DEVPROP_TYPE_INT32 = 0x00000006;
    private const uint DEVPROP_TYPE_UINT32 = 0x00000007;
    private const uint DEVPROP_TYPE_GUID = 0x0000000D;
    private const uint DEVPROP_TYPE_BOOLEAN = 0x00000011;
    private const uint DEVPROP_TYPE_STRING = 0x00000012;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVPROPKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    private static readonly DEVPROPKEY DEVPKEY_Device_BatteryPlusCharging = new()
    {
        fmtid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"),
        pid = 2
    };

    private static readonly DEVPROPKEY DEVPKEY_Device_BatteryPlusCharging_State = new()
    {
        fmtid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"),
        pid = 3
    };

    private static readonly DEVPROPKEY DEVPKEY_Device_FriendlyName = new()
    {
        fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
        pid = 14
    };

    private static readonly DEVPROPKEY DEVPKEY_Device_DeviceDesc = new()
    {
        fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
        pid = 2
    };

    private static readonly DEVPROPKEY DEVPKEY_Device_Class = new()
    {
        fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
        pid = 9
    };

    private static readonly DEVPROPKEY DEVPKEY_Device_ContainerId = new()
    {
        fmtid = new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"),
        pid = 2
    };

    private static readonly DEVPROPKEY DEVPKEY_Device_IsConnected = new()
    {
        fmtid = new Guid("83DA6326-97A6-4088-9453-A1923F573B29"),
        pid = 15
    };

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern IntPtr SetupDiGetClassDevs(IntPtr classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint memberIndex, ref SP_DEVINFO_DATA deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiGetDevicePropertyW(
        IntPtr deviceInfoSet,
        ref SP_DEVINFO_DATA deviceInfoData,
        ref DEVPROPKEY propertyKey,
        out uint propertyType,
        byte[]? propertyBuffer,
        uint propertyBufferSize,
        out uint requiredSize,
        uint flags);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiGetDeviceInstanceIdW(
        IntPtr deviceInfoSet,
        ref SP_DEVINFO_DATA deviceInfoData,
        StringBuilder deviceInstanceId,
        uint deviceInstanceIdSize,
        out uint requiredSize);

    [DllImport("setupapi.dll")]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    public string Name => "Windows PnP / Bluetooth";

    public Task<IReadOnlyList<DeviceBatteryInfo>> PollAsync(CancellationToken ct)
    {
        return Task.Run<IReadOnlyList<DeviceBatteryInfo>>(() =>
        {
            var results = new List<DeviceBatteryInfo>();
            var seenContainers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            IntPtr devInfo = SetupDiGetClassDevs(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_ALLCLASSES);
            if (devInfo == new IntPtr(-1))
            {
                return results;
            }

            try
            {
                var devData = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
                for (uint i = 0; SetupDiEnumDeviceInfo(devInfo, i, ref devData); i++)
                {
                    ct.ThrowIfCancellationRequested();

                    int? pct = ReadIntProperty(devInfo, ref devData, DEVPKEY_Device_BatteryPlusCharging);
                    if (pct is null || pct < 0 || pct > 100)
                    {
                        continue;
                    }

                    var idBuf = new StringBuilder(512);
                    SetupDiGetDeviceInstanceIdW(devInfo, ref devData, idBuf, (uint)idBuf.Capacity, out _);
                    string instanceId = idBuf.ToString();

                    // Ignore internal ACPI / system laptop battery nodes if enumerated here.
                    if (instanceId.StartsWith("ACPI\\", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    // Paired BLE devices remain "present" in PnP with a stale cached battery % even when disconnected.
                    bool? isConnected = ReadBoolProperty(devInfo, ref devData, DEVPKEY_Device_IsConnected);
                    if (isConnected == false)
                    {
                        continue;
                    }

                    string? containerKey = ReadGuidProperty(devInfo, ref devData, DEVPKEY_Device_ContainerId)?.ToString();
                    string name = ReadStringProperty(devInfo, ref devData, DEVPKEY_Device_FriendlyName)
                        ?? ReadStringProperty(devInfo, ref devData, DEVPKEY_Device_DeviceDesc)
                        ?? instanceId;
                    string devClass = ReadStringProperty(devInfo, ref devData, DEVPKEY_Device_Class) ?? "";

                    string dedupeKey = !string.IsNullOrEmpty(containerKey) ? containerKey : name;
                    if (!seenContainers.Add(dedupeKey))
                    {
                        continue;
                    }

                    bool isCharging = ReadBoolProperty(devInfo, ref devData, DEVPKEY_Device_BatteryPlusCharging_State) == true
                        || ReadIntProperty(devInfo, ref devData, DEVPKEY_Device_BatteryPlusCharging_State) == 1;

                    results.Add(new DeviceBatteryInfo
                    {
                        DeviceId = $"PNP:{dedupeKey}",
                        DisplayName = name,
                        Kind = InferKind(devClass, name),
                        Connection = instanceId.Contains("BTH", StringComparison.OrdinalIgnoreCase)
                            ? ConnectionKind.Bluetooth
                            : ConnectionKind.Unknown,
                        ProviderName = Name,
                        Percentage = pct,
                        IsCharging = isCharging,
                        StatusNote = "Windows PnP Battery",
                        LastUpdated = DateTimeOffset.UtcNow
                    });
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(devInfo);
            }

            return results;
        }, ct);
    }

    private static bool? ReadBoolProperty(IntPtr devInfo, ref SP_DEVINFO_DATA devData, DEVPROPKEY key)
    {
        var buf = new byte[16];
        if (!SetupDiGetDevicePropertyW(devInfo, ref devData, ref key, out uint propType, buf, (uint)buf.Length, out uint reqSize, 0))
        {
            return null;
        }

        if (propType == DEVPROP_TYPE_BOOLEAN && reqSize >= 1)
        {
            return buf[0] != 0;
        }
        return null;
    }

    private static int? ReadIntProperty(IntPtr devInfo, ref SP_DEVINFO_DATA devData, DEVPROPKEY key)
    {
        var buf = new byte[16];
        if (!SetupDiGetDevicePropertyW(devInfo, ref devData, ref key, out uint propType, buf, (uint)buf.Length, out uint reqSize, 0))
        {
            return null;
        }

        if (propType == DEVPROP_TYPE_BYTE && reqSize >= 1)
        {
            return buf[0];
        }
        if ((propType == DEVPROP_TYPE_UINT32 || propType == DEVPROP_TYPE_INT32) && reqSize >= 4)
        {
            return BitConverter.ToInt32(buf, 0);
        }
        return null;
    }

    private static string? ReadStringProperty(IntPtr devInfo, ref SP_DEVINFO_DATA devData, DEVPROPKEY key)
    {
        var buf = new byte[512];
        if (!SetupDiGetDevicePropertyW(devInfo, ref devData, ref key, out uint propType, buf, (uint)buf.Length, out uint reqSize, 0))
        {
            return null;
        }

        if (propType != DEVPROP_TYPE_STRING || reqSize < 2)
        {
            return null;
        }

        return Encoding.Unicode.GetString(buf, 0, (int)reqSize).TrimEnd('\0', ' ');
    }

    private static Guid? ReadGuidProperty(IntPtr devInfo, ref SP_DEVINFO_DATA devData, DEVPROPKEY key)
    {
        var buf = new byte[16];
        if (!SetupDiGetDevicePropertyW(devInfo, ref devData, ref key, out uint propType, buf, (uint)buf.Length, out uint reqSize, 0))
        {
            return null;
        }
        return propType == DEVPROP_TYPE_GUID && reqSize == 16 ? new Guid(buf) : null;
    }

    internal static DeviceKind InferKind(string devClass, string name)
    {
        string text = $"{devClass} {name}".ToLowerInvariant();
        if (text.Contains("keyboard") || text.Contains("klavye") || System.Text.RegularExpressions.Regex.IsMatch(text, @"\bkb\b") || text.Contains("keychron") || text.Contains("aula"))
            return DeviceKind.Keyboard;
        if (text.Contains("mouse") || text.Contains("fare") || text.Contains("vxe") || text.Contains("dragonfly"))
            return DeviceKind.Mouse;
        if (text.Contains("xbox") || text.Contains("gamepad") || text.Contains("controller") || text.Contains("gamesir") || text.Contains("dualsense") || text.Contains("dualshock"))
            return DeviceKind.Gamepad;
        if (text.Contains("headset") || text.Contains("headphone") || text.Contains("audio") || text.Contains("buds") || text.Contains("airpods") || text.Contains("kulaklık"))
            return DeviceKind.Headset;
        return DeviceKind.Other;
    }
}
