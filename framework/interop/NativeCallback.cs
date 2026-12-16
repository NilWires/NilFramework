using System;

namespace NilFramework.Interop;

/// <summary>Strongly rooted, synchronous numeric or explicit-marshalling callback registration.</summary>
public sealed class NativeCallback : IDisposable
{
    private int token;

    private NativeCallback() { }

    public static NativeCallback Register<T>(T callback)
        where T : Delegate
    {
        // Allocate before publishing the native handle: OOM cannot orphan it.
        var registration = new NativeCallback();
        registration.token = CallbackRuntime.Register(callback);
        return registration;
    }

    public static NativeCallback RegisterMarshalled<T>(T callback)
        where T : Delegate
    {
        var registration = new NativeCallback();
        registration.token = CallbackRuntime.RegisterMarshalled(callback);
        return registration;
    }

    public int Token
    {
        get
        {
            if (token == 0)
                throw new InvalidOperationException("Callback is disposed.");
            return token;
        }
    }
    public bool IsRegistered => token != 0 && CallbackRuntime.IsRegistered(token) != 0;

    public Exception? TakeException() => CallbackRuntime.TakeException(Token);

    public void ThrowIfFailed(int status)
    {
        if (status == 0)
            return;
        Exception? error = TakeException();
        if (error != null)
            throw error;
        throw new InvalidOperationException("Native callback failed.");
    }

    public void Dispose()
    {
        if (token == 0)
            return;
        int status = CallbackRuntime.Unregister(token);
        if (status != 0 && status != 1)
            throw new InvalidOperationException("Callback is active or cannot be disposed in this context.");
        token = 0;
    }
}

/* These bodies keep normal C# builds valid. NilFramework lowers these exact
 * signatures to runtime operations with the current HaContext. */
internal static class CallbackRuntime
{
    internal static int Register<T>(T callback)
        where T : Delegate => throw new NotSupportedException("NilFramework AOT callback intrinsic");

    internal static int RegisterMarshalled<T>(T callback)
        where T : Delegate => throw new NotSupportedException("NilFramework AOT marshalling intrinsic");

    internal static int Unregister(int token) => throw new NotSupportedException("NilFramework AOT callback intrinsic");

    internal static int IsRegistered(int token) =>
        throw new NotSupportedException("NilFramework AOT callback intrinsic");

    internal static Exception? TakeException(int token) =>
        throw new NotSupportedException("NilFramework AOT callback intrinsic");
}
