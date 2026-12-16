using System;
using System.Runtime.CompilerServices;
using NilFramework.Scheduling;

namespace System.Threading.Tasks;

public enum TaskStatus
{
    WaitingForActivation = 1,
    RanToCompletion = 5,
    Canceled = 6,
    Faulted = 7,
}

[AsyncMethodBuilder(typeof(NilFramework.Async.AsyncTaskMethodBuilder))]
public partial class Task
{
    private int state;
    private Exception? error;
    private System.AggregateException? aggregate;
    private Exception[]? failures;
    private WorkItem? first,
        last;
    internal IAsyncStateMachine? Owner;
    internal Action? Resume;
    internal WorkItem? Reserved;
    public TaskStatus Status =>
        state == 0 ? TaskStatus.WaitingForActivation
        : state == 1 ? TaskStatus.RanToCompletion
        : state == 2 ? TaskStatus.Faulted
        : TaskStatus.Canceled;
    public bool IsCompleted => state != 0;
    public bool IsCompletedSuccessfully => state == 1;
    public bool IsFaulted => state == 2;
    public bool IsCanceled => state == 3;
    public System.AggregateException? Exception
    {
        get
        {
            if (state != 2)
                return null;
            if (aggregate == null)
                aggregate =
                    failures == null ? new System.AggregateException(error!) : new System.AggregateException(failures);
            return aggregate;
        }
    }
    internal int FaultCount =>
        state != 2 ? 0
        : failures == null ? 1
        : failures.Length;

    internal Exception FaultAt(int index) => failures == null ? error! : failures[index];

    internal Exception? CancellationError => state == 3 ? error : null;

    internal void CompleteFaults(Exception[] errors)
    {
        if (IsCompleted)
            return;
        failures = errors;
        Complete(2, errors[0]);
    }

    internal bool Complete(int kind, Exception? exception)
    {
        if (state != 0)
            return false;
        state = kind;
        error = exception;
        Owner = null;
        Resume = null;
        Reserved = null;
        var item = first;
        first = last = null;
        while (item != null)
        {
            var next = item.Next;
            Scheduler.Schedule(item);
            item = next;
        }
        return true;
    }

    internal void Observe()
    {
        if (state == 0)
            throw new InvalidOperationException("Task is pending; pump Scheduler instead of blocking.");
        if (error != null)
            throw error;
    }

    internal void Continue(Action continuation)
    {
        var item = Scheduler.Reserve(continuation);
        Attach(item);
    }

    internal void Attach(WorkItem item)
    {
        if (state != 0)
        {
            Scheduler.Schedule(item);
            return;
        }
        if (last == null)
            first = item;
        else
            last.Next = item;
        last = item;
    }

    internal void Detach(WorkItem item)
    {
        if (!item.Queued)
        {
            WorkItem? previous = null;
            var current = first;
            while (current != null && current != item)
            {
                previous = current;
                current = current.Next;
            }
            if (current != null)
            {
                if (previous == null)
                    first = current.Next;
                else
                    previous.Next = current.Next;
                if (last == current)
                    last = previous;
            }
        }
        Scheduler.Release(item);
    }

    public NilFramework.Async.TaskAwaiter GetAwaiter() => new NilFramework.Async.TaskAwaiter(this);

    private static Task? completed;
    public static Task CompletedTask
    {
        get
        {
            if (completed == null)
            {
                var task = new Task();
                task.Complete(1, null);
                completed = task;
            }
            return completed;
        }
    }

    public static Task<T> FromResult<T>(T value)
    {
        var task = new Task<T>();
        task.Set(value);
        return task;
    }

    public static Task FromException(Exception error)
    {
        if (error == null)
            throw new ArgumentNullException("error");
        var task = new Task();
        task.Complete(2, error);
        return task;
    }

    public static Task<T> FromException<T>(Exception error)
    {
        if (error == null)
            throw new ArgumentNullException("error");
        var task = new Task<T>();
        task.Complete(2, error);
        return task;
    }

    public static Task FromCanceled(System.Threading.CancellationToken cancellationToken)
    {
        if (!cancellationToken.IsCancellationRequested)
            throw new ArgumentOutOfRangeException("cancellationToken");
        var task = new Task();
        task.Complete(3, new TaskCanceledException(cancellationToken));
        return task;
    }

    public static Task<T> FromCanceled<T>(System.Threading.CancellationToken cancellationToken)
    {
        if (!cancellationToken.IsCancellationRequested)
            throw new ArgumentOutOfRangeException("cancellationToken");
        var task = new Task<T>();
        task.Complete(3, new TaskCanceledException(cancellationToken));
        return task;
    }

    public static NilFramework.Async.YieldAwaitable Yield() => new NilFramework.Async.YieldAwaitable();

    private static readonly DelaySource?[] delays = new DelaySource?[16];

