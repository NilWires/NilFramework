// The table of built-in exception classes.
//
// The exception classes of namespace System listed here are implemented by the C runtime. Each is identified by
// a small number, its "kind": the 1-based position in Names. The same numbering is the HA_EX_* enumeration in
// runtime/include/nilframework_runtime.h and the index (minus one) into the runtime's ha_exception_types array,
// so the two lists must stay in the same order. In the compiler a built-in exception type is a CliType of kind
// TypeKind.Exception whose Token is the kind number; generated code passes that number to ha_exception_raise,
// ha_exception_create and ha_exception_matches.
namespace NilFramework.Compiler;

/// <summary>Name lookup and inheritance of the built-in exception classes.</summary>
internal static class ExceptionTypes
{
    /// <summary>The class names without namespace; the kind number of a class is its index plus one.</summary>
    private static readonly string[] Names =
    [
        "Exception",
        "SystemException",
        "NullReferenceException",
        "IndexOutOfRangeException",
        "OutOfMemoryException",
        "ArgumentException",
        "ArgumentNullException",
        "ArgumentOutOfRangeException",
        "OverflowException",
        "ArithmeticException",
        "DivideByZeroException",
        "InvalidOperationException",
        "NotSupportedException",
        "ApplicationException",
        "FormatException",
        "TypeInitializationException",
        "InvalidCastException",
        "NotImplementedException",
        "TimeoutException",
    ];

    /// <summary>
    /// The kind number of the base class of each class, in the order of <see cref="Names"/>; 0 marks the root.
    /// Exception (1) has no base here; SystemException (2) and ApplicationException (14) derive from Exception;
    /// ArgumentNullException (7) and ArgumentOutOfRangeException (8) from ArgumentException (6);
    /// OverflowException (9) and DivideByZeroException (11) from ArithmeticException (10); every other class
    /// from SystemException (2).
    /// </summary>
    private static readonly int[] Parents = [0, 1, 2, 2, 2, 2, 6, 6, 10, 2, 10, 2, 2, 1, 2, 2, 2, 2, 2];

    /// <summary>
    /// Returns the type of the built-in exception class with the given name (without namespace), or null
    /// when the name is not in the table.
    /// </summary>
    public static CliType? Resolve(string name)
    {
        int index = Array.IndexOf(Names, name);
        return index < 0 ? null : new(TypeKind.Exception, Token: index + 1);
    }

    /// <summary>Returns the class name for a kind number (1-based).</summary>
    internal static string Name(int token) => Names[token - 1];

    /// <summary>
    /// Tells whether an exception of kind <paramref name="actual"/> can be assigned to a location of kind
    /// <paramref name="expected"/>, that is, whether the classes are the same or the second derives from the
    /// first. Kind numbers outside the table are not assignable to anything.
    /// </summary>
    public static bool Assignable(int expected, int actual)
    {
        // Walk from the actual class up its chain of base classes until the expected one or the root is reached.
        while (actual > 0 && actual <= Parents.Length)
        {
            if (actual == expected)
                return true;
            actual = Parents[actual - 1];
        }
        return false;
    }
}
