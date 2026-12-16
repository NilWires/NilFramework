using System;

namespace NilFramework.Scheduling;

internal sealed class WorkItem
{
    internal Action? Action;
    internal WorkItem? Next;
    internal bool Queued,
        Owned;
    internal int Slot;

    internal WorkItem(Action action, int slot)
    {
        Action = action;
        Slot = slot;
    }
}

public static partial class Scheduler
{
    private static WorkItem? workHead,
        workTail;

    // workReserved counts every pending continuation (reported); tableUsed
    // counts only the bounded explicit registrations that occupy a table slot.
    private static int workReserved,
        workReady,
        tableUsed;
    private static readonly WorkItem?[] reservations = new WorkItem?[64];
    public static int PendingContinuations => workReserved;
    public static int ReadyContinuations => workReady;
    private static WorkItem? prepared;

    // An async method owns one reusable continuation for its whole lifetime, so
    // a suspension never depends on the bounded explicit continuation table.
    internal static WorkItem Own(Action action)
    {
        return new WorkItem(action, -1) { Owned = true };
    }

    internal static void Prepare(WorkItem? item)
    {
        prepared = item;
    }

    internal static WorkItem Reserve(Action action)
    {
        if (action == null)
            throw new ArgumentNullException("action");
        var owned = prepared;
        if (owned != null && ReferenceEquals(owned.Action, action) && !owned.Queued)
        {
            prepared = null;
            workReserved++;
            return owned;
        }
        if (tableUsed >= reservations.Length)
            throw new InvalidOperationException("Continuation capacity exceeded (64).");
        int slot = 0;
        while (reservations[slot] != null)
            slot++;
        var item = new WorkItem(action, slot);
        reservations[slot] = item;
        tableUsed++;
        workReserved++;
        return item;
    }

    internal static void Schedule(WorkItem item)
    {
        if (item.Queued || item.Action == null)
            throw new InvalidOperationException("Continuation is not available.");
        item.Queued = true;
        item.Next = null;
        if (workTail == null)
            workHead = item;
        else
            workTail.Next = item;
        workTail = item;
        workReady++;
    }

    internal static void Release(WorkItem item)
    {
        if (item.Action == null)
            return; // Already consumed by RunAdditional.
        if (item.Queued)
        {
            WorkItem? previous = null;
            var current = workHead;
            while (current != null && current != item)
            {
                previous = current;
                current = current.Next;
            }
            if (current == null)
                throw new InvalidOperationException("Queued continuation is missing.");
            if (previous == null)
                workHead = current.Next;
            else
                previous.Next = current.Next;
            if (workTail == current)
                workTail = previous;
            workReady--;
        }
        if (item.Owned)
        {
            workReserved--;
            item.Queued = false;
            item.Next = null;
            return;
        }
        reservations[item.Slot] = null;
        tableUsed--;
        workReserved--;
        item.Action = null;
        item.Next = null;
    }

    public static void Post(Action action)
    {
        Schedule(Reserve(action));
    }

    static partial void RunAdditional(ref bool did)
    {
        bool polled = false;
        System.Threading.Tasks.Task.PollDelays(ref polled);
        PollDeviceTasks(ref polled);
        var item = workHead;
        if (item == null)
        {
            did = polled;
            return;
        }
        workHead = item.Next;
        if (workHead == null)
            workTail = null;
        if (item.Owned)
        {
            item.Queued = false;
            item.Next = null;
            workReserved--;
            workReady--;
            did = true;
            item.Action!();
            return;
        }
        var action = item.Action;
        item.Action = null;
        item.Next = null;
        reservations[item.Slot] = null;
        tableUsed--;
        workReserved--;
        workReady--;
        did = true;
        action!();
    }

    static partial void PollDeviceTasks(ref bool did);
}
