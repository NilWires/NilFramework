using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using nanoFramework.Runtime.Native;
using NilFramework.Scheduling;

namespace nanoFramework.Networking;

// SNTP client (RFC 4330, unicast) over a UDP socket. It sets the system clock and
// DateTime.UtcNow. The exchange is driven by a scheduler timer and never waits for the
// server inside a call; only the name lookup holds the application.
public static class Sntp
{
    private const int Port = 123,
        ReplyTimeout = 3000,
        PollPeriod = 50,
        RefreshPeriod = 3600000,
        RetryLimit = 60000;
    private const long Epoch1900 = 599266080000000000;
    private static readonly byte[] request = new byte[48],
        reply = new byte[68];
    private static Timer timer;
    private static Socket socket;
    private static IPAddress peer;
    private static long sent;
    private static int server,
        failures,
        stamp;
    private static bool synchronized;
    public static string Server1 { get; set; } = "0.pool.ntp.org";
    public static string Server2 { get; set; } = "1.pool.ntp.org";
    public static bool IsEnabled => timer != null;

    // True once a server has answered since the start of the application.
    public static bool IsSynchronized => synchronized;

    // Asks now and then once an hour. Until the first answer it asks again after 2 s, 4 s and
    // so on up to a minute, so it may be started before the network is joined.
    public static void Start()
    {
        if (timer != null)
            return;
        failures = 0;
        Drop();
        timer = new Timer(Step, null, 0, Timeout.Infinite);
    }

    public static void Stop()
    {
        if (timer != null)
            timer.Dispose();
        timer = null;
        Drop();
    }

    // One request right away. Outside a timer or event handler it waits for the answer with
    // the scheduler running and returns whether the clock was set. Inside one it only
    // schedules the request and returns false.
    public static bool UpdateNow()
    {
        bool periodic = IsEnabled;
        if (Scheduler.IsPumping)
        {
            if (!periodic)
                throw new InvalidOperationException("Start SNTP before asking for an update inside a handler.");
            if (socket == null)
                timer.Change(0, Timeout.Infinite);
            return false;
        }
        if (periodic)
            timer.Change(Timeout.Infinite, Timeout.Infinite);
        Drop();
        bool before = synchronized;
        synchronized = false;
        server = 0;
        bool asked = Ask();
        while (asked && socket != null)
        {
            Scheduler.RunOnce();
            Thread.Sleep(1);
            if (socket != null)
                asked = Answer();
        }
        bool done = synchronized;
        synchronized = before || done;
        Drop();
        Schedule(done);
        return done;
    }

    private static void Drop()
    {
        if (socket != null)
        {
            try
            {
                socket.Close();
            }
            catch (Exception) { }
        }
        socket = null;
    }

    private static void Schedule(bool success)
    {
        if (timer == null)
            return;
        if (success)
        {
            failures = 0;
            timer.Change(RefreshPeriod, Timeout.Infinite);
            return;
        }
        int delay = failures < 5 ? 2000 << failures : RetryLimit;
        if (failures < 5)
            failures++;
        timer.Change(delay, Timeout.Infinite);
    }

    private static void Step(object state)
    {
        if (socket == null)
        {
            server = 0;
            if (!Ask())
            {
                Schedule(false);
                return;
            }
            timer.Change(PollPeriod, Timeout.Infinite);
            return;
        }
        if (Answer())
        {
            if (socket != null)
                timer.Change(PollPeriod, Timeout.Infinite);
            else
                Schedule(true);
        }
        else
            Schedule(false);
    }

    // Sends a request to the next server that has an address. False when none is left.
    private static bool Ask()
    {
        while (server < 2)
        {
            string host = server == 0 ? Server1 : Server2;
            server++;
            if (host == null || host.Length == 0)
                continue;
            try
            {
                peer = null;
                var addresses = Dns.GetHostAddresses(host);
                for (int i = 0; i < addresses.Length && peer == null; i++)
                    if (addresses[i].AddressFamily == AddressFamily.InterNetwork)
                        peer = addresses[i];
                if (peer == null)
                    continue;
                socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                socket.ReceiveTimeout = 1;
                Array.Clear(request, 0, request.Length);
                request[0] = 0x23; // no leap warning, version 4, client
                // The server returns the transmit time of the request; an answer to another request,
                // or one made up without seeing ours, does not carry it.
                long now = Scheduler.NowTicks;
                stamp = unchecked(stamp * 1103515245 + 12345 + (int)now);
                for (int i = 0; i < 4; i++)
                {
                    request[40 + i] = (byte)(now >> (8 * i));
                    request[44 + i] = (byte)(stamp >> (8 * i));
                }
                socket.SendTo(request, new IPEndPoint(peer, Port));
                sent = Scheduler.NowTicks;
                return true;
            }
            catch (SocketException)
            {
                Drop();
            }
        }
        return false;
    }

    // Looks for the answer without waiting. True while the exchange goes on or has set the
    // clock (the socket is then closed); false when every server has failed.
    private static bool Answer()
    {
        try
        {
            while (socket.Poll(0, SelectMode.SelectRead))
            {
                EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                int count = socket.ReceiveFrom(reply, ref from);
                long received = Scheduler.NowTicks;
                if (!Valid(count, from))
                    continue;
                uint seconds = ((uint)reply[40] << 24) | ((uint)reply[41] << 16) | ((uint)reply[42] << 8) | reply[43];
                uint fraction = ((uint)reply[44] << 24) | ((uint)reply[45] << 16) | ((uint)reply[46] << 8) | reply[47];
                // Seconds count from 1900 and wrap in 2036; a value below 1968 belongs to the next era.
                long whole = seconds;
                if ((seconds & 0x80000000u) == 0)
                    whole += 0x100000000L;
                long ticks =
                    Epoch1900
                    + whole * TimeSpan.TicksPerSecond
                    + (long)(((ulong)fraction * 10000000UL) >> 32)
                    + (received - sent) / 2;
                var time = new DateTime(ticks, DateTimeKind.Utc);
                Drop();
                if (!Rtc.SetSystemTime(time))
                    Scheduler.SetUtcNow(time);
                synchronized = true;
                return true;
            }
        }
        catch (SocketException)
        {
            Drop();
            return Ask();
        }
        if (Scheduler.NowTicks - sent < (long)ReplyTimeout * TimeSpan.TicksPerMillisecond)
            return true;
        Drop();
        return Ask();
    }

    private static bool Valid(int count, EndPoint from)
    {
        if (count < 48 || from is not IPEndPoint ip || ip.Port != Port || !ip.Address.Equals(peer))
            return false;
        int mode = reply[0] & 7,
            leap = reply[0] >> 6,
            stratum = reply[1];
        // Stratum 0 is a refusal ("kiss of death"); leap 3 is a server that has no time itself.
        if (mode != 4 || leap == 3 || stratum == 0 || stratum > 15)
            return false;
        for (int i = 0; i < 8; i++)
            if (reply[24 + i] != request[40 + i])
                return false;
        for (int i = 40; i < 48; i++)
            if (reply[i] != 0)
                return true;
        return false;
    }
}
