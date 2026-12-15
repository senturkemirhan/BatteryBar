using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace BatteryBar.Services;

public sealed record HidDeviceDescriptor(
    string DevicePath,
    ushort VendorId,
    ushort ProductId,
    ushort VersionNumber,
    ushort UsagePage,
    ushort Usage,
    ushort InputReportLength,
    ushort OutputReportLength,
    ushort FeatureReportLength,
    string Manufacturer,
    string Product);

public static class HidNative
{
    private const uint DIGCF_PRESENT = 0x02;
    private const uint DIGCF_DEVICEINTERFACE = 0x10;
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x01;
    private const uint FILE_SHARE_WRITE = 0x02;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    private const uint ERROR_IO_PENDING = 997;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct SP_DEVICE_INTERFACE_DETAIL_DATA
    {
        public int cbSize;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 512)]
        public string DevicePath;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDD_ATTRIBUTES
    {
        public int Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_CAPS
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport("hid.dll")]
    private static extern bool HidD_GetAttributes(SafeFileHandle hidDeviceObject, ref HIDD_ATTRIBUTES attributes);

    [DllImport("hid.dll")]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle hidDeviceObject, out IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr preparsedData, out HIDP_CAPS capabilities);

    [DllImport("hid.dll", CharSet = CharSet.Unicode)]
    private static extern bool HidD_GetProductString(SafeFileHandle hidDeviceObject, StringBuilder buffer, int bufferLength);

    [DllImport("hid.dll", CharSet = CharSet.Unicode)]
    private static extern bool HidD_GetManufacturerString(SafeFileHandle hidDeviceObject, StringBuilder buffer, int bufferLength);

    [DllImport("hid.dll")]
    private static extern bool HidD_GetInputReport(SafeFileHandle hidDeviceObject, byte[] reportBuffer, int reportBufferLength);

    [DllImport("hid.dll")]
    private static extern bool HidD_GetFeature(SafeFileHandle hidDeviceObject, byte[] reportBuffer, int reportBufferLength);

    [DllImport("hid.dll")]
    private static extern bool HidD_SetFeature(SafeFileHandle hidDeviceObject, byte[] reportBuffer, int reportBufferLength);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, ref SP_DEVICE_INTERFACE_DETAIL_DATA deviceInterfaceDetailData, int deviceInterfaceDetailDataSize, out int requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll")]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(SafeFileHandle hFile, IntPtr lpBuffer, uint nNumberOfBytesToWrite, out uint lpNumberOfBytesWritten, ref NativeOverlapped lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(SafeFileHandle hFile, IntPtr lpBuffer, uint nNumberOfBytesToRead, out uint lpNumberOfBytesRead, ref NativeOverlapped lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetOverlappedResult(SafeFileHandle hFile, ref NativeOverlapped lpOverlapped, out uint lpNumberOfBytesTransferred, bool bWait);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CancelIoEx(SafeFileHandle hFile, IntPtr lpOverlapped);

    public static List<HidDeviceDescriptor> EnumerateDevices()
    {
        var result = new List<HidDeviceDescriptor>();
        HidD_GetHidGuid(out var hidGuid);
        IntPtr devInfo = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (devInfo == new IntPtr(-1))
        {
            return result;
        }

        try
        {
            var ifData = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            for (uint index = 0; SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref hidGuid, index, ref ifData); index++)
            {
                var detail = new SP_DEVICE_INTERFACE_DETAIL_DATA { cbSize = IntPtr.Size == 8 ? 8 : 6 };
                if (!SetupDiGetDeviceInterfaceDetail(devInfo, ref ifData, ref detail, 1024, out _, IntPtr.Zero))
                {
                    continue;
                }

                using SafeFileHandle handle = CreateFile(detail.DevicePath, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                if (handle.IsInvalid)
                {
                    continue;
                }

                var attr = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                if (!HidD_GetAttributes(handle, ref attr))
                {
                    continue;
                }

                var caps = new HIDP_CAPS();
                if (HidD_GetPreparsedData(handle, out IntPtr preparsed))
                {
                    try
                    {
                        _ = HidP_GetCaps(preparsed, out caps);
                    }
                    finally
                    {
                        HidD_FreePreparsedData(preparsed);
                    }
                }

                var mfg = new StringBuilder(256);
                var prod = new StringBuilder(256);
                HidD_GetManufacturerString(handle, mfg, mfg.Capacity);
                HidD_GetProductString(handle, prod, prod.Capacity);

                result.Add(new HidDeviceDescriptor(
                    detail.DevicePath,
                    attr.VendorID,
                    attr.ProductID,
                    attr.VersionNumber,
                    caps.UsagePage,
                    caps.Usage,
                    caps.InputReportByteLength,
                    caps.OutputReportByteLength,
                    caps.FeatureReportByteLength,
                    mfg.ToString().Trim(),
                    prod.ToString().Trim()));
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfo);
        }

        return result;
    }

    public static SafeFileHandle OpenOverlapped(string devicePath, bool writeAccess)
    {
        uint access = writeAccess ? (GENERIC_READ | GENERIC_WRITE) : GENERIC_READ;
        return CreateFile(devicePath, access, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
    }

    public static bool TryGetInputReport(SafeFileHandle handle, byte reportId, int length, out byte[] report)
    {
        report = new byte[length];
        report[0] = reportId;
        return HidD_GetInputReport(handle, report, length);
    }

    public static bool TryGetFeatureReport(SafeFileHandle handle, byte reportId, int length, out byte[] report)
    {
        report = new byte[length];
        report[0] = reportId;
        return HidD_GetFeature(handle, report, length);
    }

    public static bool TrySetFeatureReport(SafeFileHandle handle, byte[] report) =>
        HidD_SetFeature(handle, report, report.Length);

    public static bool WriteOverlapped(SafeFileHandle handle, byte[] payload, int timeoutMs = 500)
    {
        using var ev = new ManualResetEvent(false);
        var pin = GCHandle.Alloc(payload, GCHandleType.Pinned);
        try
        {
            var ov = new NativeOverlapped { EventHandle = ev.SafeWaitHandle.DangerousGetHandle() };
            bool ok = WriteFile(handle, pin.AddrOfPinnedObject(), (uint)payload.Length, out uint _, ref ov);
            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                if (err != ERROR_IO_PENDING)
                {
                    return false;
                }

                if (!ev.WaitOne(timeoutMs))
                {
                    CancelIoEx(handle, IntPtr.Zero);
                    GetOverlappedResult(handle, ref ov, out _, true);
                    return false;
                }

                return GetOverlappedResult(handle, ref ov, out _, false);
            }
            return true;
        }
        finally
        {
            pin.Free();
        }
    }

    public static byte[]? ReadOverlapped(SafeFileHandle handle, int length, int timeoutMs)
    {
        var buffer = new byte[length];
        using var ev = new ManualResetEvent(false);
        var pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            var ov = new NativeOverlapped { EventHandle = ev.SafeWaitHandle.DangerousGetHandle() };
            bool ok = ReadFile(handle, pin.AddrOfPinnedObject(), (uint)length, out uint bytesRead, ref ov);
            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                if (err != ERROR_IO_PENDING)
                {
                    return null;
                }

                if (!ev.WaitOne(timeoutMs))
                {
                    CancelIoEx(handle, IntPtr.Zero);
                    GetOverlappedResult(handle, ref ov, out _, true);
                    return null;
                }

                if (!GetOverlappedResult(handle, ref ov, out bytesRead, false))
                {
                    return null;
                }
            }

            if (bytesRead == 0)
            {
                return null;
            }

            var result = new byte[bytesRead];
            Array.Copy(buffer, result, (int)bytesRead);
            return result;
        }
        finally
        {
            pin.Free();
        }
    }

    public static void DrainInput(SafeFileHandle handle, int reportLength, int maxPackets = 16)
    {
        for (int i = 0; i < maxPackets; i++)
        {
            if (ReadOverlapped(handle, reportLength, 15) is null)
            {
                break;
            }
        }
    }
}
