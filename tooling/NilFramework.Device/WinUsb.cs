using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace NilFramework.Device;

/// <summary>
/// Control transfers to a USB device bound to the Windows WinUSB driver, through winusb.dll and
/// setupapi.dll only. The device must already use that driver: Windows installs it by itself
/// only for devices that ask for it, and the STM32 system loader does not.
/// </summary>
internal sealed partial class WinUsbDevice : IDisposable
{
    /// <summary>The interface every USB device exposes.</summary>
    public static readonly Guid UsbDeviceInterface = new("A5DCBF10-6530-11D2-901F-00C04FB951ED");

    private SafeFileHandle? file;
    private IntPtr handle;

    /// <summary>Device paths of every present device that exposes the interface.</summary>
    public static List<string> Paths(Guid? deviceInterface = null)
    {
        if (!OperatingSystem.IsWindows())
            throw new DeviceException("Direct USB access is implemented for Windows only");
        Guid wanted = deviceInterface ?? UsbDeviceInterface;
        IntPtr set = SetupDiGetClassDevsW(ref wanted, null, IntPtr.Zero, 0x12); // PRESENT | DEVICEINTERFACE
        if (set == new IntPtr(-1))
            throw new DeviceException("The USB device list is not available");
        var found = new List<string>();
        try
        {
            for (uint index = 0; ; index++)
            {
                var item = new InterfaceData { Size = (uint)Marshal.SizeOf<InterfaceData>() };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref wanted, index, ref item))
                    break;
                SetupDiGetDeviceInterfaceDetailW(set, ref item, IntPtr.Zero, 0, out uint needed, IntPtr.Zero);
                if (needed < 6)
                    continue;
                IntPtr detail = Marshal.AllocHGlobal((int)needed);
                try
                {
                    // The detail structure is a DWORD size (8 on 64-bit builds, 6 on 32-bit) followed by the path.
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetailW(set, ref item, detail, needed, out _, IntPtr.Zero))
                        found.Add(Marshal.PtrToStringUni(detail + 4)!);
                }
                finally
                {
                    Marshal.FreeHGlobal(detail);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
        return found;
    }

