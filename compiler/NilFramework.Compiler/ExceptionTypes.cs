namespace NilFramework.Compiler;

internal static class ExceptionTypes
{
    private static readonly string[] Names = ["Exception", "SystemException", "NullReferenceException", "IndexOutOfRangeException", "OutOfMemoryException", "ArgumentException", "ArgumentNullException", "ArgumentOutOfRangeException", "OverflowException", "ArithmeticException", "DivideByZeroException", "InvalidOperationException", "NotSupportedException", "ApplicationException", "FormatException", "TypeInitializationException", "InvalidCastException", "NotImplementedException", "TimeoutException"];
    private static readonly int[] Parents = [0,1,2,2,2,2,6,6,10,2,10,2,2,1,2,2,2,2,2];
    public static CliType? Resolve(string name)
    {
        int index = Array.IndexOf(Names, name);
        return index < 0 ? null : new(TypeKind.Exception, Token: index + 1);
    }
    internal static string Name(int token) => Names[token - 1];
    public static bool Assignable(int expected, int actual)
    {
        while (actual > 0 && actual <= Parents.Length) { if (actual == expected) return true; actual = Parents[actual - 1]; }
        return false;
    }
}
