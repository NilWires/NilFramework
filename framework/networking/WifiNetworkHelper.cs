using System;
using System.Net.NetworkInformation;
using System.Threading;
using global::System.Device.Wifi;
using NilFramework.Scheduling;

namespace nanoFramework.Networking;

// Selected token-based helper API. Network state is observed from the BSP;
// credentials/automatic reconnect persistence belong to the radio provider.
public static class WifiNetworkHelper
{
    private static readonly ManualResetEvent ready = new ManualResetEvent(false);
    private static WifiAdapter wifi;
    private static bool running;
    public static WifiAdapter WifiAdapter => wifi;
    public static ManualResetEvent NetworkReady => ready;
    public static NetworkHelperStatus Status { get; private set; }
    public static Exception HelperException { get; internal set; }

    private static WifiAdapter Select(int id)
    {
        var adapters = global::System.Device.Wifi.WifiAdapter.FindAllAdapters();
        if (id < 0 || id >= adapters.Length)
            throw new NotSupportedException("Requested Wi-Fi adapter is not configured.");
        return adapters[id];
    }

    private static NetworkInterface Interface(WifiAdapter adapter)
    {
        var all = NetworkInterface.GetAllNetworkInterfaces();
        int index = adapter.NetworkInterface;
        if (index < 0 || index >= all.Length || all[index].NetworkInterfaceType != NetworkInterfaceType.Wireless80211)
            throw new NotSupportedException("Station interface is not configured.");
        return all[index];
    }

    private static bool Wait(NetworkInterface network, CancellationToken token, bool time)
    {
        while (true)
        {
            bool address = network.IsUp && network.IPv4Address != "0.0.0.0";
            if (token.IsCancellationRequested)
            {
                Status =
                    address && time
                        ? NetworkHelperStatus.TokenExpiredWaitingDateTime
                        : NetworkHelperStatus.TokenExpiredWaitingIPAddress;
                return false;
            }
            if (address && (!time || DateTime.UtcNow.Year >= 2021))
            {
                ready.Set();
                Status = NetworkHelperStatus.NetworkIsReady;
                return true;
            }
            Scheduler.RunOnce();
            Thread.Sleep(1);
        }
    }

    private static bool Start(
        string ssid,
        string password,
        IPConfiguration config,
        WifiReconnectionKind reconnection,
        bool time,
        int id,
        CancellationToken token,
        bool scan,
        bool reconnect
    )
    {
        if (running || Scheduler.IsPumping)
            throw new InvalidOperationException("Blocking Wi-Fi setup cannot reenter the scheduler.");
        running = true;
        bool selected = false;
        try
        {
            ready.Reset();
            Status = NetworkHelperStatus.Started;
            HelperException = null;
            if (wifi != null)
                wifi.Dispose();
            wifi = null;
            wifi = Select(id);
            var network = Interface(wifi);
            selected = true;
            if (token.IsCancellationRequested)
            {
                Status = NetworkHelperStatus.TokenExpiredWaitingIPAddress;
                return false;
            }
            if (!reconnect)
            {
                wifi.Disconnect();
                if (config == null)
                    network.EnableDhcp();
                else
                {
                    network.EnableStaticIPv4(config.IPAddress, config.IPSubnetMask, config.IPGatewayAddress);
                    if (config.IPDns != null)
                        network.EnableStaticIPv4Dns(config.IPDns);
                }
                if (scan)
                {
                    bool done = false;
                    AvailableNetworksChangedEventHandler completed = (sender, args) =>
                    {
                        done = true;
                    };
                    wifi.AvailableNetworksChanged += completed;
                    try
                    {
                        wifi.ScanAsync();
                        while (!done && !token.IsCancellationRequested)
                        {
                            Scheduler.RunOnce();
                            Thread.Sleep(1);
                        }
                    }
                    finally
                    {
                        wifi.AvailableNetworksChanged -= completed;
                    }
                    if (token.IsCancellationRequested)
                    {
                        wifi.Dispose();
                        Status = NetworkHelperStatus.TokenExpiredWaitingIPAddress;
                        return false;
                    }
                    bool found = false;
                    var available = wifi.NetworkReport.AvailableNetworks;
                    for (int i = 0; i < available.Length; i++)
                        if (available[i].Ssid == ssid)
                            found = true;
                    if (!found)
                    {
                        Status = NetworkHelperStatus.ErrorConnetingToWiFiWhileScanning;
                        return false;
                    }
                }
                var result = wifi.Connect(ssid, reconnection, password);
                if (result.ConnectionStatus != WifiConnectionStatus.Success)
                {
                    HelperException = new InvalidOperationException(
                        "Wi-Fi connection failed: " + result.ConnectionStatus.ToString()
                    );
                    Status = NetworkHelperStatus.ErrorConnetingToWiFiWhileScanning;
                    return false;
                }
            }
            return Wait(network, token, time);
        }
        catch (Exception e)
        {
            HelperException = e;
            Status =
                !selected && e is NotSupportedException
                    ? NetworkHelperStatus.FailedNoNetworkInterface
                    : NetworkHelperStatus.ExceptionOccurred;
            return false;
        }
        finally
        {
            running = false;
        }
    }

    public static bool ConnectDhcp(
        string ssid,
        string password,
        WifiReconnectionKind reconnectionKind = WifiReconnectionKind.Automatic,
        bool requiresDateTime = false,
        int wifiAdapterId = 0,
        CancellationToken token = default
    ) => Start(ssid, password, null, reconnectionKind, requiresDateTime, wifiAdapterId, token, false, false);

    public static bool ScanAndConnectDhcp(
        string ssid,
        string password,
        WifiReconnectionKind reconnectionKind = WifiReconnectionKind.Automatic,
        bool requiresDateTime = false,
        int WifiAdapter = 0,
        CancellationToken token = default
    ) => Start(ssid, password, null, reconnectionKind, requiresDateTime, WifiAdapter, token, true, false);

    public static bool ConnectFixAddress(
        string ssid,
        string password,
        IPConfiguration ipConfiguration,
        WifiReconnectionKind reconnectionKind = WifiReconnectionKind.Automatic,
        bool requiresDateTime = false,
        int WifiAdapter = 0,
        CancellationToken token = default
    )
    {
        if (ipConfiguration == null)
            throw new ArgumentNullException(nameof(ipConfiguration));
        return Start(
            ssid,
            password,
            ipConfiguration,
            reconnectionKind,
            requiresDateTime,
            WifiAdapter,
            token,
            false,
            false
        );
    }

    public static bool Reconnect(
        bool requiresDateTime = false,
        int wifiAdapterId = 0,
        CancellationToken token = default
    ) => Start(null, null, null, WifiReconnectionKind.Automatic, requiresDateTime, wifiAdapterId, token, false, true);

    public static void Disconnect()
    {
        if (running)
            throw new InvalidOperationException("Wi-Fi setup is active.");
        if (wifi != null)
        {
            wifi.Disconnect();
            wifi.Dispose();
            wifi = null;
        }
        ready.Reset();
        Status = NetworkHelperStatus.None;
    }

    public static void Reset()
    {
        if (running)
            throw new InvalidOperationException("Wi-Fi setup is active.");
        if (wifi != null)
            wifi.Dispose();
        wifi = null;
        ready.Reset();
        Status = NetworkHelperStatus.None;
        HelperException = null;
    }
}
