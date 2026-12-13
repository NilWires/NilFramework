using System;
namespace System.Threading;

public class SynchronizationLockException : SystemException
{
    public SynchronizationLockException():base("The current managed owner does not hold this monitor."){}
    public SynchronizationLockException(string message):base(message){}
    public SynchronizationLockException(string message,Exception innerException):base(message,innerException){}
}

/// <summary>Reentrant monitors for the serialized managed owner; not an OS-thread mutex.</summary>
public static class Monitor
{
    private const int Capacity=32;
    private static object?[]? owners;
    private static int[]? depths;
    private static int Find(object obj)
    {
        if(owners!=null)for(int i=0;i<Capacity;i++)if(ReferenceEquals(owners[i],obj))return i;
        return -1;
    }
    public static void Enter(object obj)
    {
        if(obj==null)throw new ArgumentNullException(nameof(obj));
        int found=Find(obj);
        if(found>=0){if(depths![found]==int.MaxValue)throw new InvalidOperationException("Monitor recursion budget exceeded.");depths[found]++;return;}
        if(owners==null){
            // Publish the paired tables only after both allocations succeed.
            var nextOwners=new object?[Capacity];var nextDepths=new int[Capacity];owners=nextOwners;depths=nextDepths;
        }
        for(int i=0;i<Capacity;i++)if(owners[i]==null){owners[i]=obj;depths![i]=1;return;}
        throw new InvalidOperationException("Managed monitor budget exceeded (32 held objects).");
    }
    public static void Enter(object obj,ref bool lockTaken)
    {
        if(lockTaken)throw new ArgumentException("lockTaken must initially be false.",nameof(lockTaken));
        Enter(obj);lockTaken=true;
    }
    public static void Exit(object obj)
    {
        if(obj==null)throw new ArgumentNullException(nameof(obj));
        int found=Find(obj);if(found<0)throw new SynchronizationLockException();
        if(--depths![found]==0)owners![found]=null;
    }
    public static bool IsEntered(object obj)
    {
        if(obj==null)throw new ArgumentNullException(nameof(obj));return Find(obj)>=0;
    }
}
