using System;
using NilFramework.Scheduling;

namespace System.Threading.Tasks;

public partial class Task
{
    public static Task WhenAll(params Task[] tasks)
    {
        var group = new AllGroup(Snapshot(tasks, false));
        group.Start();
        return group.Output;
    }

    public static Task<T[]> WhenAll<T>(params Task<T>[] tasks)
    {
        var group = new AllGroup<T>(Snapshot(tasks, false));
        group.Start();
        return group.Promise;
    }

    public static Task<Task> WhenAny(params Task[] tasks)
    {
        var group = new AnyGroup(Snapshot(tasks, true));
        group.Start();
        return group.Promise;
    }

    public static Task<Task<T>> WhenAny<T>(params Task<T>[] tasks)
    {
        var group = new AnyGroup<T>(Snapshot(tasks, true));
        group.Start();
        return group.Promise;
    }

    private static Task[] Snapshot(Task[] tasks, bool any)
    {
        if (tasks == null)
            throw new ArgumentNullException("tasks");
        if (any && tasks.Length == 0)
            throw new ArgumentException("WhenAny requires at least one task.");
        var copy = new Task[tasks.Length];
        for (int i = 0; i < tasks.Length; i++)
        {
            if (tasks[i] == null)
                throw new ArgumentException("A task is null.");
            copy[i] = tasks[i];
        }
        return copy;
    }

    private static Task[] Snapshot<T>(Task<T>[] tasks, bool any)
    {
        if (tasks == null)
            throw new ArgumentNullException("tasks");
        if (any && tasks.Length == 0)
            throw new ArgumentException("WhenAny requires at least one task.");
        var copy = new Task[tasks.Length];
        for (int i = 0; i < tasks.Length; i++)
        {
            if (tasks[i] == null)
                throw new ArgumentException("A task is null.");
            copy[i] = tasks[i];
        }
        return copy;
    }

    private sealed class JoinWaiter
    {
        internal JoinGroup? Group;
        internal readonly int Index;
        internal WorkItem? Item;

        internal JoinWaiter(JoinGroup group, int index)
        {
            Group = group;
            Index = index;
        }

        internal void Run()
        {
            Group?.Arrive(Index);
        }
    }

    private abstract class JoinGroup
    {
        protected readonly Task[] Inputs;
        internal readonly Task Output;
        private readonly bool any;
        private JoinWaiter?[]? waiters;
        private int remaining;
        private bool active;

        protected JoinGroup(Task[] inputs, Task output, bool any)
        {
            Inputs = inputs;
            Output = output;
            this.any = any;
        }

        internal void Start()
        {
            for (int i = 0; i < Inputs.Length; i++)
            {
                if (Inputs[i].IsCompleted)
                {
                    if (any)
                    {
                        Finish(Inputs[i]);
                        return;
                    }
                }
                else
                    remaining++;
            }
            if (remaining == 0)
            {
                Finish(null);
                return;
            }
            // Reserve every node before publishing any subscription. A capacity/OOM
            // failure rolls back both allocated and attached nodes without orphan roots.
            waiters = new JoinWaiter?[Inputs.Length];
            try
            {
                for (int i = 0; i < Inputs.Length; i++)
                    if (!Inputs[i].IsCompleted)
                    {
                        var waiter = new JoinWaiter(this, i);
                        waiters[i] = waiter;
                        waiter.Item = Scheduler.Reserve(new Action(waiter.Run));
                    }
                active = true;
                for (int i = 0; i < Inputs.Length; i++)
                {
                    var waiter = waiters[i];
                    if (waiter != null)
                        Inputs[i].Attach(waiter.Item!);
                }
            }
            catch
            {
                Cleanup();
                throw;
            }
        }

        internal void Arrive(int index)
        {
            if (!active)
                return;
            if (any)
                Finish(Inputs[index]);
            else if (--remaining == 0)
                Finish(null);
        }

        private void Cleanup()
        {
            active = false;
            var saved = waiters;
            waiters = null;
            if (saved == null)
                return;
            for (int i = 0; i < saved.Length; i++)
            {
                var waiter = saved[i];
                if (waiter == null)
                    continue;
                if (waiter.Item != null)
                    Inputs[i].Detach(waiter.Item);
                waiter.Item = null;
                waiter.Group = null;
            }
        }

        private void Finish(Task? winner)
        {
            try
            {
                if (!any)
                {
                    int count = 0;
                    Exception? canceled = null;
                    for (int i = 0; i < Inputs.Length; i++)
                    {
                        count = checked(count + Inputs[i].FaultCount);
                        if (canceled == null)
                            canceled = Inputs[i].CancellationError;
                    }
                    if (count != 0)
                    {
                        var errors = new Exception[count];
                        int next = 0;
                        for (int i = 0; i < Inputs.Length; i++)
                        for (int j = 0; j < Inputs[i].FaultCount; j++)
                            errors[next++] = Inputs[i].FaultAt(j);
                        Cleanup();
                        Output.CompleteFaults(errors);
                        return;
                    }
                    if (canceled != null)
                    {
                        Cleanup();
                        Output.Complete(3, canceled);
                        return;
                    }
                }
                Prepare(winner);
                Cleanup();
                Publish(winner);
            }
            catch (Exception error)
            {
                Cleanup();
                Output.Complete(2, error);
            }
        }

        protected virtual void Prepare(Task? winner) { }

        protected abstract void Publish(Task? winner);
    }

    private sealed class AllGroup : JoinGroup
    {
        internal AllGroup(Task[] inputs)
            : base(inputs, new Task(), false) { }

        protected override void Publish(Task? winner)
        {
            Output.Complete(1, null);
        }
    }

    private sealed class AllGroup<T> : JoinGroup
    {
        internal readonly Task<T[]> Promise;
        private readonly T[] results;

        internal AllGroup(Task[] inputs)
            : base(inputs, new Task<T[]>(), false)
        {
            Promise = (Task<T[]>)Output;
            results = new T[inputs.Length];
        }

        protected override void Prepare(Task? winner)
        {
            for (int i = 0; i < Inputs.Length; i++)
                results[i] = ((Task<T>)Inputs[i]).Result;
        }

        protected override void Publish(Task? winner)
        {
            Promise.Set(results);
        }
    }

    private sealed class AnyGroup : JoinGroup
    {
        internal readonly Task<Task> Promise;

        internal AnyGroup(Task[] inputs)
            : base(inputs, new Task<Task>(), true)
        {
            Promise = (Task<Task>)Output;
        }

        protected override void Publish(Task? winner)
        {
            Promise.Set(winner!);
        }
    }

    private sealed class AnyGroup<T> : JoinGroup
    {
        internal readonly Task<Task<T>> Promise;

        internal AnyGroup(Task[] inputs)
            : base(inputs, new Task<Task<T>>(), true)
        {
            Promise = (Task<Task<T>>)Output;
        }

        protected override void Publish(Task? winner)
        {
            Promise.Set((Task<T>)winner!);
        }
    }
}
