using System;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using NilFramework.Scheduling;

namespace nanoFramework.Networking;

public enum NetworkHelperStatus
{
    None,
    Started,
    NetworkIsReady,
    FailedNoNetworkInterface,
    TokenExpiredWaitingIPAddress,
    TokenExpiredWaitingDateTime,
    ErrorConnetingToWiFiWhileScanning,
    ExceptionOccurred,
    Reconnecting,
}

public class IPConfiguration
{
    public string IPAddress { get; set; }
    public string IPSubnetMask { get; set; }
    public string IPGatewayAddress { get; set; }
    public string[] IPDns { get; set; }

    public IPConfiguration(
        string ipv4Address,
        string ipv4SubnetMask,
        string ipv4GatewayAddress,
        string[] ipv4DnsAddresses = null
    )
    {
        IPAddress = ipv4Address;
        IPSubnetMask = ipv4SubnetMask;
        IPGatewayAddress = ipv4GatewayAddress;
        IPDns = ipv4DnsAddresses;
    }
}

// Single-owner cooperative helper. The application must pump Scheduler for
// background monitoring. No SDK networking task or managed thread is created.
public static class NetworkHelper
{
    private static readonly ManualResetEvent ready = new ManualResetEvent(false);
    private static Timer monitor;
    private static NetworkInterface selected;
    private static bool requiresTime,
        connecting;
    public static ManualResetEvent NetworkReady => ready;
    public static NetworkHelperStatus Status { get; private set; }
    public static Exception HelperException { get; internal set; }

    private static NetworkInterface Select(IPConfiguration config)
    {
        var all = NetworkInterface.GetAllNetworkInterfaces();
        for (int i = 0; i < all.Length; i++)
            if (all[i].NetworkInterfaceType == NetworkInterfaceType.Ethernet)
            {
                var n = all[i];
                if (config != null)
                {
                    n.EnableStaticIPv4(config.IPAddress, config.IPSubnetMask, config.IPGatewayAddress);
                    if (config.IPDns != null)
                        n.EnableStaticIPv4Dns(config.IPDns);
                }
                return n;
            }
        return null;
    }

    private static bool HasAddress(NetworkInterface n) => n.IsUp && n.IPv4Address != "0.0.0.0";

    private static bool HasTime() => DateTime.UtcNow.Year >= 2021;

    private static bool CheckReady(NetworkInterface n, bool dateTime) => HasAddress(n) && (!dateTime || HasTime());

    public static void SetupNetworkHelper(bool requiresDateTime = false) => SetupNetworkHelper(null, requiresDateTime);

    public static void SetupNetworkHelper(IPConfiguration ipConfiguration, bool requiresDateTime = false)
    {
        if (monitor != null || connecting)
            throw new InvalidOperationException("Network helper is already active.");
        ready.Reset();
        HelperException = null;
        Status = NetworkHelperStatus.Started;
        try
        {
            selected = Select(ipConfiguration);
            if (selected == null)
            {
                Status = NetworkHelperStatus.FailedNoNetworkInterface;
                throw new NotSupportedException("No Ethernet interface configured.");
            }
            requiresTime = requiresDateTime;
            monitor = new Timer(Poll, null, Timeout.Infinite, Timeout.Infinite);
            Poll(null);
            monitor.Change(250, 250);
        }
        catch (Exception e)
        {
            if (monitor != null)
                monitor.Dispose();
            monitor = null;
            selected = null;
            HelperException = e;
            if (Status != NetworkHelperStatus.FailedNoNetworkInterface)
                Status = NetworkHelperStatus.ExceptionOccurred;
            throw;
        }
    }

    private static void Poll(object state)
    {
        try
        {
            if (selected != null && CheckReady(selected, requiresTime))
            {
                ready.Set();
                Status = NetworkHelperStatus.NetworkIsReady;
                HelperException = null;
            }
            else
            {
                ready.Reset();
                Status = NetworkHelperStatus.Reconnecting;
            }
        }
        catch (Exception e)
        {
            ready.Reset();
            Status = NetworkHelperStatus.ExceptionOccurred;
            HelperException = e;
        }
    }

    public static bool SetupAndConnectNetwork(CancellationToken token = default, bool requiresDateTime = false) =>
        SetupAndConnectNetwork(null, token, requiresDateTime);

    public static bool SetupAndConnectNetwork(
        IPConfiguration ipConfiguration,
        CancellationToken token = default,
        bool requiresDateTime = false
    )
    {
        if (monitor != null || connecting)
            throw new InvalidOperationException("Network helper is already active.");
        if (Scheduler.IsPumping)
            throw new InvalidOperationException("Blocking network setup cannot reenter the scheduler.");
        connecting = true;
        try
        {
            ready.Reset();
            HelperException = null;
            Status = NetworkHelperStatus.Started;
            var n = Select(ipConfiguration);
            if (n == null)
            {
                Status = NetworkHelperStatus.FailedNoNetworkInterface;
                return false;
            }
            while (true)
            {
                bool address = HasAddress(n);
                if (token.IsCancellationRequested)
                {
                    Status =
                        address && requiresDateTime
                            ? NetworkHelperStatus.TokenExpiredWaitingDateTime
                            : NetworkHelperStatus.TokenExpiredWaitingIPAddress;
                    return false;
                }
                if (address && (!requiresDateTime || HasTime()))
                {
                    ready.Set();
                    Status = NetworkHelperStatus.NetworkIsReady;
                    return true;
                }
                Scheduler.RunOnce();
                Thread.Sleep(1);
            }
        }
        catch (Exception e)
        {
            HelperException = e;
            Status = NetworkHelperStatus.ExceptionOccurred;
            return false;
        }
        finally
        {
            connecting = false;
        }
    }

    public static void Reset()
    {
        if (connecting)
            throw new InvalidOperationException("Cannot reset a blocking setup in progress.");
        if (monitor != null)
            monitor.Dispose();
        monitor = null;
        selected = null;
        requiresTime = false;
        ready.Reset();
        HelperException = null;
        Status = NetworkHelperStatus.None;
    }
}
