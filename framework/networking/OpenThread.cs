using System;
using System.Runtime.InteropServices;
using NilFramework.Interop;

namespace NilFramework.Networking;

public enum ThreadRole
{
    Disabled = 0,
    Detached = 1,
    Child = 2,
    Router = 3,
    Leader = 4,
}

public sealed class ThreadDatagram
{
    public byte[] Address { get; }
    public byte[] Data { get; }
    public int Port { get; }

    internal ThreadDatagram(byte[] address, byte[] data, int port)
    {
        Address = address;
        Data = data;
        Port = port;
    }
}

public sealed class ThreadRoleChangedEventArgs : EventArgs
{
    public ThreadRole Role { get; }

    internal ThreadRoleChangedEventArgs(ThreadRole role)
    {
        Role = role;
    }
}

public delegate void ThreadRoleChanged(OpenThreadNode sender, ThreadRoleChangedEventArgs args);
public delegate void ThreadDatagramReceived(OpenThreadNode sender, ThreadDatagram datagram);
internal delegate void ThreadNativeEvent(int kind, int a, int b, int c);

public sealed class OpenThreadNode : IDisposable
{
    private int handle = -1;
    private NativeCallback? callback;
    private bool pumping;

    private OpenThreadNode() { }

    public event ThreadRoleChanged? RoleChanged;
    public event ThreadDatagramReceived? DatagramReceived;

    public static OpenThreadNode Open(byte[] activeDataset, int localPort)
    {
        if (activeDataset == null)
            throw new ArgumentNullException("activeDataset");
        if (activeDataset.Length > 254 || localPort < 1 || localPort > 65535)
            throw new ArgumentOutOfRangeException("configuration");
        var node = new OpenThreadNode();
        node.callback = NativeCallback.RegisterMarshalled<ThreadNativeEvent>(new ThreadNativeEvent(node.Deliver));
        try
        {
            int h = NativeOpen(node.callback.Token, localPort, activeDataset, activeDataset.Length);
            Check(h);
            node.handle = h;
            return node;
        }
        catch
        {
            node.callback.Dispose();
            throw;
        }
    }

    // Empty dataset means use an existing commissioned dataset; no generated defaults.
    public static OpenThreadNode OpenStored(int localPort) => Open(new byte[0], localPort);

    private void Validate()
    {
        if (handle < 0)
            throw new InvalidOperationException("Thread node is disposed.");
    }

    private static void Check(int status)
    {
        if (status < 0)
            throw new InvalidOperationException("OpenThread adapter failed.");
    }

    public ThreadRole Role
    {
        get
        {
            Validate();
            int role = NativeRole(handle);
            Check(role);
            return (ThreadRole)role;
        }
    }
    public int DroppedEvents
    {
        get
        {
            Validate();
            int count = NativeDropped(handle);
            Check(count);
            return count;
        }
    }
    public byte[] LocalAddress
    {
        get
        {
            Validate();
            var address = new byte[16];
            Check(NativeAddress(handle, address, 16));
            return address;
        }
    }

    public void Send(byte[] address, int port, byte[] data)
    {
        Validate();
        if (address == null || data == null)
            throw new ArgumentNullException("buffer");
        if (address.Length != 16 || data.Length > 512 || port < 1 || port > 65535)
            throw new ArgumentOutOfRangeException("datagram");
        Check(NativeSend(handle, address, address.Length, port, data, data.Length));
    }

    private void Deliver(int kind, int a, int b, int c)
    {
        if (kind == 0)
        {
            RoleChanged?.Invoke(this, new ThreadRoleChangedEventArgs((ThreadRole)a));
            return;
        }
        if (kind != 1 || b < 0 || b > 512 || c < 1 || c > 65535)
            throw new InvalidOperationException("Invalid Thread event.");
        var handler = DatagramReceived;
        if (handler == null)
            return;
        var data = new byte[b];
        var address = new byte[16];
        Check(NativeCopy(handle, a, data, b, address, 16));
        var datagram = new ThreadDatagram(address, data, c);
        handler(this, datagram);
    }

    public int Poll(int budget = 8)
    {
        Validate();
        if (pumping)
            throw new InvalidOperationException("Thread dispatcher cannot be reentered.");
        if (budget < 1 || budget > 8)
            throw new ArgumentOutOfRangeException("budget");
        pumping = true;
        try
        {
            int token = 0,
                processed = 0;
            int status = NativePump(handle, budget, ref token, ref processed);
            if (status < 0)
            {
                var error = callback!.TakeException();
                if (error != null)
                    throw error;
                Check(status);
            }
            return processed;
        }
        finally
        {
            pumping = false;
        }
    }

    public void Dispose()
    {
        if (handle < 0)
            return;
        if (pumping)
            throw new InvalidOperationException("Dispose after Thread callback returns.");
        Check(NativeClose(handle));
        handle = -1;
        callback!.Dispose();
        callback = null;
        RoleChanged = null;
        DatagramReceived = null;
    }

    [DllImport("nilframework", EntryPoint = "hex_ot_open", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeOpen(int token, int port, byte[] dataset, int length);

    [DllImport("nilframework", EntryPoint = "hex_ot_close", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeClose(int handle);

    [DllImport("nilframework", EntryPoint = "hex_ot_role", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeRole(int handle);

    [DllImport("nilframework", EntryPoint = "hex_ot_dropped", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeDropped(int handle);

    [DllImport("nilframework", EntryPoint = "hex_ot_address", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeAddress(int handle, byte[] address, int length);

    [DllImport("nilframework", EntryPoint = "hex_ot_send", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeSend(
        int handle,
        byte[] address,
        int addressLength,
        int port,
        byte[] data,
        int length
    );

    [DllImport("nilframework", EntryPoint = "hex_ot_copy", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeCopy(
        int handle,
        int ticket,
        byte[] data,
        int length,
        byte[] address,
        int addressLength
    );

    [DllImport("nilframework", EntryPoint = "hex_ot_pump", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativePump(int handle, int budget, ref int token, ref int processed);
}