    /// <summary>Paths of present devices with this vendor and product ID.</summary>
    public static List<string> Find(int vendor, int product)
    {
        string key = $"vid_{vendor:x4}&pid_{product:x4}";
        return Paths().Where(path => path.Contains(key, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>The serial number part of a device path, or null for one interface of a composite device.</summary>
    public static string? SerialOf(string path)
    {
        Match match = DevicePath().Match(path.ToLowerInvariant());
        return match.Success ? match.Groups[1].Value : null;
    }

    [GeneratedRegex(@"^\\\\\?\\usb#vid_[0-9a-f]{4}&pid_[0-9a-f]{4}#([^#]+)#")]
    private static partial Regex DevicePath();

    public WinUsbDevice(string path, uint timeoutMilliseconds = 5000)
    {
        file = CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero); // read/write, shared, existing, overlapped
        if (file.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            file.Dispose();
            file = null;
            throw new DeviceException(
                $"The USB device could not be opened (error {error}); another program may be using it"
            );
        }
        if (!WinUsb_Initialize(file, out handle))
        {
            int error = Marshal.GetLastWin32Error();
            Dispose();
            throw new DeviceException($"The USB device does not use the WinUSB driver (error {error})");
        }
        WinUsb_SetPipePolicy(handle, 0, 3, 4, ref timeoutMilliseconds); // PIPE_TRANSFER_TIMEOUT on the control pipe
    }

    public void Dispose()
    {
        if (handle != IntPtr.Zero)
        {
            WinUsb_Free(handle);
            handle = IntPtr.Zero;
        }
        file?.Dispose();
        file = null;
    }

    /// <summary>One control transfer that sends <paramref name="data"/>.</summary>
    public void ControlOut(byte requestType, byte request, ushort value, ushort index, ReadOnlySpan<byte> data)
    {
        byte[] buffer = data.Length == 0 ? new byte[1] : data.ToArray();
        var setup = new SetupPacket
        {
            RequestType = requestType,
            Request = request,
            Value = value,
            Index = index,
            Length = (ushort)data.Length,
        };
        if (!WinUsb_ControlTransfer(handle, setup, buffer, (uint)data.Length, out _, IntPtr.Zero))
            throw new IOException($"USB control request 0x{request:x2} failed (error {Marshal.GetLastWin32Error()})");
    }

    /// <summary>One control transfer that receives up to <paramref name="length"/> bytes.</summary>
    public byte[] ControlIn(byte requestType, byte request, ushort value, ushort index, int length)
    {
        byte[] buffer = new byte[Math.Max(length, 1)];
        var setup = new SetupPacket
        {
            RequestType = requestType,
            Request = request,
            Value = value,
            Index = index,
            Length = (ushort)length,
        };
        if (!WinUsb_ControlTransfer(handle, setup, buffer, (uint)length, out uint done, IntPtr.Zero))
            throw new IOException($"USB control request 0x{request:x2} failed (error {Marshal.GetLastWin32Error()})");
        return buffer.AsSpan(0, (int)done).ToArray();
    }

    public byte[] Descriptor(byte kind, byte index = 0, ushort language = 0, int length = 1024)
    {
        byte[] buffer = new byte[length];
        if (!WinUsb_GetDescriptor(handle, kind, index, language, buffer, (uint)length, out uint done))
            throw new IOException(
                $"USB descriptor {kind}.{index} is not available (error {Marshal.GetLastWin32Error()})"
            );
        return buffer.AsSpan(0, (int)done).ToArray();
    }

    public string String(byte index, ushort language = 0x0409)
    {
        byte[] data = Descriptor(3, index, language);
        return data.Length >= 2 ? Encoding.Unicode.GetString(data, 2, Math.Min(data[0], data.Length) - 2) : "";
    }

    /// <summary>Every descriptor of the first configuration as (type, bytes).</summary>
    public List<(byte Kind, byte[] Bytes)> Descriptors()
    {
        byte[] data = Descriptor(2, 0, 0, 4096);
        var rows = new List<(byte, byte[])>();
        for (int offset = 0; offset + 2 <= data.Length && data[offset] != 0; offset += data[offset])
        {
            int size = Math.Min(data[offset], data.Length - offset);
            rows.Add((data[offset + 1], data.AsSpan(offset, size).ToArray()));
        }
        return rows;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InterfaceData
    {
        public uint Size;
        public Guid Class;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct SetupPacket
    {
        public byte RequestType;
        public byte Request;
        public ushort Value;
        public ushort Index;
        public ushort Length;
    }

    [DllImport("setupapi", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr SetupDiGetClassDevsW(
        ref Guid classGuid,
        string? enumerator,
        IntPtr parent,
        uint flags
    );

    [DllImport("setupapi", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr set,
        IntPtr device,
        ref Guid classGuid,
        uint index,
        ref InterfaceData data
    );

    [DllImport("setupapi", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(
        IntPtr set,
        ref InterfaceData data,
        IntPtr detail,
        uint size,
        out uint needed,
        IntPtr device
    );

    [DllImport("setupapi", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(
        string name,
        uint access,
        uint share,
        IntPtr security,
        uint creation,
        uint flags,
        IntPtr template
    );

    [DllImport("winusb", SetLastError = true)]
    private static extern bool WinUsb_Initialize(SafeFileHandle file, out IntPtr handle);

    [DllImport("winusb", SetLastError = true)]
    private static extern bool WinUsb_Free(IntPtr handle);

    [DllImport("winusb", SetLastError = true)]
    private static extern bool WinUsb_ControlTransfer(
        IntPtr handle,
        SetupPacket setup,
        byte[] buffer,
        uint length,
        out uint transferred,
        IntPtr overlapped
    );

    [DllImport("winusb", SetLastError = true)]
    private static extern bool WinUsb_GetDescriptor(
        IntPtr handle,
        byte type,
        byte index,
        ushort language,
        byte[] buffer,
        uint length,
        out uint transferred
    );

    [DllImport("winusb", SetLastError = true)]
    private static extern bool WinUsb_SetPipePolicy(IntPtr handle, byte pipe, uint policy, uint length, ref uint value);
}
