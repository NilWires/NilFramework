using System;

namespace System.Threading;

// Single owner context. No ISR/user callback runs concurrently with this list.
internal sealed class CancellationState
{
    internal bool Requested,
        Disposed;
    private WaitHandle? waitHandle;

    internal WaitHandle GetWaitHandle()
    {
        if (Disposed)
            throw new ObjectDisposedException("CancellationTokenSource");
        if (waitHandle == null)
            waitHandle = new CancellationWaitHandle(this);
        return waitHandle;
    }

    internal void CloseWaitHandle()
    {
        if (waitHandle != null)
        {
            waitHandle.Dispose();
            waitHandle = null;
        }
    }

    internal CancellationNode? First;
    internal int Count;

    internal CancellationTokenRegistration Register(Action? action, Action<object?>? withState, object? state)
    {
        if (Requested)
        {
            if (action != null)
                action();
            else
                withState!(state);
            return default;
        }
        if (Disposed)
            return default;
        if (Count == 64)
            throw new InvalidOperationException("Cancellation callback capacity exceeded (64).");
        var node = new CancellationNode(this, action, withState, state);
        node.Next = First;
        if (First != null)
            First.Previous = node;
        First = node;
        Count++;
        return new CancellationTokenRegistration(node);
    }

    internal void Cancel(bool throwOnFirst)
    {
        if (Requested)
            return;
        Requested = true;
        int capacity = Count,
            count = 0;
        Exception[]? errors = null;
        try
        {
            while (First != null)
            {
                var node = First;
                node.Remove();
                try
                {
                    node.Invoke();
                }
                catch (Exception error)
                {
                    if (throwOnFirst)
                        throw;
                    if (errors == null)
                        errors = new Exception[capacity];
                    errors[count++] = error;
                }
            }
        }
        finally
        {
            Clear();
        }
        if (count != 0)
        {
            var actual = new Exception[count];
            for (int i = 0; i < count; i++)
                actual[i] = errors![i];
            throw new AggregateException(actual);
        }
    }

    internal void Clear()
    {
        while (First != null)
        {
            var node = First;
            node.Remove();
            node.Clear();
        }
    }
}

internal sealed class CancellationNode
{
    internal CancellationState? Owner;
    internal CancellationNode? Previous,
        Next;
    private Action? action;
    private Action<object?>? withState;
    private object? state;

    internal CancellationNode(CancellationState owner, Action? action, Action<object?>? withState, object? state)
    {
        Owner = owner;
        this.action = action;
        this.withState = withState;
        this.state = state;
    }

    internal void Remove()
    {
        var owner = Owner;
        if (owner == null)
            return;
        if (Previous == null)
            owner.First = Next;
        else
            Previous.Next = Next;
        if (Next != null)
            Next.Previous = Previous;
        owner.Count--;
        Owner = null;
        Previous = Next = null;
    }

    internal void Clear()
    {
        action = null;
        withState = null;
        state = null;
    }

    internal void Invoke()
    {
        var a = action;
        var b = withState;
        var argument = state;
        Clear();
        if (a != null)
            a();
        else
            b!(argument);
    }
}

public readonly struct CancellationTokenRegistration : IDisposable
{
    private readonly CancellationNode? node;

    internal CancellationTokenRegistration(CancellationNode node)
    {
        this.node = node;
    }

    public void Dispose()
    {
        if (node != null)
        {
            node.Remove();
            node.Clear();
        }
    }

    public bool Unregister()
    {
        if (node == null || node.Owner == null)
            return false;
        Dispose();
        return true;
    }
}