    public static Task Delay(int millisecondsDelay) => Delay(millisecondsDelay, default);

    public static Task Delay(TimeSpan delay) => Delay(delay, default);

    public static Task Delay(TimeSpan delay, System.Threading.CancellationToken cancellationToken) =>
        Delay(System.Threading.CancellationTokenSource.Milliseconds(delay, "delay"), cancellationToken);

    public static Task Delay(int millisecondsDelay, System.Threading.CancellationToken cancellationToken)
    {
        int milliseconds = millisecondsDelay;
        var token = cancellationToken;
        if (milliseconds < -1)
            throw new ArgumentOutOfRangeException("millisecondsDelay");
        if (token.IsCancellationRequested)
            return FromCanceled(token);
        if (milliseconds == 0 && !token.IsCancellationRequested)
            return CompletedTask;
        int slot = -1;
        for (int i = 0; i < delays.Length; i++)
            if (delays[i] == null)
            {
                slot = i;
                break;
            }
        if (slot < 0)
            throw new InvalidOperationException("Delay capacity exceeded (16).");
        var source = new DelaySource(milliseconds, token, slot);
        delays[slot] = source;
        try
        {
            source.Start();
            return source.Task;
        }
        catch
        {
            delays[slot] = null;
            throw;
        }
    }

    internal static void PollDelays(ref bool did)
    {
        for (int i = 0; i < delays.Length; i++)
        {
            var source = delays[i];
            if (source == null)
                continue;
            if (source.Token.IsCancellationRequested)
            {
                source.Cancel();
                did = true;
            }
            else if (Scheduler.NowTicks >= source.Due)
            {
                source.Task.Complete(1, null);
                source.Stop();
                delays[i] = null;
                did = true;
            }
        }
    }

    private sealed class DelaySource
    {
        internal readonly Task Task = new Task();
        internal readonly long Due;
        internal readonly System.Threading.CancellationToken Token;
        private readonly TaskCanceledException cancelled;
        private readonly int slot;
        private System.Threading.CancellationTokenRegistration registration;

        internal DelaySource(int milliseconds, System.Threading.CancellationToken token, int slot)
        {
            Token = token;
            this.slot = slot;
            cancelled = new TaskCanceledException(token);
            Due = milliseconds < 0 ? long.MaxValue : checked(Scheduler.NowTicks + (long)milliseconds * 10000);
        }

        internal void Start()
        {
            if (Token.CanBeCanceled)
                registration = Token.Register(Cancel);
        }

        internal void Stop()
        {
            registration.Dispose();
        }

        internal void Cancel()
        {
            Task.Complete(3, cancelled);
            Stop();
            delays[slot] = null;
        }
    }
}

[AsyncMethodBuilder(typeof(NilFramework.Async.AsyncTaskMethodBuilder<>))]
public partial class Task<T> : Task
{
    private T result = default!;

    internal bool Set(T value)
    {
        if (IsCompleted)
            return false;
        result = value;
        return Complete(1, null);
    }

    public T Result
    {
        get
        {
            Observe();
            return result;
        }
    }

    public new NilFramework.Async.TaskAwaiter<T> GetAwaiter() => new NilFramework.Async.TaskAwaiter<T>(this);
}

public class TaskCompletionSource<T>
{
    private readonly Task<T> task = new Task<T>();
    public Task<T> Task => task;

    public bool TrySetResult(T result) => task.Set(result);

    public void SetResult(T result)
    {
        if (!TrySetResult(result))
            throw new InvalidOperationException("Task already completed.");
    }

    public bool TrySetException(Exception error)
    {
        if (error == null)
            throw new ArgumentNullException("error");
        return task.Complete(2, error);
    }

    public void SetException(Exception error)
    {
        if (!TrySetException(error))
            throw new InvalidOperationException("Task already completed.");
    }

    public bool TrySetCanceled()
    {
        if (task.IsCompleted)
            return false;
        var error = new TaskCanceledException();
        return task.Complete(3, error);
    }

    public bool TrySetCanceled(System.Threading.CancellationToken cancellationToken)
    {
        if (task.IsCompleted)
            return false;
        return task.Complete(3, new TaskCanceledException(cancellationToken));
    }

    public void SetCanceled()
    {
        if (!TrySetCanceled())
            throw new InvalidOperationException("Task already completed.");
    }

    public void SetCanceled(System.Threading.CancellationToken cancellationToken)
    {
        if (!TrySetCanceled(cancellationToken))
            throw new InvalidOperationException("Task already completed.");
    }
}

public sealed class TaskCanceledException : System.OperationCanceledException
{
    public TaskCanceledException()
        : base("Task was canceled.") { }

    internal TaskCanceledException(System.Threading.CancellationToken token)
        : base("Task was canceled.", null, token) { }
}
