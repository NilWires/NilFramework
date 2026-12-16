using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using NilFramework.Scheduling;

namespace NilFramework.Networking;

/// <summary>Exclusive serialized plaintext TCP reader. Pump Scheduler to progress.</summary>
public sealed class MqttFrameReceiver : IDisposable
{
    sealed class Request
    {
        internal readonly TaskCompletionSource<byte[]> Promise = new TaskCompletionSource<byte[]>();
        internal readonly CancellationToken Token;
        internal readonly long Started;
        internal readonly int Timeout;
        internal readonly Exception Canceled,
            TimedOut,
            Disposed;
        internal CancellationTokenRegistration Registration;
        internal Timer Timer;

        internal Request(int timeout, CancellationToken token)
        {
            Token = token;
            Timeout = timeout;
            Started = Scheduler.NowTicks;
            Canceled = new OperationCanceledException(token);
            TimedOut = new TimeoutException("MQTT frame deadline expired.");
            Disposed = new ObjectDisposedException(nameof(MqttFrameReceiver));
        }
    }

    readonly Socket socket;
    readonly bool ownsSocket;
    readonly MqttFrameDecoder decoder;
    readonly byte[] bytes = new byte[256];
    Request current;
    int at,
        end;
    bool closing,
        disposed,
        faulted;

    public MqttFrameReceiver(Socket socket, bool ownsSocket = false, int maximumPacketBytes = 65536)
    {
        if (socket == null)
            throw new ArgumentNullException(nameof(socket));
        if (!socket.Connected || socket.SocketType != SocketType.Stream)
            throw new ArgumentException("A connected exclusive TCP socket is required.", nameof(socket));
        decoder = new MqttFrameDecoder(maximumPacketBytes);
        this.socket = socket;
        this.ownsSocket = ownsSocket;
    }

    public bool IsFaulted => faulted;

    void Alive()
    {
        if (closing)
            throw new ObjectDisposedException(nameof(MqttFrameReceiver));
        if (faulted)
            throw new InvalidOperationException("The MQTT transport is faulted; create a new connection.");
    }

    // The wrapper preserves cancellation state without allocating an exception at
    // completion. An await never needs a bounded continuation slot (the method owns
    // its continuation), so this finally always observes the suspended request.
    public async Task<byte[]> ReceiveFrameAsync(
        int millisecondsTimeout = 30000,
        CancellationToken cancellationToken = default
    )
    {
        Request request = null;
        try
        {
            return await Begin(millisecondsTimeout, cancellationToken, out request);
        }
        finally
        {
            if (request != null && ReferenceEquals(current, request))
                Release(request);
        }
    }

    Task<byte[]> Begin(int timeout, CancellationToken token, out Request request)
    {
        request = null;
        Alive();
        if (timeout < Timeout.Infinite)
            throw new ArgumentOutOfRangeException(nameof(timeout));
        if (current != null)
            throw new InvalidOperationException("A frame receive is already pending.");
        if (token.IsCancellationRequested)
            return Task.FromCanceled<byte[]>(token);
        if (timeout == 0)
            return Task.FromException<byte[]>(new TimeoutException("MQTT frame deadline expired."));
        var pending = new Request(timeout, token);
        request = pending;
        current = pending;
        try
        {
            if (token.CanBeCanceled)
                pending.Registration = token.Register(Cancel, pending);
            pending.Timer = new Timer(Pump, pending, 0, 1);
        }
        catch
        {
            Release(pending);
            throw;
        }
        return pending.Promise.Task;
    }

    void Release(Request request)
    {
        if (!ReferenceEquals(current, request))
            return;
        current = null;
        request.Timer?.Dispose();
        request.Registration.Dispose();
    }

    void Cancel(object state)
    {
        var request = (Request)state;
        if (!ReferenceEquals(current, request))
            return;
        Release(request);
        request.Promise.TrySetException(request.Canceled);
    }

    void Error(Request request, Exception error, bool fatal)
    {
        if (!ReferenceEquals(current, request))
            return;
        if (fatal)
        {
            faulted = true;
            decoder.Reset();
            at = end = 0;
        }
        Release(request);
        request.Promise.TrySetException(error);
    }

    void Pump(object state)
    {
        var request = (Request)state;
        if (!ReferenceEquals(current, request) || closing)
            return;
        try
        {
            if (request.Token.IsCancellationRequested)
            {
                Cancel(request);
                return;
            }
            long elapsed = Scheduler.NowTicks - request.Started;
            if (elapsed < 0)
                throw new IOException("The monotonic clock moved backwards.");
            if (request.Timeout >= 0 && elapsed >= (long)request.Timeout * TimeSpan.TicksPerMillisecond)
            {
                Error(request, request.TimedOut, false);
                return;
            }
            int budget = 4096;
            while (budget > 0)
            {
                if (at < end)
                {
                    int count = end - at;
                    if (count > budget)
                        count = budget;
                    int used = decoder.Push(bytes, at, count);
                    at += used;
                    budget -= used;
                    if (decoder.HasFrame)
                    {
                        byte[] packet = decoder.TakeFrame();
                        Release(request);
                        request.Promise.TrySetResult(packet);
                        return;
                    }
                    if (used == 0)
                        throw new IOException("MQTT framing made no progress.");
                    continue;
                }
                int available = socket.Available;
                if (available == 0)
                {
                    if (socket.Poll(0, SelectMode.SelectRead))
                    {
                        decoder.CompleteInput();
                        throw new IOException("The MQTT connection closed.");
                    }
                    return;
                }
                int take = available;
                if (take > bytes.Length)
                    take = bytes.Length;
                if (take > budget)
                    take = budget;
                int received = socket.Receive(bytes, 0, take, SocketFlags.None);
                if (received == 0)
                {
                    decoder.CompleteInput();
                    throw new IOException("The MQTT connection closed.");
                }
                if (received < 0 || received > take)
                    throw new IOException("Invalid socket receive result.");
                at = 0;
                end = received;
            }
        }
        catch (Exception error)
        {
            Error(request, error, true);
        }
    }

    public void Dispose()
    {
        if (disposed)
            return;
        closing = true;
        var request = current;
        if (request != null)
        {
            Release(request);
            request.Promise.TrySetException(request.Disposed);
        }
        decoder.Reset();
        at = end = 0;
        if (ownsSocket)
            socket.Dispose();
        disposed = true;
    }
}
