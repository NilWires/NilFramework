using System;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace System.Device.Wifi;

public enum WifiReconnectionKind
{
    Automatic,
    Manual,
}

public enum WifiConnectionStatus
{
    AccessRevoked,
    InvalidCredential,
    NetworkNotAvailable,
    Success,
    Timeout,
    UnspecifiedFailure,
    UnsupportedAuthenticationProtocol,
}

public enum WifiNetworkKind
{
    Adhoc,
    Any,
    Infrastructure,
}

public delegate void AvailableNetworksChangedEventHandler(WifiAdapter sender, object e);

public class WifiConnectionResult
{
    public WifiConnectionStatus ConnectionStatus { get; }

    internal WifiConnectionResult(WifiConnectionStatus status)
    {
        ConnectionStatus = status;
    }
}

public class WifiAvailableNetwork
{
    public string Bsid { get; internal set; } = "";
    public string Ssid { get; internal set; } = "";
    internal sbyte Rssi;
    public WifiNetworkKind NetworkKind => WifiNetworkKind.Any;
    public double NetworkRssiInDecibelMilliwatts => Rssi;
    public byte SignalBars =>
        (byte)(
            Rssi > -55 ? 4
            : Rssi > -75 ? 3
            : Rssi > -85 ? 2
            : Rssi > -96 ? 1
            : 0
        );
}

public class WifiNetworkReport
{
    public WifiAvailableNetwork[] AvailableNetworks { get; }

    internal WifiNetworkReport(WifiAvailableNetwork[] networks)
    {
        AvailableNetworks = networks;
    }
}

public sealed class WifiAdapter : IDisposable
{
    private readonly int adapter;
    private bool disposed;
    private int ticket;
    private Timer scanTimer;
    private WifiNetworkReport report = new WifiNetworkReport(new WifiAvailableNetwork[0]);
    public int NetworkInterface { get; }
    public event AvailableNetworksChangedEventHandler AvailableNetworksChanged;

    private WifiAdapter(int index)
    {
        adapter = index;
        NetworkInterface = Check(Interface(index));
    }

    private static int Check(int n)
    {
        if (n == -6)
            throw new NotSupportedException("Wi-Fi provider/capability is not installed.");
        if (n < 0)
            throw new SocketException(-n);
        return n;
    }

    private void Ready()
    {
        if (disposed)
            throw new ObjectDisposedException(nameof(WifiAdapter));
    }

    private static byte[] Text(string text, int max, bool empty)
    {
        if (text == null)
            throw new ArgumentNullException(nameof(text));
        for (int i = 0; i < text.Length; i++)
            if (text[i] == '\0')
                throw new ArgumentException("NUL in Wi-Fi text.");
        var bytes = new UTF8Encoding(false, true).GetBytes(text);
        if ((!empty && bytes.Length == 0) || bytes.Length > max)
            throw new ArgumentException("Wi-Fi UTF-8 field exceeds its limit.");
        return bytes;
    }

    public static WifiAdapter[] FindAllAdapters()
    {
        int n = Check(Count());
        if (n > 4)
            throw new SocketException((int)SocketError.Fault);
        var all = new WifiAdapter[n];
        for (int i = 0; i < n; i++)
            all[i] = new WifiAdapter(i);
        return all;
    }

    public WifiNetworkReport NetworkReport
    {
        get
        {
            Ready();
            return report;
        }
    }

    public WifiConnectionResult Connect(
        WifiAvailableNetwork availableNetwork,
        WifiReconnectionKind reconnectionKind,
        string passwordCredential
    )
    {
        if (availableNetwork == null)
            throw new ArgumentNullException(nameof(availableNetwork));
        return Connect(availableNetwork.Ssid, reconnectionKind, passwordCredential);
    }

    public WifiConnectionResult Connect(string ssid, WifiReconnectionKind reconnectionKind, string passwordCredential)
    {
        Ready();
        if (reconnectionKind < WifiReconnectionKind.Automatic || reconnectionKind > WifiReconnectionKind.Manual)
            throw new ArgumentOutOfRangeException(nameof(reconnectionKind));
        byte[] name = Text(ssid, 32, false),
            password = Text(passwordCredential, 64, true);
        try
        {
            // The wait runs the scheduler, so timers and events of the application keep working. Inside
            // a scheduler callback, or with a provider that cannot report progress, it stays in the native call.
            int status,
                started = NilFramework.Scheduling.Scheduler.IsPumping
                    ? -6
                    : ConnectBegin(adapter, name, name.Length, password, password.Length, (int)reconnectionKind);
            if (started == -6)
                status = Check(
                    NativeConnect(adapter, name, name.Length, password, password.Length, (int)reconnectionKind)
                );
            else
            {
                Check(started);
                while ((status = Check(ConnectPoll(adapter)) - 1) < 0)
                {
                    NilFramework.Scheduling.Scheduler.RunOnce();
                    Thread.Sleep(1);
                }
            }
            if (status > 6)
                throw new SocketException((int)SocketError.Fault);
            return new WifiConnectionResult((WifiConnectionStatus)status);
        }
        finally
        {
            for (int i = 0; i < password.Length; i++)
                password[i] = 0;
        }
    }

