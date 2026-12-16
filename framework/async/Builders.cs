using System;
using System.Threading.Tasks;

namespace System.Runtime.CompilerServices
{
    public interface IAsyncStateMachine
    {
        void MoveNext();
        void SetStateMachine(IAsyncStateMachine stateMachine);
    }

    public interface INotifyCompletion
    {
        void OnCompleted(Action continuation);
    }

    public interface ICriticalNotifyCompletion : INotifyCompletion
    {
        void UnsafeOnCompleted(Action continuation);
    }
}

namespace NilFramework.Async
{
    using System.Runtime.CompilerServices;

    internal sealed class Runner<T> : IAsyncStateMachine
        where T : IAsyncStateMachine
    {
        private T state;
        internal readonly Action Resume;

        internal Runner(T state)
        {
            this.state = state;
            Resume = new Action(Run);
        }

        private void Run()
        {
            MoveNext();
        }

        public void MoveNext()
        {
            state.MoveNext();
        }

        public void SetStateMachine(IAsyncStateMachine machine)
        {
            state.SetStateMachine(machine);
        }
    }

    public struct AsyncTaskMethodBuilder
    {
        private Task task;
        private IAsyncStateMachine? runner;

        public static AsyncTaskMethodBuilder Create()
        {
            return new AsyncTaskMethodBuilder { task = new Task() };
        }

        public Task Task => task;

        public void SetResult()
        {
            task.Complete(1, null);
        }

        public void SetException(Exception error)
        {
            task.Complete(error is OperationCanceledException ? 3 : 2, error);
        }

        public void SetStateMachine(IAsyncStateMachine machine)
        {
            runner = machine;
        }

        public void Start<T>(ref T machine)
            where T : IAsyncStateMachine
        {
            var next = new Runner<T>(machine);
            runner = next;
            task.Owner = next;
            task.Resume = next.Resume;
            task.Reserved = NilFramework.Scheduling.Scheduler.Own(next.Resume);
            next.SetStateMachine(next);
            next.MoveNext();
        }

        public void AwaitOnCompleted<A, S>(ref A awaiter, ref S machine)
            where A : INotifyCompletion
            where S : IAsyncStateMachine
        {
            NilFramework.Scheduling.Scheduler.Prepare(task.Reserved);
            try
            {
                awaiter.OnCompleted(task.Resume!);
            }
            finally
            {
                NilFramework.Scheduling.Scheduler.Prepare(null);
            }
        }

        public void AwaitUnsafeOnCompleted<A, S>(ref A awaiter, ref S machine)
            where A : ICriticalNotifyCompletion
            where S : IAsyncStateMachine
        {
            NilFramework.Scheduling.Scheduler.Prepare(task.Reserved);
            try
            {
                awaiter.UnsafeOnCompleted(task.Resume!);
            }
            finally
            {
                NilFramework.Scheduling.Scheduler.Prepare(null);
            }
        }
    }

    public struct AsyncTaskMethodBuilder<T>
    {
        private Task<T> task;
        private IAsyncStateMachine? runner;

        public static AsyncTaskMethodBuilder<T> Create()
        {
            return new AsyncTaskMethodBuilder<T> { task = new Task<T>() };
        }

        public Task<T> Task => task;

        public void SetResult(T value)
        {
            task.Set(value);
        }

        public void SetException(Exception error)
        {
            task.Complete(error is OperationCanceledException ? 3 : 2, error);
        }

        public void SetStateMachine(IAsyncStateMachine machine)
        {
            runner = machine;
        }

        public void Start<S>(ref S machine)
            where S : IAsyncStateMachine
        {
            var next = new Runner<S>(machine);
            runner = next;
            task.Owner = next;
            task.Resume = next.Resume;
            task.Reserved = NilFramework.Scheduling.Scheduler.Own(next.Resume);
            next.SetStateMachine(next);
            next.MoveNext();
        }

        public void AwaitOnCompleted<A, S>(ref A awaiter, ref S machine)
            where A : INotifyCompletion
            where S : IAsyncStateMachine
        {
            NilFramework.Scheduling.Scheduler.Prepare(task.Reserved);
            try
            {
                awaiter.OnCompleted(task.Resume!);
            }
            finally
            {
                NilFramework.Scheduling.Scheduler.Prepare(null);
            }
        }

        public void AwaitUnsafeOnCompleted<A, S>(ref A awaiter, ref S machine)
            where A : ICriticalNotifyCompletion
            where S : IAsyncStateMachine
        {
            NilFramework.Scheduling.Scheduler.Prepare(task.Reserved);
            try
            {
                awaiter.UnsafeOnCompleted(task.Resume!);
            }
            finally
            {
                NilFramework.Scheduling.Scheduler.Prepare(null);
            }
        }
    }

    public struct TaskAwaiter : ICriticalNotifyCompletion
    {
        private readonly Task task;

        internal TaskAwaiter(Task task)
        {
            this.task = task;
        }

        public bool IsCompleted => task.IsCompleted;

        public void GetResult()
        {
            task.Observe();
        }

        public void OnCompleted(Action continuation)
        {
            task.Continue(continuation);
        }

        public void UnsafeOnCompleted(Action continuation)
        {
            task.Continue(continuation);
        }
    }

    public struct TaskAwaiter<T> : ICriticalNotifyCompletion
    {
        private readonly Task<T> task;

        internal TaskAwaiter(Task<T> task)
        {
            this.task = task;
        }

        public bool IsCompleted => task.IsCompleted;

        public T GetResult() => task.Result;

        public void OnCompleted(Action continuation)
        {
            task.Continue(continuation);
        }

        public void UnsafeOnCompleted(Action continuation)
        {
            task.Continue(continuation);
        }
    }

    public struct YieldAwaitable
    {
        public YieldAwaiter GetAwaiter() => new YieldAwaiter();

        public struct YieldAwaiter : ICriticalNotifyCompletion
        {
            public bool IsCompleted => false;

            public void GetResult() { }

            public void OnCompleted(Action action)
            {
                NilFramework.Scheduling.Scheduler.Post(action);
            }

            public void UnsafeOnCompleted(Action action)
            {
                NilFramework.Scheduling.Scheduler.Post(action);
            }
        }
    }
}
