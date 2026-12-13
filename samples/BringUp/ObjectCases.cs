namespace NilFramework.Samples;

public sealed class HeapNode
{
    public int Value;
    public HeapNode? Next;
    public HeapNode(int value, HeapNode? next) { Value = value; Next = next; }
    public int Add(int value) => Value + value;
}

public sealed class HeapPair
{
    public HeapNode Left;
    public HeapNode Right;
    public HeapNode Scratch;
    public bool Flag;
    public HeapPair(HeapNode left, HeapNode right)
    {
        Left = left;
        Right = right;
        // Force a collection inside the constructor while this and both parameters are live.
        Scratch = new HeapNode(left.Value + right.Value, null);
        Flag = left.Value < right.Value;
    }
    public int Total() => Left.Value + Right.Value + Scratch.Value + (Flag ? 1 : 0);
}

public static class ObjectCases
{
    private static HeapNode Make(int value, HeapNode? next) => new HeapNode(value, next);

    public static int Chain(int a, int b)
    {
        HeapNode head = Make(a, null);
        for (int i = 0; i < (b & 15); ++i) head = Make(i, head);
        int sum = 0;
        HeapNode? cursor = head;
        while (cursor != null) { sum += cursor.Value; cursor = cursor.Next; }
        return sum;
    }

    public static int NestedArguments(int a, int b) => new HeapPair(Make(a, null), Make(b, null)).Total();

    public static int Cycle(int a, int b)
    {
        var first = Make(a, null);
        var second = Make(b, first);
        first.Next = second;
        for (int i = 0; i < 20; ++i) _ = new HeapNode(i, null);
        return first.Value + first.Next.Value;
    }

    public static int ReturnedReferences(int a, int b)
    {
        var node = Make(a, Make(b, null));
        return node.Value - node.Next!.Value;
    }

    public static int NullBranch(int a, int b)
    {
        HeapNode? node = a < 0 ? null : Make(a, null);
        return node == null ? b : node.Value;
    }

    public static int InstanceCall(int a, int b) => Make(a, null).Add(b);
}

// Unhandled managed faults for the explicitly experimental object profile.
public static class ObjectFaults
{
    public static int Null(int a, int b)
    {
        HeapNode? node = null;
        return node!.Value + a + b;
    }
    public static int Oom(int a, int b)
    {
        HeapNode? head = null;
        for (int i = 0; i < 1024; ++i) head = new HeapNode(i, head);
        return head!.Value + a + b;
    }
}

public sealed class FinalizedNode { ~FinalizedNode() { } }
public class BaseNode { }
public sealed class DerivedNode : BaseNode { }
public class VirtualNode { public virtual int Get() => 1; }
public static class ObjectRejected
{
    public static int Finalizer(int a, int b) => new FinalizedNode() == null ? a : b;
    public static int Inheritance(int a, int b) => new DerivedNode() == null ? a : b;
    public static int Virtual(int a, int b) => new VirtualNode().Get() + a + b;
}