public readonly struct CancellationToken
{
    private readonly CancellationState? state;
    private static readonly CancellationState neverCanceled = new CancellationState();
    private static readonly CancellationState canceled = new CancellationState { Requested = true };

    internal CancellationToken(CancellationState state)
    {
        this.state = state;
    }

    public CancellationToken(bool canceled)
    {
        state = canceled ? CancellationToken.canceled : null;
    }

    public static CancellationToken None => default;
    public bool IsCancellationRequested => state != null && state.Requested;
    public bool CanBeCanceled => state != null;
    public WaitHandle WaitHandle => (state ?? neverCanceled).GetWaitHandle();

    public void ThrowIfCancellationRequested()
    {
        if (IsCancellationRequested)
            throw new OperationCanceledException(this);
    }

    public CancellationTokenRegistration Register(Action callback)
    {
        if (callback == null)
            throw new ArgumentNullException("callback");
        return state == null ? default : state.Register(callback, null, null);
    }

    public CancellationTokenRegistration Register(Action<object?> callback, object? state)
    {
        if (callback == null)
            throw new ArgumentNullException("callback");
        return this.state == null ? default : this.state.Register(null, callback, state);
    }

    public bool Equals(CancellationToken other) => state == other.state;

    public override bool Equals(object? other) => other is CancellationToken token && Equals(token);

    public override int GetHashCode() => state == null ? 0 : state.GetHashCode();

    public static bool operator ==(CancellationToken left, CancellationToken right) => left.Equals(right);

    public static bool operator !=(CancellationToken left, CancellationToken right) => !left.Equals(right);
}

public sealed class CancellationTokenSource : IDisposable
{
    private readonly CancellationState state = new CancellationState();
    private bool disposed;
    private Timer? timer;
    private CancellationTokenRegistration[]? links;

    public CancellationTokenSource() { }

    public CancellationTokenSource(int millisecondsDelay)
    {
        CancelAfter(millisecondsDelay);
    }

    public CancellationTokenSource(TimeSpan delay)
    {
        CancelAfter(delay);
    }

    private void Validate()
    {
        if (disposed)
            throw new ObjectDisposedException("CancellationTokenSource");
    }

    public CancellationToken Token
    {
        get
        {
            Validate();
            return new CancellationToken(state);
        }
    }
    public bool IsCancellationRequested => state.Requested;

    public void Cancel() => Cancel(false);

    public void Cancel(bool throwOnFirstException)
    {
        Validate();
        var previous = timer;
        timer = null;
        if (previous != null)
            previous.Dispose();
        state.Cancel(throwOnFirstException);
    }

    private void TimedCancel(object? ignored)
    {
        if (!disposed)
            Cancel();
    }

    internal static int Milliseconds(TimeSpan delay, string parameter)
    {
        long value = delay.Ticks / TimeSpan.TicksPerMillisecond;
        if (value < -1 || value > int.MaxValue)
            throw new ArgumentOutOfRangeException(parameter);
        return (int)value;
    }

    public void CancelAfter(TimeSpan delay) => CancelAfter(Milliseconds(delay, "delay"));

    public void CancelAfter(int millisecondsDelay)
    {
        Validate();
        if (millisecondsDelay < -1)
            throw new ArgumentOutOfRangeException("millisecondsDelay");
        if (state.Requested)
            return;
        if (millisecondsDelay < 0)
        {
            if (timer != null)
            {
                timer.Dispose();
                timer = null;
            }
            return;
        }
        if (timer == null)
        {
            if (millisecondsDelay < 0)
                return;
            timer = new Timer(TimedCancel, null, millisecondsDelay, Timeout.Infinite);
        }
        else
            timer.Change(millisecondsDelay, Timeout.Infinite);
    }

    private void LinkedCancel()
    {
        if (!disposed)
            Cancel();
    }

    public static CancellationTokenSource CreateLinkedTokenSource(CancellationToken token) =>
        CreateLinkedTokenSource(new CancellationToken[] { token });

    public static CancellationTokenSource CreateLinkedTokenSource(CancellationToken token1, CancellationToken token2) =>
        CreateLinkedTokenSource(new CancellationToken[] { token1, token2 });

    public static CancellationTokenSource CreateLinkedTokenSource(params CancellationToken[] tokens)
    {
        if (tokens == null)
            throw new ArgumentNullException("tokens");
        if (tokens.Length == 0)
            throw new ArgumentException("At least one token is required.");
        var result = new CancellationTokenSource();
        try
        {
            result.links = new CancellationTokenRegistration[tokens.Length];
            for (int i = 0; i < tokens.Length; i++)
                result.links[i] = tokens[i].Register(result.LinkedCancel);
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        if (timer != null)
        {
            timer.Dispose();
            timer = null;
        }
        if (links != null)
        {
            for (int i = 0; i < links.Length; i++)
                links[i].Dispose();
            links = null;
        }
        state.Disposed = true;
        state.CloseWaitHandle();
        state.Clear();
    }
}
