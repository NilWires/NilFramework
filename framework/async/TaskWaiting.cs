using System;
using System.Threading;

namespace System.Threading.Tasks
{
    public partial class Task
    {
        public System.Runtime.CompilerServices.ConfiguredTaskAwaitable ConfigureAwait(bool continueOnCapturedContext) =>
            new System.Runtime.CompilerServices.ConfiguredTaskAwaitable(this);

        public Task WaitAsync(CancellationToken cancellationToken) => WaitAsync(Timeout.Infinite, cancellationToken);

        public Task WaitAsync(TimeSpan timeout) => WaitAsync(timeout, default);

        public Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) =>
            WaitAsync(CancellationTokenSource.Milliseconds(timeout, "timeout"), cancellationToken);

        private Task WaitAsync(int milliseconds, CancellationToken token)
        {
            if (IsCompleted)
                return this;
            if (token.IsCancellationRequested)
                return FromCanceled(token);
            if (milliseconds == Timeout.Infinite && !token.CanBeCanceled)
                return this;
            if (milliseconds == 0)
                return FromException(new TimeoutException());
            return WaitCore(this, milliseconds, token);
        }

        private static async Task WaitCore(Task source, int milliseconds, CancellationToken token)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            try
            {
                var delay = Delay(milliseconds, deadline.Token);
                var winner = await WhenAny(new Task[] { source, delay });
                if (winner == source)
                {
                    await source;
                    return;
                }
                token.ThrowIfCancellationRequested();
                throw new TimeoutException();
            }
            finally
            {
                deadline.Cancel();
            }
        }
    }

    public partial class Task<T>
    {
        public new System.Runtime.CompilerServices.ConfiguredTaskAwaitable<T> ConfigureAwait(
            bool continueOnCapturedContext
        ) => new System.Runtime.CompilerServices.ConfiguredTaskAwaitable<T>(this);

        public new Task<T> WaitAsync(CancellationToken cancellationToken) =>
            WaitTyped(this, base.WaitAsync(cancellationToken));

        public new Task<T> WaitAsync(TimeSpan timeout) => WaitTyped(this, base.WaitAsync(timeout));

        public new Task<T> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) =>
            WaitTyped(this, base.WaitAsync(timeout, cancellationToken));

        private static async Task<T> WaitTyped(Task<T> source, Task waiting)
        {
            await waiting;
            return source.Result;
        }
    }
}

namespace System.Runtime.CompilerServices
{
    // There is one cooperative owner context; neither overload captures an OS
    // SynchronizationContext or schedules a ThreadPool worker.
    public readonly struct ConfiguredTaskAwaitable
    {
        private readonly System.Threading.Tasks.Task task;

        internal ConfiguredTaskAwaitable(System.Threading.Tasks.Task task)
        {
            this.task = task;
        }

        public NilFramework.Async.TaskAwaiter GetAwaiter() => task.GetAwaiter();
    }

    public readonly struct ConfiguredTaskAwaitable<T>
    {
        private readonly System.Threading.Tasks.Task<T> task;

        internal ConfiguredTaskAwaitable(System.Threading.Tasks.Task<T> task)
        {
            this.task = task;
        }

        public NilFramework.Async.TaskAwaiter<T> GetAwaiter() => task.GetAwaiter();
    }
}