    public void Disconnect()
    {
        Ready();
        StopScan();
        Check(NativeDisconnect(adapter));
    }

    public void SetDeviceName(string deviceName)
    {
        Ready();
        var bytes = Text(deviceName, 32, false);
        Check(Name(adapter, bytes, bytes.Length));
    }

    public void ScanAsync()
    {
        Ready();
        if (ticket != 0)
            throw new InvalidOperationException("Scan is already active.");
        var timer = new Timer(Poll, null, Timeout.Infinite, Timeout.Infinite);
        try
        {
            ticket = Check(ScanStart(adapter));
            if (ticket == 0)
                throw new SocketException((int)SocketError.Fault);
            scanTimer = timer;
            timer.Change(0, 1);
        }
        catch
        {
            timer.Dispose();
            scanTimer = null;
            if (ticket != 0)
            {
                int old = ticket;
                ticket = 0;
                Check(ScanCancel(old));
            }
            throw;
        }
    }

    private void StopScan()
    {
        if (scanTimer != null)
            scanTimer.Dispose();
        scanTimer = null;
        if (ticket != 0)
        {
            int old = ticket;
            Check(ScanCancel(old));
            ticket = 0;
        }
    }

    private void Poll(object ignored)
    {
        if (disposed || ticket == 0)
            return;
        try
        {
            if (Check(ScanPoll(ticket)) == 0)
                return;
            var bytes = new byte[640];
            int n = Check(ScanRead(ticket, bytes, 16));
            ticket = 0;
            if (scanTimer != null)
                scanTimer.Dispose();
            scanTimer = null;
            if (n > 16)
                throw new SocketException((int)SocketError.Fault);
            var networks = new WifiAvailableNetwork[n];
            for (int i = 0; i < n; i++)
            {
                int at = i * 40,
                    length = bytes[at + 6];
                if (length > 32)
                    throw new SocketException((int)SocketError.Fault);
                networks[i] = new WifiAvailableNetwork
                {
                    Ssid = Encoding.UTF8.GetString(bytes, at + 8, length),
                    Bsid = NilFramework.CompilerServices.ByteFormatting.ToString(bytes, at, 6),
                    Rssi = unchecked((sbyte)bytes[at + 7]),
                };
            }
            report = new WifiNetworkReport(networks);
        }
        catch
        {
            StopScan();
            throw;
        }
        var handler = AvailableNetworksChanged;
        if (handler != null)
            handler(this, new EventArgs());
    }

    public void Dispose()
    {
        if (disposed)
            return;
        StopScan();
        AvailableNetworksChanged = null;
        disposed = true;
    }

    [DllImport("nilframework", EntryPoint = "hex_wifi_count", CallingConvention = CallingConvention.Cdecl)]
    static extern int Count();

    [DllImport("nilframework", EntryPoint = "hex_wifi_interface", CallingConvention = CallingConvention.Cdecl)]
    static extern int Interface(int adapter);

    [DllImport("nilframework", EntryPoint = "hex_wifi_connect", CallingConvention = CallingConvention.Cdecl)]
    static extern int NativeConnect(int adapter, byte[] ssid, int sn, byte[] password, int pn, int reconnection);

    [DllImport("nilframework", EntryPoint = "hex_wifi_connect_begin", CallingConvention = CallingConvention.Cdecl)]
    static extern int ConnectBegin(int adapter, byte[] ssid, int sn, byte[] password, int pn, int reconnection);

    [DllImport("nilframework", EntryPoint = "hex_wifi_connect_poll", CallingConvention = CallingConvention.Cdecl)]
    static extern int ConnectPoll(int adapter);

    [DllImport("nilframework", EntryPoint = "hex_wifi_disconnect", CallingConvention = CallingConvention.Cdecl)]
    static extern int NativeDisconnect(int adapter);

    [DllImport("nilframework", EntryPoint = "hex_wifi_name", CallingConvention = CallingConvention.Cdecl)]
    static extern int Name(int adapter, byte[] name, int length);

    [DllImport("nilframework", EntryPoint = "hex_wifi_scan_start", CallingConvention = CallingConvention.Cdecl)]
    static extern int ScanStart(int adapter);

    [DllImport("nilframework", EntryPoint = "hex_wifi_scan_poll", CallingConvention = CallingConvention.Cdecl)]
    static extern int ScanPoll(int ticket);

    [DllImport("nilframework", EntryPoint = "hex_wifi_scan_read", CallingConvention = CallingConvention.Cdecl)]
    static extern int ScanRead(int ticket, byte[] records, int capacity);

    [DllImport("nilframework", EntryPoint = "hex_wifi_scan_cancel", CallingConvention = CallingConvention.Cdecl)]
    static extern int ScanCancel(int ticket);
}
