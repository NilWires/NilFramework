using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace NilFramework.Device;

internal sealed record UsbVolume(string Root, string Label);

/// <summary>One USB device as the operating system lists it. Nothing here talks to the device.</summary>
internal sealed record UsbEntry(
    string Vid,
    string Pid,
    string Serial,
    string InstanceId,
    List<string> Ports,
    List<UsbVolume> Volumes
);

/// <summary>
/// Passive list of connected USB devices with their serial ports and drive letters, read from
/// the Windows device tree. No device is opened for I/O and nothing is sent to any of them.
/// </summary>
internal static partial class Inventory
{
    public static List<UsbEntry> Read()
    {
        if (!OperatingSystem.IsWindows())
            throw new DeviceException("Native USB inventory currently supports Windows");
        Dictionary<uint, List<UsbVolume>> volumes = VolumesByDiskNumber();
        var rows = new List<UsbEntry>();
        foreach (string id in DeviceIds("USB"))
        {
            Match match = UsbInstance().Match(id);
            if (!match.Success || CM_Locate_DevNodeW(out uint node, id, 0) != 0)
                continue;
            var ports = new List<string>();
            var found = new List<UsbVolume>();
            // A simple serial device is the port itself; a composite one carries it as a child.
            void Inspect(uint child)
            {
                string kind = Property(child, 0x08); // CM_DRP_CLASS
                if (kind == "Ports")
                {
                    Match port = ComPort().Match(Property(child, 0x0D)); // CM_DRP_FRIENDLYNAME
                    if (port.Success)
                        ports.Add(port.Groups[1].Value);
                }
                else if (
                    kind == "DiskDrive"
                    && DiskNumber(InstanceId(child)) is uint number
                    && volumes.TryGetValue(number, out List<UsbVolume>? letters)
                )
                    found.AddRange(letters);
            }
            Inspect(node);
            Walk(node, 0, Inspect);
            rows.Add(
                new UsbEntry(match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value, id, ports, found)
            );
        }
        // The system lists devices in no particular order; a stable order keeps output comparable.
        rows.Sort((x, y) => string.Compare(x.InstanceId, y.InstanceId, StringComparison.OrdinalIgnoreCase));
        return rows;
    }

    [GeneratedRegex(@"^USB\\VID_([0-9A-F]{4})&PID_([0-9A-F]{4})\\([^\\]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex UsbInstance();

    [GeneratedRegex(@"\((COM[0-9]+)\)")]
    private static partial Regex ComPort();

    private static void Walk(uint node, int depth, Action<uint> visit)
    {
        if (depth > 16 || CM_Get_Child(out uint child, node, 0) != 0)
            return;
        do
        {
            visit(child);
            Walk(child, depth + 1, visit);
        } while (CM_Get_Sibling(out child, child, 0) == 0);
    }

    private static List<string> DeviceIds(string enumerator)
    {
        const uint flags = 0x1 | 0x100; // FILTER_ENUMERATOR | FILTER_PRESENT
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (CM_Get_Device_ID_List_SizeW(out uint length, enumerator, flags) != 0)
                break;
            char[] buffer = new char[length + 16];
            uint status = CM_Get_Device_ID_ListW(enumerator, buffer, (uint)buffer.Length, flags);
            if (status == 0x1A)
                continue; // The list grew between the two calls.
            if (status != 0)
                break;
            return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList();
        }
        throw new DeviceException("The Windows device list is not available");
    }

    private static string InstanceId(uint node)
    {
        char[] buffer = new char[512];
        return CM_Get_Device_IDW(node, buffer, (uint)buffer.Length, 0) == 0
            ? new string(buffer).TrimEnd('\0').Split('\0')[0]
            : "";
    }

    private static string Property(uint node, uint property)
    {
        byte[] buffer = new byte[1024];
        uint length = (uint)buffer.Length;
        if (CM_Get_DevNode_Registry_PropertyW(node, property, out _, buffer, ref length, 0) != 0 || length < 2)
            return "";
        return System.Text.Encoding.Unicode.GetString(buffer, 0, (int)length).Split('\0')[0];
    }

    /// <summary>The storage device number of a disk, which its volumes report too.</summary>
    private static uint? DiskNumber(string instanceId)
    {
        Guid disk = new("53F56307-B6BF-11D0-94F2-00A0C91EFB8B");
        if (CM_Get_Device_Interface_List_SizeW(out uint length, ref disk, instanceId, 0) != 0 || length < 2)
            return null;
        char[] buffer = new char[length];
        if (CM_Get_Device_Interface_ListW(ref disk, instanceId, buffer, length, 0) != 0)
            return null;
        string path = new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return path.Length == 0 ? null : StorageNumber(path)?.Number;
    }

    private static (uint Type, uint Number)? StorageNumber(string path)
    {
        // Opened without read or write access: only the device number is asked for.
        using SafeFileHandle handle = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (handle.IsInvalid)
            return null;
        byte[] data = new byte[12];
        if (
            !DeviceIoControl(handle, 0x2D1080, IntPtr.Zero, 0, data, (uint)data.Length, out uint done, IntPtr.Zero)
            || done < 12
        )
            return null;
        return (BitConverter.ToUInt32(data, 0), BitConverter.ToUInt32(data, 4));
    }

    private static Dictionary<uint, List<UsbVolume>> VolumesByDiskNumber()
    {
        var result = new Dictionary<uint, List<UsbVolume>>();
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType is not (DriveType.Removable or DriveType.Fixed))
                continue;
            string letter = drive.Name.TrimEnd('\\');
            if (StorageNumber(@"\\.\" + letter) is not (7, uint number))
                continue; // FILE_DEVICE_DISK
            string label = "";
            try
            {
                if (drive.IsReady)
                    label = drive.VolumeLabel;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (!result.TryGetValue(number, out List<UsbVolume>? list))
                result[number] = list = [];
            list.Add(new UsbVolume(letter + "\\", label));
        }
        return result;
    }

    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_ID_List_SizeW(out uint length, string? filter, uint flags);

    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_ID_ListW(string? filter, [Out] char[] buffer, uint length, uint flags);

    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)]
    private static extern uint CM_Locate_DevNodeW(out uint node, string id, uint flags);

    [DllImport("cfgmgr32")]
    private static extern uint CM_Get_Child(out uint child, uint node, uint flags);

    [DllImport("cfgmgr32")]
    private static extern uint CM_Get_Sibling(out uint sibling, uint node, uint flags);

    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_IDW(uint node, [Out] char[] buffer, uint length, uint flags);

    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_DevNode_Registry_PropertyW(
        uint node,
        uint property,
        out uint type,
        [Out] byte[] buffer,
        ref uint length,
        uint flags
    );

    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_Interface_List_SizeW(
        out uint length,
        ref Guid interfaceClass,
        string deviceId,
        uint flags
    );

    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_Interface_ListW(
        ref Guid interfaceClass,
        string deviceId,
        [Out] char[] buffer,
        uint length,
        uint flags
    );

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

    [DllImport("kernel32", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle handle,
        uint code,
        IntPtr input,
        uint inputLength,
        [Out] byte[] output,
        uint outputLength,
        out uint returned,
        IntPtr overlapped
    );
}
