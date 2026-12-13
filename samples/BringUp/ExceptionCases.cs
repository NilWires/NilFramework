namespace NilFramework.Samples;

public sealed class ExceptionTrace { public int Value; public Exception? Saved; }

public static class ExceptionCases
{
    public static int BoundedOOM(int a, int b)
    {
        var t = new ExceptionTrace();
        HeapNode? head = null;
        try {
            try { for (int i = 0; i < 10000; ++i) head = new HeapNode(i, head); return -1000; }
            finally { t.Value = 100; }
        }
        catch (OutOfMemoryException e) { return a + b + t.Value + (e.Message[0] == 'I' ? 1 : 0); }
    }
    private static void Fail(int value) { if ((value & 1) == 0) throw new InvalidOperationException("failure"); }
    public static int BasicCatch(int a, int b)
    {
        try { Fail(a); return a + b; }
        catch (InvalidOperationException e) { return b + e.Message.Length; }
    }
    public static int CatchOrder(int a, int b)
    {
        try { if ((a & 1) == 0) throw new ArgumentException("arg"); throw new InvalidOperationException("op"); }
        catch (ArgumentException e) { return b + e.Message.Length + 10; }
        catch (SystemException e) { return b + e.Message.Length + 20; }
        catch (Exception) { return -100; }
    }
    private static int ReturnWithFinally(ExceptionTrace trace, int a)
    {
        try { trace.Value = 1; return a; }
        finally { trace.Value = trace.Value * 10 + 2; }
    }
    public static int EarlyReturn(int a, int b)
    {
        var trace = new ExceptionTrace();
        int value = ReturnWithFinally(trace, a);
        return value + trace.Value * 100 + b;
    }
    public static int NestedFinally(int a, int b)
    {
        var t = new ExceptionTrace();
        try {
            try { t.Value = 1; Fail(a); t.Value = 2; }
            finally { t.Value = t.Value * 10 + 3; _ = new HeapNode(b, null); }
        }
        catch (Exception e) { t.Value = t.Value * 10 + e.Message.Length; }
        finally { t.Value = t.Value * 10 + 4; }
        return t.Value;
    }
    public static int LoopLeave(int a, int b)
    {
        int sum = a;
        for (int i = 0; i < 5; ++i) {
            try { if (i == 1) continue; if (i == 3) break; sum += b; }
            finally { sum += i + 10; }
        }
        return sum;
    }
    public static int Rethrow(int a, int b)
    {
        var t = new ExceptionTrace();
        try {
            try { throw new ApplicationException("original"); }
            catch (Exception e) { t.Saved = e; _ = new HeapNode(a, null); throw; }
        }
        catch (Exception e) { return ((object)e == (object?)t.Saved ? 100 : 0) + e.Message.Length + b; }
    }
    public static int FinallyReplaces(int a, int b)
    {
        try { try { throw new InvalidOperationException("old"); } finally { throw new FormatException("new"); } }
        catch (FormatException e) { return a + b + e.Message.Length; }
        catch (InvalidOperationException) { return -1000; }
    }
    public static int FinallyPreserves(int a, int b)
    {
        var t = new ExceptionTrace();
        try {
            try { throw new InvalidOperationException("original"); }
            finally {
                try { throw new ArgumentException("inside"); }
                catch (ArgumentException e) { t.Value = e.Message.Length; _ = new string((char)a, 3); }
                finally { t.Value += 10; }
            }
        }
        catch (InvalidOperationException e) { return t.Value + e.Message.Length + b; }
    }
    public static int InnerException(int a, int b)
    {
        try { try { throw new Exception("inner"); } catch (Exception e) { throw new InvalidOperationException("outer", e); } }
        catch (InvalidOperationException e) { return e.Message.Length + e.InnerException!.Message.Length + a + b; }
    }
    public static int ThrowNull(int a, int b)
    {
        Exception? e = null;
        try { throw e!; } catch (NullReferenceException) { return a + b + 3; }
    }
    public static int CatchBounds(int a, int b)
    {
        try { int[] array = new int[1]; return array[a]; }
        catch (IndexOutOfRangeException) { return b + 4; }
    }
    public static int CatchNull(int a, int b)
    {
        try { HeapNode? node = null; return node!.Value; }
        catch (SystemException) { return a + b + 5; }
    }
    public static int Checked(int a, int b)
    {
        try { return checked(a + b); }
        catch (ArithmeticException) { return 100 + (a & 7); }
    }
    public static int CheckedMultiply(int a, int b)
    {
        try { return checked(a * b); }
        catch (OverflowException) { return 200 + (b & 7); }
    }
    public static int CatchStringRange(int a, int b)
    {
        try { return "abc".Substring(a, b).Length; }
        catch (ArgumentOutOfRangeException) { return a + b + 8; }
    }
    public static int CatchOOM(int a, int b)
    {
        var t = new ExceptionTrace();
        try { try { _ = new int[int.MaxValue]; return -1; } finally { t.Value = 10; } }
        catch (OutOfMemoryException e) { return a + b + t.Value + (e.Message.Length > 0 ? 1 : 0); }
    }
    public static int CatchAll(int a, int b)
    {
        try { Fail(a); return a; } catch { return b; }
    }
    private static Exception MakeException(int a) => new Exception(new string((char)a, 4), new ApplicationException("inner"));
    public static int TemporaryRoots(int a, int b)
    {
        try { throw MakeException(a); }
        catch (Exception e) { _ = new HeapNode(b, null); return e.Message.Length + e.InnerException!.Message.Length + a; }
    }
    public static int DefaultMessages(int a, int b) => new Exception().Message.Length + new SystemException().Message.Length + new InvalidOperationException().Message.Length + a + b;
    public static int ArgumentNames(int a, int b)
    {
        try {
            if ((a & 1) == 0) throw new ArgumentNullException(new string('x', 3));
            throw new ArgumentOutOfRangeException("count", "bad count");
        }
        catch (ArgumentException e) { return e.Message.Length + (e.ParamName ?? "none").Length + a + b; }
    }
    public static int ArgumentInner(int a, int b)
    {
        try { throw new ArgumentException(new string('m', 3), new string('p', 2), new Exception("inner")); }
        catch (ArgumentException e) { return e.Message.Length + e.ParamName!.Length + e.InnerException!.Message.Length + a + b; }
    }
    public static int NullMessages(int a, int b) => new InvalidOperationException((string?)null).Message.Length + new ArgumentException((string?)null).Message.Length + new ArgumentNullException("p", (string?)null).Message.Length + a + b;
    public static int TemporaryMessage(int a, int b) => new ArgumentNullException(new string((char)a, 2)).Message.Length + new ArgumentException("bad", string.Empty).Message.Length + b;
    private static HeapNode ConstructorCaller(int a) => new ThrowingNode(a).Node;
    public static int ConstructorThrows(int a, int b)
    {
        try { return ConstructorCaller(a).Value + b; }
        catch (NotSupportedException e) { return e.Message.Length + b; }
    }
}

public static class NativeExceptionCases
{
    [System.Runtime.InteropServices.DllImport("nilframework", EntryPoint = "native_raise", CallingConvention = System.Runtime.InteropServices.CallingConvention.Cdecl)]
    private static extern int NativeRaise(int value);
    public static int NativeBoundary(int a, int b)
    {
        var t = new ExceptionTrace(); int result;
        try { result = NativeRaise(a) + b; }
        catch (InvalidOperationException) { result = b - a; }
        finally { t.Value = 10; }
        return result + t.Value;
    }
}

public sealed class ThrowingNode
{
    public HeapNode Node;
    public ThrowingNode(int a) { Node = new HeapNode(a, null); if ((a & 1) == 0) throw new NotSupportedException("constructor"); }
}

public static class ExceptionRejected
{
    public static int Filtered(int a, int b)
    {
        try { throw new Exception("filter"); }
        catch (Exception) when (a >= 0) { return a; }
        catch (Exception) { return b; }
    }
}
